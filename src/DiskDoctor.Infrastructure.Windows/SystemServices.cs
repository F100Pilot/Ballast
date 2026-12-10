using System.Diagnostics;

using DiskDoctor.Domain.Cleanup;
using DiskDoctor.Domain.Common;

namespace DiskDoctor.Infrastructure.Windows;

public sealed class WindowsEnvironment : ISystemEnvironment
{
    public string? GetVariable(string name) => Environment.GetEnvironmentVariable(name);

    public IReadOnlyList<string> FixedDriveRoots =>
        DriveInfo.GetDrives().Where(d => d.DriveType == DriveType.Fixed && d.IsReady).Select(d => d.Name).ToList();
}

public enum DriveKind
{
    Fixed,
    Removable,
    Network,
    Optical,
    Other,
}

public sealed record DriveStatus(string Root, string Label, string FileSystem, DriveKind Kind, bool IsReady, long TotalBytes, long FreeBytes)
{
    public double FreeFraction => TotalBytes <= 0 ? 0 : (double)FreeBytes / TotalBytes;

    public bool IsLowOnSpace => IsReady && FreeFraction < 0.10;
}

/// <summary>Drive overview (US-1.1). Drives that are not ready are reported, not thrown.</summary>
public sealed class DriveService : IFreeSpaceProbe
{
    public IReadOnlyList<DriveStatus> GetDrives()
    {
        var list = new List<DriveStatus>();
        foreach (var d in DriveInfo.GetDrives())
        {
            var kind = d.DriveType switch
            {
                DriveType.Fixed => DriveKind.Fixed,
                DriveType.Removable => DriveKind.Removable,
                DriveType.Network => DriveKind.Network,
                DriveType.CDRom => DriveKind.Optical,
                _ => DriveKind.Other,
            };
            try
            {
                list.Add(d.IsReady
                    ? new DriveStatus(d.Name, d.VolumeLabel, d.DriveFormat, kind, true, d.TotalSize, d.TotalFreeSpace)
                    : new DriveStatus(d.Name, string.Empty, string.Empty, kind, false, 0, 0));
            }
            catch (IOException)
            {
                list.Add(new DriveStatus(d.Name, string.Empty, string.Empty, kind, false, 0, 0));
            }
            catch (UnauthorizedAccessException)
            {
                list.Add(new DriveStatus(d.Name, string.Empty, string.Empty, kind, false, 0, 0));
            }
        }

        return list;
    }

    public long? GetFreeBytes(string path)
    {
        var root = Path.GetPathRoot(path);
        if (string.IsNullOrEmpty(root))
        {
            return null;
        }

        try
        {
            var drive = new DriveInfo(root);
            return drive.IsReady ? drive.TotalFreeSpace : null;
        }
        catch (ArgumentException)
        {
            return null;
        }
    }
}

/// <summary>Weekly headless scan via schtasks.exe in the user's context, without elevation (ADR-0008).</summary>
public sealed class WeeklyScanScheduler
{
    public const string TaskName = @"DiskDoctor\WeeklyScan";

    private static string Schtasks => Path.Combine(Environment.SystemDirectory, "schtasks.exe");

    public CommandResult Create(string executablePath, string root, DayOfWeek day, TimeOnly time)
    {
        var days = day.ToString()[..3].ToUpperInvariant();
        var action = $"\"{executablePath}\" --scan \"{root.TrimEnd('\\')}\" --headless";
        return Run(["/Create", "/TN", TaskName, "/TR", action, "/SC", "WEEKLY", "/D", days, "/ST", time.ToString("HH:mm", System.Globalization.CultureInfo.InvariantCulture), "/F"]);
    }

    public CommandResult Delete() => Run(["/Delete", "/TN", TaskName, "/F"]);

    public bool Exists() => Run(["/Query", "/TN", TaskName]).Succeeded;

    private static CommandResult Run(IReadOnlyList<string> args)
    {
        var info = new ProcessStartInfo(Schtasks)
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        };
        foreach (var a in args)
        {
            info.ArgumentList.Add(a);
        }

        using var p = Process.Start(info)!;
        var stdout = p.StandardOutput.ReadToEnd();
        var stderr = p.StandardError.ReadToEnd();
        if (!p.WaitForExit(30_000))
        {
            p.Kill();
            return new CommandResult(-1, stdout, stderr, true);
        }

        return new CommandResult(p.ExitCode, stdout, stderr, false);
    }
}
