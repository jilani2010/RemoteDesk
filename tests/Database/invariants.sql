-- Run against a newly migrated, disposable database. The fixtures are rolled back.
BEGIN;
SET LOCAL search_path=remotedesk,pg_catalog;
DO $$
DECLARE
    engineer uuid;
    alternate uuid;
    viewer uuid;
    computer uuid;
    project uuid;
    part uuid;
    lease uuid;
    previous uuid;
    version uuid;
    test_hash bytea := sha256('hello'::bytea);
    original uuid := gen_random_uuid();
BEGIN
    INSERT INTO users(identity_subject,display_name) VALUES ('a','A') RETURNING id INTO engineer;
    INSERT INTO users(identity_subject,display_name) VALUES ('b','B') RETURNING id INTO alternate;
    INSERT INTO users(identity_subject,display_name) VALUES ('c','C') RETURNING id INTO viewer;
    INSERT INTO user_roles VALUES (engineer,'engineer'), (alternate,'engineer'), (viewer,'viewer');
    INSERT INTO devices(name) VALUES ('Test') RETURNING id INTO computer;
    INSERT INTO device_assignments VALUES (computer,engineer,false),(computer,alternate,false),(computer,viewer,false);
    INSERT INTO projects(name) VALUES ('Test') RETURNING id INTO project;
    INSERT INTO project_members VALUES (project,engineer,'edit'), (project,alternate,'edit'), (project,viewer,'read');
    INSERT INTO files(name,project_id,created_by) VALUES ('test.sldprt',project,engineer) RETURNING id INTO part;
    INSERT INTO file_versions(file_id,number,author_id,device_id,description,sha256,byte_count,object_id)
    VALUES (part,1,engineer,computer,'initial',test_hash,5,original);
    BEGIN
        PERFORM checkout(part,viewer,computer);
        RAISE EXCEPTION 'Viewer got a lock';
    EXCEPTION WHEN insufficient_privilege THEN NULL; END;
    lease := checkout(part,engineer,computer);
    BEGIN
        PERFORM checkout(part,alternate,computer);
        RAISE EXCEPTION 'Lease collision';
    EXCEPTION WHEN lock_not_available THEN NULL; END;
    BEGIN
        PERFORM checkin(part,alternate,computer,lease,'wrong owner',test_hash,5,gen_random_uuid());
        RAISE EXCEPTION 'Other engineer overwrote the working copy';
    EXCEPTION WHEN lock_not_available THEN NULL; END;
    BEGIN
        PERFORM checkin(part,engineer,computer,lease,'invalid digest','x'::bytea,5,gen_random_uuid());
        RAISE EXCEPTION 'Malformed digest accepted';
    EXCEPTION WHEN check_violation THEN NULL; END;
    previous := lease;
    UPDATE file_locks SET acquired_at=now()-interval '2 days', expires_at=now()-interval '1 day' WHERE file_id=part;
    lease := checkout(part,engineer,computer);
    BEGIN
        PERFORM checkin(part,engineer,computer,previous,'stale owner',test_hash,5,gen_random_uuid());
        RAISE EXCEPTION 'Stale token accepted';
    EXCEPTION WHEN lock_not_available THEN NULL; END;
    PERFORM checkin(part,engineer,computer,lease,'modified',sha256('world'::bytea),5,gen_random_uuid());
    lease := checkout(part,alternate,computer);
    version := checkin(part,alternate,computer,lease,'restore original',NULL,NULL,NULL,'{}',1);
    IF NOT EXISTS (SELECT FROM file_versions WHERE id=version AND number=3 AND restored_from=1
                   AND sha256=test_hash AND object_id=original) THEN RAISE EXCEPTION 'Restore corrupt'; END IF;
    IF (SELECT count(*) FROM file_versions WHERE file_id=part) <> 3
        OR EXISTS (SELECT FROM file_locks WHERE file_id=part)
        OR EXISTS (SELECT FROM engineering_revisions WHERE file_id=part)
        OR (SELECT count(*) FROM audit_log WHERE subject_id=part) <> 6
        THEN RAISE EXCEPTION 'Version, checkout, revision or audit invariant failed'; END IF;
    BEGIN
        DELETE FROM file_versions WHERE id=version;
        RAISE EXCEPTION 'Mutable history';
    EXCEPTION WHEN object_not_in_prerequisite_state THEN NULL; END;
    BEGIN
        UPDATE audit_log SET operation='edited' WHERE subject_id=part;
        RAISE EXCEPTION 'Mutable audit';
    EXCEPTION WHEN object_not_in_prerequisite_state THEN NULL; END;
END $$;
ROLLBACK;
