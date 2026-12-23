CREATE TABLE public.products (
    sku text PRIMARY KEY,
    name text NOT NULL,
    description text NOT NULL DEFAULT '',
    category text NOT NULL DEFAULT 'other',
    image_url text
);
INSERT INTO public.products(sku,name) SELECT DISTINCT sku,sku FROM public.drops;
ALTER TABLE public.drops ADD CONSTRAINT drop_product FOREIGN KEY(sku) REFERENCES public.products;
CREATE INDEX drop_window ON public.drops(closes_at,opens_at);

CREATE VIEW public.sale_catalog AS
SELECT d.id,d.sku,p.name,p.description,p.category,p.image_url,d.price_cents,d.currency,
       d.opens_at,d.closes_at,d.total-d.held-d.sold AS available,d.total=d.sold AS sold_out
FROM public.drops d JOIN public.products p ON d.sku=p.sku;

CREATE TABLE public.reservation_requests (
    customer_id uuid NOT NULL REFERENCES public.customers,
    request_id uuid NOT NULL,
    drop_id uuid NOT NULL REFERENCES public.drops,
    admission_id uuid NOT NULL UNIQUE,
    digest text NOT NULL,
    outcome text NOT NULL,
    reservation_id uuid UNIQUE REFERENCES public.reservations,
    created_at timestamptz NOT NULL DEFAULT now(),
    PRIMARY KEY(customer_id,request_id)
);
CREATE TABLE public.reservation_events (
    id bigint GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
    reservation_id uuid NOT NULL REFERENCES public.reservations,
    event text NOT NULL CHECK(event IN ('held','expired','cancelled')),
    recorded_at timestamptz NOT NULL DEFAULT now()
);

-- Use JSON snapshots containing immutable fields only, including on retries after expiry.
CREATE FUNCTION public.sale_replay(p_customer uuid,p_request uuid,p_digest text)
RETURNS jsonb LANGUAGE sql SECURITY DEFINER SET search_path=pg_catalog,pg_temp AS $$
    SELECT CASE WHEN q.digest<>p_digest THEN jsonb_build_object('outcome','key_conflict')
        ELSE jsonb_build_object('outcome',q.outcome,'id',q.reservation_id,'dropId',q.drop_id,
             'expiresAt',r.expires_at,'priceCents',r.price_cents,'currency',r.currency) END
    FROM public.reservation_requests q LEFT JOIN public.reservations r ON r.id=q.reservation_id
    WHERE q.customer_id=p_customer AND q.request_id=p_request
$$;

CREATE FUNCTION public.sale_reserve(p_customer uuid,p_drop uuid,p_request uuid,p_digest text,
    p_admission uuid,p_until timestamptz)
RETURNS jsonb LANGUAGE plpgsql SECURITY DEFINER SET search_path=pg_catalog,pg_temp AS $$
DECLARE prior jsonb; claim uuid; result text;
BEGIN
    -- Serialize requests from this customer even if the key is reused across drops.
    PERFORM 1 FROM public.customers WHERE id=p_customer AND active FOR UPDATE;
    IF NOT FOUND THEN RETURN '{"outcome":"denied"}'; END IF;
    prior := public.sale_replay(p_customer,p_request,p_digest);
    IF prior IS NOT NULL THEN RETURN prior; END IF;
    IF EXISTS (SELECT 1 FROM public.reservation_requests WHERE admission_id=p_admission)
        THEN RETURN '{"outcome":"used"}'; END IF;
    PERFORM 1 FROM public.drops WHERE id=p_drop FOR UPDATE;
    IF NOT FOUND THEN RETURN '{"outcome":"missing"}'; END IF;
    IF p_until IS NULL OR clock_timestamp()>=p_until THEN RETURN '{"outcome":"expired"}'; END IF;
    claim := public.reserve_one(p_drop,p_customer);
    IF claim IS NOT NULL THEN
        result := 'held';
        INSERT INTO public.reservation_events(reservation_id,event) VALUES (claim,'held');
    ELSIF EXISTS (SELECT 1 FROM public.reservations WHERE drop_id=p_drop AND customer_id=p_customer AND state<>'released') THEN
        result := 'already_claimed';
    ELSE
        result := 'unavailable';
    END IF;
    INSERT INTO public.reservation_requests(customer_id,request_id,drop_id,admission_id,digest,outcome,reservation_id)
        VALUES(p_customer,p_request,p_drop,p_admission,p_digest,result,claim);
    RETURN public.sale_replay(p_customer,p_request,p_digest);
