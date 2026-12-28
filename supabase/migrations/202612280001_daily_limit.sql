-- Lets each user control other PCs for two hours a day. Needs 202612250003_session_signaling.sql.
-- Deletes nothing and changes no existing function. A day starts at midnight in Bangladesh.

BEGIN;

CREATE TABLE public.control_time (
    user_id uuid NOT NULL REFERENCES auth.users(id) ON DELETE CASCADE,
    day date NOT NULL,
    seconds numeric NOT NULL DEFAULT 0,
    PRIMARY KEY (user_id, day)
);
ALTER TABLE public.control_time ENABLE ROW LEVEL SECURITY;
REVOKE ALL ON TABLE public.control_time FROM PUBLIC, anon, authenticated;

ALTER TABLE public.connection_requests
    ADD COLUMN counted_at timestamptz,
    ADD COLUMN ended_at timestamptz;

CREATE FUNCTION public.control_seconds_left(p_user_id uuid) RETURNS integer
LANGUAGE sql STABLE SECURITY DEFINER SET search_path = ''
AS $$
    SELECT greatest(0, ceil(7200 - coalesce((
        SELECT t.seconds FROM public.control_time AS t
        WHERE t.user_id = p_user_id AND t.day = (now() AT TIME ZONE 'Asia/Dhaka')::date), 0)))::integer;
$$;

-- No new request once today's time is used up.
CREATE FUNCTION public.check_daily_limit() RETURNS trigger
LANGUAGE plpgsql SECURITY DEFINER SET search_path = ''
AS $$
BEGIN
    IF public.control_seconds_left(NEW.sender_id) = 0 THEN
        RAISE EXCEPTION 'Daily limit reached' USING ERRCODE = 'RS006';
    END IF;
    RETURN NEW;
END;
$$;
CREATE TRIGGER check_daily_limit BEFORE INSERT ON public.connection_requests
    FOR EACH ROW EXECUTE FUNCTION public.check_daily_limit();

-- Both PCs call this every 30 seconds while connected, and once more when the session ends. The time
-- belongs to the person who asked for control. Returns how much of it is left today.
CREATE FUNCTION public.count_session_time(p_request_id uuid, p_ended boolean)
RETURNS TABLE (seconds_left integer)
LANGUAGE plpgsql SECURITY DEFINER SET search_path = ''
AS $$
DECLARE
    v_sender_id uuid;
    v_counted_at timestamptz;
    v_now timestamptz;
    v_seconds numeric;
BEGIN
    -- The lock stops both PCs from counting the same seconds.
    SELECT r.sender_id, r.counted_at INTO v_sender_id, v_counted_at
    FROM public.connection_requests AS r
    WHERE r.id = p_request_id AND auth.uid() IN (r.sender_id, r.receiver_id) AND r.status = 'accepted'
      AND r.signaled_at IS NOT NULL AND r.ended_at IS NULL AND r.responded_at > now() - interval '1 day'
    FOR UPDATE;
    IF NOT FOUND THEN
        RAISE EXCEPTION 'Session is no longer open' USING ERRCODE = 'RS005';
    END IF;

    -- now() is the time before waiting for the lock, so it could turn the count back.
    -- A long gap, such as a PC that slept, is cut short.
    v_now := clock_timestamp();
    v_seconds := least(120, extract(epoch FROM v_now - coalesce(v_counted_at, v_now)));
    UPDATE public.connection_requests AS r
    SET counted_at = v_now, ended_at = CASE WHEN p_ended THEN v_now END
    WHERE r.id = p_request_id;
    INSERT INTO public.control_time AS t (user_id, day, seconds)
    VALUES (v_sender_id, (now() AT TIME ZONE 'Asia/Dhaka')::date, greatest(0, v_seconds))
    ON CONFLICT (user_id, day) DO UPDATE SET seconds = t.seconds + excluded.seconds;
    RETURN QUERY SELECT public.control_seconds_left(v_sender_id);
END;
$$;

-- The ice-servers function uses this to make a relay password end together with the day's time.
CREATE FUNCTION public.get_relay_seconds(p_request_id uuid)
RETURNS TABLE (seconds_left integer)
LANGUAGE sql STABLE SECURITY DEFINER SET search_path = ''
AS $$
    SELECT public.control_seconds_left(r.sender_id)
    FROM public.connection_requests AS r
    WHERE r.id = p_request_id AND auth.uid() IN (r.sender_id, r.receiver_id) AND r.status = 'accepted'
      AND r.ended_at IS NULL AND r.responded_at > now() - interval '2 minutes';
$$;

REVOKE ALL ON FUNCTION
    public.control_seconds_left(uuid), public.check_daily_limit(),
    public.count_session_time(uuid, boolean), public.get_relay_seconds(uuid)
    FROM PUBLIC, anon, authenticated;
GRANT EXECUTE ON FUNCTION public.count_session_time(uuid, boolean), public.get_relay_seconds(uuid) TO authenticated;

COMMIT;