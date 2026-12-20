BEGIN;
SET LOCAL search_path = remotedesk, pg_catalog;

-- Called only by a future trusted API, with principal and workstation taken from its authenticated context.
-- Functions use invoker privileges. No grant to end users is implied.
CREATE FUNCTION lock_for_edit(p_file uuid, p_user uuid, p_device uuid)
RETURNS void LANGUAGE plpgsql SET search_path = pg_catalog, remotedesk AS $$
DECLARE
    target files%ROWTYPE;
BEGIN
    SELECT * INTO STRICT target FROM files WHERE id = p_file FOR UPDATE;
    IF NOT EXISTS (
        SELECT 1 FROM users u
        JOIN project_members pm ON pm.user_id = u.id AND pm.project_id = target.project_id
        JOIN device_assignments da ON da.user_id = u.id AND da.device_id = p_device
        JOIN devices d ON d.id = da.device_id AND d.disabled_at IS NULL
        JOIN user_roles ur ON ur.user_id = u.id
        WHERE u.id = p_user AND u.enabled AND pm.permission IN ('edit','review','manage')
          AND ur.role_name IN ('engineer','senior_engineer','design_lead','administrator')
    ) THEN
        RAISE EXCEPTION 'Editing denied' USING ERRCODE = '42501';
    END IF;
    IF target.state IN ('pending_approval','obsolete','admin_locked') THEN
        RAISE EXCEPTION 'File state prevents editing' USING ERRCODE = '55000';
    END IF;
END $$;

CREATE FUNCTION checkout(p_file uuid, p_user uuid, p_device uuid)
RETURNS uuid LANGUAGE plpgsql SET search_path = pg_catalog, remotedesk AS $$
DECLARE
    lease uuid;
    base integer;
BEGIN
    PERFORM lock_for_edit(p_file, p_user, p_device);
    DELETE FROM file_locks WHERE file_id = p_file AND expires_at <= clock_timestamp();
    IF FOUND THEN
        INSERT INTO audit_log(user_id,device_id,subject_id,operation) VALUES (p_user,p_device,p_file,'lease_expired');
    END IF;
    IF EXISTS (SELECT FROM file_locks WHERE file_id = p_file) THEN
        RAISE EXCEPTION 'Already checked out' USING ERRCODE = '55P03';
    END IF;
    SELECT max(number) INTO base FROM file_versions WHERE file_id = p_file;
    IF base IS NULL THEN RAISE EXCEPTION 'Initial version required' USING ERRCODE = '55000'; END IF;
    INSERT INTO file_locks(file_id, owner_id, device_id, base_number, expires_at)
    VALUES (p_file,p_user,p_device,base,clock_timestamp() + interval '8 hours') RETURNING lease_id INTO lease;
    INSERT INTO audit_log(user_id,device_id,subject_id,operation) VALUES (p_user,p_device,p_file,'checkout');
    RETURN lease;
END $$;

CREATE FUNCTION checkin(p_file uuid, p_user uuid, p_device uuid, p_lease uuid, p_description text,
    p_digest bytea, p_bytes bigint, p_object uuid, p_properties jsonb DEFAULT '{}', p_restore integer DEFAULT NULL)
RETURNS uuid LANGUAGE plpgsql SET search_path = pg_catalog, remotedesk AS $$
DECLARE
    base integer;
    old file_versions%ROWTYPE;
    created uuid;
BEGIN
    PERFORM lock_for_edit(p_file,p_user,p_device);
    SELECT base_number INTO base FROM file_locks
    WHERE file_id=p_file AND owner_id=p_user AND device_id=p_device AND lease_id=p_lease
      AND expires_at > clock_timestamp() FOR UPDATE;
    IF base IS NULL OR base IS DISTINCT FROM (SELECT max(number) FROM file_versions WHERE file_id=p_file) THEN
        RAISE EXCEPTION 'Lease invalid or stale' USING ERRCODE = '55P03';
    END IF;
    IF p_restore IS NOT NULL THEN
        SELECT * INTO STRICT old FROM file_versions WHERE file_id=p_file AND number=p_restore;
        p_digest := old.sha256;
        p_bytes := old.byte_count;
        p_object := old.object_id;
        p_properties := old.properties;
    END IF;
    INSERT INTO file_versions(file_id, number, author_id, device_id, description, properties, sha256, byte_count, object_id, restored_from)
    VALUES (p_file,base+1,p_user,p_device,p_description,p_properties,p_digest,p_bytes,p_object,p_restore)
    RETURNING id INTO created;
    IF p_restore IS NOT NULL THEN
        INSERT INTO file_references(owner_version,target_version,path_in_assembly)
        SELECT created,target_version,path_in_assembly FROM file_references WHERE owner_version=old.id;
    END IF;
    UPDATE files SET state = 'checked_in' WHERE id = p_file;
    DELETE FROM file_locks WHERE file_id=p_file;
    INSERT INTO audit_log(user_id,device_id,subject_id,operation,detail)
    VALUES (p_user,p_device,p_file,CASE WHEN p_restore IS NULL THEN 'checkin' ELSE 'restore' END,
            jsonb_build_object('number',base+1,'version_id',created));
    RETURN created;
END $$;

REVOKE EXECUTE ON ALL FUNCTIONS IN SCHEMA remotedesk FROM PUBLIC;
INSERT INTO schema_history VALUES (2, now());
COMMIT;
