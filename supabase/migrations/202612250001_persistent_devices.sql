-- Gives each PC one persistent device address per account.
-- Deletes nothing: existing devices and requests stay as they are.

BEGIN;

-- The app creates one random installation id per Windows user and sends it at every sign-in.
-- Older rows keep NULL and are not matched to a PC.
ALTER TABLE public.devices ADD COLUMN installation_id uuid;
ALTER TABLE public.devices
    ADD CONSTRAINT devices_user_installation_key UNIQUE (user_id, installation_id);

CREATE FUNCTION public.register_device(p_device_name text, p_installation_id uuid)
RETURNS TABLE (device_id uuid, device_code text)
LANGUAGE plpgsql SECURITY DEFINER SET search_path = ''
AS $$
#variable_conflict use_column
DECLARE
    v_user_id uuid := auth.uid();
    v_name text := btrim(p_device_name);
    v_id uuid;
    v_code text;
BEGIN
    IF v_user_id IS NULL THEN
        RAISE EXCEPTION 'Login required' USING ERRCODE = '42501';
    END IF;
    IF v_name IS NULL OR char_length(v_name) NOT BETWEEN 1 AND 100 THEN
        RAISE EXCEPTION 'Invalid device name' USING ERRCODE = '22023';
    END IF;
    IF p_installation_id IS NULL THEN
        RAISE EXCEPTION 'Invalid installation id' USING ERRCODE = '22023';
    END IF;

    -- One registration at a time per user, so the device limit cannot be raced.
    PERFORM pg_catalog.pg_advisory_xact_lock(pg_catalog.hashtextextended(v_user_id::text, 0));

    -- A known PC keeps its address.
    UPDATE public.devices AS d
    SET device_name = v_name
    WHERE d.user_id = v_user_id AND d.installation_id = p_installation_id
    RETURNING d.id, d.device_code INTO v_id, v_code;
    IF FOUND THEN
        RETURN QUERY SELECT v_id, v_code;
        RETURN;
    END IF;

    IF (SELECT count(*) FROM public.devices AS d
        WHERE d.user_id = v_user_id AND d.installation_id IS NOT NULL) >= 10 THEN
        RAISE EXCEPTION 'Device limit reached' USING ERRCODE = 'RS001';
    END IF;

    FOR v_attempt IN 1..20 LOOP
        v_code := (100000000 + floor(random() * 900000000)::bigint)::text;
        INSERT INTO public.devices AS d (user_id, device_code, device_name, installation_id)
        VALUES (v_user_id, v_code, v_name, p_installation_id)
        ON CONFLICT (device_code) DO NOTHING
        RETURNING d.id INTO v_id;
        IF FOUND THEN
            RETURN QUERY SELECT v_id, v_code;
            RETURN;
        END IF;
    END LOOP;
    RAISE EXCEPTION 'Could not generate a unique device address';
END;
$$;

REVOKE ALL ON FUNCTION public.register_device(text, uuid) FROM PUBLIC, anon;
GRANT EXECUTE ON FUNCTION public.register_device(text, uuid) TO authenticated;

-- The old version created a new device on every call. It is kept, but the app can no longer call it.
REVOKE ALL ON FUNCTION public.register_device(text) FROM PUBLIC, anon, authenticated;

-- The live project gives "anon" TRUNCATE, REFERENCES and TRIGGER on both tables. The app needs none of these.
-- Devices are reached only through functions; users may read their own requests (limited by row level security).
REVOKE ALL ON TABLE public.devices, public.connection_requests FROM PUBLIC, anon, authenticated;
GRANT SELECT ON TABLE public.connection_requests TO authenticated;

COMMIT;
