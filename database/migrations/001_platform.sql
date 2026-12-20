-- PostgreSQL 15+. Run once as a migration owner, never as a desktop user.
BEGIN;
CREATE SCHEMA remotedesk;
SET LOCAL search_path = remotedesk, pg_catalog;
CREATE TABLE schema_history (
    version integer PRIMARY KEY,
    applied_at timestamptz NOT NULL DEFAULT now()
);

-- Principal IDs are for the future ASP.NET Core Identity service. No credentials here.
CREATE TABLE departments (
    id uuid PRIMARY KEY DEFAULT gen_random_uuid(),
    name text NOT NULL UNIQUE
);
CREATE TABLE users (
    id uuid PRIMARY KEY DEFAULT gen_random_uuid(),
    identity_subject text NOT NULL UNIQUE,
    display_name text NOT NULL,
    department_id uuid REFERENCES departments,
    enabled boolean NOT NULL DEFAULT true
);
CREATE TABLE roles (name text PRIMARY KEY);
INSERT INTO roles VALUES ('administrator'), ('engineer'), ('senior_engineer'), ('design_lead'), ('viewer'), ('it_support');
CREATE TABLE user_roles (
    user_id uuid REFERENCES users,
    role_name text REFERENCES roles,
    PRIMARY KEY (user_id, role_name)
);
CREATE TABLE devices (
    id uuid PRIMARY KEY DEFAULT gen_random_uuid(),
    department_id uuid REFERENCES departments,
    name text NOT NULL,
    registration_fingerprint bytea UNIQUE CHECK (octet_length(registration_fingerprint) = 32),
    inventory jsonb NOT NULL DEFAULT '{}',
    last_address inet,
    last_seen timestamptz,
    status text NOT NULL DEFAULT 'offline' CHECK (status IN
        ('offline','online','connecting','busy','unresponsive','restarting','recovering','maintenance')),
    disabled_at timestamptz
);
CREATE INDEX devices_activity ON devices(status, last_seen);
CREATE TABLE device_assignments (
    device_id uuid REFERENCES devices,
    user_id uuid REFERENCES users,
    can_control boolean NOT NULL DEFAULT false,
    PRIMARY KEY (device_id, user_id)
);
CREATE TABLE device_heartbeats (
    device_id uuid REFERENCES devices,
    observed_at timestamptz DEFAULT clock_timestamp(),
    metrics jsonb NOT NULL,
    PRIMARY KEY (device_id, observed_at)
);
CREATE TABLE remote_sessions (
    id uuid PRIMARY KEY DEFAULT gen_random_uuid(),
    requester_id uuid NOT NULL REFERENCES users,
    controller_id uuid NOT NULL REFERENCES devices,
    target_id uuid NOT NULL REFERENCES devices,
    requested_at timestamptz NOT NULL DEFAULT now(),
    approved_at timestamptz,
    access text CHECK (access IN ('view','control')),
    ended_at timestamptz,
    end_reason text,
    CHECK (target_id <> controller_id),
    CHECK ((approved_at IS NULL) = (access IS NULL)),
    CHECK (approved_at >= requested_at AND ended_at >= requested_at),
    CHECK (ended_at >= approved_at)
);
CREATE INDEX sessions_target_time ON remote_sessions(target_id, requested_at DESC);
CREATE TABLE hardware_controllers (
    id uuid PRIMARY KEY DEFAULT gen_random_uuid(),
    device_id uuid NOT NULL UNIQUE REFERENCES devices,
    public_key_fingerprint bytea NOT NULL UNIQUE CHECK (octet_length(public_key_fingerprint) = 32),
    private_gateway_id text,
    disabled_at timestamptz
);
CREATE TABLE hardware_telemetry (
    controller_id uuid REFERENCES hardware_controllers,
    observed_at timestamptz DEFAULT clock_timestamp(),
    pc_power boolean,
    independent_pulse_at timestamptz,
    network_up boolean,
    external_celsius numeric(6,2),
    PRIMARY KEY (controller_id, observed_at)
);
CREATE TABLE recovery_events (
    id uuid PRIMARY KEY DEFAULT gen_random_uuid(),
    controller_id uuid NOT NULL REFERENCES hardware_controllers,
    requested_by uuid NOT NULL REFERENCES users,
    authorized_by uuid REFERENCES users,
    requested_at timestamptz NOT NULL DEFAULT now(),
    operation text NOT NULL CHECK (operation IN ('restart_os','power_on','power_button','force_shutdown')),
    evidence jsonb NOT NULL,
    expires_at timestamptz NOT NULL CHECK (expires_at > requested_at),
    executed_at timestamptz,
    outcome text,
    CHECK (executed_at IS NULL OR (authorized_by IS NOT NULL AND executed_at BETWEEN requested_at AND expires_at))
);

