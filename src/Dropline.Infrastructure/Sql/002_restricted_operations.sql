-- Only the schema owner runs this migration. The local bootstrap removes
-- untrusted CREATE grants before any SECURITY DEFINER routine is exposed.
REVOKE ALL ON public.drops, public.reservations FROM PUBLIC, dropline_api, dropline_worker;

-- Use the same order as reserve_one. Reading the immutable drop ID does
-- not lock the reservation. Recheck all mutable conditions after waiting.
CREATE OR REPLACE FUNCTION public.expire_one(p_id uuid) RETURNS boolean
LANGUAGE plpgsql SECURITY DEFINER SET search_path = pg_catalog, pg_temp AS $$
DECLARE target uuid;
BEGIN
    SELECT drop_id INTO target FROM public.reservations WHERE id = p_id;
    IF NOT FOUND THEN RETURN false; END IF;
    PERFORM 1 FROM public.drops WHERE id = target FOR UPDATE;
    UPDATE public.reservations SET state = 'released'
    WHERE id = p_id AND drop_id = target AND state = 'held'
      AND expires_at <= clock_timestamp();
    IF NOT FOUND THEN RETURN false; END IF;
    UPDATE public.drops SET held = held - 1 WHERE id = target;
    RETURN true;
END;
$$;

-- The original function uses unqualified table names. Only the trusted
-- migrator can create in public. Put temporary objects last explicitly.
ALTER FUNCTION public.reserve_one(uuid,uuid) SET search_path = pg_catalog, public, pg_temp;
ALTER FUNCTION public.reserve_one(uuid,uuid) SECURITY DEFINER;
REVOKE ALL ON FUNCTION public.reserve_one(uuid,uuid), public.expire_one(uuid)
    FROM PUBLIC, dropline_api, dropline_worker;
GRANT EXECUTE ON FUNCTION public.reserve_one(uuid,uuid) TO dropline_api;
GRANT EXECUTE ON FUNCTION public.expire_one(uuid) TO dropline_worker;
