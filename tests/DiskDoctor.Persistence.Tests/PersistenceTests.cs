using System.Text.Json;

using DiskDoctor.Domain.Cleanup;
using DiskDoctor.Domain.Snapshots;

namespace DiskDoctor.Persistence.Tests;

public sealed class PersistenceTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "dd-tests-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        if (Directory.Exists(_dir))
        {
            Directory.Delete(_dir, recursive: true);
        }
    }

    private static SnapshotData Sample(string root, DateTime at, long size) => new(
        new SnapshotHeader(0, root, at.AddMinutes(-2), at, 3, size, size / 2, 1, 0, "0.1.0", "1.0.0"),
        [new FolderSize(root, 0, size, size / 2, 3), new FolderSize(root + @"\a 'quoted'; DROP TABLE snapshot;--", 1, size, size / 2, 3)],
        [new LargeFileRecord(root + @"\big.iso", 900, at, 2)],
        [new DriveSample(at, @"C:\", 1000, 100)]);

    [Fact]
    [Trait("Story", "US-4.1")]
    public void Saves_and_loads_snapshots_round_trip()
    {
        var store = new SqliteSnapshotStore(Path.Combine(_dir, "db.sqlite"));
        var at = new DateTime(2026, 12, 1, 10, 0, 0, DateTimeKind.Utc);

        var id = store.Save(Sample(@"C:\", at, 500));

        var header = Assert.Single(store.ListSnapshots(@"c:\"));
        Assert.Equal(id, header.Id);
        Assert.Equal(at, header.FinishedUtc);
        Assert.Equal(500, header.ApparentBytes);
        var folders = store.LoadFolders(id);
        Assert.Contains(folders, f => f.Path.Contains("DROP TABLE", StringComparison.Ordinal)); // stored as data, not executed
        var large = Assert.Single(store.LoadLargeFiles(id));
        Assert.Equal(2u, large.LinkCount);
        Assert.Single(store.LoadDriveSamples(@"C:\"));
        Assert.Equal(1, store.SchemaVersion);
    }

    [Fact]
    [Trait("Story", "US-4.3")]
    public void Drive_samples_are_ordered_and_filterable()
    {
        var store = new SqliteSnapshotStore(Path.Combine(_dir, "db.sqlite"));
        var t = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        store.SaveDriveSamples([new DriveSample(t.AddDays(2), @"C:\", 10, 3), new DriveSample(t, @"C:\", 10, 5), new DriveSample(t, @"D:\", 10, 9)]);

        var c = store.LoadDriveSamples(@"C:\");

        Assert.Equal([5L, 3L], c.Select(s => s.FreeBytes));
        Assert.Equal(3, store.LoadDriveSamples().Count);
    }

    [Fact]
    public void Reopening_an_existing_database_keeps_data_and_schema()
    {
        var path = Path.Combine(_dir, "db.sqlite");
        new SqliteSnapshotStore(path).Save(Sample(@"D:\", DateTime.UtcNow, 10));

        var reopened = new SqliteSnapshotStore(path);

        Assert.Single(reopened.ListSnapshots());
        Assert.Equal(1, reopened.SchemaVersion);
    }

    [Fact]
    [Trait("Story", "US-6.6")]
    public void Action_log_appends_one_json_line_per_action_without_file_contents()
    {
        var log = new JsonlActionLog(_dir, "0.1.0");
        var at = new DateTime(2026, 12, 10, 8, 0, 0, DateTimeKind.Utc);

        log.Append(new ActionLogEntry(at, Guid.NewGuid(), "os.temp", @"C:\Temp\a.msi", "recycle", 100, 100, ActionResult.Recycled));
        log.Append(new ActionLogEntry(at, Guid.NewGuid(), "x", @"C:\Windows", "recycle", 0, 0, ActionResult.Denied, Detail: "Deny-list"));

        var lines = File.ReadAllLines(log.CurrentFile(at));
        Assert.Equal(2, lines.Length);
        using var doc = JsonDocument.Parse(lines[1]);
        Assert.Equal("denied", doc.RootElement.GetProperty("result").GetString());
        Assert.Equal(@"C:\Windows", doc.RootElement.GetProperty("path").GetString());
        Assert.Equal("0.1.0", doc.RootElement.GetProperty("appVersion").GetString());
        Assert.True(doc.RootElement.TryGetProperty("ts", out _));
        Assert.EndsWith("actions-202612.jsonl", log.CurrentFile(at), StringComparison.Ordinal);
    }

    [Fact]
    public void App_paths_honor_override_variable()
    {
        var previous = Environment.GetEnvironmentVariable(AppPaths.OverrideVariable);
        try
        {
            Environment.SetEnvironmentVariable(AppPaths.OverrideVariable, _dir);
            var paths = AppPaths.Resolve();
            Assert.Equal(Path.GetFullPath(_dir), paths.Root);
            Assert.EndsWith("diskdoctor.db", paths.Database, StringComparison.Ordinal);
        }
        finally
        {
            Environment.SetEnvironmentVariable(AppPaths.OverrideVariable, previous);
        }
    }
}
