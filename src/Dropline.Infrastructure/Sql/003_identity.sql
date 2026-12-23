-- The administrator creates identity and audit for the migrator before upgrade.
CREATE TABLE identity.users (
    "Id" uuid PRIMARY KEY,
    "UserName" varchar(256) NOT NULL,
    "NormalizedUserName" varchar(256) NOT NULL UNIQUE,
    "Email" varchar(256) NOT NULL,
    "NormalizedEmail" varchar(256) NOT NULL UNIQUE,
    "EmailConfirmed" boolean NOT NULL,
    "PasswordHash" text,
    "SecurityStamp" text NOT NULL,
    "ConcurrencyStamp" text,
    "PhoneNumber" text,
    "PhoneNumberConfirmed" boolean NOT NULL,
    "TwoFactorEnabled" boolean NOT NULL,
    "LockoutEnd" timestamptz,
    "LockoutEnabled" boolean NOT NULL,
    "AccessFailedCount" integer NOT NULL
);

CREATE TABLE public.customers (
    id uuid PRIMARY KEY,
    user_id uuid NOT NULL UNIQUE REFERENCES identity.users,
    display_name varchar(80) NOT NULL CHECK (length(trim(display_name)) > 0),
    active boolean NOT NULL DEFAULT true,
    created_at timestamptz NOT NULL DEFAULT now()
);

CREATE TABLE identity.sessions (
    id uuid PRIMARY KEY,
    user_id uuid NOT NULL REFERENCES identity.users,
    stamp text NOT NULL,
    issued_at timestamptz NOT NULL DEFAULT now(),
    last_seen timestamptz NOT NULL DEFAULT now(),
    revoked_at timestamptz
);
CREATE INDEX live_sessions ON identity.sessions(user_id) WHERE revoked_at IS NULL;

CREATE TABLE audit.security_events (
    id uuid PRIMARY KEY DEFAULT gen_random_uuid(),
    recorded_at timestamptz NOT NULL DEFAULT now(),
    user_id uuid,
    event varchar(64) NOT NULL,
    correlation_id varchar(128) NOT NULL
);

GRANT USAGE ON SCHEMA identity, audit TO dropline_api;
GRANT SELECT, INSERT, UPDATE ON identity.users TO dropline_api;
GRANT SELECT, INSERT (id, user_id, display_name) ON public.customers TO dropline_api;
GRANT SELECT, INSERT (id, user_id, stamp), UPDATE (last_seen, revoked_at)
    ON identity.sessions TO dropline_api;
GRANT INSERT (user_id, event, correlation_id) ON audit.security_events TO dropline_api;

-- Explicit projection, no caller-supplied customer field in HTTP requests.
CREATE FUNCTION public.customer_reservations(p_customer uuid, p_id uuid)
RETURNS TABLE (id uuid, drop_id uuid, price_cents bigint, currency text, state text, expires_at timestamptz)
LANGUAGE sql STABLE SECURITY DEFINER SET search_path = pg_catalog, pg_temp AS $$
    SELECT r.id, r.drop_id, r.price_cents, r.currency, r.state, r.expires_at
    FROM public.reservations r WHERE r.customer_id = p_customer AND (p_id IS NULL OR r.id = p_id)
    ORDER BY r.expires_at DESC, r.id
$$;
REVOKE ALL ON FUNCTION public.customer_reservations(uuid,uuid) FROM PUBLIC;
GRANT EXECUTE ON FUNCTION public.customer_reservations(uuid,uuid) TO dropline_api;
CREATE INDEX reservations_by_customer ON public.reservations(customer_id, expires_at DESC);
