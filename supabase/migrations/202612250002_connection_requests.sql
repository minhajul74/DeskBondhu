-- Makes connection requests device-to-device, short-lived, limited and cancellable.
-- Needs 202612250001_persistent_devices.sql. Deletes no devices or requests.
-- An "accepted" request is NOT permission to control a PC. The receiving app enforces that separately.

BEGIN;

ALTER TABLE public.connection_requests
    ADD COLUMN sender_device_id uuid REFERENCES public.devices(id),
    ADD COLUMN expires_at timestamptz,
    ADD COLUMN responded_at timestamptz;

-- Requests from before this change have long expired.
UPDATE public.connection_requests SET expires_at = created_at + interval '2 minutes';
ALTER TABLE public.connection_requests
    ALTER COLUMN expires_at SET DEFAULT now() + interval '2 minutes',
    ALTER COLUMN expires_at SET NOT NULL;

ALTER TABLE public.connection_requests DROP CONSTRAINT connection_requests_status_check;
ALTER TABLE public.connection_requests ADD CONSTRAINT connection_requests_status_check
    CHECK (status IN ('pending', 'accepted', 'rejected', 'cancelled', 'expired'));

-- At most one open request from one PC to another.
CREATE UNIQUE INDEX connection_requests_one_pending_key
    ON public.connection_requests (sender_device_id, device_id) WHERE status = 'pending';
CREATE INDEX connection_requests_incoming_idx
    ON public.connection_requests (device_id) WHERE status = 'pending';

-- Counts every attempt, including wrong addresses, so addresses cannot be guessed in bulk.
CREATE TABLE public.connection_attempts (
    id bigint GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
    user_id uuid NOT NULL REFERENCES auth.users(id) ON DELETE CASCADE,
    attempted_at timestamptz NOT NULL DEFAULT now()
);
CREATE INDEX connection_attempts_user_idx ON public.connection_attempts (user_id, attempted_at);
ALTER TABLE public.connection_attempts ENABLE ROW LEVEL SECURITY;
REVOKE ALL ON TABLE public.connection_attempts FROM PUBLIC, anon, authenticated;

-- Sends a request. Returns no row when the address does not exist: raising an error there
-- would roll back the attempt counter.
CREATE FUNCTION public.send_connection_request(p_sender_device_id uuid, p_device_code text)
RETURNS TABLE (request_id uuid, seconds_left integer)
LANGUAGE plpgsql SECURITY DEFINER SET search_path = ''
AS $$
#variable_conflict use_column
DECLARE
    v_user_id uuid := auth.uid();
    v_device_id uuid;
    v_receiver_id uuid;
    v_request_id uuid;
    v_expires_at timestamptz;
BEGIN
    IF v_user_id IS NULL OR NOT EXISTS (
        SELECT 1 FROM public.devices AS d WHERE d.id = p_sender_device_id AND d.user_id = v_user_id) THEN
        RAISE EXCEPTION 'Not your device' USING ERRCODE = '42501';
    END IF;

    PERFORM pg_catalog.pg_advisory_xact_lock(pg_catalog.hashtextextended(v_user_id::text, 1));
    DELETE FROM public.connection_attempts AS a
    WHERE a.user_id = v_user_id AND a.attempted_at < now() - interval '5 minutes';
    IF (SELECT count(*) FROM public.connection_attempts AS a WHERE a.user_id = v_user_id) >= 10 THEN
        RAISE EXCEPTION 'Too many requests' USING ERRCODE = 'RS002';
    END IF;
    INSERT INTO public.connection_attempts (user_id) VALUES (v_user_id);

    SELECT d.id, d.user_id INTO v_device_id, v_receiver_id
    FROM public.devices AS d WHERE d.device_code = p_device_code;
    IF NOT FOUND THEN
        RETURN;
    END IF;
    IF v_receiver_id = v_user_id THEN
        RAISE EXCEPTION 'Own account' USING ERRCODE = 'RS003';
    END IF;

    UPDATE public.connection_requests AS r SET status = 'expired'
    WHERE r.sender_device_id = p_sender_device_id AND r.device_id = v_device_id
      AND r.status = 'pending' AND r.expires_at <= now();

    -- Asking again while a request is open returns the open one.
    SELECT r.id, r.expires_at INTO v_request_id, v_expires_at
    FROM public.connection_requests AS r
    WHERE r.sender_device_id = p_sender_device_id AND r.device_id = v_device_id AND r.status = 'pending';
    IF NOT FOUND THEN
        INSERT INTO public.connection_requests AS r (sender_id, receiver_id, device_id, sender_device_id)
        VALUES (v_user_id, v_receiver_id, v_device_id, p_sender_device_id)
        RETURNING r.id, r.expires_at INTO v_request_id, v_expires_at;
    END IF;
    RETURN QUERY SELECT v_request_id, ceil(extract(epoch FROM v_expires_at - now()))::integer;
