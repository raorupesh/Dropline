-- No baggage, account data or incoming headers. Only the API's generated W3C span context.
ALTER TABLE public.orders ADD COLUMN trace_parent text;
ALTER TABLE public.orders ALTER COLUMN trace_parent SET DEFAULT
    nullif(current_setting('dropline.trace_parent',true), '');
ALTER TABLE public.orders ADD CONSTRAINT valid_trace_parent CHECK
    (trace_parent ~ '^00-[0-9a-f]{32}-[0-9a-f]{16}-0[01]$');

-- Return context to the current worker statement only. Clear it on terminal transitions.
CREATE FUNCTION public.order_trace_transition() RETURNS trigger
LANGUAGE plpgsql SET search_path=pg_catalog AS $$
BEGIN
    PERFORM set_config('dropline.completed_parent',coalesce(OLD.trace_parent,''),true);
    IF NEW.status='declined' OR NEW.fulfilled_at IS NOT NULL THEN NEW.trace_parent:=NULL; END IF;
    RETURN NEW;
END $$;
REVOKE ALL ON FUNCTION public.order_trace_transition() FROM PUBLIC;
CREATE TRIGGER order_trace_transition BEFORE UPDATE OF status,fulfilled_at ON public.orders
    FOR EACH ROW EXECUTE FUNCTION public.order_trace_transition();
