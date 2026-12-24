CREATE TABLE public.mandates (
    id uuid PRIMARY KEY,
    agent_id uuid NOT NULL REFERENCES public.agents,
    token_digest bytea UNIQUE NOT NULL CHECK(octet_length(token_digest)=32),
    category text NOT NULL CHECK(length(category) BETWEEN 1 AND 80),
    sku text NOT NULL CHECK(length(sku)<=80),
    cap bigint NOT NULL CHECK(cap BETWEEN 1 AND 100000000),
    threshold bigint NOT NULL CHECK(threshold BETWEEN 0 AND cap),
    expires_at timestamptz NOT NULL,
    revoked_at timestamptz
);
CREATE INDEX mandate_agent ON public.mandates(agent_id);
CREATE TABLE public.delegations (
    id uuid PRIMARY KEY DEFAULT gen_random_uuid(),
    mandate_id uuid NOT NULL REFERENCES public.mandates,
    request_id uuid NOT NULL,
    reservation_id uuid UNIQUE NOT NULL REFERENCES public.reservations,
    sku text NOT NULL,
    deadline timestamptz NOT NULL,
    decision text NOT NULL CHECK(decision IN ('pending','accepted','denied','expired','revoked')),
    UNIQUE(mandate_id,request_id)
);
CREATE INDEX review_deadline ON public.delegations(deadline) WHERE decision='pending';
CREATE TABLE audit.mandate_events (
    mandate_id uuid NOT NULL REFERENCES public.mandates,
    attempt uuid REFERENCES public.delegations,
    event text NOT NULL,
    recorded_at timestamptz NOT NULL DEFAULT clock_timestamp()
);

CREATE VIEW public.agent_ledger AS
SELECT t.id,t.mandate_id,t.request_id,t.sku,t.deadline,r.drop_id,r.price_cents,
       coalesce(o.status,t.decision) AS state
FROM public.delegations t JOIN public.reservations r ON r.id=t.reservation_id
LEFT JOIN public.orders o ON o.reservation_id=r.id;

CREATE FUNCTION public.issue_mandate(buyer uuid, agent uuid, mid uuid, digest bytea, cat text,
    item text, maximum bigint, approval bigint, until_at timestamptz)
RETURNS boolean LANGUAGE plpgsql SECURITY DEFINER SET search_path=pg_catalog AS $$
BEGIN
    PERFORM 1 FROM public.agents WHERE id=agent AND owner_id=buyer AND revoked_at IS NULL FOR UPDATE;
    IF NOT FOUND OR until_at<=clock_timestamp() OR until_at>clock_timestamp()+interval '1 hour'
        THEN RETURN false; END IF;
    INSERT INTO public.mandates(id,agent_id,token_digest,category,sku,cap,threshold,expires_at)
        VALUES(mid,agent,digest,cat,item,maximum,approval,until_at);
    INSERT INTO audit.mandate_events VALUES(mid,NULL,'issued',DEFAULT);
    RETURN true;
END $$;

CREATE FUNCTION public.owner_mandates(buyer uuid) RETURNS jsonb
LANGUAGE sql STABLE SECURITY DEFINER SET search_path=pg_catalog AS $$
    SELECT coalesce(jsonb_agg(jsonb_build_object('id',m.id,'agentId',a.id,'agent',a.name,
        'category',m.category,'sku',m.sku,'capCents',m.cap,'thresholdCents',m.threshold,
        'expiresAt',m.expires_at,'revokedAt',m.revoked_at,'spentCents',x.spent,
        'reservedCents',x.reserved,'attempts',x.items) ORDER BY m.expires_at DESC),'[]'::jsonb)
    FROM public.mandates m JOIN public.agents a ON a.id=m.agent_id
    CROSS JOIN LATERAL (
        SELECT coalesce(sum(price_cents) FILTER(WHERE state='paid'),0) spent,
            coalesce(sum(price_cents) FILTER(WHERE state IN ('pending','processing')),0) reserved,
            coalesce(jsonb_agg(jsonb_build_object('id',id,'sku',sku,'dropId',drop_id,'amountCents',price_cents,
                'status',state,'deadline',deadline) ORDER BY deadline DESC),'[]'::jsonb) items
        FROM public.agent_ledger WHERE mandate_id=m.id
    ) x WHERE a.owner_id=buyer
$$;

