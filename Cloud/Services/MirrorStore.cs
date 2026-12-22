using System.Collections.Concurrent;
using Infrastructure.Data;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Sync;

namespace Cloud.Services;

public sealed class CloudOptions
{
    /// <summary>Folder for control.db and the per-site mirror files. Put it on a persistent volume and back it up.</summary>
    public string DataRoot { get; set; } = "data";
    /// <summary>
    /// SQL Server connection string for the control database (clients, subscriptions, tokens, accounts).
    /// Empty means SQLite (control.db in DataRoot), which is what tests, a local trial and a free test host use.
    /// Shop mirrors are SQLite files either way.
    /// </summary>
    public string ControlConnectionString { get; set; } = "";
    /// <summary>
    /// Refuse shop data that is not end-to-end encrypted. Leave off only while something still reads the copy on the server
    /// (the phone's pick-lists); turn on for production so the provider can never be handed readable shop data.
    /// </summary>
    public bool RequireEncryption { get; set; }    /// <summary>Admin portal account. The environment is the source of truth: restart with a new password to change it.</summary>
    public string AdminUser { get; set; } = "";
    public string AdminPassword { get; set; } = "";
    /// <summary>Public address of this site (https://cloud.example.com). Used to build enrolment links; falls back to the address the portal was opened on.</summary>
    public string PublicUrl { get; set; } = "";
    /// <summary>Time zone the portal shows times in (IANA name). Data is always stored in UTC.</summary>
    public string TimeZone { get; set; } = "Asia/Beirut";
    /// <summary>Symbol the Finance pages put before amounts. The books keep one currency; this only changes how it is shown.</summary>
    public string CurrencySymbol { get; set; } = "$";
    /// <summary>
    /// The licence issuer's PUBLIC key (Base64 SubjectPublicKeyInfo), used to verify the key each till hands over so the cloud knows the
    /// shop's plan. Defaults to the key built into the app; only tests change it.
    /// </summary>
    public string LicensePublicKey { get; set; } = Common.Licensing.LicensePublicKey.SpkiBase64;
    /// <summary>
    /// Where the licence SIGNING key lives on this server, to issue licence keys from the portal and the admin app. Empty (the default)
    /// turns online issuing off. It must be the passphrase-protected private.pem (LicenseIssuer protect); the passphrase is typed at
    /// each issue and never stored, so the server's files alone cannot make a key. Keep the file outside the site folder.
    /// </summary>
    public string LicenseSigningKeyPath { get; set; } = "";
    /// <summary>The mail account the cloud sends from (an SMTP server). Empty Host turns every email off.</summary>
    public MailSettings Mail { get; set; } = new();
    /// <summary>Who gets an email when a shop sends the demo slip on the landing page: addresses separated by commas. Empty: no email.</summary>
    public string DemoAlertEmails { get; set; } = "";
}

/// <summary>
/// An SMTP account (Gmail with an app password, the host's own mail, Zoho, Brevo...). Port 587 with STARTTLS is what works:
/// the .NET mail client cannot do port 465 (TLS from the first byte).
/// </summary>
public sealed class MailSettings
{
    public string Host { get; set; } = "";
    public int Port { get; set; } = 587;
    /// <summary>Encrypt the connection (STARTTLS). Leave on; only a local test server goes without.</summary>
    public bool UseSsl { get; set; } = true;
    public string UserName { get; set; } = "";
    public string Password { get; set; } = "";
    /// <summary>The sender's address; the account's own address when empty.</summary>
    public string From { get; set; } = "";
    public string FromName { get; set; } = "Coduo POS";

    public bool IsSet => !string.IsNullOrWhiteSpace(Host) && !string.IsNullOrWhiteSpace(string.IsNullOrWhiteSpace(From) ? UserName : From);
    public string Sender => string.IsNullOrWhiteSpace(From) ? UserName : From;
}

