using Microsoft.Data.Sqlite;
using WolvenKit.Application;
using SQLitePCL;

namespace WolvenKit.Relationships;

public sealed record RelationshipOrigin(string Archive, string Source, ulong Hash);
public sealed record RelationshipRow(ulong Hash, IReadOnlyList<ulong> Targets, bool Incomplete = false);
public sealed record RelationshipPage(IReadOnlyList<RelationshipOrigin> Rows, bool HasMore);
public sealed record RelationshipOutgoing(IReadOnlyList<ulong> Hashes, bool HasMore);
public sealed record RelationshipArchiveCoverage(bool Exact, bool Complete);

/// <summary>Reads prepared databases. External files must pass the snapshot import before opening.</summary>
public sealed class RelationshipDatabase : IDisposable
{
    internal const int Format = 1;
    internal const int ApplicationId = 0x574B4135; // WKA5
    internal const int MaxTargets = int.MaxValue - 1;
    internal const int MaxOrigins = int.MaxValue - 1;

    private readonly SqliteConnection connection;

    private RelationshipDatabase(SqliteConnection connection) => this.connection = connection;

    public static RelationshipDatabase Create(string path)
    {
        using (File.Open(path, FileMode.CreateNew)) { }
        var database = Connect(path, writable: true);
        try
        {
            database.Execute("""
                CREATE TABLE Archives(Id INTEGER PRIMARY KEY, Name TEXT NOT NULL, Source TEXT NOT NULL);
                CREATE UNIQUE INDEX IX_Archives_Name_Source ON Archives(Name,Source);
                CREATE TABLE Files(Id INTEGER PRIMARY KEY, ArchiveId INTEGER NOT NULL REFERENCES Archives(Id) ON DELETE CASCADE, Hash INTEGER NOT NULL);
                CREATE UNIQUE INDEX IX_Files_ArchiveId_Hash ON Files(ArchiveId,Hash);
                CREATE TABLE RedFileUse(RedFileId INTEGER NOT NULL REFERENCES Files(Id) ON DELETE CASCADE, Hash INTEGER NOT NULL, PRIMARY KEY(RedFileId,Hash));
                """);
            database.PrepareSchema();
            return database;
        }
        catch { database.Dispose(); throw; }
    }

    internal void PrepareSchema() => Execute($"""
        CREATE INDEX IX_RedFileUse_Hash_RedFileId ON RedFileUse(Hash,RedFileId);
        CREATE TABLE RelationshipCoverage(ArchiveId INTEGER PRIMARY KEY REFERENCES Archives(Id) ON DELETE CASCADE,
            Version TEXT NOT NULL, Complete INTEGER NOT NULL CHECK(Complete IN (0,1)));
        CREATE TABLE RelationshipIncomplete(RedFileId INTEGER PRIMARY KEY REFERENCES Files(Id) ON DELETE CASCADE);
        PRAGMA application_id={ApplicationId};
        PRAGMA user_version={Format};
        """);

    public static RelationshipDatabase Open(string path)
    {
        var database = Connect(path, writable: false);
        try
        {
            if (database.Scalar("PRAGMA application_id") != ApplicationId || database.Scalar("PRAGMA user_version") != Format)
                throw new InvalidDataException("The prepared relationship database has an incompatible format.");
            return database;
        }
        catch { database.Dispose(); throw; }
    }

    internal static RelationshipDatabase Connect(string path, bool writable)
    {
        var absolute = Path.GetFullPath(path);
        var connection = new SqliteConnection(new SqliteConnectionStringBuilder
        {
            DataSource = writable ? absolute : new Uri(absolute).AbsoluteUri + "?immutable=1",
            Mode = writable ? SqliteOpenMode.ReadWrite : SqliteOpenMode.ReadOnly,
            Pooling = false,
            DefaultTimeout = 1
        }.ToString());
        try
        {
            connection.Open();
            var database = new RelationshipDatabase(connection);
            database.Execute("PRAGMA trusted_schema=OFF; PRAGMA foreign_keys=ON; PRAGMA cache_size=-8192; PRAGMA temp_store=FILE;");
            database.Execute(writable ? "PRAGMA journal_mode=DELETE; PRAGMA synchronous=FULL; PRAGMA max_page_count=262144;" : "PRAGMA query_only=ON;");
            return database;
        }
        catch { connection.Dispose(); throw; }
    }