-- Caller holds the policy and attempt locks. Only pending attempts can transition.
CREATE FUNCTION public.resolve_attempt(t public.delegations, outcome text) RETURNS void
LANGUAGE plpgsql SET search_path=pg_catalog AS $$
DECLARE r public.reservations%ROWTYPE;
BEGIN
    SELECT * INTO STRICT r FROM public.reservations WHERE id=t.reservation_id;
    PERFORM 1 FROM public.drops WHERE id=r.drop_id FOR UPDATE;
    IF t.deadline<=clock_timestamp() THEN outcome:='expired'; END IF;
    UPDATE public.delegations SET decision=outcome WHERE id=t.id AND decision='pending';
    IF NOT FOUND THEN RETURN; END IF;
    IF outcome='accepted' THEN
        INSERT INTO public.orders(customer_id,request_id,reservation_id,method)
            VALUES(r.customer_id,gen_random_uuid(),r.id,'demo_success');
    ELSE
        UPDATE public.reservations SET state='released' WHERE id=r.id AND state='paying';
        IF NOT FOUND THEN RAISE EXCEPTION 'Missing pending stock'; END IF;
        UPDATE public.drops SET held=held-1 WHERE id=r.drop_id;
    END IF;
    INSERT INTO audit.mandate_events VALUES(t.mandate_id,t.id,outcome,DEFAULT);
END $$;

CREATE FUNCTION public.review_attempt(buyer uuid, target uuid, approve boolean) RETURNS text
LANGUAGE plpgsql SECURITY DEFINER SET search_path=pg_catalog AS $$
DECLARE t public.delegations%ROWTYPE; m public.mandates%ROWTYPE; result text;
BEGIN
    PERFORM 1 FROM public.customers WHERE id=buyer AND active FOR UPDATE;
    IF NOT FOUND THEN RETURN 'missing'; END IF;
    PERFORM 1 FROM public.agents a JOIN public.mandates p ON a.id=p.agent_id
        JOIN public.delegations d ON d.mandate_id=p.id
        WHERE d.id=target AND a.owner_id=buyer AND a.revoked_at IS NULL AND p.revoked_at IS NULL
        FOR UPDATE OF a;
    IF NOT FOUND THEN RETURN 'missing'; END IF;
    SELECT p.* INTO m FROM public.mandates p JOIN public.delegations d ON d.mandate_id=p.id
        WHERE d.id=target AND p.revoked_at IS NULL FOR UPDATE OF p;
    IF NOT FOUND THEN RETURN 'missing'; END IF;
    SELECT * INTO t FROM public.delegations WHERE id=target FOR UPDATE;
    IF t.decision='pending' THEN
        PERFORM public.resolve_attempt(t,CASE WHEN approve THEN 'accepted' ELSE 'denied' END);
    END IF;
    SELECT decision INTO result FROM public.delegations WHERE id=target;
    RETURN result;
END $$;

CREATE FUNCTION public.revoke_mandate(buyer uuid, target uuid) RETURNS boolean
LANGUAGE plpgsql SECURITY DEFINER SET search_path=pg_catalog AS $$
DECLARE t public.delegations%ROWTYPE;
BEGIN
    UPDATE public.mandates m SET revoked_at=clock_timestamp()
        FROM public.agents a WHERE m.id=target AND m.agent_id=a.id AND a.owner_id=buyer AND m.revoked_at IS NULL;
    IF NOT FOUND THEN RETURN EXISTS(SELECT FROM public.mandates m JOIN public.agents a ON a.id=m.agent_id
        WHERE m.id=target AND a.owner_id=buyer); END IF;
    FOR t IN SELECT d.* FROM public.delegations d JOIN public.reservations r ON r.id=d.reservation_id
        WHERE d.mandate_id=target AND d.decision='pending' ORDER BY r.drop_id FOR UPDATE OF d LOOP
        PERFORM public.resolve_attempt(t,'revoked');
    END LOOP;
    INSERT INTO audit.mandate_events VALUES(target,NULL,'revoked',DEFAULT);
    RETURN true;
END $$;

CREATE FUNCTION public.cascade_agent_revocation() RETURNS trigger
LANGUAGE plpgsql SET search_path=pg_catalog AS $$
BEGIN
    PERFORM public.revoke_mandate(NEW.owner_id,id) FROM public.mandates
        WHERE agent_id=NEW.id AND revoked_at IS NULL ORDER BY id;
    RETURN NEW;
END $$;
CREATE TRIGGER revoke_permissions AFTER UPDATE OF revoked_at ON public.agents
    FOR EACH ROW WHEN (NEW.revoked_at IS NOT NULL) EXECUTE FUNCTION public.cascade_agent_revocation();

CREATE FUNCTION public.timeout_review() RETURNS boolean
LANGUAGE plpgsql SECURITY DEFINER SET search_path=pg_catalog AS $$
DECLARE t public.delegations%ROWTYPE;
BEGIN
    SELECT * INTO t FROM public.delegations WHERE decision='pending' AND deadline<=clock_timestamp()
        ORDER BY deadline LIMIT 1 FOR UPDATE SKIP LOCKED;
    IF NOT FOUND THEN RETURN false; END IF;
    PERFORM public.resolve_attempt(t,'expired');
    RETURN true;
END $$;

CREATE FUNCTION public.delegate_purchase(buyer uuid, agent uuid, mid uuid, digest_key bytea,
    target uuid, request uuid, pass uuid, pass_until timestamptz)