/// <summary>
/// One SQLite file per site, same schema as the till. Isolation is physical: a bug in a query cannot leak
/// across clients because no two clients share a database file, and the file name is derived from a GUID
/// we generated, never from anything a till sends.
/// </summary>
public sealed class MirrorStore(IOptions<CloudOptions> options)
{
    private readonly ConcurrentDictionary<Guid, bool> _ready = new();
    private readonly ConcurrentDictionary<Guid, SemaphoreSlim> _locks = new();
    private readonly string _root = Path.GetFullPath(options.Value.DataRoot);

    /// <summary>Newest migration this cloud build knows. A till reporting a later one is refused.</summary>
    public string LatestMigration { get; } = ReadLatestMigration();

    public string PathFor(Guid siteId) => Path.Combine(_root, "sites", siteId.ToString("N") + ".db");

    public bool Exists(Guid siteId) => File.Exists(PathFor(siteId));

    /// <summary>Serialises writes to one site; different sites never wait on each other.</summary>
    public SemaphoreSlim LockFor(Guid siteId) => _locks.GetOrAdd(siteId, _ => new SemaphoreSlim(1, 1));

    /// <summary>Creates the mirror on first use and brings it to this build's schema (also after a cloud upgrade).</summary>
    public void EnsureReady(Guid siteId)
    {
        if (_ready.ContainsKey(siteId)) return;
        var path = PathFor(siteId);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);

        var connectionString = new SqliteConnectionStringBuilder { DataSource = path }.ToString();
        using var context = new ErpDbContext(new DbContextOptionsBuilder<ErpDbContext>().UseSqlite(connectionString).Options);
        context.Database.Migrate();

        // WAL: the portal reads row counts while a till is writing.
        using (var connection = new SqliteConnection(connectionString))
        {
            connection.Open();
            using var cmd = connection.CreateCommand();
            cmd.CommandText = "PRAGMA journal_mode=WAL;";
            cmd.ExecuteNonQuery();
        }