END;
$$;

CREATE FUNCTION public.cancel_hold(p_customer uuid,p_id uuid) RETURNS text
LANGUAGE plpgsql SECURITY DEFINER SET search_path=pg_catalog,pg_temp AS $$
DECLARE target uuid; current_state text;
BEGIN
    SELECT drop_id INTO target FROM public.reservations WHERE id=p_id AND customer_id=p_customer;
    IF NOT FOUND THEN RETURN 'missing'; END IF;
    PERFORM 1 FROM public.drops WHERE id=target FOR UPDATE;
    SELECT state INTO current_state FROM public.reservations
        WHERE id=p_id AND customer_id=p_customer AND drop_id=target FOR UPDATE;
    IF NOT FOUND THEN RETURN 'missing'; END IF;
    IF current_state='released' THEN RETURN 'released'; END IF;
    IF current_state<>'held' THEN RETURN 'conflict'; END IF;
    UPDATE public.reservations SET state='released' WHERE id=p_id;
    UPDATE public.drops SET held=held-1 WHERE id=target;
    INSERT INTO public.reservation_events(reservation_id,event) VALUES(p_id,'cancelled');
    RETURN 'released';
END;
$$;

CREATE FUNCTION public.expire_recorded(p_id uuid) RETURNS boolean
LANGUAGE plpgsql SECURITY DEFINER SET search_path=pg_catalog,pg_temp AS $$
BEGIN
    IF NOT public.expire_one(p_id) THEN RETURN false; END IF;
    INSERT INTO public.reservation_events(reservation_id,event) VALUES(p_id,'expired');
    RETURN true;
END;
$$;
CREATE VIEW public.due_holds AS SELECT id,expires_at FROM public.reservations
    WHERE state='held' AND expires_at<=now();
CREATE VIEW public.inventory_drift AS
SELECT d.id FROM public.drops d LEFT JOIN public.reservations r ON r.drop_id=d.id
GROUP BY d.id HAVING d.held<>count(*) FILTER (WHERE r.state IN ('held','paying'))
    OR d.sold<>count(*) FILTER (WHERE r.state='paid');

CREATE FUNCTION public.eligible_for_queue(p_customer uuid,p_drop uuid) RETURNS boolean
LANGUAGE sql SECURITY DEFINER SET search_path=pg_catalog,pg_temp AS $$
    SELECT NOT EXISTS (SELECT 1 FROM public.reservations
        WHERE customer_id=p_customer AND drop_id=p_drop AND state<>'released')
$$;

REVOKE EXECUTE ON FUNCTION public.reserve_one(uuid,uuid) FROM dropline_api;
REVOKE EXECUTE ON FUNCTION public.expire_one(uuid) FROM dropline_worker;
REVOKE EXECUTE ON FUNCTION public.sale_reserve(uuid,uuid,uuid,text,uuid,timestamptz),
    public.sale_replay(uuid,uuid,text), public.cancel_hold(uuid,uuid),public.eligible_for_queue(uuid,uuid),
    public.expire_recorded(uuid) FROM PUBLIC;
GRANT SELECT ON public.sale_catalog TO dropline_api,dropline_worker;
GRANT SELECT ON public.due_holds,public.inventory_drift TO dropline_worker;
GRANT EXECUTE ON FUNCTION public.expire_recorded(uuid) TO dropline_worker;
GRANT EXECUTE ON FUNCTION public.sale_replay(uuid,uuid,text),public.sale_reserve(uuid,uuid,uuid,text,uuid,timestamptz),
    public.cancel_hold(uuid,uuid),public.eligible_for_queue(uuid,uuid) TO dropline_api;