RETURNS jsonb LANGUAGE plpgsql SECURITY DEFINER SET search_path=pg_catalog AS $$
DECLARE m public.mandates%ROWTYPE; d public.drops%ROWTYPE; used numeric;
    prior public.agent_ledger%ROWTYPE; t public.delegations%ROWTYPE; result jsonb; claim uuid;
BEGIN
    PERFORM 1 FROM public.customers WHERE id=buyer AND active FOR UPDATE;
    IF NOT FOUND THEN RETURN '{"status":"forbidden"}'; END IF;
    PERFORM 1 FROM public.agents WHERE id=agent AND owner_id=buyer AND revoked_at IS NULL FOR UPDATE;
    IF NOT FOUND THEN RETURN '{"status":"forbidden"}'; END IF;
    SELECT * INTO m FROM public.mandates WHERE id=mid AND agent_id=agent AND token_digest=digest_key
        AND revoked_at IS NULL FOR UPDATE;
    IF NOT FOUND OR m.expires_at<=clock_timestamp() THEN RETURN '{"status":"forbidden"}'; END IF;
    SELECT * INTO prior FROM public.agent_ledger WHERE mandate_id=mid AND request_id=request;
    IF FOUND THEN
        IF prior.drop_id<>target THEN RETURN '{"status":"key_conflict"}'; END IF;
        RETURN jsonb_build_object('id',prior.id,'status',prior.state,'amountCents',prior.price_cents);
    END IF;
    SELECT * INTO d FROM public.drops WHERE id=target FOR UPDATE;
    IF NOT FOUND OR d.currency<>'USD' OR (m.sku<>'' AND m.sku<>d.sku) OR NOT EXISTS
        (SELECT FROM public.products WHERE sku=d.sku AND category=m.category) THEN
        INSERT INTO audit.mandate_events VALUES(mid,NULL,'scope_denied',DEFAULT);
        RETURN '{"status":"forbidden"}';
    END IF;
    SELECT coalesce(sum(price_cents),0) INTO used FROM public.agent_ledger
        WHERE mandate_id=mid AND state IN ('pending','processing','paid');
    IF used+d.price_cents>m.cap THEN
        INSERT INTO audit.mandate_events VALUES(mid,NULL,'budget_denied',DEFAULT);
        RETURN '{"status":"budget_exceeded"}';
    END IF;
    IF d.opens_at>clock_timestamp()+interval '5 minutes' OR d.closes_at<=clock_timestamp()
        OR NOT public.eligible_for_queue(buyer,target) THEN RETURN '{"status":"unavailable"}'; END IF;
    IF pass IS NULL THEN RETURN '{"status":"queue"}'; END IF;
    IF least(pass_until,m.expires_at)<=clock_timestamp() THEN RETURN '{"status":"forbidden"}'; END IF;
    result:=public.sale_reserve(buyer,target,gen_random_uuid(),mid::text,pass,least(pass_until,m.expires_at));
    IF result->>'outcome'<>'held' THEN RETURN '{"status":"unavailable"}'; END IF;
    claim:=(result->>'id')::uuid;
    UPDATE public.reservations SET state='paying' WHERE id=claim;
    INSERT INTO public.delegations(mandate_id,request_id,reservation_id,sku,deadline,decision)
        SELECT mid,request,claim,d.sku,least(expires_at,m.expires_at),'pending'
        FROM public.reservations WHERE id=claim RETURNING * INTO t;
    IF m.threshold=0 OR used+d.price_cents<m.threshold THEN
        PERFORM public.resolve_attempt(t,'accepted');
    ELSE
        INSERT INTO audit.mandate_events VALUES(mid,t.id,'pending',DEFAULT);
    END IF;
    RETURN (SELECT jsonb_build_object('id',id,'status',state,'amountCents',price_cents)
        FROM public.agent_ledger WHERE id=t.id);
END $$;

REVOKE ALL ON FUNCTION public.resolve_attempt(public.delegations,text),public.cascade_agent_revocation(),
    public.timeout_review(),public.issue_mandate(uuid,uuid,uuid,bytea,text,text,bigint,bigint,timestamptz),
    public.owner_mandates(uuid),public.review_attempt(uuid,uuid,boolean),public.revoke_mandate(uuid,uuid),
    public.delegate_purchase(uuid,uuid,uuid,bytea,uuid,uuid,uuid,timestamptz) FROM PUBLIC;
GRANT EXECUTE ON FUNCTION public.timeout_review() TO dropline_worker;
GRANT EXECUTE ON FUNCTION public.issue_mandate(uuid,uuid,uuid,bytea,text,text,bigint,bigint,timestamptz),
    public.owner_mandates(uuid),public.review_attempt(uuid,uuid,boolean),public.revoke_mandate(uuid,uuid),
    public.delegate_purchase(uuid,uuid,uuid,bytea,uuid,uuid,uuid,timestamptz) TO dropline_api;
