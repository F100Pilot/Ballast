using System.IO;

using DiskDoctor.Domain.FileSystem;
using DiskDoctor.Domain.Rules;
using DiskDoctor.Infrastructure.Windows;
using DiskDoctor.Persistence;

namespace DiskDoctor.App.Services;

public static class RealBackend
{
    public static Backend Create()
    {
        var paths = AppPaths.Resolve();
        Directory.CreateDirectory(paths.Root);
        var reader = new Win32DirectoryReader();
        var drives = new DriveService();
        var (rules, warnings) = LoadRules(paths.LocalRules);
        return new Backend(
            reader,
            new Win32FileIdentityProvider(),
            new ProcessCommandRunner(),
            new Win32LockDetector(reader),
            new ShellRecycler(reader),
            drives,
            drives,
            new Win32PathCanonicalizer(),
            new SqliteSnapshotStore(paths.Database),
            new JsonlActionLog(paths.LogsDirectory, DiskDoctorService.AppVersion),
            new WindowsEnvironment(),
            TimeProvider.System,
            new WindowsScanScheduler(),
            rules,
            warnings,
            paths.Root,
            paths.LogsDirectory,
            paths.ReportsDirectory,
            IsDemo: false,
            SystemProbe: Environment.ProcessPath is { } exe ? new ElevatedSystemProbe(exe) : null,
            Archives: new ArchiveLister(),
            Hasher: new FileHasher());
    }

    /// <summary>Embedded rules plus an optional local override file; an invalid local file is ignored entirely.</summary>
    private static (RuleSet Rules, IReadOnlyList<string> Warnings) LoadRules(string localPath)
    {
        var embedded = RuleLoader.LoadEmbedded();
        if (!File.Exists(localPath))
        {
            return (embedded, []);
        }

        var local = RuleLoader.Parse(File.ReadAllText(localPath), isLocal: true);
        return local.IsValid
            ? (embedded.MergeWith(local.RuleSet!), [])
            : (embedded, ["rules.local.json foi ignorado: " + string.Join(" ", local.Errors)]);
    }

    private sealed class WindowsScanScheduler : IScanScheduler
    {
        private readonly WeeklyScanScheduler _scheduler = new();

        public bool IsEnabled => _scheduler.Exists();

        public string? Enable(string root, DayOfWeek day, TimeOnly time)
        {
            var exe = Environment.ProcessPath ?? throw new InvalidOperationException("Unknown executable path.");
            var result = _scheduler.Create(exe, root, day, time);
            return result.Succeeded ? null : (result.StandardError + result.StandardOutput).Trim();
        }

        public string? Disable()
        {
            var result = _scheduler.Delete();
            return result.Succeeded ? null : (result.StandardError + result.StandardOutput).Trim();
        }
    }
}
