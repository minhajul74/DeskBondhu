-- Lets two PCs exchange signed connection details after a request is accepted.
-- Needs 202612250002_connection_requests.sql. Deletes no devices or requests.
-- The database only passes messages on. The receiving app decides whether a session may start, using the
-- key shown in the request and its own record that the person pressed Accept.

BEGIN;

-- Public keys only. Each is made for one request; the private halves never leave the apps.
ALTER TABLE public.connection_requests
    ADD COLUMN sender_key text CHECK (sender_key ~ '^[A-Za-z0-9+/=]{100,200}$'),
    ADD COLUMN receiver_key text CHECK (receiver_key ~ '^[A-Za-z0-9+/=]{100,200}$'),
    ADD COLUMN signaled_at timestamptz;

-- Connection details contain network addresses, so app users cannot read this table directly.
CREATE TABLE public.session_details (
    request_id uuid PRIMARY KEY REFERENCES public.connection_requests(id) ON DELETE CASCADE,
    offer text NOT NULL CHECK (octet_length(offer) <= 65536),
    offer_signature text NOT NULL CHECK (octet_length(offer_signature) <= 200),
    answer text CHECK (octet_length(answer) <= 65536),
    answer_signature text CHECK (octet_length(answer_signature) <= 200),
    created_at timestamptz NOT NULL DEFAULT now()
);
ALTER TABLE public.session_details ENABLE ROW LEVEL SECURITY;
REVOKE ALL ON TABLE public.session_details FROM PUBLIC, anon, authenticated;

-- These four functions are replaced by versions that carry the keys.
DROP FUNCTION public.send_connection_request(uuid, text);
DROP FUNCTION public.list_incoming_requests(uuid);
DROP FUNCTION public.get_sent_request(uuid);
DROP FUNCTION public.respond_to_request(uuid, uuid, text);

-- Returns no row when the address does not exist: raising an error there would roll back the attempt counter.
CREATE FUNCTION public.send_connection_request(p_sender_device_id uuid, p_device_code text, p_sender_key text)
RETURNS TABLE (request_id uuid, seconds_left integer)
LANGUAGE plpgsql SECURITY DEFINER SET search_path = ''
AS $$
#variable_conflict use_column
DECLARE
    v_user_id uuid := auth.uid();
    v_device_id uuid;
    v_receiver_id uuid;
BEGIN
    IF v_user_id IS NULL OR NOT EXISTS (
        SELECT 1 FROM public.devices AS d WHERE d.id = p_sender_device_id AND d.user_id = v_user_id) THEN
        RAISE EXCEPTION 'Not your device' USING ERRCODE = '42501';
    END IF;
    IF p_sender_key IS NULL THEN
        RAISE EXCEPTION 'Missing key' USING ERRCODE = '22023';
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

    -- A new request has a new key, so it replaces an open one instead of reusing it.
    UPDATE public.connection_requests AS r
    SET status = CASE WHEN r.expires_at <= now() THEN 'expired' ELSE 'cancelled' END
    WHERE r.sender_device_id = p_sender_device_id AND r.device_id = v_device_id AND r.status = 'pending';

    RETURN QUERY
    INSERT INTO public.connection_requests AS r (sender_id, receiver_id, device_id, sender_device_id, sender_key)
    VALUES (v_user_id, v_receiver_id, v_device_id, p_sender_device_id, p_sender_key)
    RETURNING r.id, ceil(extract(epoch FROM r.expires_at - now()))::integer;
END;
$$;

-- Open requests for one of the caller's own PCs, with who is asking.
CREATE FUNCTION public.list_incoming_requests(p_device_id uuid)
RETURNS TABLE (request_id uuid, sender_email text, sender_device_code text, sender_device_name text,
               seconds_left integer, sender_key text)
LANGUAGE sql STABLE SECURITY DEFINER SET search_path = ''
AS $$
    SELECT r.id, u.email::text, s.device_code, s.device_name,
           ceil(extract(epoch FROM r.expires_at - now()))::integer, r.sender_key
    FROM public.connection_requests AS r
    JOIN public.devices AS s ON s.id = r.sender_device_id
    JOIN auth.users AS u ON u.id = r.sender_id
    WHERE r.device_id = p_device_id AND r.receiver_id = auth.uid()
      AND r.status = 'pending' AND r.expires_at > now() AND r.sender_key IS NOT NULL
    ORDER BY r.created_at
    LIMIT 10;
$$;

CREATE FUNCTION public.get_sent_request(p_request_id uuid)
RETURNS TABLE (status text, seconds_left integer, receiver_key text)
LANGUAGE sql STABLE SECURITY DEFINER SET search_path = ''
AS $$
    SELECT CASE WHEN r.status = 'pending' AND r.expires_at <= now() THEN 'expired' ELSE r.status END,
           greatest(0, ceil(extract(epoch FROM r.expires_at - now())))::integer, r.receiver_key
    FROM public.connection_requests AS r
    WHERE r.id = p_request_id AND r.sender_id = auth.uid();
