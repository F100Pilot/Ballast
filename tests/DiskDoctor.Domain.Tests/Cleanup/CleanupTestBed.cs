using DiskDoctor.Domain.Cleanup;
using DiskDoctor.Domain.Rules;
using DiskDoctor.Domain.Safety;
using DiskDoctor.Domain.Tests.Support;

namespace DiskDoctor.Domain.Tests.Cleanup;

internal sealed class CleanupTestBed
{
    public CleanupTestBed()
    {
        Deny = DenyList.CreateDefault(Env, @"C:\Users\paulo\AppData\Local\DiskDoctor");
        Canonicalizer = new FakeCanonicalizer(Fs);
        Recycler = new FakeRecycler(Fs);
        Planner = new CleanupPlanner(Fs, Fs, Commands, Deny, Env, Time);
        Executor = new CleanupExecutor(Deny, Canonicalizer, Fs, Locks, Recycler, Commands, FreeSpace, Log, Time);
    }

    public FakeFileSystem Fs { get; } = new();

    public FakeEnvironment Env { get; } = new();

    public ManualTimeProvider Time { get; } = new();

    public FakeCommandRunner Commands { get; } = new();

    public FakeLockDetector Locks { get; } = new();

    public FakeFreeSpace FreeSpace { get; } = new();

    public InMemoryActionLog Log { get; } = new();

    public DenyList Deny { get; }

    public FakeCanonicalizer Canonicalizer { get; }

    public FakeRecycler Recycler { get; }

    public CleanupPlanner Planner { get; }

    public CleanupExecutor Executor { get; }

    public static RuleSet Rules { get; } = RuleLoader.LoadEmbedded();

    public static Rule Rule(string id) => Rules.Find(id) ?? throw new ArgumentException(id);

    public static Rule CustomRule(string paths, Classification classification = Classification.Safe, TargetKind target = TargetKind.Entries, CleanupMethod method = CleanupMethod.Recycle) => new()
    {
        Id = "test.rule",
        Name = "Teste",
        Group = UsageGroup.Other,
        Classification = classification,
        Explanation = "e",
        Regeneration = "r",
        Paths = [paths],
        Target = target,
        Method = method,
    };

    public DateTime Days(int ago) => Time.GetUtcNow().UtcDateTime.AddDays(-ago);
}