END;
$$;

-- Open requests for one of the caller's own PCs, with who is asking.
CREATE FUNCTION public.list_incoming_requests(p_device_id uuid)
RETURNS TABLE (request_id uuid, sender_email text, sender_device_code text, sender_device_name text, seconds_left integer)
LANGUAGE sql STABLE SECURITY DEFINER SET search_path = ''
AS $$
    SELECT r.id, u.email::text, s.device_code, s.device_name,
           ceil(extract(epoch FROM r.expires_at - now()))::integer
    FROM public.connection_requests AS r
    JOIN public.devices AS s ON s.id = r.sender_device_id
    JOIN auth.users AS u ON u.id = r.sender_id
    WHERE r.device_id = p_device_id AND r.receiver_id = auth.uid()
      AND r.status = 'pending' AND r.expires_at > now()
    ORDER BY r.created_at
    LIMIT 10;
$$;

CREATE FUNCTION public.get_sent_request(p_request_id uuid)
RETURNS TABLE (status text, seconds_left integer)
LANGUAGE sql STABLE SECURITY DEFINER SET search_path = ''
AS $$
    SELECT CASE WHEN r.status = 'pending' AND r.expires_at <= now() THEN 'expired' ELSE r.status END,
           greatest(0, ceil(extract(epoch FROM r.expires_at - now())))::integer
    FROM public.connection_requests AS r
    WHERE r.id = p_request_id AND r.sender_id = auth.uid();
$$;

-- Only the PC that was asked can answer, once, before the request expires.
CREATE FUNCTION public.respond_to_request(p_request_id uuid, p_device_id uuid, p_response text)
RETURNS void
LANGUAGE plpgsql SECURITY DEFINER SET search_path = ''
AS $$
BEGIN
    IF p_response IS NULL OR p_response NOT IN ('accepted', 'rejected') THEN
        RAISE EXCEPTION 'Invalid response' USING ERRCODE = '22023';
    END IF;
    UPDATE public.connection_requests AS r
    SET status = p_response, responded_at = now()
    WHERE r.id = p_request_id AND r.device_id = p_device_id AND r.receiver_id = auth.uid()
      AND r.status = 'pending' AND r.expires_at > now();
    IF NOT FOUND THEN
        RAISE EXCEPTION 'Request is no longer open' USING ERRCODE = 'RS004';
    END IF;
END;
$$;

CREATE FUNCTION public.cancel_request(p_request_id uuid)
RETURNS void
LANGUAGE plpgsql SECURITY DEFINER SET search_path = ''
AS $$
BEGIN
    UPDATE public.connection_requests AS r
    SET status = 'cancelled', responded_at = now()
    WHERE r.id = p_request_id AND r.sender_id = auth.uid() AND r.status = 'pending';
    IF NOT FOUND THEN
        RAISE EXCEPTION 'Request is no longer open' USING ERRCODE = 'RS004';
    END IF;
END;
$$;

REVOKE ALL ON FUNCTION
    public.send_connection_request(uuid, text), public.list_incoming_requests(uuid),
    public.get_sent_request(uuid), public.respond_to_request(uuid, uuid, text), public.cancel_request(uuid)
    FROM PUBLIC, anon;
GRANT EXECUTE ON FUNCTION
    public.send_connection_request(uuid, text), public.list_incoming_requests(uuid),
    public.get_sent_request(uuid), public.respond_to_request(uuid, uuid, text), public.cancel_request(uuid)
    TO authenticated;

-- The old versions have no expiry, limits or device check. They are kept, but the app can no longer call them.
REVOKE ALL ON FUNCTION
    public.find_device(text), public.send_connection_request(text), public.respond_to_request(uuid, text)
    FROM PUBLIC, anon, authenticated;

-- Tells signed-in participants when their requests change. Row level security limits who sees what.
ALTER PUBLICATION supabase_realtime ADD TABLE public.connection_requests;

COMMIT;
