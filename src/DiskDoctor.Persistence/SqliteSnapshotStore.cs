using System.Globalization;

using DiskDoctor.Domain.Snapshots;

using Microsoft.Data.Sqlite;

namespace DiskDoctor.Persistence;

/// <summary>SQLite snapshot store (ADR-0006). All queries are parameterized.</summary>
public sealed class SqliteSnapshotStore : ISnapshotStore
{
    private static readonly string[] Migrations =
    [
        """
        CREATE TABLE snapshot (
            id INTEGER PRIMARY KEY AUTOINCREMENT,
            root TEXT NOT NULL,
            started_utc TEXT NOT NULL,
            finished_utc TEXT NOT NULL,
            status TEXT NOT NULL,
            file_count INTEGER NOT NULL,
            apparent_bytes INTEGER NOT NULL,
            reclaimable_bytes INTEGER NOT NULL,
            cloud_only_skipped INTEGER NOT NULL,
            access_denied_count INTEGER NOT NULL,
            app_version TEXT NOT NULL,
            rules_version TEXT NOT NULL
        );
        CREATE TABLE folder_size (
            snapshot_id INTEGER NOT NULL REFERENCES snapshot(id) ON DELETE CASCADE,
            path TEXT NOT NULL COLLATE NOCASE,
            depth INTEGER NOT NULL,
            apparent_bytes INTEGER NOT NULL,
            reclaimable_bytes INTEGER NOT NULL,
            file_count INTEGER NOT NULL,
            PRIMARY KEY (snapshot_id, path)
        );
        CREATE TABLE large_file (
            snapshot_id INTEGER NOT NULL REFERENCES snapshot(id) ON DELETE CASCADE,
            path TEXT NOT NULL,
            size_bytes INTEGER NOT NULL,
            modified_utc TEXT NOT NULL,
            link_count INTEGER NOT NULL
        );
        CREATE TABLE drive_sample (
            id INTEGER PRIMARY KEY AUTOINCREMENT,
            snapshot_id INTEGER NULL REFERENCES snapshot(id) ON DELETE SET NULL,
            captured_utc TEXT NOT NULL,
            drive TEXT NOT NULL,
            total_bytes INTEGER NOT NULL,
            free_bytes INTEGER NOT NULL
        );
        CREATE INDEX ix_snapshot_root ON snapshot(root, finished_utc);
        CREATE INDEX ix_drive_sample ON drive_sample(drive, captured_utc);
        """,
    ];

    private readonly string _connectionString;

