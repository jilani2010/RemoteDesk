using Npgsql;

// This executable owns its test schema. Each run needs a fresh disposable database.
var connection = Environment.GetEnvironmentVariable("REMOTEDESK_TEST_DB")
    ?? throw new InvalidOperationException("Set REMOTEDESK_TEST_DB for a new remotedesk_test database.");
var options = new NpgsqlConnectionStringBuilder(connection);
if (options.Database != "remotedesk_test")
    throw new InvalidOperationException("Only the dedicated remotedesk_test database can be used.");

await using var pool = NpgsqlDataSource.Create(connection);
await using var setup = await pool.OpenConnectionAsync();
var root = AppContext.BaseDirectory;
foreach (var path in Directory.GetFiles(Path.Combine(root, "migrations"), "*.sql").Order(StringComparer.Ordinal)
    .Append(Path.Combine(root, "invariants.sql")))
{
    await using var cmd = new NpgsqlCommand(await File.ReadAllTextAsync(path), setup);
    await cmd.ExecuteNonQueryAsync();
    Console.WriteLine($"Passed {Path.GetFileName(path)}");
}

await using (var seed = new NpgsqlCommand("""
    SET search_path = remotedesk,pg_catalog;
    INSERT INTO users(identity_subject,display_name)
        SELECT 'test-'||n, 'Engineer '||n FROM generate_series(1,10) AS n;
    INSERT INTO user_roles SELECT id,'engineer' FROM users;
    INSERT INTO projects(name) VALUES ('Assembly');
    INSERT INTO project_members SELECT p.id,u.id,'edit' FROM users u CROSS JOIN projects p;
    INSERT INTO devices(name) SELECT identity_subject FROM users;
    INSERT INTO device_assignments SELECT d.id,u.id,false FROM users u JOIN devices d ON u.identity_subject=d.name;
    INSERT INTO files(project_id,name,created_by)
        SELECT p.id,'assembly.sldasm',u.id FROM users u CROSS JOIN projects p LIMIT 1;
    INSERT INTO file_versions(file_id,number,author_id,device_id,description,sha256,byte_count,object_id)
        SELECT f.id,1,f.created_by,a.device_id,'initial',sha256(''::bytea),0,gen_random_uuid()
        FROM files f JOIN device_assignments a ON a.user_id=f.created_by;
    """, setup))
    await seed.ExecuteNonQueryAsync();

const int users = 10;
var start = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(25));
var ready = 0;
async Task<bool> TryCheckout(int n)
{
    await using var db = await pool.OpenConnectionAsync(timeout.Token);
    if (Interlocked.Increment(ref ready) == users) start.SetResult();
    await start.Task.WaitAsync(timeout.Token);
    await using var command = new NpgsqlCommand("""
        SELECT remotedesk.checkout(f.id, a.user_id, a.device_id)
        FROM remotedesk.device_assignments a
        JOIN remotedesk.users u ON u.id=a.user_id
        CROSS JOIN remotedesk.files f
        WHERE u.identity_subject=$1
        """, db);
    command.Parameters.AddWithValue($"test-{n}");
    try { return await command.ExecuteScalarAsync(timeout.Token) is Guid; }
    catch (PostgresException e) when (e.SqlState == PostgresErrorCodes.LockNotAvailable) { return false; }
}

var results = await Task.WhenAll(Enumerable.Range(1, users).Select(TryCheckout));
await using var verify = new NpgsqlCommand("""
    SELECT (SELECT count(*) FROM remotedesk.file_locks)=1
       AND (SELECT count(*) FROM remotedesk.audit_log WHERE operation='checkout')=1
    """, setup);
if (results.Count(won => won) != 1 || await verify.ExecuteScalarAsync() is not true)
    throw new InvalidOperationException("Expected one lease and one checkout event.");
Console.WriteLine("Passed concurrent checkout. One winner and nine conflicts on ten connections.");
