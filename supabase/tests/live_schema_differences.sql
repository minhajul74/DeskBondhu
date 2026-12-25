-- For a throwaway local PostgreSQL only. Run after the initial schema to imitate the live project,
-- as inspected on 2026-12-25. The live database was not built from exactly the same SQL.
ALTER TABLE public.devices ALTER COLUMN device_name DROP NOT NULL;
ALTER TABLE public.devices DROP CONSTRAINT devices_device_code_check, DROP CONSTRAINT devices_device_name_check;
DROP INDEX public.connection_requests_receiver_idx, public.connection_requests_sender_idx;

ALTER TABLE public.connection_requests
    DROP CONSTRAINT connection_requests_sender_id_fkey,
    DROP CONSTRAINT connection_requests_receiver_id_fkey,
    DROP CONSTRAINT connection_requests_device_id_fkey,
    ADD CONSTRAINT connection_requests_sender_id_fkey FOREIGN KEY (sender_id) REFERENCES auth.users(id),
    ADD CONSTRAINT connection_requests_receiver_id_fkey FOREIGN KEY (receiver_id) REFERENCES auth.users(id),
    ADD CONSTRAINT connection_requests_device_id_fkey FOREIGN KEY (device_id) REFERENCES public.devices(id);

CREATE POLICY "Users can send requests" ON public.connection_requests FOR INSERT TO authenticated
WITH CHECK (auth.uid() = sender_id AND status = 'pending' AND EXISTS (
    SELECT 1 FROM public.devices d WHERE d.id = device_id AND d.user_id = receiver_id));

REVOKE SELECT ON public.devices FROM authenticated;
GRANT REFERENCES, TRIGGER, TRUNCATE ON public.devices, public.connection_requests TO anon;
