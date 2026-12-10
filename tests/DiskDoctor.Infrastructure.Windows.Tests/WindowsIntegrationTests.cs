using System.Diagnostics;

using DiskDoctor.Domain.Cleanup;
using DiskDoctor.Domain.Rules;
using DiskDoctor.Domain.Safety;
using DiskDoctor.Domain.Scanning;

namespace DiskDoctor.Infrastructure.Windows.Tests;

/// <summary>Integration tests against the real NTFS filesystem in a temporary directory (Windows CI only).</summary>
public sealed class WindowsIntegrationTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "dd-int-" + Guid.NewGuid().ToString("N")[..8]);
    private readonly List<Process> _children = [];

    public WindowsIntegrationTests() => Directory.CreateDirectory(_root);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public void Dispose()
    {
        foreach (var p in _children)
        {
            try
            {
                p.Kill(entireProcessTree: true);
                p.WaitForExit(10_000); // Kill is asynchronous: wait until the handles are released
            }
            catch (InvalidOperationException)
            {
            }

            p.Dispose();
        }

        // Never use Directory.EnumerateDirectories(AllDirectories) here: it follows junctions (a loop, or
        // C:\Windows via the "innocent" link). The app's own permanent delete never follows reparse points.
        var recycler = new ShellRecycler(new Win32DirectoryReader());
        var outcome = recycler.DeletePermanently(_root);
        for (var attempt = 0; attempt < 10 && !outcome.Succeeded; attempt++)
        {
            Thread.Sleep(200);
            outcome = recycler.DeletePermanently(_root);
        }

        Assert.True(outcome.Succeeded, outcome.Message);
    }

    private static void Cmd(string arguments)
    {
        using var p = Process.Start(new ProcessStartInfo("cmd.exe", "/c " + arguments) { UseShellExecute = false, CreateNoWindow = true })!;
        p.WaitForExit();
        Assert.Equal(0, p.ExitCode);
    }

    private string Write(string relative, int bytes)
    {
        var path = Path.Combine(_root, relative);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllBytes(path, new byte[bytes]);
        return path;
    }

    private static Scanner NewScanner(bool forceFallback = false) =>
        new(new Win32DirectoryReader(), new Win32FileIdentityProvider { ForceHandleFallback = forceFallback }, TimeProvider.System);

    [Fact]
    public void Reader_lists_entries_with_sizes()
    {
        Write(@"a\one.bin", 10);
        Write("two.bin", 20);

        var entries = new Win32DirectoryReader().Enumerate(_root).ToList();

        Assert.Contains(entries, e => e.Name == "two.bin" && e.Length == 20 && !e.IsDirectory);
        Assert.Contains(entries, e => e.Name == "a" && e.IsDirectory);
        Assert.Null(new Win32DirectoryReader().GetEntry(Path.Combine(_root, "missing")));
    }

    [Fact]
    [Trait("Critical", "US-2.2")]
    public async Task Real_junction_to_parent_terminates_without_double_counting()
    {
        Write(@"sub\data.bin", 1000);
        Cmd($"mklink /J \"{Path.Combine(_root, "sub", "loop")}\" \"{_root}\"");

        var result = await NewScanner().ScanAsync(_root, new ScanOptions(), null, Ct).WaitAsync(TimeSpan.FromSeconds(30), Ct);

        Assert.True(result.IsComplete);
        Assert.Equal(1000, result.Root.ApparentBytes);
        Assert.Equal(1, result.Root.LinksSkipped);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    [Trait("Critical", "US-2.4")]
    public async Task Real_hardlink_is_not_reclaimable_with_both_identity_strategies(bool forceFallback)
    {
        var original = Write(@"cache\pkg.whl", 4096);
        Directory.CreateDirectory(Path.Combine(_root, "venv"));
        Cmd($"mklink /H \"{Path.Combine(_root, "venv", "pkg.whl")}\" \"{original}\"");
        Write(@"cache\own.bin", 100);

        var identity = new Win32FileIdentityProvider { ForceHandleFallback = forceFallback }.TryGet(original);
        var result = await NewScanner(forceFallback).ScanAsync(Path.Combine(_root, "cache"), new ScanOptions(), null, Ct);

        Assert.Equal(2u, identity!.Value.LinkCount);
        Assert.Equal(100, result.Root.ReclaimableBytes);
        Assert.Equal(4196, result.Root.ApparentBytes);
    }

    [Fact]
    [Trait("Critical", "US-6.5")]
    public void Canonicalizer_resolves_junction_so_the_deny_list_sees_the_real_target()
    {
        var windows = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
        var link = Path.Combine(_root, "innocent");
        Cmd($"mklink /J \"{link}\" \"{windows}\"");

        var canonical = new Win32PathCanonicalizer().Canonicalize(link);
        var deny = DenyList.CreateDefault(new WindowsEnvironment(), Path.Combine(_root, "appdata"));

        Assert.Equal(Domain.Common.WinPath.Normalize(windows), canonical, StringComparer.OrdinalIgnoreCase);
        Assert.True(deny.Check(link, canonical).IsDenied);
    }

    [Fact]
    [Trait("Critical", "US-7.1")]
    public async Task Given_process_with_cache_open_When_cleaning_Then_pid_and_command_line_are_shown_and_nothing_is_deleted()
    {
        var cacheDir = Path.Combine(_root, "cache");
        var locked = Write(@"cache\index.db", 128);
        var script = $"$f=[IO.File]::Open('{locked}','Open','ReadWrite','None'); Start-Sleep -Seconds 120";
        var child = Process.Start(new ProcessStartInfo("powershell.exe") { ArgumentList = { "-NoProfile", "-NonInteractive", "-Command", script }, UseShellExecute = false, CreateNoWindow = true })!;
        _children.Add(child);
        await WaitUntilLockedAsync(locked);

        var reader = new Win32DirectoryReader();
        var detector = new Win32LockDetector(reader);
        var lockers = await detector.FindLockersAsync(new LockQuery([cacheDir], []), Ct);

        var locker = Assert.Single(lockers, l => l.ProcessId == child.Id);
        Assert.Equal(LockReason.OpenFile, locker.Reason);
        Assert.Contains(locked, locker.CommandLine, StringComparison.OrdinalIgnoreCase);

        // Full executor with real adapters: blocked, nothing deleted.
        var log = new RecordingLog();
        var env = new WindowsEnvironment();
        var deny = DenyList.CreateDefault(env, Path.Combine(_root, "appdata"));
        var identity = new Win32FileIdentityProvider();
        var commands = new ProcessCommandRunner();
        var planner = new CleanupPlanner(reader, identity, commands, deny, env, TimeProvider.System);
        var rule = new Rule
        {
            Id = "test.cache",
            Name = "t",
            Group = UsageGroup.Temp,
            Classification = Classification.Safe,
            Explanation = "e",
            Regeneration = "r",
            Paths = [cacheDir],
            Target = TargetKind.Directory,
            Method = CleanupMethod.Recycle,
        };
        var plan = await planner.PlanAsync(rule, Ct);
        var executor = new CleanupExecutor(deny, new Win32PathCanonicalizer(), reader, detector, new ShellRecycler(reader), commands, new DriveService(), log, TimeProvider.System);

        var result = await executor.ExecuteAsync(plan, plan.Items.Select(i => i.Path).ToList(), DeletionMode.RecycleBin, Ct);

        Assert.Equal(CategoryOutcome.Blocked, result.Outcome);
        Assert.Contains(result.Lockers, l => l.ProcessId == child.Id);
        Assert.True(File.Exists(locked));
        Assert.All(log.Entries, e => Assert.Equal(ActionResult.Blocked, e.Result));
        Assert.False(child.HasExited); // never terminated without confirmation
    }

    [Fact]
    [Trait("Story", "US-6.4")]
    public void Permanent_delete_removes_a_junction_without_touching_its_target()
    {
        var target = Write(@"keep\precious.txt", 5);
        var doomed = Path.Combine(_root, "doomed");
        Directory.CreateDirectory(doomed);
        Write(@"doomed\x.bin", 5);
        Cmd($"mklink /J \"{Path.Combine(doomed, "link")}\" \"{Path.GetDirectoryName(target)}\"");

        var outcome = new ShellRecycler(new Win32DirectoryReader()).DeletePermanently(doomed);

        Assert.True(outcome.Succeeded, outcome.Message);
        Assert.False(Directory.Exists(doomed));
        Assert.True(File.Exists(target));
    }

    [Fact]
    [Trait("Story", "US-6.4")]
    public void Recycle_moves_a_file_out_of_place()
    {
        var file = Write("trash.tmp", 10);

        var outcome = new ShellRecycler(new Win32DirectoryReader()).MoveToRecycleBin(file);

        Assert.True(outcome.Succeeded, outcome.Message);
        Assert.False(File.Exists(file));
    }

    [Fact]
    public async Task Command_runner_resolves_on_path_and_captures_output()
    {
        var runner = new ProcessCommandRunner();
        var cmd = runner.ResolveExecutable("cmd");

        var result = await runner.RunAsync(cmd!, ["/c", "echo", "hello"], TimeSpan.FromSeconds(30), Ct);

        Assert.EndsWith("cmd.exe", cmd, StringComparison.OrdinalIgnoreCase);
        Assert.True(result.Succeeded);
        Assert.Contains("hello", result.StandardOutput, StringComparison.Ordinal);
        Assert.Null(runner.ResolveExecutable(@"..\evil"));
        Assert.Null(runner.ResolveExecutable("definitely-not-a-real-tool-xyz"));
    }

    [Fact]
    public async Task Command_runner_times_out_and_kills_its_child()
    {
        var runner = new ProcessCommandRunner();

        var result = await runner.RunAsync(runner.ResolveExecutable("powershell")!, ["-NoProfile", "-Command", "Start-Sleep -Seconds 60"], TimeSpan.FromSeconds(2), Ct);

        Assert.True(result.TimedOut);
    }

    [Fact]
    [Trait("Story", "US-1.1")]
    public void Drive_service_reports_the_system_drive()
    {
        var drives = new DriveService().GetDrives();

        var system = Assert.Single(drives, d => d.Root.StartsWith(Path.GetPathRoot(Environment.SystemDirectory)!, StringComparison.OrdinalIgnoreCase));
        Assert.True(system.IsReady);
        Assert.True(system.TotalBytes > system.FreeBytes);
    }

    private static async Task WaitUntilLockedAsync(string path)
    {
        for (var i = 0; i < 100; i++)
        {
            try
            {
                using (File.Open(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
                {
                }
            }
            catch (IOException)
            {
                return;
            }

            await Task.Delay(100, Ct);
        }

        Assert.Fail("Child process never locked the file.");
    }

    private sealed class RecordingLog : IActionLog
    {
        public List<ActionLogEntry> Entries { get; } = [];

        public void Append(ActionLogEntry entry) => Entries.Add(entry);
    }
}

public sealed class DarkTitleBarTests
{
    [Theory]
    [InlineData(0x0B0D12u, 0x120D0Bu)]
    [InlineData(0xF2F4F8u, 0xF8F4F2u)]
    [InlineData(0xFF0000u, 0x0000FFu)]
    public void Converts_rgb_to_colorref(uint rgb, uint colorRef) => Assert.Equal(colorRef, DarkTitleBar.ToColorRef(rgb));
}
