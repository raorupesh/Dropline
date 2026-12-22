BEGIN;
CREATE TABLE drops (
    id uuid PRIMARY KEY,
    sku text NOT NULL,
    opens_at timestamptz NOT NULL,
    closes_at timestamptz NOT NULL CHECK (closes_at > opens_at),
    price_cents bigint NOT NULL CHECK (price_cents > 0),
    currency text NOT NULL CHECK (currency ~ '^[A-Z]{3}$'),
    total integer NOT NULL CHECK (total >= 0),
    held integer NOT NULL DEFAULT 0 CHECK (held >= 0),
    sold integer NOT NULL DEFAULT 0 CHECK (sold >= 0),
    CHECK (held::bigint + sold <= total)
);

CREATE TABLE reservations (
    id uuid PRIMARY KEY DEFAULT gen_random_uuid(),
    drop_id uuid NOT NULL REFERENCES drops,
    customer_id uuid NOT NULL,
    quantity integer NOT NULL DEFAULT 1 CHECK (quantity = 1),
    price_cents bigint NOT NULL CHECK (price_cents > 0),
    currency text NOT NULL,
    expires_at timestamptz NOT NULL,
    state text NOT NULL DEFAULT 'held' CHECK (state IN ('held','paying','paid','released'))
);
CREATE UNIQUE INDEX customer_drop ON reservations(customer_id,drop_id) WHERE state <> 'released';
CREATE INDEX expiring ON reservations(expires_at) WHERE state = 'held';

-- Call after admission checks. NULL means no new hold was granted.
CREATE FUNCTION reserve_one(p_drop uuid, p_customer uuid) RETURNS uuid
LANGUAGE plpgsql AS $$
DECLARE
    item drops%ROWTYPE;
    observed timestamptz;
    result uuid;
BEGIN
    SELECT * INTO item FROM drops WHERE id = p_drop FOR UPDATE;
    observed := clock_timestamp();
    IF NOT FOUND OR observed < item.opens_at OR observed >= item.closes_at
       OR item.held + item.sold >= item.total THEN
        RETURN NULL;
    END IF;
    INSERT INTO reservations(drop_id, customer_id, price_cents, currency, expires_at)
    VALUES (p_drop, p_customer, item.price_cents, item.currency,
            least(item.closes_at, observed + interval '2 minutes'))
    ON CONFLICT (customer_id, drop_id) WHERE state <> 'released' DO NOTHING
    RETURNING id INTO result;
    IF result IS NOT NULL THEN
        UPDATE drops SET held = held + 1 WHERE id = p_drop;
    END IF;
    RETURN result;
END;
$$;

CREATE FUNCTION expire_one(p_id uuid) RETURNS boolean
LANGUAGE plpgsql AS $$
DECLARE target uuid;
BEGIN
    UPDATE reservations SET state = 'released'
    WHERE id = p_id AND state = 'held' AND expires_at <= clock_timestamp()
    RETURNING drop_id INTO target;
    IF NOT FOUND THEN RETURN false; END IF;
    UPDATE drops SET held = held - 1 WHERE id = target;
    RETURN true;
END;
$$;
COMMIT;
