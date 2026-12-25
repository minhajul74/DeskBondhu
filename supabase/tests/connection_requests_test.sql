-- Run after local_supabase_stub.sql and the migrations, on a throwaway local PostgreSQL only.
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
    SELECT set_config('request.jwt.claim.sub',
        CASE p_user WHEN 'A' THEN 'aaaaaaaa-0000-0000-0000-000000000001' WHEN 'B' THEN 'bbbbbbbb-0000-0000-0000-000000000002' END, true);
$$;

INSERT INTO public.devices (id, user_id, device_code, device_name, installation_id) VALUES
    ('a0000000-0000-0000-0000-000000000001', 'aaaaaaaa-0000-0000-0000-000000000001', '100000001', 'A-PC', gen_random_uuid()),
    ('b0000000-0000-0000-0000-000000000001', 'bbbbbbbb-0000-0000-0000-000000000002', '200000001', 'B-PC', gen_random_uuid()),
    ('b0000000-0000-0000-0000-000000000002', 'bbbbbbbb-0000-0000-0000-000000000002', '200000002', 'B-Laptop', gen_random_uuid());

SET LOCAL ROLE anon;
SELECT pg_temp.expect_error($$SELECT * FROM public.send_connection_request('a0000000-0000-0000-0000-000000000001', '200000001')$$, '42501');
SELECT pg_temp.expect_error($$SELECT * FROM public.list_incoming_requests('b0000000-0000-0000-0000-000000000001')$$, '42501');

SET LOCAL ROLE authenticated;
DO $$
DECLARE
    a_pc constant uuid := 'a0000000-0000-0000-0000-000000000001';
    b_pc constant uuid := 'b0000000-0000-0000-0000-000000000001';
    b_laptop constant uuid := 'b0000000-0000-0000-0000-000000000002';
    v_id uuid; v_again uuid; v_row record;
BEGIN
    PERFORM pg_temp.act_as('A');
    SELECT request_id INTO v_id FROM public.send_connection_request(a_pc, '200000001');
    SELECT request_id INTO v_again FROM public.send_connection_request(a_pc, '200000001');
    ASSERT v_id IS NOT NULL AND v_id = v_again, 'a repeated request returns the open one';
    ASSERT NOT EXISTS (SELECT 1 FROM public.send_connection_request(a_pc, '999999999')), 'unknown address returns nothing';
    PERFORM pg_temp.expect_error(format('SELECT * FROM public.send_connection_request(%L, %L)', a_pc, '100000001'), 'RS003');
    PERFORM pg_temp.expect_error(format('SELECT * FROM public.send_connection_request(%L, %L)', b_pc, '200000002'), '42501');
    PERFORM pg_temp.expect_error(format('SELECT public.respond_to_request(%L, %L, %L)', v_id, b_pc, 'accepted'), 'RS004');
    ASSERT NOT EXISTS (SELECT 1 FROM public.list_incoming_requests(b_pc)), 'A cannot list B''s requests';

    PERFORM pg_temp.act_as('B');
    SELECT * INTO v_row FROM public.list_incoming_requests(b_pc);
    ASSERT v_row.request_id = v_id AND v_row.sender_email = 'a@example.com' AND v_row.sender_device_code = '100000001'
        AND v_row.seconds_left BETWEEN 1 AND 120, 'B sees who is asking';
    ASSERT NOT EXISTS (SELECT 1 FROM public.list_incoming_requests(b_laptop)), 'B''s other PC is not asked';
    ASSERT NOT EXISTS (SELECT 1 FROM public.get_sent_request(v_id)), 'B is not the sender';
    PERFORM pg_temp.expect_error(format('SELECT public.cancel_request(%L)', v_id), 'RS004');
    PERFORM pg_temp.expect_error(format('SELECT public.respond_to_request(%L, %L, %L)', v_id, b_laptop, 'accepted'), 'RS004');
    PERFORM pg_temp.expect_error(format('SELECT public.respond_to_request(%L, %L, %L)', v_id, b_pc, 'cancelled'), '22023');
    PERFORM public.respond_to_request(v_id, b_pc, 'accepted');
    PERFORM pg_temp.expect_error(format('SELECT public.respond_to_request(%L, %L, %L)', v_id, b_pc, 'rejected'), 'RS004');

    PERFORM pg_temp.act_as('A');
    ASSERT (SELECT status FROM public.get_sent_request(v_id)) = 'accepted', 'A sees the answer';
    PERFORM pg_temp.expect_error(format('SELECT public.cancel_request(%L)', v_id), 'RS004');

    SELECT request_id INTO v_id FROM public.send_connection_request(a_pc, '200000001');
    ASSERT v_id <> v_again, 'an answered request is not reused';
    PERFORM public.cancel_request(v_id);
    PERFORM pg_temp.act_as('B');
    PERFORM pg_temp.expect_error(format('SELECT public.respond_to_request(%L, %L, %L)', v_id, b_pc, 'accepted'), 'RS004');

    PERFORM pg_temp.act_as('A');
    SELECT request_id INTO v_id FROM public.send_connection_request(a_pc, '200000001');
    PERFORM set_config('test.request', v_id::text, true);
END $$;

SELECT pg_temp.expect_error($$SELECT public.find_device('200000001')$$, '42501');
SELECT pg_temp.expect_error($$SELECT public.send_connection_request('200000001')$$, '42501');
SELECT pg_temp.expect_error($$SELECT public.respond_to_request(gen_random_uuid(), 'accepted')$$, '42501');
SELECT pg_temp.expect_error($$SELECT * FROM public.connection_attempts$$, '42501');
SELECT pg_temp.expect_error($$UPDATE public.connection_requests SET status = 'accepted'$$, '42501');

-- Expiry, using the owner role to move the time.
RESET ROLE;
UPDATE public.connection_requests SET expires_at = now() - interval '1 second' WHERE id = current_setting('test.request')::uuid;
SET LOCAL ROLE authenticated;
DO $$
DECLARE v_id uuid := current_setting('test.request')::uuid; v_new uuid;
BEGIN
    ASSERT (SELECT status FROM public.get_sent_request(v_id)) = 'expired', 'A sees that it expired';
    PERFORM pg_temp.act_as('B');
    ASSERT NOT EXISTS (SELECT 1 FROM public.list_incoming_requests('b0000000-0000-0000-0000-000000000001')), 'expired is hidden';
    PERFORM pg_temp.expect_error(format('SELECT public.respond_to_request(%L, %L, %L)',
        v_id, 'b0000000-0000-0000-0000-000000000001', 'accepted'), 'RS004');
    PERFORM pg_temp.act_as('A');
    SELECT request_id INTO v_new FROM public.send_connection_request('a0000000-0000-0000-0000-000000000001', '200000001');
    ASSERT v_new <> v_id, 'a new request can follow an expired one';

    -- Six attempts counted so far, including the unknown address. Four more reach the limit of ten.
    FOR i IN 1..4 LOOP PERFORM public.send_connection_request('a0000000-0000-0000-0000-000000000001', '999999999'); END LOOP;
    PERFORM pg_temp.expect_error(
        $q$SELECT * FROM public.send_connection_request('a0000000-0000-0000-0000-000000000001', '999999999')$q$, 'RS002');
END $$;

ROLLBACK;
SELECT 'all connection request checks passed' AS result;
