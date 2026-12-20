# Central database design

The schema targets PostgreSQL 15 or later and was exercised on PostgreSQL 17.6. The Windows prototype runs without PostgreSQL. Only a future authenticated service will have access to this database.

## Apply the migrations

Use an empty development database with a dedicated migration owner. Keep authentication in PostgreSQL client configuration or an appropriate secret store. Run from the repository root in order.

```sh
psql -v ON_ERROR_STOP=1 -d remotedesk_dev -f database/migrations/001_platform.sql
psql -v ON_ERROR_STOP=1 -d remotedesk_dev -f database/migrations/002_versioning.sql
psql -d remotedesk_dev -c 'TABLE remotedesk.schema_history'
```

Each file is a separate transaction. Apply each exactly once. A pre-existing schema stops migration 001. If a step fails, review the failing transaction and the history table before resuming. Before upgrading any persistent installation, take a verified backup and test restoring it to a separate database. No destructive rollback script is included.

## Automated verification

Provide a **new, disposable** database named `remotedesk_test`. The test runner creates schema objects and sample data, so start each run with a fresh database. It refuses other database names. The executable reads the environment directly. It does not load a .env file.

```powershell
$env:REMOTEDESK_TEST_DB = 'Host=localhost;Database=remotedesk_test;Username=remotedesk_test'
dotnet run --project tests/Database -c Release
```

The owner needs permission to create a schema. Use a PostgreSQL password file or local authentication. The runner applies the migrations, executes the rollback-only fixture in tests/Database/invariants.sql and then races ten independent connections against one part. One lease and one checkout event must survive. It leaves the database available for inspection.

## Relationships

```mermaid
erDiagram
    USERS ||--o{ DEVICE_ASSIGNMENTS : receives
    DEVICES ||--o{ DEVICE_ASSIGNMENTS : allows
    DEVICES ||--o{ REMOTE_SESSIONS : hosts
    DEVICES ||--o| HARDWARE_CONTROLLERS : pairs
    HARDWARE_CONTROLLERS ||--o{ HARDWARE_TELEMETRY : reports
    HARDWARE_CONTROLLERS ||--o{ RECOVERY_EVENTS : records
    USERS ||--o{ PROJECT_MEMBERS : joins
    PROJECTS ||--o{ PROJECT_MEMBERS : permits
    PROJECTS ||--o{ FOLDERS : groups
    PROJECTS ||--o{ FILES : owns
    FOLDERS o|--o{ FILES : contains
    FILES ||--o| FILE_LOCKS : leases
    FILES ||--o{ FILE_VERSIONS : retains
    FILE_VERSIONS ||--o{ FILE_REFERENCES : pins
    FILE_VERSIONS ||--o{ ENGINEERING_REVISIONS : releases
    FILE_VERSIONS ||--o{ APPROVAL_REQUESTS : reviews
    FILE_VERSIONS ||--o{ SYNC_JOBS : replicates
```

- **Accounts and devices.** A service identity subject maps to a user, roles, department and device assignments. Device and independent hardware fingerprints are distinct. Device and hardware heartbeats are timestamped separately. A recovery record stores request evidence, authorizer and expiry. Database records alone cannot authorize or execute a power operation.
- **Storage.** A version points to an immutable object UUID, byte count and 32-byte digest. The storage service must calculate and verify SHA-256 over the actual bytes before accepting the object. The database enforces digest length. It cannot verify the contents of a NAS or Drive object. Separate mappings and jobs track replicas. Credential references must refer to a secure vault.
- **Concurrency.** The server creates file metadata and an initial version in one transaction. Checkout takes the file row lock and checks active membership, editing role and workstation assignment. One lease per file records owner, device, base version and an eight-hour expiry. A live lease prevents replacement even by the same user. An expired lease is replaced with a new random lease UUID. The service should derive user and workstation from authenticated context, never from caller claims.
- **History.** Check-in rechecks permission, owner, device, lease ID, expiry and base version. It creates a new version and audit event, then releases the lease in the same transaction. Restore uses the earlier version's object, digest, properties and references. Release numbering is independent. A future approval API must verify release authority, enforce project rules and lock the file before publishing a revision.
- **Remaining controls.** There are no client database grants. Use a restricted service account, separate migration ownership, parameterized queries, and no direct end-user access. Invoker functions are database consistency helpers. Privileged writes, truncation and administrative DDL require separate controls. The service still needs to validate folder cycles, assembly completeness, membership changes, object retention, audit export and hardware evidence.
