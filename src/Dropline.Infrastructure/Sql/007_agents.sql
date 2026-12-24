CREATE TABLE public.agents (
    id uuid PRIMARY KEY DEFAULT gen_random_uuid(),
    owner_id uuid NOT NULL REFERENCES public.customers,
    name text NOT NULL CHECK (length(trim(name)) BETWEEN 1 AND 60),
    key_digest bytea UNIQUE CHECK (octet_length(key_digest)=32),
    created_at timestamptz NOT NULL DEFAULT now(),
    last_used_at timestamptz,
    revoked_at timestamptz,
    CHECK ((key_digest IS NULL) = (revoked_at IS NOT NULL))
);
CREATE INDEX agents_owner ON public.agents(owner_id,created_at);
CREATE TABLE audit.agent_events (
    agent_id uuid NOT NULL REFERENCES public.agents,
    action text NOT NULL CHECK(action IN ('created','revoked','identified')),
    recorded_at timestamptz NOT NULL DEFAULT clock_timestamp()
);

CREATE FUNCTION public.register_agent(buyer uuid, label text, digest bytea) RETURNS uuid
LANGUAGE plpgsql SECURITY DEFINER SET search_path=pg_catalog AS $$
DECLARE agent uuid;
BEGIN
    PERFORM 1 FROM public.customers WHERE id=buyer AND active FOR UPDATE;
    IF NOT FOUND OR (SELECT count(*) FROM public.agents WHERE owner_id=buyer AND revoked_at IS NULL)>=5
        THEN RETURN NULL; END IF;
    INSERT INTO public.agents(owner_id,name,key_digest) VALUES(buyer,label,digest) RETURNING id INTO agent;
    INSERT INTO audit.agent_events(agent_id,action) VALUES(agent,'created');
    RETURN agent;
END $$;

CREATE FUNCTION public.list_agents(buyer uuid) RETURNS jsonb
LANGUAGE sql STABLE SECURITY DEFINER SET search_path=pg_catalog AS $$
    SELECT coalesce(jsonb_agg(jsonb_build_object('id',id,'name',name,'createdAt',created_at,
        'lastUsedAt',last_used_at,'revokedAt',revoked_at) ORDER BY created_at DESC),'[]'::jsonb)
    FROM public.agents WHERE owner_id=buyer
$$;

CREATE FUNCTION public.revoke_agent(buyer uuid, agent uuid) RETURNS boolean
LANGUAGE plpgsql SECURITY DEFINER SET search_path=pg_catalog AS $$
BEGIN
    UPDATE public.agents SET revoked_at=clock_timestamp(),key_digest=NULL
        WHERE id=agent AND owner_id=buyer AND revoked_at IS NULL;
    IF FOUND THEN
        INSERT INTO audit.agent_events(agent_id,action) VALUES(agent,'revoked');
        RETURN true;
    END IF;
    RETURN EXISTS(SELECT FROM public.agents WHERE id=agent AND owner_id=buyer);
END $$;

CREATE FUNCTION public.identify_agent(digest bytea) RETURNS jsonb
LANGUAGE plpgsql SECURITY DEFINER SET search_path=pg_catalog AS $$
DECLARE agent uuid; label text;
BEGIN
    UPDATE public.agents a SET last_used_at=clock_timestamp()
        FROM public.customers c WHERE c.id=a.owner_id AND c.active AND a.key_digest=digest
        AND a.revoked_at IS NULL RETURNING a.id,a.name INTO agent,label;
    IF NOT FOUND THEN RETURN NULL; END IF;
    INSERT INTO audit.agent_events(agent_id,action) VALUES(agent,'identified');
    RETURN jsonb_build_object('id',agent,'name',label,'scope','identity:read');
END $$;

REVOKE ALL ON FUNCTION public.register_agent(uuid,text,bytea),public.list_agents(uuid),
    public.revoke_agent(uuid,uuid),public.identify_agent(bytea) FROM PUBLIC;
GRANT EXECUTE ON FUNCTION public.register_agent(uuid,text,bytea),public.list_agents(uuid),
    public.revoke_agent(uuid,uuid),public.identify_agent(bytea) TO dropline_api;
