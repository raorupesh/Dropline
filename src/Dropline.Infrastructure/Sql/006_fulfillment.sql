-- EF applies the schema, trigger and backfill together under the orders table lock.
ALTER TABLE public.orders ADD COLUMN fulfilled_at timestamptz,
    ADD CONSTRAINT fulfillment_requires_payment CHECK(fulfilled_at IS NULL OR status='paid');

CREATE TABLE public.paid_outbox (
    id uuid PRIMARY KEY DEFAULT gen_random_uuid(),
    order_id uuid UNIQUE NOT NULL REFERENCES public.orders,
    created_at timestamptz NOT NULL DEFAULT now(),
    sent_at timestamptz
);
CREATE INDEX pending_paid_events ON public.paid_outbox(created_at) WHERE sent_at IS NULL;

CREATE OR REPLACE FUNCTION public.own_order(buyer uuid, target uuid) RETURNS jsonb
LANGUAGE sql STABLE SECURITY DEFINER SET search_path=pg_catalog AS $$
    SELECT jsonb_build_object('id',o.id,'reservationId',r.id,'status',o.status,
        'priceCents',r.price_cents,'currency',r.currency,'fulfilled',o.fulfilled_at IS NOT NULL)
    FROM public.orders o JOIN public.reservations r ON r.id=o.reservation_id
    WHERE o.id=target AND o.customer_id=buyer AND r.customer_id=buyer
$$;

-- The payment transaction owns both the status transition and the event.
CREATE FUNCTION public.enqueue_paid() RETURNS trigger
LANGUAGE plpgsql SET search_path=pg_catalog AS $$
BEGIN
    INSERT INTO public.paid_outbox(order_id) VALUES(NEW.id);
    RETURN NEW;
END $$;
REVOKE ALL ON FUNCTION public.enqueue_paid() FROM PUBLIC;
CREATE TRIGGER order_paid AFTER UPDATE OF status ON public.orders
    FOR EACH ROW WHEN (OLD.status='processing' AND NEW.status='paid')
    EXECUTE FUNCTION public.enqueue_paid();

-- Sprint 4 recorded payments but did not deliver orders.
INSERT INTO public.paid_outbox(order_id) SELECT id FROM public.orders WHERE status='paid';

CREATE TABLE public.local_delivery (
    id bigint GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
    event_id uuid NOT NULL REFERENCES public.paid_outbox
);
CREATE TABLE public.fulfillment_inbox (
    event_id uuid PRIMARY KEY REFERENCES public.paid_outbox,
    received_at timestamptz NOT NULL DEFAULT now()
);
CREATE TABLE public.fulfillments (
    order_id uuid PRIMARY KEY REFERENCES public.orders,
    created_at timestamptz NOT NULL DEFAULT now()
);

CREATE FUNCTION public.relay_paid() RETURNS void
LANGUAGE sql SECURITY DEFINER SET search_path=pg_catalog AS $$
    WITH batch AS (
        SELECT id FROM public.paid_outbox WHERE sent_at IS NULL
        ORDER BY created_at LIMIT 50 FOR UPDATE SKIP LOCKED
    ), sent AS (
        UPDATE public.paid_outbox SET sent_at=now() WHERE id IN (SELECT id FROM batch)
        RETURNING id
    )
    INSERT INTO public.local_delivery(event_id) SELECT id FROM sent
$$;

CREATE FUNCTION public.fulfill_next() RETURNS boolean
LANGUAGE plpgsql SECURITY DEFINER SET search_path=pg_catalog AS $$
DECLARE message public.local_delivery%ROWTYPE; target uuid;
BEGIN
    SELECT * INTO message FROM public.local_delivery ORDER BY id LIMIT 1 FOR UPDATE SKIP LOCKED;
    IF NOT FOUND THEN RETURN false; END IF;
    INSERT INTO public.fulfillment_inbox(event_id) VALUES(message.event_id) ON CONFLICT DO NOTHING;
    IF FOUND THEN
        SELECT order_id INTO target FROM public.paid_outbox WHERE id=message.event_id;
        UPDATE public.orders SET fulfilled_at=now() WHERE id=target AND status='paid';
        IF NOT FOUND THEN RAISE EXCEPTION 'Expected paid order'; END IF;
        INSERT INTO public.fulfillments(order_id) VALUES(target);
    END IF;
    DELETE FROM public.local_delivery WHERE id=message.id;
    RETURN true;
END $$;

REVOKE ALL ON FUNCTION public.relay_paid(),public.fulfill_next() FROM PUBLIC;
GRANT EXECUTE ON FUNCTION public.relay_paid(),public.fulfill_next() TO dropline_worker;