    public SqliteSnapshotStore(string databasePath)
    {
        ArgumentException.ThrowIfNullOrEmpty(databasePath);
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(databasePath))!);
        _connectionString = new SqliteConnectionStringBuilder
        {
            DataSource = databasePath,
            Mode = SqliteOpenMode.ReadWriteCreate,
            Pooling = false,
        }.ToString();
        Migrate();
    }

    public int SchemaVersion
    {
        get
        {
            using var c = Open();
            return Convert.ToInt32(Scalar(c, "PRAGMA user_version;"), CultureInfo.InvariantCulture);
        }
    }

    public long Save(SnapshotData snapshot)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        using var c = Open();
        using var tx = c.BeginTransaction();
        var h = snapshot.Header;
        long id;
        using (var cmd = Command(c, tx, """
            INSERT INTO snapshot (root, started_utc, finished_utc, status, file_count, apparent_bytes, reclaimable_bytes,
                                  cloud_only_skipped, access_denied_count, app_version, rules_version)
            VALUES ($root, $started, $finished, 'completed', $files, $apparent, $reclaimable, $cloud, $denied, $app, $rules);
            SELECT last_insert_rowid();
            """))
        {
            cmd.Parameters.AddWithValue("$root", h.Root);
            cmd.Parameters.AddWithValue("$started", Iso(h.StartedUtc));
            cmd.Parameters.AddWithValue("$finished", Iso(h.FinishedUtc));
            cmd.Parameters.AddWithValue("$files", h.FileCount);
            cmd.Parameters.AddWithValue("$apparent", h.ApparentBytes);
            cmd.Parameters.AddWithValue("$reclaimable", h.ReclaimableBytes);
            cmd.Parameters.AddWithValue("$cloud", h.CloudOnlySkipped);
            cmd.Parameters.AddWithValue("$denied", h.AccessDeniedCount);
            cmd.Parameters.AddWithValue("$app", h.AppVersion);
            cmd.Parameters.AddWithValue("$rules", h.RulesVersion);
            id = (long)cmd.ExecuteScalar()!;
        }

        using (var cmd = Command(c, tx, "INSERT INTO folder_size VALUES ($id, $path, $depth, $apparent, $reclaimable, $files);"))
        {
            var pId = cmd.Parameters.Add("$id", SqliteType.Integer);
            var pPath = cmd.Parameters.Add("$path", SqliteType.Text);
            var pDepth = cmd.Parameters.Add("$depth", SqliteType.Integer);
            var pApparent = cmd.Parameters.Add("$apparent", SqliteType.Integer);
            var pReclaimable = cmd.Parameters.Add("$reclaimable", SqliteType.Integer);
            var pFiles = cmd.Parameters.Add("$files", SqliteType.Integer);
            cmd.Prepare();
            foreach (var f in snapshot.Folders)
            {
                pId.Value = id;
                pPath.Value = f.Path;
                pDepth.Value = f.Depth;
                pApparent.Value = f.ApparentBytes;
                pReclaimable.Value = f.ReclaimableBytes;
                pFiles.Value = f.FileCount;
                cmd.ExecuteNonQuery();
            }
        }

        using (var cmd = Command(c, tx, "INSERT INTO large_file VALUES ($id, $path, $size, $modified, $links);"))
        {
            foreach (var f in snapshot.LargeFiles)
            {
                cmd.Parameters.Clear();
                cmd.Parameters.AddWithValue("$id", id);
                cmd.Parameters.AddWithValue("$path", f.Path);
                cmd.Parameters.AddWithValue("$size", f.SizeBytes);
                cmd.Parameters.AddWithValue("$modified", Iso(f.ModifiedUtc));
                cmd.Parameters.AddWithValue("$links", (long)f.LinkCount);
                cmd.ExecuteNonQuery();
            }
        }

        InsertDriveSamples(c, tx, snapshot.Drives, id);
        tx.Commit();
        return id;
    }

    public IReadOnlyList<SnapshotHeader> ListSnapshots(string? root = null)
    {
        using var c = Open();
        using var cmd = Command(c, null, """
            SELECT id, root, started_utc, finished_utc, file_count, apparent_bytes, reclaimable_bytes,
                   cloud_only_skipped, access_denied_count, app_version, rules_version
            FROM snapshot WHERE $root IS NULL OR root = $root COLLATE NOCASE ORDER BY finished_utc;
            """);
        cmd.Parameters.AddWithValue("$root", (object?)root ?? DBNull.Value);
        using var r = cmd.ExecuteReader();
        var list = new List<SnapshotHeader>();
        while (r.Read())
        {
            list.Add(new SnapshotHeader(
                r.GetInt64(0), r.GetString(1), ParseIso(r.GetString(2)), ParseIso(r.GetString(3)), r.GetInt64(4), r.GetInt64(5),
                r.GetInt64(6), r.GetInt64(7), r.GetInt64(8), r.GetString(9), r.GetString(10)));
        }

        return list;
    }

    public IReadOnlyList<FolderSize> LoadFolders(long snapshotId)
    {
        using var c = Open();
        using var cmd = Command(c, null, "SELECT path, depth, apparent_bytes, reclaimable_bytes, file_count FROM folder_size WHERE snapshot_id = $id;");
        cmd.Parameters.AddWithValue("$id", snapshotId);
        using var r = cmd.ExecuteReader();
        var list = new List<FolderSize>();
        while (r.Read())
        {
            list.Add(new FolderSize(r.GetString(0), r.GetInt32(1), r.GetInt64(2), r.GetInt64(3), r.GetInt64(4)));
        }

        return list;
    }

    public IReadOnlyList<LargeFileRecord> LoadLargeFiles(long snapshotId)
    {
        using var c = Open();
        using var cmd = Command(c, null, "SELECT path, size_bytes, modified_utc, link_count FROM large_file WHERE snapshot_id = $id ORDER BY size_bytes DESC;");
        cmd.Parameters.AddWithValue("$id", snapshotId);
        using var r = cmd.ExecuteReader();
        var list = new List<LargeFileRecord>();
        while (r.Read())
        {
            list.Add(new LargeFileRecord(r.GetString(0), r.GetInt64(1), ParseIso(r.GetString(2)), (uint)r.GetInt64(3)));
        }

        return list;
    }

    public void SaveDriveSamples(IReadOnlyList<DriveSample> samples, long? snapshotId = null)
    {
        ArgumentNullException.ThrowIfNull(samples);
        using var c = Open();
        using var tx = c.BeginTransaction();
        InsertDriveSamples(c, tx, samples, snapshotId);
        tx.Commit();
    }

    public IReadOnlyList<DriveSample> LoadDriveSamples(string? drive = null)
    {
        using var c = Open();
        using var cmd = Command(c, null, """
            SELECT captured_utc, drive, total_bytes, free_bytes FROM drive_sample
            WHERE $drive IS NULL OR drive = $drive COLLATE NOCASE ORDER BY captured_utc;
            """);
        cmd.Parameters.AddWithValue("$drive", (object?)drive ?? DBNull.Value);
        using var r = cmd.ExecuteReader();
        var list = new List<DriveSample>();
        while (r.Read())
        {
            list.Add(new DriveSample(ParseIso(r.GetString(0)), r.GetString(1), r.GetInt64(2), r.GetInt64(3)));
        }

        return list;
    }

    private static void InsertDriveSamples(SqliteConnection c, SqliteTransaction tx, IReadOnlyList<DriveSample> samples, long? snapshotId)
    {
        using var cmd = Command(c, tx, "INSERT INTO drive_sample (snapshot_id, captured_utc, drive, total_bytes, free_bytes) VALUES ($sid, $at, $drive, $total, $free);");
        foreach (var s in samples)
        {
            cmd.Parameters.Clear();
            cmd.Parameters.AddWithValue("$sid", (object?)snapshotId ?? DBNull.Value);
            cmd.Parameters.AddWithValue("$at", Iso(s.CapturedUtc));
            cmd.Parameters.AddWithValue("$drive", s.Drive);
            cmd.Parameters.AddWithValue("$total", s.TotalBytes);
            cmd.Parameters.AddWithValue("$free", s.FreeBytes);
            cmd.ExecuteNonQuery();
        }
    }

    private void Migrate()
    {
        using var c = Open();
        Execute(c, "PRAGMA journal_mode = WAL;");
        var version = Convert.ToInt32(Scalar(c, "PRAGMA user_version;"), CultureInfo.InvariantCulture);
        if (version > Migrations.Length)
        {
            throw new InvalidOperationException($"Database schema v{version} is newer than this app supports (v{Migrations.Length}).");
        }

        for (var i = version; i < Migrations.Length; i++)
        {
            using var tx = c.BeginTransaction();
            using (var cmd = Command(c, tx, Migrations[i]))
            {
                cmd.ExecuteNonQuery();
            }

            // PRAGMA does not accept parameters; the value is an internal integer.
            using (var cmd = Command(c, tx, "PRAGMA user_version = " + (i + 1).ToString(CultureInfo.InvariantCulture) + ";"))
            {
                cmd.ExecuteNonQuery();
            }

            tx.Commit();
        }
    }

    private SqliteConnection Open()
    {
        var c = new SqliteConnection(_connectionString);
        c.Open();
        Execute(c, "PRAGMA foreign_keys = ON; PRAGMA busy_timeout = 5000;");
        return c;
    }

#pragma warning disable CA2100 // SQL text is constant; values are always parameters.
    private static SqliteCommand Command(SqliteConnection c, SqliteTransaction? tx, string sql)
    {
        var cmd = c.CreateCommand();
        cmd.CommandText = sql;
        cmd.Transaction = tx;
        return cmd;
    }
#pragma warning restore CA2100

    private static void Execute(SqliteConnection c, string sql)
    {
        using var cmd = Command(c, null, sql);
        cmd.ExecuteNonQuery();
    }

    private static object? Scalar(SqliteConnection c, string sql)
    {
        using var cmd = Command(c, null, sql);
        return cmd.ExecuteScalar();
    }

    private static string Iso(DateTime utc) => DateTime.SpecifyKind(utc, DateTimeKind.Utc).ToString("O", CultureInfo.InvariantCulture);

    private static DateTime ParseIso(string s) => DateTime.Parse(s, CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal);
}
