using DiskDoctor.Domain.Cleanup;
using DiskDoctor.Domain.Rules;

namespace DiskDoctor.Domain.Tests.Cleanup;

[Trait("Story", "US-6.5")]
public sealed class ManualSelectionTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private readonly CleanupTestBed _bed = new();

    [Fact]
    public async Task Picked_items_are_planned_preselected_with_literal_paths()
    {
        _bed.Fs.AddFile(@"I:\Software\setup.iso", 500).AddFile(@"I:\100% fotos\a.jpg", 30);
        var rule = ManualSelection.Create([@"I:\Software", @"I:\100% fotos"]);

        var plan = await _bed.Planner.PlanAsync(rule, Ct);

        Assert.Equal(CleanupMethod.Recycle, plan.Method);
        Assert.Equal(2, plan.Items.Count);
        Assert.All(plan.Items, i => Assert.True(i.SelectedByDefault));
        Assert.Contains(plan.Items, i => i.Path == @"I:\100% fotos" && i.ApparentBytes == 30);
        Assert.Equal("Seleção manual (2 itens)", rule.Name);
    }

    [Fact]
    [Trait("Critical", "US-6.5")]
    public async Task Picking_a_protected_path_is_excluded_and_refused_on_execution()
    {
        _bed.Fs.AddFile(@"C:\Windows\System32\a.dll", 5).AddFile(@"D:\tmp\x.bin", 5);
        var rule = ManualSelection.Create([@"C:\Windows\System32", @"D:\tmp\x.bin"]);

        var plan = await _bed.Planner.PlanAsync(rule, Ct);
        var result = await _bed.Executor.ExecuteAsync(plan, [@"C:\Windows\System32", @"D:\tmp\x.bin"], DeletionMode.RecycleBin, Ct);

        Assert.Equal(@"D:\tmp\x.bin", Assert.Single(plan.Items).Path);
        Assert.Contains(plan.Excluded, e => e.Path == @"C:\Windows\System32");
        Assert.Equal([@"D:\tmp\x.bin"], _bed.Recycler.Recycled);
        Assert.Contains(_bed.Log.Entries, e => e.Path == @"C:\Windows\System32" && e.Result == ActionResult.Denied);
        Assert.True(_bed.Fs.Exists(@"C:\Windows\System32\a.dll"));
    }

    [Fact]
    public async Task Picked_junction_is_never_followed()
    {
        _bed.Fs.AddJunction(@"D:\link", @"D:\real").AddFile(@"D:\real\keep.bin", 9);

        var plan = await _bed.Planner.PlanAsync(ManualSelection.Create([@"D:\link"]), Ct);

        Assert.Empty(plan.Items);
        Assert.Contains(plan.Excluded, e => e.Path == @"D:\link");
    }
}

public sealed class ManualSelectionProtectedFolderTests
{
    [Fact]
    [Trait("Critical", "US-6.5")]
    public async Task Picking_a_whole_personal_folder_is_excluded_with_guidance()
    {
        var bed = new CleanupTestBed();
        bed.Fs.AddFile(@"C:\Users\paulo\Videos\film.mp4", 100);

        var plan = await bed.Planner.PlanAsync(ManualSelection.Create([@"C:\Users\paulo\Videos"]), TestContext.Current.CancellationToken);

        Assert.Empty(plan.Items);
        var excluded = Assert.Single(plan.Excluded);
        Assert.Contains("Só o conteúdo pode ser limpo", excluded.Reason, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Items_inside_a_personal_folder_can_be_picked()
    {
        var bed = new CleanupTestBed();
        bed.Fs.AddFile(@"C:\Users\paulo\Videos\film.mp4", 100);

        var plan = await bed.Planner.PlanAsync(ManualSelection.Create([@"C:\Users\paulo\Videos\film.mp4"]), TestContext.Current.CancellationToken);

        Assert.Equal(@"C:\Users\paulo\Videos\film.mp4", Assert.Single(plan.Items).Path);
    }
}