    public void AddArchive(string name, string source, string version, bool complete, IEnumerable<RelationshipRow> rows,
        CancellationToken token = default)
    {
        using var write = BeginArchive(name, source);
        foreach (var row in rows) write.Add(row, token);
        write.Complete(version, complete, token);
    }

    internal ArchiveWriter BeginArchive(string name, string source) => new(this, name, source);

    internal sealed class ArchiveWriter : IDisposable
    {
        private readonly RelationshipDatabase database;
        private readonly SqliteTransaction transaction;
        private readonly long archiveId;
        private readonly SqliteCommand files;
        private readonly SqliteCommand edges;
        private readonly SqliteCommand incomplete;

        internal ArchiveWriter(RelationshipDatabase database, string name, string source)
        {
            this.database = database;
            transaction = database.connection.BeginTransaction();
            try
            {
                using var remove = database.Command("DELETE FROM Archives WHERE Name=$name AND Source=$source;",
                    ("$name", name), ("$source", source));
                remove.ExecuteNonQuery();
                using var archive = database.Command("INSERT INTO Archives(Name,Source) VALUES ($name,$source) RETURNING Id;",
                    ("$name", name), ("$source", source));
                archiveId = (long)archive.ExecuteScalar()!;
                files = database.Command("INSERT INTO Files(ArchiveId,Hash) VALUES ($archive,$hash) RETURNING Id;",
                    ("$archive", archiveId), ("$hash", 0L));
                edges = database.Command("INSERT OR IGNORE INTO RedFileUse(RedFileId,Hash) VALUES ($id,$target);",
                    ("$id", 0L), ("$target", 0L));
                incomplete = database.Command("INSERT INTO RelationshipIncomplete VALUES ($id);", ("$id", 0L));
                files.Prepare();
                edges.Prepare();
            }
            catch { transaction.Dispose(); throw; }
        }

        internal void Add(RelationshipRow row, CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            files.Parameters["$hash"].Value = unchecked((long)row.Hash);
            var id = (long)files.ExecuteScalar()!;
            edges.Parameters["$id"].Value = id;
            if (row.Incomplete)
            {
                incomplete.Parameters["$id"].Value = id;
                incomplete.ExecuteNonQuery();
            }
            foreach (var target in row.Targets)
            {
                token.ThrowIfCancellationRequested();
                edges.Parameters["$target"].Value = unchecked((long)target);
                edges.ExecuteNonQuery();
            }
        }

        internal void Complete(string version, bool complete, CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            using var command = database.Command("INSERT INTO RelationshipCoverage VALUES ($archive,$version,$complete);",
                ("$archive", archiveId), ("$version", version), ("$complete", complete ? 1 : 0));
            command.ExecuteNonQuery();
            transaction.Commit();
        }

        public void Dispose()
        {
            files.Dispose();
            edges.Dispose();
            incomplete.Dispose();
            transaction.Dispose();
        }
    }

    public RelationshipArchiveCoverage Coverage(string name, string source, string version)
    {
        using var command = Command("""
            SELECT c.Complete FROM RelationshipCoverage c JOIN Archives a ON a.Id=c.ArchiveId
            WHERE a.Name=$name AND a.Source=$source AND c.Version=$version;
            """, ("$name", name), ("$source", source), ("$version", version));
        return command.ExecuteScalar() is long result ? new(true, result == 1) : new(false, false);
    }

    internal bool IsCompleteFile(string name, string source, ulong hash)
    {
        using var command = Command("""
            SELECT 1 FROM Archives a JOIN Files f ON a.Id=f.ArchiveId
            WHERE a.Name=$name AND a.Source=$source AND f.Hash=$hash
            AND NOT EXISTS(SELECT 1 FROM RelationshipIncomplete i WHERE i.RedFileId=f.Id);
            """, ("$name", name), ("$source", source), ("$hash", unchecked((long)hash)));
        return command.ExecuteScalar() is long;
    }