        _ready[siteId] = true;
    }

    /// <summary>
    /// Deletes a site's mirror file for good. Waits for a push that is in flight, and drops pooled connections first
    /// because Windows will not delete a file that is still open.
    /// </summary>
    public async Task DeleteAsync(Guid siteId)
    {
        var gate = LockFor(siteId);
        await gate.WaitAsync();
        try
        {
            SqliteConnection.ClearAllPools();
            var path = PathFor(siteId);
            foreach (var file in new[] { path, path + "-wal", path + "-shm" })
                if (File.Exists(file)) File.Delete(file);
            _ready.TryRemove(siteId, out _);
        }
        finally { gate.Release(); }
    }

    public IReadOnlyDictionary<string, long> CountRows(Guid siteId, IEnumerable<string> tables)
    {
        var result = new Dictionary<string, long>();
        if (!Exists(siteId)) return result;

        using var connection = new SqliteConnection(new SqliteConnectionStringBuilder
        {
            DataSource = PathFor(siteId),
            Mode = SqliteOpenMode.ReadOnly,
        }.ToString());
        connection.Open();
        foreach (var table in tables)
        {
            using var cmd = connection.CreateCommand();
            cmd.CommandText = $"SELECT COUNT(*) FROM {SyncSchema.Q(table)}"; // names come from code, never from a request
            result[table] = (long)cmd.ExecuteScalar()!;
        }

        // Encrypted rows: the provider can count them by table but not read them.
        if (HasEncryptedTable(connection))
        {
            using var cmd = connection.CreateCommand();
            cmd.CommandText = $"SELECT TableName, COUNT(*) FROM {SyncSchema.Q(MirrorApplier.EncryptedTable)} GROUP BY TableName";
            using var reader = cmd.ExecuteReader();
            while (reader.Read())
                result[reader.GetString(0)] = result.GetValueOrDefault(reader.GetString(0)) + reader.GetInt64(1);
        }
        return result;
    }

    /// <summary>True once this shop has sent end-to-end encrypted rows. The server cannot answer questions about such a copy; the phone does.</summary>
    public bool HasEncryptedRows(Guid siteId)
    {
        if (!Exists(siteId)) return false;
        using var connection = new SqliteConnection(new SqliteConnectionStringBuilder
        {
            DataSource = PathFor(siteId),
            Mode = SqliteOpenMode.ReadOnly,
        }.ToString());
        connection.Open();
        if (!HasEncryptedTable(connection)) return false;
        using var cmd = connection.CreateCommand();
        cmd.CommandText = $"SELECT EXISTS(SELECT 1 FROM {SyncSchema.Q(MirrorApplier.EncryptedTable)})";
        return Convert.ToInt64(cmd.ExecuteScalar()) == 1;
    }

    /// <summary>One end-to-end encrypted row as the cloud holds it: opaque to the server, readable only by whoever has the shop's key.</summary>
    public sealed record EncryptedRow(long Id, string Payload, string UpdatedAt);

    /// <summary>
    /// Opens a shop's encrypted rows for reading: one connection and one snapshot for everything read from it, so a push that lands in
    /// between cannot make two answers disagree. A shop that has sent nothing reads as empty. Dispose it when done.
    /// </summary>
    public EncryptedCopy OpenCopy(Guid siteId)
    {
        if (!Exists(siteId)) return new EncryptedCopy(null);
        var connection = OpenReadOnly(siteId);
        try
        {
            if (HasEncryptedTable(connection)) return new EncryptedCopy(connection);
        }
        catch
        {
            connection.Dispose();
            throw;
        }
        connection.Dispose();
        return new EncryptedCopy(null);
    }

    /// <inheritdoc cref="EncryptedCopy.Ids"/>
    public IReadOnlyList<long> EncryptedRowIds(Guid siteId, string table)
    {
        using var copy = OpenCopy(siteId);
        return copy.Ids(table);
    }

    /// <summary>One shop's encrypted rows, as of the moment it was opened (<see cref="OpenCopy"/>). Table names are bound parameters, never part of the SQL.</summary>
    public sealed class EncryptedCopy : IDisposable
    {
        private static readonly string Rows = SyncSchema.Q(MirrorApplier.EncryptedTable);
        private readonly SqliteConnection? _connection;
        private readonly SqliteTransaction? _snapshot;

        internal EncryptedCopy(SqliteConnection? connection)
        {
            _connection = connection;
            _snapshot = connection?.BeginTransaction(deferred: true);
        }

        /// <summary>
        /// Up to <paramref name="limit"/> rows of one table, oldest arrival first, strictly after the cursor
        /// (<paramref name="afterUpdatedAt"/>, <paramref name="afterId"/>).
        /// </summary>
        public IReadOnlyList<EncryptedRow> After(string table, string? afterUpdatedAt, long afterId, int limit)
            // The condition is left out when there is no cursor, not written as "$u IS NULL OR ...": that form cannot use the index to jump
            // to the cursor, so every page would walk all the ones before it.
            => Read($"""
                SELECT RowId, Payload, UpdatedAt FROM {Rows}
                WHERE TableName = $t {(afterUpdatedAt is null ? "" : "AND (UpdatedAt, RowId) > ($u, $id)")}
                ORDER BY UpdatedAt, RowId LIMIT $limit
                """, table, limit, afterUpdatedAt is null ? [] : [("$u", afterUpdatedAt), ("$id", afterId)]);

        /// <summary>
        /// Up to <paramref name="limit"/> rows of one table, highest row id first, below <paramref name="beforeId"/> (null: from the top).
        /// The till numbers rows as it creates them, so for receipts this is newest first: a long history can be read a page at a time
        /// instead of all at once. The server still learns nothing it did not have: the row ids are already in the clear.
        /// </summary>
        public IReadOnlyList<EncryptedRow> Newest(string table, long? beforeId, int limit)
            => Read($"""
                SELECT RowId, Payload, UpdatedAt FROM {Rows}
                WHERE TableName = $t {(beforeId is null ? "" : "AND RowId < $b")}
                ORDER BY RowId DESC LIMIT $limit
                """, table, limit, beforeId is null ? [] : [("$b", beforeId.Value)]);

        /// <summary>The row of a table that arrived last (null for an empty table): the point to ask "what changed since" from.</summary>
        public EncryptedRow? LastArrival(string table)
            => Read($"SELECT RowId, '', UpdatedAt FROM {Rows} WHERE TableName = $t ORDER BY UpdatedAt DESC, RowId DESC LIMIT $limit", table, 1, []).FirstOrDefault();

        /// <summary>How many rows a table has, from row id <paramref name="fromId"/> up (null: all). A browser that holds more has rows the shop deleted.</summary>
        public long Count(string table, long? fromId)
        {
            if (_connection is null) return 0;
            using var cmd = Command($"SELECT COUNT(*) FROM {Rows} WHERE TableName = $t {(fromId is null ? "" : "AND RowId >= $from")}", table);
            if (fromId is not null) cmd.Parameters.AddWithValue("$from", fromId);
            return (long)cmd.ExecuteScalar()!;
        }

        /// <summary>Ids of every row of one table. A phone uses it to drop rows the shop has since deleted.</summary>
        public IReadOnlyList<long> Ids(string table)
        {
            var ids = new List<long>();
            if (_connection is null) return ids;
            using var cmd = Command($"SELECT RowId FROM {Rows} WHERE TableName = $t ORDER BY RowId", table);
            using var reader = cmd.ExecuteReader();
            while (reader.Read()) ids.Add(reader.GetInt64(0));
            return ids;
        }

        private List<EncryptedRow> Read(string sql, string table, int limit, (string Name, object Value)[] parameters)
        {
            var rows = new List<EncryptedRow>();
            if (_connection is null) return rows;
            using var cmd = Command(sql, table);
            cmd.Parameters.AddWithValue("$limit", limit);
            foreach (var (name, value) in parameters) cmd.Parameters.AddWithValue(name, value);
            using var reader = cmd.ExecuteReader();
            while (reader.Read()) rows.Add(new EncryptedRow(reader.GetInt64(0), reader.GetString(1), reader.GetString(2)));
            return rows;
        }

        private SqliteCommand Command(string sql, string table)
        {
            var cmd = _connection!.CreateCommand();
            cmd.Transaction = _snapshot;
            cmd.CommandText = sql;
            cmd.Parameters.AddWithValue("$t", table);
            return cmd;
        }

        public void Dispose()
        {
            _snapshot?.Dispose();
            _connection?.Dispose();
        }
    }

    private SqliteConnection OpenReadOnly(Guid siteId)
    {
        var connection = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = PathFor(siteId), Mode = SqliteOpenMode.ReadOnly }.ToString());
        connection.Open();
        return connection;
    }

    private static bool HasEncryptedTable(SqliteConnection connection)
    {
        using var cmd = connection.CreateCommand();
        cmd.CommandText = $"SELECT 1 FROM sqlite_master WHERE type = 'table' AND name = '{MirrorApplier.EncryptedTable}'";
        return cmd.ExecuteScalar() is not null;
    }

    private static string ReadLatestMigration()
    {
        using var context = new ErpDbContext(new DbContextOptionsBuilder<ErpDbContext>().UseSqlite("Data Source=:memory:").Options);
        return context.Database.GetMigrations().LastOrDefault() ?? "";
    }

    /// <summary>The synced table list, taken from the model without opening any database.</summary>
    public static SyncSchema BuildSchema()
    {
        using var context = new ErpDbContext(new DbContextOptionsBuilder<ErpDbContext>().UseSqlite("Data Source=:memory:").Options);
        return SyncSchema.FromModel(context.Model);
    }
}
