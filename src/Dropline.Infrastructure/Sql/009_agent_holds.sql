CREATE TABLE public.agent_holds (
    reservation_id uuid PRIMARY KEY REFERENCES public.reservations,
    mandate_id uuid NOT NULL REFERENCES public.mandates,
    request_id uuid NOT NULL,
    sku text NOT NULL,
    UNIQUE(mandate_id,request_id)
);

CREATE FUNCTION public.agent_step(buyer uuid, agent uuid, mid uuid, credential bytea,
    operation text, target uuid, request uuid, pass uuid, pass_until timestamptz)
RETURNS jsonb LANGUAGE plpgsql SECURITY DEFINER SET search_path=pg_catalog AS $$
DECLARE m public.mandates%ROWTYPE; r public.reservations%ROWTYPE; d public.drops%ROWTYPE;
    t public.delegations%ROWTYPE; result jsonb; used numeric; item text;
BEGIN
    PERFORM 1 FROM public.customers WHERE id=buyer AND active FOR UPDATE;
    IF NOT FOUND THEN RETURN '{"status":"forbidden"}'; END IF;
    PERFORM 1 FROM public.agents WHERE id=agent AND owner_id=buyer AND revoked_at IS NULL FOR UPDATE;
    IF NOT FOUND THEN RETURN '{"status":"forbidden"}'; END IF;
    SELECT * INTO m FROM public.mandates WHERE id=mid AND agent_id=agent AND token_digest=credential
        AND revoked_at IS NULL FOR UPDATE;
    IF NOT FOUND OR m.expires_at<=clock_timestamp() THEN RETURN '{"status":"forbidden"}'; END IF;
    SELECT coalesce(sum(price_cents),0) INTO used FROM public.agent_ledger
        WHERE mandate_id=mid AND state IN ('pending','processing','paid');
    IF operation='permission' THEN
        RETURN jsonb_build_object('category',m.category,'sku',m.sku,'remainingCents',m.cap-used,
            'expiresAt',m.expires_at,'currency','USD','thresholdCents',m.threshold);
    END IF;
    IF operation='order' THEN
        SELECT jsonb_build_object('orderId',id,'status',state,'amountCents',price_cents,'sku',sku)
            INTO result FROM public.agent_ledger WHERE id=target AND mandate_id=mid;
        RETURN coalesce(result,'{"status":"missing"}');
    END IF;
    IF operation IN ('join','reserve') THEN
        IF operation='reserve' THEN
            SELECT res.* INTO r FROM public.agent_holds h JOIN public.reservations res ON res.id=h.reservation_id
                WHERE h.mandate_id=mid AND h.request_id=request;
            IF FOUND AND r.drop_id<>target THEN RETURN '{"status":"conflict"}'; END IF;
        END IF;
        IF r.id IS NULL THEN
            -- A null admission only performs the existing eligibility, scope and budget checks.
            result:=public.delegate_purchase(buyer,agent,mid,credential,target,gen_random_uuid(),NULL,NULL);
            IF result->>'status'<>'queue' OR pass IS NULL OR operation='join' THEN RETURN result; END IF;
            result:=public.sale_reserve(buyer,target,gen_random_uuid(),mid::text,pass,least(pass_until,m.expires_at));
            IF result->>'outcome'<>'held' THEN RETURN '{"status":"unavailable"}'; END IF;
            SELECT * INTO STRICT r FROM public.reservations WHERE id=(result->>'id')::uuid;
            INSERT INTO public.agent_holds SELECT r.id,mid,request,sku FROM public.drops WHERE id=target;
            INSERT INTO audit.mandate_events VALUES(mid,NULL,'held',DEFAULT);
        END IF;
        RETURN jsonb_build_object('holdId',r.id,'expiresAt',least(r.expires_at,m.expires_at),
            'status',r.state,'amountCents',r.price_cents);
    END IF;
    IF operation<>'checkout' THEN RETURN '{"status":"missing"}'; END IF;
    SELECT h.sku INTO item FROM public.agent_holds h WHERE h.reservation_id=target AND h.mandate_id=mid;
    IF NOT FOUND THEN RETURN '{"status":"missing"}'; END IF;
    SELECT * INTO t FROM public.delegations WHERE reservation_id=target AND mandate_id=mid;
    IF NOT FOUND THEN
        SELECT * INTO d FROM public.drops WHERE id=(SELECT drop_id FROM public.reservations WHERE id=target) FOR UPDATE;
        SELECT * INTO r FROM public.reservations WHERE id=target AND customer_id=buyer FOR UPDATE;
        IF NOT FOUND OR r.state<>'held' OR least(m.expires_at,r.expires_at,d.closes_at)<=clock_timestamp()
            THEN RETURN '{"status":"unavailable"}'; END IF;
        IF d.sku<>item OR r.currency<>'USD' OR (m.sku<>'' AND m.sku<>item) OR NOT EXISTS
            (SELECT FROM public.products WHERE sku=item AND category=m.category)
            THEN RETURN '{"status":"forbidden"}'; END IF;
        IF used+r.price_cents>m.cap THEN RETURN '{"status":"budget_exceeded"}'; END IF;
        UPDATE public.reservations SET state='paying' WHERE id=target;
        INSERT INTO public.delegations(mandate_id,request_id,reservation_id,sku,deadline,decision)
            VALUES(mid,gen_random_uuid(),r.id,item,least(r.expires_at,m.expires_at,d.closes_at),'pending')
            RETURNING * INTO t;
        IF m.threshold=0 OR used+r.price_cents<m.threshold THEN
            PERFORM public.resolve_attempt(t,'accepted');
        ELSE
            INSERT INTO audit.mandate_events VALUES(mid,t.id,'pending',DEFAULT);
        END IF;
    END IF;
    RETURN (SELECT jsonb_build_object('orderId',id,'status',state,'amountCents',price_cents,'sku',sku)
        FROM public.agent_ledger WHERE id=t.id);
END $$;
REVOKE ALL ON FUNCTION public.agent_step(uuid,uuid,uuid,bytea,text,uuid,uuid,uuid,timestamptz) FROM PUBLIC;
GRANT EXECUTE ON FUNCTION public.agent_step(uuid,uuid,uuid,bytea,text,uuid,uuid,uuid,timestamptz) TO dropline_api;
