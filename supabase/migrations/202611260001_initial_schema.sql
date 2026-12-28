-- DeskBondhu initial schema for a NEW Supabase project.
-- Do NOT run against an existing project with these objects.
-- Supabase Auth (auth.users) must already exist.

CREATE TABLE public.devices (
    id uuid PRIMARY KEY DEFAULT gen_random_uuid(),
    user_id uuid NOT NULL REFERENCES auth.users(id) ON DELETE CASCADE,
    device_code text NOT NULL UNIQUE CHECK (device_code ~ '^[0-9]{9}$'),
    device_name text NOT NULL CHECK (char_length(btrim(device_name)) BETWEEN 1 AND 100),
    created_at timestamptz NOT NULL DEFAULT now()
);

CREATE TABLE public.connection_requests (
    id uuid PRIMARY KEY DEFAULT gen_random_uuid(),
    sender_id uuid NOT NULL REFERENCES auth.users(id) ON DELETE CASCADE,
    receiver_id uuid NOT NULL REFERENCES auth.users(id) ON DELETE CASCADE,
    device_id uuid NOT NULL REFERENCES public.devices(id) ON DELETE CASCADE,
    status text NOT NULL DEFAULT 'pending'
        CHECK (status IN ('pending', 'accepted', 'rejected', 'cancelled')),
    created_at timestamptz NOT NULL DEFAULT now(),
    CONSTRAINT no_self_request CHECK (sender_id <> receiver_id)
);
CREATE INDEX connection_requests_receiver_idx ON public.connection_requests(receiver_id, created_at DESC);
CREATE INDEX connection_requests_sender_idx ON public.connection_requests(sender_id, created_at DESC);

ALTER TABLE public.devices ENABLE ROW LEVEL SECURITY;
ALTER TABLE public.connection_requests ENABLE ROW LEVEL SECURITY;

CREATE POLICY devices_owner_select ON public.devices
FOR SELECT TO authenticated USING (user_id = (SELECT auth.uid()));

CREATE POLICY requests_participant_select ON public.connection_requests
FOR SELECT TO authenticated
USING (sender_id = (SELECT auth.uid()) OR receiver_id = (SELECT auth.uid()));

-- Restrict table-level operations: all writes go through validated RPCs.
REVOKE ALL ON TABLE public.devices, public.connection_requests FROM PUBLIC, anon, authenticated;
GRANT USAGE ON SCHEMA public TO authenticated;
GRANT SELECT ON TABLE public.devices, public.connection_requests TO authenticated;

CREATE OR REPLACE FUNCTION public.register_device(p_device_name text)
RETURNS TABLE(device_id uuid, device_code text)
LANGUAGE plpgsql SECURITY DEFINER SET search_path = ''
AS $$
DECLARE
    v_code text;
    v_id uuid;
    v_attempt integer;
BEGIN
    IF auth.uid() IS NULL THEN RAISE EXCEPTION 'Login required'; END IF;
    IF p_device_name IS NULL OR char_length(btrim(p_device_name)) NOT BETWEEN 1 AND 100 THEN
        RAISE EXCEPTION 'Invalid device name';
    END IF;
    FOR v_attempt IN 1..20 LOOP
        v_code := (100000000 + floor(random() * 900000000)::bigint)::text;
        INSERT INTO public.devices(user_id, device_code, device_name)
        VALUES (auth.uid(), v_code, btrim(p_device_name))
        ON CONFLICT (device_code) DO NOTHING
        RETURNING id INTO v_id;
        IF v_id IS NOT NULL THEN
            RETURN QUERY SELECT v_id, v_code;
            RETURN;
        END IF;
    END LOOP;
    RAISE EXCEPTION 'Could not generate unique device ID';
END;
$$;

CREATE OR REPLACE FUNCTION public.find_device(p_device_code text)
RETURNS TABLE(device_id uuid, device_name text)
LANGUAGE sql SECURITY DEFINER SET search_path = ''
AS $$
    SELECT d.id, d.device_name
    FROM public.devices d
    WHERE d.device_code = p_device_code
      AND auth.uid() IS NOT NULL
    LIMIT 1;
$$;

CREATE OR REPLACE FUNCTION public.send_connection_request(p_device_code text)
RETURNS uuid LANGUAGE plpgsql SECURITY DEFINER SET search_path = ''
AS $$
DECLARE
    v_device_id uuid;
    v_receiver_id uuid;
    v_request_id uuid;
BEGIN
    IF auth.uid() IS NULL THEN RAISE EXCEPTION 'Login required'; END IF;
    SELECT d.id, d.user_id INTO v_device_id, v_receiver_id
    FROM public.devices d WHERE d.device_code = p_device_code;
    IF v_device_id IS NULL THEN RAISE EXCEPTION 'Device not found'; END IF;
    IF v_receiver_id = auth.uid() THEN RAISE EXCEPTION 'Cannot connect to your own account'; END IF;
    INSERT INTO public.connection_requests(sender_id, receiver_id, device_id, status)
    VALUES (auth.uid(), v_receiver_id, v_device_id, 'pending')
    RETURNING id INTO v_request_id;
    RETURN v_request_id;
END;
$$;

CREATE OR REPLACE FUNCTION public.respond_to_request(p_request_id uuid, p_response text)
RETURNS void LANGUAGE plpgsql SECURITY DEFINER SET search_path = ''
AS $$
BEGIN
    IF auth.uid() IS NULL THEN RAISE EXCEPTION 'Not authenticated'; END IF;
    IF p_response IS NULL OR p_response NOT IN ('accepted', 'rejected') THEN
        RAISE EXCEPTION 'Invalid response';
    END IF;
    UPDATE public.connection_requests
    SET status = p_response
    WHERE id = p_request_id
      AND receiver_id = auth.uid()
      AND status = 'pending';
    IF NOT FOUND THEN RAISE EXCEPTION 'Request not found or unauthorized'; END IF;
END;
$$;

REVOKE ALL ON FUNCTION public.register_device(text) FROM PUBLIC, anon;
REVOKE ALL ON FUNCTION public.find_device(text) FROM PUBLIC, anon;
REVOKE ALL ON FUNCTION public.send_connection_request(text) FROM PUBLIC, anon;
REVOKE ALL ON FUNCTION public.respond_to_request(uuid, text) FROM PUBLIC, anon;
GRANT EXECUTE ON FUNCTION public.register_device(text) TO authenticated;
GRANT EXECUTE ON FUNCTION public.find_device(text) TO authenticated;
GRANT EXECUTE ON FUNCTION public.send_connection_request(text) TO authenticated;
GRANT EXECUTE ON FUNCTION public.respond_to_request(uuid, text) TO authenticated;
