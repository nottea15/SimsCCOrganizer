using SimsModManager.Core.Operations;
using SimsModManager.Core.Organizing;
using SimsModManager.Core.Scanning;
using SimsModManager.Core.Tests.Operations;
using SimsModManager.TestKit;

namespace SimsModManager.Core.Tests.Organizing;

/// <summary>
/// Organize end to end on a sandbox folder: scan, plan, run through the journal, then one Undo puts every file and
/// folder back (the phase 7 "done when").
/// </summary>
public sealed class OrganizeJournalTests : IDisposable
{
    // By file name, so a creator follows its file through moves (in the app it rides on the file's row).
    private static readonly Dictionary<string, string> CreatorByName = new(StringComparer.OrdinalIgnoreCase)
    {
        ["simsTrouble_bob.package"] = "simsTrouble",
        ["pp_physics.ts4script"] = "PixelPeach",
        ["pp_physics.package"] = "PixelPeach",
    };

    private readonly JournalFixture _f = new();

    public void Dispose() => _f.Dispose();

    private async Task BuildAsync()
    {
        await _f.Database.InitializeAsync();
        await new PackageBuilder().AddCasPart(bodyType: 2).SaveAsync(_f.Mods(@"new stuff\simsTrouble_bob.package"));
        await new PackageBuilder().AddObject().SaveAsync(_f.Mods(@"new stuff\sofa.package"));
        await File.WriteAllTextAsync(_f.Mods(@"new stuff\readme.txt"), "thanks for downloading");
        ScriptBuilder.Save(_f.Mods(@"SCRIPTS!!\deep\pp_physics.ts4script"));
        await new PackageBuilder().AddTuning().SaveAsync(_f.Mods(@"SCRIPTS!!\deep\pp_physics.package"));
        Directory.CreateDirectory(_f.Mods("lots"));
        await File.WriteAllBytesAsync(_f.Mods(@"lots\0x1!0x2.trayitem"), [1, 2, 3, 4]);
        await File.WriteAllTextAsync(_f.Mods("Resource.cfg"), "Priority 500\nPackedFile *.package\nPackedFile */*.package\nPackedFile */*/*.package\n");
        await _f.RescanAsync();
    }

    private async Task<OrganizePlan> PlanAsync()
    {
        var items = (await _f.Files.ListAsync(_f.Library.Id))
            .Where(f => !f.Disabled)
            .Select(f => new OrganizeItem(f.RelativePath, f.Kind, f.Classification, f.Problems, CreatorByName.GetValueOrDefault(Path.GetFileName(f.RelativePath))))
            .ToList();
        return OrganizePlanner.Plan(_f.Paths, items, new OrganizeOptions(FolderTemplate.CategoryCreator, _f.Library.MaxPackageDepth));
    }

    private SortedSet<string> Layout() =>
    [
        .. Directory.EnumerateFileSystemEntries(_f.Paths.Root, "*", SearchOption.AllDirectories)
            .Select(p => Path.GetRelativePath(_f.Paths.Root, p) + (Directory.Exists(p) ? "\\" : "")),
    ];

    [Fact]
    public async Task Organize_MovesByTemplate_AndOneUndoRestoresTheLayout()
    {
        await BuildAsync();
        var before = Layout();
        var bob = (await _f.FilesAsync(@"new stuff\simsTrouble_bob.package")).Single();

        Assert.Equal(2, _f.Library.MaxPackageDepth); // from the Resource.cfg above: just deep enough for Category\Creator

        var plan = await PlanAsync();
        Assert.True(plan.IsExecutable, string.Join("; ", plan.Violations.Select(v => v.Message)));
        var result = await _f.Journal.RunAsync(_f.Library, plan.Operation);

        Assert.Equal(OperationStatus.Done, result.Status);
        Assert.True(File.Exists(_f.Mods(@"Create-a-Sim\simsTrouble\simsTrouble_bob.package")), string.Join("\n", plan.Moves.Select(m => $"{m.From} → {m.To}")));
        Assert.True(File.Exists(_f.Mods(@"Build-Buy\_Unknown Creator\sofa.package")));
        Assert.True(File.Exists(_f.Mods(@"Script Mods – PixelPeach\pp_physics.ts4script")));
        Assert.True(File.Exists(_f.Mods(@"Script Mods – PixelPeach\pp_physics.package")));
        Assert.True(File.Exists(Path.Combine(_f.Paths.Tray, "0x1!0x2.trayitem")));
        Assert.True(File.Exists(_f.Mods("Resource.cfg")));
        Assert.True(File.Exists(_f.Mods(@"new stuff\readme.txt")), "files organize doesn't sort stay, and keep their folder");
        Assert.False(Directory.Exists(_f.Mods("SCRIPTS!!")), "folders the plan emptied are tidied up");
        Assert.False(Directory.Exists(_f.Mods("lots")));

        // The index followed: same row (so tags and dates survive), new path, and the script is no longer too deep.
        var moved = (await _f.FilesAsync(@"Create-a-Sim\simsTrouble\simsTrouble_bob.package")).Single();
        Assert.Equal(bob.Id, moved.Id);
        var script = (await _f.FilesAsync(@"Script Mods – PixelPeach\pp_physics.ts4script")).Single();
        Assert.False(script.Problems.HasFlag(FileProblems.ScriptTooDeep));
        Assert.Empty((await PlanAsync()).Operation.Steps); // organized: nothing left to do

        var undo = await _f.Journal.UndoAsync(_f.Library, result.OperationId);

        Assert.Equal(OperationStatus.Done, undo.Status);
        Assert.Equal(before, Layout());
        Assert.Equal(bob.Id, (await _f.FilesAsync(@"new stuff\simsTrouble_bob.package")).Single().Id);
    }
}
