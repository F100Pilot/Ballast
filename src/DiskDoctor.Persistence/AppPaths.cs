namespace DiskDoctor.Persistence;

/// <summary>Local data locations (NFR-10). DISKDOCTOR_DATA_DIR overrides the root (tests, CI).</summary>
public sealed record AppPaths(string Root)
{
    public const string OverrideVariable = "DISKDOCTOR_DATA_DIR";

    public string Database => Path.Combine(Root, "diskdoctor.db");

    public string LogsDirectory => Path.Combine(Root, "logs");

    public string LocalRules => Path.Combine(Root, "rules.local.json");

    public string ReportsDirectory => Path.Combine(Root, "reports");

    public static AppPaths Resolve()
    {
        var overridden = Environment.GetEnvironmentVariable(OverrideVariable);
        var root = !string.IsNullOrWhiteSpace(overridden)
            ? overridden
            : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "DiskDoctor");
        return new AppPaths(Path.GetFullPath(root));
    }
}
