CREATE TABLE public.orders (
    id uuid PRIMARY KEY DEFAULT gen_random_uuid(),
    customer_id uuid NOT NULL REFERENCES public.customers,
    request_id uuid NOT NULL,
    reservation_id uuid UNIQUE NOT NULL REFERENCES public.reservations,
    method text NOT NULL CHECK(method IN ('demo_success','demo_decline')),
    status text NOT NULL DEFAULT 'processing' CHECK(status IN ('processing','paid','declined')),
    created_at timestamptz NOT NULL DEFAULT now(),
    UNIQUE(customer_id,request_id)
);
CREATE INDEX pending_orders ON public.orders(created_at) WHERE status='processing';
CREATE TABLE public.demo_payments (
    order_id uuid PRIMARY KEY REFERENCES public.orders,
    captured boolean NOT NULL,
    decided_at timestamptz NOT NULL DEFAULT now()
);

CREATE FUNCTION public.start_checkout(buyer uuid, request uuid, claim uuid, payment text)
RETURNS text LANGUAGE plpgsql SECURITY DEFINER SET search_path=pg_catalog AS $$
DECLARE prior public.orders%ROWTYPE; target uuid; result uuid;
BEGIN
    PERFORM 1 FROM public.customers WHERE id=buyer AND active FOR UPDATE;
    IF NOT FOUND THEN RETURN 'missing'; END IF;
    SELECT * INTO prior FROM public.orders WHERE customer_id=buyer AND request_id=request;
    IF FOUND THEN
        IF prior.reservation_id<>claim OR prior.method<>payment THEN RETURN 'conflict'; END IF;
        RETURN prior.id::text;
    END IF;
    SELECT drop_id INTO target FROM public.reservations WHERE id=claim AND customer_id=buyer;
    IF NOT FOUND THEN RETURN 'missing'; END IF;
    PERFORM 1 FROM public.drops WHERE id=target FOR UPDATE;
    PERFORM 1 FROM public.reservations WHERE id=claim FOR UPDATE;
    UPDATE public.reservations SET state='paying'
        WHERE id=claim AND customer_id=buyer AND state='held' AND expires_at>clock_timestamp();
    IF NOT FOUND THEN RETURN 'unavailable'; END IF;
    INSERT INTO public.orders(customer_id,request_id,reservation_id,method)
        VALUES(buyer,request,claim,payment) RETURNING id INTO result;
    RETURN result::text;
END $$;

CREATE FUNCTION public.own_order(buyer uuid, target uuid) RETURNS jsonb
LANGUAGE sql STABLE SECURITY DEFINER SET search_path=pg_catalog AS $$
    SELECT jsonb_build_object('id',o.id,'reservationId',r.id,'status',o.status,
        'priceCents',r.price_cents,'currency',r.currency)
    FROM public.orders o JOIN public.reservations r ON r.id=o.reservation_id
    WHERE o.id=target AND o.customer_id=buyer AND r.customer_id=buyer
$$;

CREATE FUNCTION public.demo_charge() RETURNS void
LANGUAGE sql SECURITY DEFINER SET search_path=pg_catalog AS $$
    INSERT INTO public.demo_payments(order_id,captured)
    SELECT o.id,o.method='demo_success' FROM public.orders o
    WHERE o.status='processing' AND NOT EXISTS
        (SELECT FROM public.demo_payments p WHERE p.order_id=o.id)
    ORDER BY o.created_at LIMIT 50 FOR UPDATE SKIP LOCKED
    ON CONFLICT DO NOTHING
$$;

-- Process one order per transaction so unrelated drops never share locks.
CREATE FUNCTION public.settle_next() RETURNS boolean
LANGUAGE plpgsql SECURITY DEFINER SET search_path=pg_catalog AS $$
DECLARE item record;
BEGIN
    SELECT o.id,o.reservation_id,r.drop_id,p.captured INTO item
    FROM public.orders o JOIN public.demo_payments p ON p.order_id=o.id
    JOIN public.reservations r ON r.id=o.reservation_id
    WHERE o.status='processing' ORDER BY o.created_at
    LIMIT 1 FOR UPDATE OF o SKIP LOCKED;
    IF NOT FOUND THEN RETURN false; END IF;
    PERFORM 1 FROM public.drops WHERE id=item.drop_id FOR UPDATE;
    UPDATE public.reservations SET state=CASE WHEN item.captured THEN 'paid' ELSE 'released' END
        WHERE id=item.reservation_id AND state='paying';
    IF NOT FOUND THEN RAISE EXCEPTION 'Unexpected payment state'; END IF;
    UPDATE public.drops SET held=held-1,sold=sold+item.captured::int WHERE id=item.drop_id;
    UPDATE public.orders SET status=CASE WHEN item.captured THEN 'paid' ELSE 'declined' END
        WHERE id=item.id;
    RETURN true;
END $$;

REVOKE ALL ON FUNCTION public.start_checkout(uuid,uuid,uuid,text),public.own_order(uuid,uuid),
    public.demo_charge(),public.settle_next() FROM PUBLIC;
GRANT EXECUTE ON FUNCTION public.start_checkout(uuid,uuid,uuid,text),public.own_order(uuid,uuid) TO dropline_api;
GRANT EXECUTE ON FUNCTION public.demo_charge(),public.settle_next() TO dropline_worker;