CREATE TABLE projects (
    id uuid PRIMARY KEY DEFAULT gen_random_uuid(),
    name text NOT NULL UNIQUE,
    requires_approval boolean NOT NULL DEFAULT true,
    revision_rule text NOT NULL DEFAULT 'alphabetic' CHECK (revision_rule IN ('alphabetic', 'numeric'))
);
CREATE TABLE project_members (
    project_id uuid REFERENCES projects,
    user_id uuid REFERENCES users,
    permission text NOT NULL CHECK (permission IN ('read','edit','review','manage')),
    PRIMARY KEY (project_id, user_id)
);
CREATE INDEX projects_by_member ON project_members(user_id);
CREATE DOMAIN entry_name AS text CHECK (length(VALUE) BETWEEN 1 AND 255 AND VALUE NOT IN ('.','..')
    AND position('/' in VALUE) = 0 AND position(chr(92) in VALUE) = 0);
CREATE TABLE folders (
    id uuid PRIMARY KEY DEFAULT gen_random_uuid(),
    project_id uuid NOT NULL REFERENCES projects,
    parent_id uuid,
    name entry_name NOT NULL,
    UNIQUE (project_id, id),
    FOREIGN KEY (project_id, parent_id) REFERENCES folders(project_id, id),
    CHECK (parent_id IS DISTINCT FROM id)
);
CREATE UNIQUE INDEX folder_names ON folders(project_id, parent_id, lower(name)) NULLS NOT DISTINCT;
CREATE TABLE files (
    id uuid PRIMARY KEY DEFAULT gen_random_uuid(),
    project_id uuid NOT NULL REFERENCES projects,
    folder_id uuid,
    name entry_name NOT NULL,
    created_by uuid NOT NULL REFERENCES users,
    created_at timestamptz NOT NULL DEFAULT now(),
    state text NOT NULL DEFAULT 'available' CHECK (state IN
        ('available','checked_in','pending_approval','released','obsolete','admin_locked')),
    FOREIGN KEY (project_id, folder_id) REFERENCES folders(project_id, id)
);
CREATE UNIQUE INDEX file_names ON files(project_id, folder_id, lower(name)) NULLS NOT DISTINCT;
CREATE TABLE file_versions (
    id uuid PRIMARY KEY DEFAULT gen_random_uuid(),
    file_id uuid NOT NULL REFERENCES files,
    number integer NOT NULL CHECK (number > 0),
    author_id uuid NOT NULL REFERENCES users,
    device_id uuid NOT NULL REFERENCES devices,
    checked_in_at timestamptz NOT NULL DEFAULT clock_timestamp(),
    description text NOT NULL CHECK (btrim(description) <> ''),
    properties jsonb NOT NULL DEFAULT '{}',
    sha256 bytea NOT NULL CHECK (octet_length(sha256) = 32),
    byte_count bigint NOT NULL CHECK (byte_count >= 0),
    object_id uuid NOT NULL,
    restored_from integer CHECK (restored_from < number),
    UNIQUE (file_id, number),
    FOREIGN KEY (file_id, restored_from) REFERENCES file_versions(file_id, number)
);
CREATE INDEX versions_properties ON file_versions USING gin(properties);
CREATE INDEX versions_by_author ON file_versions(author_id, checked_in_at DESC);
CREATE INDEX versions_by_digest ON file_versions(sha256);
CREATE TABLE file_references (
    owner_version uuid REFERENCES file_versions,
    target_version uuid REFERENCES file_versions,
    path_in_assembly text NOT NULL,
    PRIMARY KEY (owner_version, path_in_assembly),
    CHECK (owner_version <> target_version)
);
CREATE TABLE file_locks (
    file_id uuid PRIMARY KEY REFERENCES files,
    lease_id uuid NOT NULL UNIQUE DEFAULT gen_random_uuid(),
    owner_id uuid NOT NULL REFERENCES users,
    device_id uuid NOT NULL REFERENCES devices,
    base_number integer NOT NULL,
    acquired_at timestamptz NOT NULL DEFAULT clock_timestamp(),
    expires_at timestamptz NOT NULL CHECK (expires_at > acquired_at),
    FOREIGN KEY (file_id, base_number) REFERENCES file_versions(file_id, number)
);
CREATE INDEX leases_by_expiry ON file_locks(expires_at);
CREATE TABLE approval_requests (
    id uuid PRIMARY KEY DEFAULT gen_random_uuid(),
    version_id uuid NOT NULL REFERENCES file_versions,
    submitted_by uuid NOT NULL REFERENCES users,
    submitted_at timestamptz NOT NULL DEFAULT now(),
    reviewed_by uuid REFERENCES users,
    reviewed_at timestamptz,
    decision text CHECK (decision IN ('approved','rejected')),
    comments text,
    CHECK ((decision IS NULL) = (reviewed_at IS NULL) AND (decision IS NULL) = (reviewed_by IS NULL)),
    CHECK (reviewed_at >= submitted_at),
    CHECK (submitted_by <> reviewed_by)
);
CREATE UNIQUE INDEX pending_by_version ON approval_requests(version_id) WHERE decision IS NULL;
CREATE TABLE engineering_revisions (
    file_id uuid NOT NULL REFERENCES files,
    label text NOT NULL CHECK (btrim(label) <> ''),
    version_number integer NOT NULL,
    released_by uuid NOT NULL REFERENCES users,
    released_at timestamptz NOT NULL DEFAULT now(),
    PRIMARY KEY(file_id, label),
    FOREIGN KEY (file_id, version_number) REFERENCES file_versions(file_id, number)
);
CREATE TABLE storage_providers (
    id uuid PRIMARY KEY DEFAULT gen_random_uuid(),
    kind text NOT NULL CHECK (kind IN ('nas','drive')),
    credential_vault_ref text,
    label text NOT NULL UNIQUE
);
CREATE TABLE cloud_mappings (
    provider_id uuid REFERENCES storage_providers,
    version_id uuid REFERENCES file_versions,
    remote_id text NOT NULL,
    verified_at timestamptz,
    PRIMARY KEY (provider_id, version_id),
    UNIQUE (provider_id, remote_id)
);
CREATE TABLE sync_jobs (
    id uuid PRIMARY KEY DEFAULT gen_random_uuid(),
    provider_id uuid NOT NULL REFERENCES storage_providers,
    version_id uuid NOT NULL REFERENCES file_versions,
    operation text NOT NULL CHECK (operation IN ('upload','download','verify','backup')),
    attempts integer NOT NULL DEFAULT 0 CHECK (attempts >= 0),
    state text NOT NULL DEFAULT 'queued' CHECK (state IN ('queued','running','conflict','failed','complete')),
    next_attempt_at timestamptz NOT NULL DEFAULT now(),
    last_error_code text
);
CREATE UNIQUE INDEX active_sync ON sync_jobs(provider_id, version_id, operation) WHERE state IN ('queued','running');
CREATE INDEX sync_due ON sync_jobs(next_attempt_at) WHERE state = 'queued';
CREATE TABLE notifications (
    id uuid PRIMARY KEY DEFAULT gen_random_uuid(),
    recipient_id uuid NOT NULL REFERENCES users,
    occurred_at timestamptz NOT NULL DEFAULT now(),
    event_type text NOT NULL,
    subject_id uuid,
    read_at timestamptz
);
CREATE INDEX unread ON notifications(recipient_id, occurred_at DESC) WHERE read_at IS NULL;
CREATE TABLE audit_log (
    id bigint GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
    occurred_at timestamptz NOT NULL DEFAULT clock_timestamp(),
    user_id uuid REFERENCES users,
    device_id uuid REFERENCES devices,
    subject_id uuid NOT NULL,
    operation text NOT NULL,
    detail jsonb NOT NULL DEFAULT '{}'
);
CREATE INDEX audit_subject ON audit_log(subject_id, occurred_at DESC);

CREATE FUNCTION reject_history_change() RETURNS trigger LANGUAGE plpgsql AS $$
BEGIN
    RAISE EXCEPTION 'Historical rows cannot be changed' USING ERRCODE = '55000';
END $$;
CREATE TRIGGER immutable_versions BEFORE UPDATE OR DELETE ON file_versions
    FOR EACH ROW EXECUTE FUNCTION reject_history_change();
CREATE TRIGGER immutable_references BEFORE UPDATE OR DELETE ON file_references
    FOR EACH ROW EXECUTE FUNCTION reject_history_change();
CREATE TRIGGER immutable_revisions BEFORE UPDATE OR DELETE ON engineering_revisions
    FOR EACH ROW EXECUTE FUNCTION reject_history_change();
CREATE TRIGGER immutable_audit BEFORE UPDATE OR DELETE ON audit_log
    FOR EACH ROW EXECUTE FUNCTION reject_history_change();

INSERT INTO schema_history VALUES (1, now());
COMMIT;
