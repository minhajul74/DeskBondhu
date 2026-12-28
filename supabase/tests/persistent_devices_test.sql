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

-- A device from before installation ids.
INSERT INTO public.devices (user_id, device_code, device_name)
VALUES ('bbbbbbbb-0000-0000-0000-000000000002', '987654321', 'Old PC') ON CONFLICT (device_code) DO NOTHING;

-- Without a sign-in, neither version can be called.
SET LOCAL ROLE anon;
SELECT pg_temp.expect_error($$SELECT public.register_device('PC', gen_random_uuid())$$, '42501');
SELECT pg_temp.expect_error($$SELECT public.register_device('PC')$$, '42501');

-- User A.
SET LOCAL ROLE authenticated;
SELECT pg_temp.expect_error($$SELECT public.register_device('PC', gen_random_uuid())$$, '42501');
SET LOCAL request.jwt.claim.sub = 'aaaaaaaa-0000-0000-0000-000000000001';

DO $$
DECLARE
    v_pc constant uuid := '11111111-1111-1111-1111-111111111111';
    v_first record; v_again record; v_other record;
BEGIN
    SELECT * INTO v_first FROM public.register_device('  Laptop  ', v_pc);
    SELECT * INTO v_again FROM public.register_device('Renamed', v_pc);
    SELECT * INTO v_other FROM public.register_device('Desktop', gen_random_uuid());
    ASSERT v_first.device_code ~ '^[1-9][0-9]{8}$', 'address has nine digits';
    ASSERT v_first = v_again, 'the same PC keeps its address';
    ASSERT v_first.device_code <> v_other.device_code, 'another PC gets another address';

    FOR i IN 1..8 LOOP PERFORM public.register_device('PC ' || i, gen_random_uuid()); END LOOP;
    SELECT * INTO v_again FROM public.register_device('Laptop', v_pc);
    ASSERT v_first = v_again, 'a known PC works at the limit';
END $$;

SELECT pg_temp.expect_error($$SELECT public.register_device('Eleventh', gen_random_uuid())$$, 'RS001');
SELECT pg_temp.expect_error($$SELECT public.register_device('  ', gen_random_uuid())$$, '22023');
SELECT pg_temp.expect_error($$SELECT public.register_device(NULL, gen_random_uuid())$$, '22023');
SELECT pg_temp.expect_error($$SELECT public.register_device('PC', NULL::uuid)$$, '22023');
SELECT pg_temp.expect_error($$SELECT public.register_device('PC')$$, '42501');
SELECT pg_temp.expect_error($$UPDATE public.devices SET device_name = 'x'$$, '42501');
SELECT pg_temp.expect_error($$DELETE FROM public.devices$$, '42501');
SELECT pg_temp.expect_error($$SELECT * FROM public.devices$$, '42501');
SELECT pg_temp.expect_error($$INSERT INTO public.connection_requests DEFAULT VALUES$$, '42501');

-- User B on the same PC gets a separate device.
SET LOCAL request.jwt.claim.sub = 'bbbbbbbb-0000-0000-0000-000000000002';
DO $$
BEGIN
    PERFORM public.register_device('Laptop', '11111111-1111-1111-1111-111111111111');
END $$;

SET LOCAL ROLE anon;
SELECT pg_temp.expect_error($$TRUNCATE public.connection_requests$$, '42501');
SELECT pg_temp.expect_error($$SELECT * FROM public.connection_requests$$, '42501');

-- Check the stored rows as the database owner.
RESET ROLE;
DO $$
BEGIN
    ASSERT (SELECT count(*) FROM public.devices WHERE installation_id = '11111111-1111-1111-1111-111111111111') = 2,
        'one row per user for the shared PC, without duplicates';
    ASSERT (SELECT count(*) FROM public.devices WHERE user_id = 'aaaaaaaa-0000-0000-0000-000000000001'
        AND installation_id IS NOT NULL) = 10, 'user A stops at ten PCs';
    ASSERT (SELECT count(*) FROM public.devices WHERE device_code = '987654321' AND installation_id IS NULL) = 1,
        'a device without an installation id is left alone';
END $$;

ROLLBACK;
SELECT 'all persistent device checks passed' AS result;
