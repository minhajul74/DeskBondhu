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
    ('b0000000-0000-0000-0000-000000000001', 'bbbbbbbb-0000-0000-0000-000000000002', '200000001', 'B-PC', gen_random_uuid()),
    ('b0000000-0000-0000-0000-000000000002', 'bbbbbbbb-0000-0000-0000-000000000002', '200000002', 'B-Laptop', gen_random_uuid());

SET LOCAL ROLE authenticated;
DO $$
DECLARE
    a_pc constant uuid := 'a0000000-0000-0000-0000-000000000001';
    b_pc constant uuid := 'b0000000-0000-0000-0000-000000000001';
    b_laptop constant uuid := 'b0000000-0000-0000-0000-000000000002';
    a_key constant text := repeat('A', 124);
    b_key constant text := repeat('B', 124);
    v_old uuid; v_id uuid; v_row record;
BEGIN
    PERFORM pg_temp.act_as('A');
    PERFORM pg_temp.expect_error(format('SELECT * FROM public.send_connection_request(%L, %L, NULL)', a_pc, '200000001'), '22023');
    PERFORM pg_temp.expect_error(format('SELECT * FROM public.send_connection_request(%L, %L, %L)', a_pc, '200000001', 'short'), '23514');
    SELECT request_id INTO v_old FROM public.send_connection_request(a_pc, '200000001', a_key);
    SELECT request_id INTO v_id FROM public.send_connection_request(a_pc, '200000001', a_key);
    ASSERT v_id <> v_old AND (SELECT status FROM public.get_sent_request(v_old)) = 'cancelled', 'a new request replaces the open one';
    PERFORM pg_temp.expect_error(format('SELECT public.send_session_offer(%L, %L, %L)', v_id, 'offer', 'sig'), 'RS005');

    PERFORM pg_temp.act_as('B');
    SELECT * INTO v_row FROM public.list_incoming_requests(b_pc);
    ASSERT v_row.request_id = v_id AND v_row.sender_key = a_key, 'B receives the sender key';
    PERFORM pg_temp.expect_error(format('SELECT public.respond_to_request(%L, %L, %L, NULL)', v_id, b_pc, 'accepted'), '22023');
    PERFORM public.respond_to_request(v_id, b_pc, 'accepted', b_key);
    PERFORM pg_temp.expect_error(format('SELECT public.send_session_offer(%L, %L, %L)', v_id, 'offer', 'sig'), 'RS005');
    PERFORM pg_temp.expect_error(format('SELECT public.send_session_answer(%L, %L, %L, %L)', v_id, b_pc, 'answer', 'sig'), 'RS005');

    PERFORM pg_temp.act_as('C');
    PERFORM pg_temp.expect_error(format('SELECT public.send_session_offer(%L, %L, %L)', v_id, 'offer', 'sig'), 'RS005');

    PERFORM pg_temp.act_as('A');
    ASSERT (SELECT receiver_key FROM public.get_sent_request(v_id)) = b_key, 'A receives the receiver key';
    PERFORM pg_temp.expect_error(format('SELECT public.send_session_offer(%L, %L, %L)', v_id, repeat('x', 65537), 'sig'), '23514');
    PERFORM public.send_session_offer(v_id, 'offer', 'sig-a');
    PERFORM pg_temp.expect_error(format('SELECT public.send_session_offer(%L, %L, %L)', v_id, 'second', 'sig'), 'RS005');
    PERFORM pg_temp.expect_error(format('SELECT public.send_session_answer(%L, %L, %L, %L)', v_id, b_pc, 'answer', 'sig'), 'RS005');

    PERFORM pg_temp.act_as('C');
    ASSERT NOT EXISTS (SELECT 1 FROM public.get_session_details(v_id)), 'a stranger reads nothing';
    PERFORM pg_temp.expect_error(format('SELECT public.send_session_answer(%L, %L, %L, %L)', v_id, b_pc, 'answer', 'sig'), 'RS005');

    PERFORM pg_temp.act_as('B');
    PERFORM pg_temp.expect_error(format('SELECT public.send_session_answer(%L, %L, %L, %L)', v_id, b_laptop, 'answer', 'sig'), 'RS005');
    ASSERT (SELECT offer FROM public.get_session_details(v_id)) = 'offer', 'B reads the offer';
    PERFORM public.send_session_answer(v_id, b_pc, 'answer', 'sig-b');
    PERFORM pg_temp.expect_error(format('SELECT public.send_session_answer(%L, %L, %L, %L)', v_id, b_pc, 'again', 'sig'), 'RS005');

    PERFORM pg_temp.act_as('A');
    ASSERT (SELECT answer || answer_signature FROM public.get_session_details(v_id)) = 'answersig-b', 'A reads the answer';

    -- A second accepted request, used below for the time limits.
    SELECT request_id INTO v_id FROM public.send_connection_request(a_pc, '200000001', a_key);
    PERFORM pg_temp.act_as('B');
    PERFORM public.respond_to_request(v_id, b_pc, 'accepted', b_key);
    PERFORM set_config('test.request', v_id::text, true);
    PERFORM set_config('test.first', v_old::text, true);
END $$;

SELECT pg_temp.expect_error($$SELECT * FROM public.session_details$$, '42501');
SELECT pg_temp.expect_error($$UPDATE public.connection_requests SET receiver_key = NULL$$, '42501');
SET LOCAL ROLE anon;
SELECT pg_temp.expect_error($$SELECT * FROM public.get_session_details(gen_random_uuid())$$, '42501');
SELECT pg_temp.expect_error($$SELECT public.send_session_offer(gen_random_uuid(), 'o', 's')$$, '42501');

RESET ROLE;
UPDATE public.session_details SET created_at = now() - interval '2 hours';
UPDATE public.connection_requests SET responded_at = now() - interval '61 seconds' WHERE id = current_setting('test.request')::uuid;
SET LOCAL ROLE authenticated;
SELECT pg_temp.act_as('A');
SELECT pg_temp.expect_error(format('SELECT public.send_session_offer(%L, %L, %L)', current_setting('test.request'), 'late', 'sig'), 'RS005');

RESET ROLE;
UPDATE public.connection_requests SET responded_at = now() WHERE id = current_setting('test.request')::uuid;
SET LOCAL ROLE authenticated;
SELECT public.send_session_offer(current_setting('test.request')::uuid, 'fresh', 'sig');
RESET ROLE;
DO $$ BEGIN
    ASSERT (SELECT string_agg(offer, ',') FROM public.session_details) = 'fresh', 'old connection details are removed';
END $$;

ROLLBACK;
SELECT 'all session signaling checks passed' AS result;