$$;

-- Only the PC that was asked can answer, once, before the request expires. Accepting needs a key.
CREATE FUNCTION public.respond_to_request(p_request_id uuid, p_device_id uuid, p_response text, p_receiver_key text)
RETURNS void
LANGUAGE plpgsql SECURITY DEFINER SET search_path = ''
AS $$
BEGIN
    IF p_response IS NULL OR p_response NOT IN ('accepted', 'rejected')
        OR (p_response = 'accepted') <> (p_receiver_key IS NOT NULL) THEN
        RAISE EXCEPTION 'Invalid response' USING ERRCODE = '22023';
    END IF;
    UPDATE public.connection_requests AS r
    SET status = p_response, responded_at = now(), receiver_key = p_receiver_key
    WHERE r.id = p_request_id AND r.device_id = p_device_id AND r.receiver_id = auth.uid()
      AND r.status = 'pending' AND r.expires_at > now();
    IF NOT FOUND THEN
        RAISE EXCEPTION 'Request is no longer open' USING ERRCODE = 'RS004';
    END IF;
END;
$$;

-- The requesting PC goes first: one offer, within a minute of the Accept.
CREATE FUNCTION public.send_session_offer(p_request_id uuid, p_offer text, p_signature text)
RETURNS void
LANGUAGE plpgsql SECURITY DEFINER SET search_path = ''
AS $$
BEGIN
    UPDATE public.connection_requests AS r SET signaled_at = now()
    WHERE r.id = p_request_id AND r.sender_id = auth.uid() AND r.status = 'accepted'
      AND r.receiver_key IS NOT NULL AND r.responded_at > now() - interval '1 minute' AND r.signaled_at IS NULL;
    IF NOT FOUND THEN
        RAISE EXCEPTION 'Session is no longer open' USING ERRCODE = 'RS005';
    END IF;
    INSERT INTO public.session_details (request_id, offer, offer_signature) VALUES (p_request_id, p_offer, p_signature);

    -- Do not keep network addresses longer than needed.
    DELETE FROM public.session_details AS s WHERE s.created_at < now() - interval '1 hour';
END;
$$;

-- The PC being controlled replies once, after its app has checked the offer.
CREATE FUNCTION public.send_session_answer(p_request_id uuid, p_device_id uuid, p_answer text, p_signature text)
RETURNS void
LANGUAGE plpgsql SECURITY DEFINER SET search_path = ''
AS $$
BEGIN
    IF p_answer IS NULL OR p_signature IS NULL THEN
        RAISE EXCEPTION 'Invalid answer' USING ERRCODE = '22023';
    END IF;
    UPDATE public.session_details AS s SET answer = p_answer, answer_signature = p_signature
    FROM public.connection_requests AS r
    WHERE s.request_id = p_request_id AND r.id = s.request_id AND r.device_id = p_device_id
      AND r.receiver_id = auth.uid() AND s.answer IS NULL AND s.created_at > now() - interval '1 minute';
    IF NOT FOUND THEN
        RAISE EXCEPTION 'Session is no longer open' USING ERRCODE = 'RS005';
    END IF;
    UPDATE public.connection_requests AS r SET signaled_at = now() WHERE r.id = p_request_id;
END;
$$;

-- Either participant reads the exchange while the session is being set up.
CREATE FUNCTION public.get_session_details(p_request_id uuid)
RETURNS TABLE (offer text, offer_signature text, answer text, answer_signature text)
LANGUAGE sql STABLE SECURITY DEFINER SET search_path = ''
AS $$
    SELECT s.offer, s.offer_signature, s.answer, s.answer_signature
    FROM public.session_details AS s
    JOIN public.connection_requests AS r ON r.id = s.request_id
    WHERE s.request_id = p_request_id AND auth.uid() IN (r.sender_id, r.receiver_id)
      AND s.created_at > now() - interval '2 minutes';
$$;

REVOKE ALL ON FUNCTION
    public.send_connection_request(uuid, text, text), public.list_incoming_requests(uuid),
    public.get_sent_request(uuid), public.respond_to_request(uuid, uuid, text, text),
    public.send_session_offer(uuid, text, text), public.send_session_answer(uuid, uuid, text, text),
    public.get_session_details(uuid)
    FROM PUBLIC, anon;
GRANT EXECUTE ON FUNCTION
    public.send_connection_request(uuid, text, text), public.list_incoming_requests(uuid),
    public.get_sent_request(uuid), public.respond_to_request(uuid, uuid, text, text),
    public.send_session_offer(uuid, text, text), public.send_session_answer(uuid, uuid, text, text),
    public.get_session_details(uuid)
    TO authenticated;

COMMIT;