    public RelationshipOutgoing Outgoing(string name, string source, ulong hash, CancellationToken token) => Run(token, () =>
    {
        using var command = Command("""
            SELECT u.Hash FROM Archives a JOIN Files f ON f.ArchiveId=a.Id JOIN RedFileUse u ON u.RedFileId=f.Id
            WHERE a.Name=$name AND a.Source=$source AND f.Hash=$hash ORDER BY u.Hash<0,u.Hash LIMIT $limit;
            """, ("$name", name), ("$source", source), ("$hash", unchecked((long)hash)), ("$limit", MaxTargets + 1));
        using var reader = command.ExecuteReader();
        var rows = new List<ulong>();
        while (reader.Read())
        {
            token.ThrowIfCancellationRequested();
            if (rows.Count == MaxTargets) return new RelationshipOutgoing(rows, true);
            rows.Add(unchecked((ulong)reader.GetInt64(0)));
        }
        return new RelationshipOutgoing(rows, false);
    });

    public RelationshipPage Incoming(ulong target, int offset, int limit, CancellationToken token) => Run(token, () =>
    {
        if (offset < 0 || offset > MaxOrigins || limit < 1 || limit > MaxOrigins)
            throw new ArgumentOutOfRangeException(nameof(offset));
        using var command = Command("""
            SELECT a.Name,a.Source,f.Hash FROM RedFileUse u INDEXED BY IX_RedFileUse_Hash_RedFileId
            JOIN Files f ON f.Id=u.RedFileId JOIN Archives a ON a.Id=f.ArchiveId
            WHERE u.Hash=$hash ORDER BY u.RedFileId LIMIT $limit OFFSET $offset;
            """, ("$hash", unchecked((long)target)), ("$limit", limit + 1), ("$offset", offset));
        using var reader = command.ExecuteReader();
        var rows = new List<RelationshipOrigin>();
        while (reader.Read())
        {
            token.ThrowIfCancellationRequested();
            if (rows.Count == limit) return new RelationshipPage(rows, true);
            rows.Add(new(reader.GetString(0), reader.GetString(1), unchecked((ulong)reader.GetInt64(2))));
        }
        return new RelationshipPage(rows, false);
    });

    internal PublishedRelationshipResult PublishedIncoming(ulong target, CancellationToken token) => Run(token, () =>
    {
        // Upstream projects owner hashes before matching them against loaded archives.
        using var command = Command("""
            SELECT DISTINCT f.Hash FROM RedFileUse u INDEXED BY IX_RedFileUse_Hash_RedFileId
            JOIN Files f ON f.Id=u.RedFileId WHERE u.Hash=$hash ORDER BY f.Hash LIMIT $limit;
            """, ("$hash", unchecked((long)target)), ("$limit", MaxOrigins + 1));
        using var reader = command.ExecuteReader();
        var hashes = new List<ulong>();
        while (reader.Read())
        {
            token.ThrowIfCancellationRequested();
            if (hashes.Count == MaxOrigins) return new PublishedRelationshipResult(hashes, true);
            hashes.Add(unchecked((ulong)reader.GetInt64(0)));
        }
        return new PublishedRelationshipResult(hashes, false);
    });

    internal T Run<T>(CancellationToken token, Func<T> operation)
    {
        token.ThrowIfCancellationRequested();
        raw.sqlite3_progress_handler(connection.Handle!, 1000, _ => token.IsCancellationRequested ? 1 : 0, null);
        try
        {
            var result = operation();
            token.ThrowIfCancellationRequested();
            return result;
        }
        catch (SqliteException) when (token.IsCancellationRequested) { throw new OperationCanceledException(token); }
        finally { raw.sqlite3_progress_handler(connection.Handle!, 0, null, null); }
    }

    internal void Execute(string sql)
    {
        using var command = Command(sql);
        command.ExecuteNonQuery();
    }

    internal long Scalar(string sql)
    {
        using var command = Command(sql);
        return (long)command.ExecuteScalar()!;
    }

    internal void Validate()
    {
        using var integrity = Command("PRAGMA quick_check(1);");
        if (integrity.ExecuteScalar() is not "ok") throw new InvalidDataException("Relationship database integrity check failed.");
        using var foreign = Command("PRAGMA foreign_key_check;");
        using var reader = foreign.ExecuteReader();
        if (reader.Read()) throw new InvalidDataException("Relationship database contains a broken owner reference.");
    }

    private SqliteCommand Command(string sql, params (string Name, object Value)[] parameters)
    {
        var command = connection.CreateCommand();
        command.CommandText = sql;
        foreach (var (name, value) in parameters) command.Parameters.AddWithValue(name, value);
        return command;
    }

    public void Dispose() => connection.Dispose();
}
