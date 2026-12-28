-- Run after local_supabase_stub.sql and all migrations, on a throwaway local PostgreSQL only.
-- Any failed check stops the script with an error. Everything is rolled back.
BEGIN;

CREATE FUNCTION pg_temp.expect_error(p_sql text, p_state text) RETURNS void LANGUAGE plpgsql AS $$
BEGIN
    EXECUTE p_sql;
    RAISE EXCEPTION 'NO_ERROR';
EXCEPTION WHEN OTHERS THEN
    IF SQLSTATE <> p_state OR SQLERRM = 'NO_ERROR' THEN
        RAISE EXCEPTION 'Expected % but got % (%) from: %', p_state, SQLSTATE, SQLERRM, p_sql;
    END IF;
END $$;
CREATE FUNCTION pg_temp.act_as(p_user text) RETURNS void LANGUAGE sql AS $$
    SELECT set_config('request.jwt.claim.sub', CASE p_user
        WHEN 'A' THEN 'aaaaaaaa-0000-0000-0000-000000000001'
        WHEN 'B' THEN 'bbbbbbbb-0000-0000-0000-000000000002'
        WHEN 'C' THEN 'cccccccc-0000-0000-0000-000000000003' END, true);
$$;

INSERT INTO auth.users VALUES ('cccccccc-0000-0000-0000-000000000003', 'c@example.com');
INSERT INTO public.devices (id, user_id, device_code, device_name, installation_id) VALUES
    ('a0000000-0000-0000-0000-000000000001', 'aaaaaaaa-0000-0000-0000-000000000001', '100000001', 'A-PC', gen_random_uuid()),
    ('b0000000-0000-0000-0000-000000000001', 'bbbbbbbb-0000-0000-0000-000000000002', '200000001', 'B-PC', gen_random_uuid());

DO $$
DECLARE
    a_user constant uuid := 'aaaaaaaa-0000-0000-0000-000000000001';
    b_user constant uuid := 'bbbbbbbb-0000-0000-0000-000000000002';
    a_pc constant uuid := 'a0000000-0000-0000-0000-000000000001';
    b_pc constant uuid := 'b0000000-0000-0000-0000-000000000001';
    a_key constant text := repeat('A', 124);
    today constant date := (now() AT TIME ZONE 'Asia/Dhaka')::date;
    v_id uuid;
BEGIN
    PERFORM pg_temp.act_as('A');
    SELECT request_id INTO v_id FROM public.send_connection_request(a_pc, '200000001', a_key);
    ASSERT NOT EXISTS (SELECT 1 FROM public.get_relay_seconds(v_id)), 'no relay before Accept';
    PERFORM pg_temp.expect_error(format('SELECT * FROM public.count_session_time(%L, false)', v_id), 'RS005');
    PERFORM pg_temp.act_as('B');
    PERFORM public.respond_to_request(v_id, b_pc, 'accepted', a_key);
    ASSERT (SELECT seconds_left FROM public.get_relay_seconds(v_id)) = 7200, 'a new user has two hours';
    PERFORM pg_temp.act_as('A');
    PERFORM public.send_session_offer(v_id, 'offer', 'sig');

    PERFORM pg_temp.act_as('C');
    PERFORM pg_temp.expect_error(format('SELECT * FROM public.count_session_time(%L, false)', v_id), 'RS005');
    ASSERT NOT EXISTS (SELECT 1 FROM public.get_relay_seconds(v_id)), 'a stranger gets nothing';

    PERFORM pg_temp.act_as('A');
    ASSERT (SELECT seconds_left FROM public.count_session_time(v_id, false)) = 7200, 'the first call starts the clock';
    UPDATE public.connection_requests SET counted_at = now() - interval '30 seconds' WHERE id = v_id;
    PERFORM pg_temp.act_as('B');
    ASSERT (SELECT seconds_left FROM public.count_session_time(v_id, false)) = 7170, 'the other PC counts too';
    PERFORM pg_temp.act_as('A');
    ASSERT (SELECT seconds_left FROM public.count_session_time(v_id, false)) = 7170, 'the same seconds count once';
    ASSERT NOT EXISTS (SELECT 1 FROM public.control_time WHERE user_id = b_user), 'sharing uses no time';
    UPDATE public.connection_requests SET counted_at = now() - interval '5 hours' WHERE id = v_id;
    ASSERT (SELECT seconds_left FROM public.count_session_time(v_id, false)) = 7050, 'a long gap is cut to two minutes';

    UPDATE public.control_time SET seconds = 7195 WHERE user_id = a_user AND day = today;
    ASSERT (SELECT seconds_left FROM public.get_relay_seconds(v_id)) = 5, 'the relay gets only what is left';
    UPDATE public.connection_requests SET counted_at = now() - interval '30 seconds' WHERE id = v_id;
    ASSERT (SELECT seconds_left FROM public.count_session_time(v_id, true)) = 0, 'the time is used up';
    PERFORM pg_temp.expect_error(format('SELECT * FROM public.count_session_time(%L, false)', v_id), 'RS005');
    PERFORM pg_temp.expect_error(
        format('SELECT * FROM public.send_connection_request(%L, %L, %L)', a_pc, '200000001', a_key), 'RS006');

    PERFORM pg_temp.act_as('B');
    ASSERT EXISTS (SELECT 1 FROM public.send_connection_request(b_pc, '100000001', a_key)), 'others are not affected';
    UPDATE public.control_time SET day = today - 1 WHERE user_id = a_user;
    PERFORM pg_temp.act_as('A');
    ASSERT EXISTS (SELECT 1 FROM public.send_connection_request(a_pc, '200000001', a_key)), 'the next day starts fresh';
END $$;

SET LOCAL ROLE authenticated;
SELECT pg_temp.expect_error('SELECT * FROM public.control_time', '42501');
SELECT pg_temp.expect_error('SELECT public.control_seconds_left(gen_random_uuid())', '42501');
SET LOCAL ROLE anon;
SELECT pg_temp.expect_error('SELECT * FROM public.count_session_time(gen_random_uuid(), false)', '42501');
SELECT pg_temp.expect_error('SELECT * FROM public.get_relay_seconds(gen_random_uuid())', '42501');

ROLLBACK;
SELECT 'all daily limit checks passed' AS result;
