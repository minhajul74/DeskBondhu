-- Read-only. Run in the Supabase SQL Editor to compare the live schema with the migrations.
-- It returns structure and row counts only, never user data.
WITH t(name) AS (VALUES ('devices'), ('connection_requests'))
SELECT jsonb_pretty(jsonb_build_object(
    'columns', (
        SELECT jsonb_agg(format('%s.%s %s null=%s default=%s',
            table_name, column_name, data_type, is_nullable, column_default)
            ORDER BY table_name, ordinal_position)
        FROM information_schema.columns
        WHERE table_schema = 'public' AND table_name IN (SELECT name FROM t)),
    'constraints', (
        SELECT jsonb_agg(format('%s %s: %s', c.conrelid::regclass, c.conname, pg_get_constraintdef(c.oid)) ORDER BY c.conname)
        FROM pg_constraint c
        WHERE c.conrelid IN ('public.devices'::regclass, 'public.connection_requests'::regclass)),
    'indexes', (
        SELECT jsonb_agg(indexdef ORDER BY indexname)
        FROM pg_indexes WHERE schemaname = 'public' AND tablename IN (SELECT name FROM t)),
    'rls_enabled', (
        SELECT jsonb_object_agg(relname, relrowsecurity)
        FROM pg_class WHERE oid IN ('public.devices'::regclass, 'public.connection_requests'::regclass)),
    'policies', (
        SELECT jsonb_agg(format('%s.%s %s to %s using (%s) check (%s)',
            tablename, policyname, cmd, roles, qual, with_check) ORDER BY tablename, policyname)
        FROM pg_policies WHERE schemaname = 'public'),
    'table_grants', (
        SELECT jsonb_agg(format('%s: %s %s', table_name, grantee, privilege_type)
            ORDER BY table_name, grantee, privilege_type)
        FROM information_schema.role_table_grants
        WHERE table_schema = 'public' AND table_name IN (SELECT name FROM t)
          AND grantee IN ('PUBLIC', 'anon', 'authenticated')),
    'triggers', (
        SELECT jsonb_agg(pg_get_triggerdef(oid)) FROM pg_trigger
        WHERE NOT tgisinternal
          AND tgrelid IN ('public.devices'::regclass, 'public.connection_requests'::regclass)),
    'functions', (
        SELECT jsonb_agg(jsonb_build_object('definition', pg_get_functiondef(p.oid), 'access', p.proacl::text) ORDER BY p.proname)
        FROM pg_proc p WHERE p.pronamespace = 'public'::regnamespace AND p.prokind = 'f'),
    'realtime_tables', (
        SELECT jsonb_agg(format('%s.%s', schemaname, tablename))
        FROM pg_publication_tables WHERE pubname = 'supabase_realtime'),
    'row_counts', jsonb_build_object(
        'devices', (SELECT count(*) FROM public.devices),
        'connection_requests', (SELECT count(*) FROM public.connection_requests))
)) AS live_schema;
