using SimsModManager.App.ViewModels;
using SimsModManager.TestKit;

namespace SimsModManager.App.Tests;

/// <summary>
/// The Organize wizard's Preview and Apply steps through the shell, on a real scanned sandbox: CAS\simsTrouble_WavyBob_Hair,
/// CAS\simsTrouble_Top, "top copy" (unknown creator) and BB\sofa (unknown creator).
/// </summary>
public sealed class OrganizePreviewTests
{
    private static string[] Lines(PlanTreeViewModel tree) =>
        [.. tree.Rows.Select(r => $"{new string(' ', r.Depth * 2)}{r.Chevron}{r.Name} [{r.Meta}]{(r.IsNew ? " NEW" : "")}{(r.IsMoved ? " moved" : r.IsConflict ? " conflict" : r.IsRemoved ? " removed" : "")}")];

    [Fact]
    public async Task Continue_PlansWithTheRecommendedTemplate_AndShowsBothTrees()
    {
        using var harness = new ShellHarness();
        var (_, wizard) = await OpenPreviewAsync(harness);
        var preview = wizard.Preview;

        Assert.Equal(WizardPage.Preview, wizard.Page);
        Assert.Same(preview, wizard.Current);
        Assert.Equal("Organize Mods folder", wizard.Title);
        Assert.Equal("4 files · nothing changes until you press Apply", wizard.Subtitle);
        Assert.Equal([true, true, false, false], wizard.Steps.Select(s => s.IsDone));
        Assert.True(preview.Templates[0].IsSelected);
        Assert.Equal(["Mods/", "{Category}", "/", "{Creator}", "/"], preview.Templates[0].Parts.Select(p => p.Text));
        Assert.Equal(("4", "5", "0"), (preview.MoveCountText, preview.NewFolderCountText, preview.ConflictCountText));
        Assert.Equal("Apply organize · 4 files", preview.ApplyText);
        Assert.True(wizard.ApplyPlanCommand.CanExecute(null));
        Assert.Equal("Packages ≤ 5 folders deep (Resource.cfg)", preview.DepthRuleText);
        Assert.Equal(
        [
            "▾Mods [4]",
            "  ▾BB [emptied] removed",
            "    sofa.package [→ moves] moved",
            "  ▾CAS [emptied] removed",
            "    simsTrouble_Top.package [→ moves] moved",
            "    simsTrouble_WavyBob_Hair.package [→ moves] moved",
            "  top copy.package [→ moves] moved",
        ],
        Lines(preview.Before));
        Assert.Equal(
        [
            "▾Mods [4]",
            "  ▾Build-Buy [1] NEW",
            "    ▸_Unknown Creator [1] NEW",
            "  ▾Create-a-Sim [3] NEW",
            "    ▸_Unknown Creator [1] NEW",
            "    ▸simsTrouble [2] NEW",
        ],
        Lines(preview.After));
    }

    [Fact]
    public async Task FoldersOpenAndClose()
    {
        using var harness = new ShellHarness();
        var (_, wizard) = await OpenPreviewAsync(harness);
        var after = wizard.Preview.After;

        after.Rows.Single(r => r.Name == "simsTrouble").ToggleCommand.Execute(null);

        Assert.Equal(
            ["    ▾simsTrouble [2] NEW", "      simsTrouble_Top.package [moved] moved", "      simsTrouble_WavyBob_Hair.package [moved] moved"],
            Lines(after)[^3..]);

        after.Rows.Single(r => r.Name == "Create-a-Sim").ToggleCommand.Execute(null);
        Assert.Equal("  ▸Create-a-Sim [3] NEW", Lines(after)[^1]);
    }

    [Fact]
    public async Task AnotherTemplate_OrRule_PlansAgain()
    {
        using var harness = new ShellHarness();
        var (_, wizard) = await OpenPreviewAsync(harness);
        var preview = wizard.Preview;

        preview.Templates[1].SelectCommand.Execute(null); // Creator / Category
        await preview.Planning;

        Assert.False(preview.Templates[0].IsSelected);
        Assert.Equal("Mods/{Creator}/{Category}/", preview.AfterPath);
        Assert.Contains("  ▾simsTrouble [2] NEW", Lines(preview.After));

        preview.UnknownCreatorFolder = false;
        await preview.Planning;

        Assert.Contains("  ▾Build-Buy [1] NEW", Lines(preview.After)); // the unknown sofa: no creator level
        Assert.DoesNotContain(preview.After.Rows, r => r.Name == "_Unknown Creator");
    }

    [Fact]
    public async Task TheFlatTemplate_NamesFoldersCasHair_ThenTheCreator()
    {
        using var harness = new ShellHarness();
        var (_, wizard) = await OpenPreviewAsync(harness);
        var preview = wizard.Preview;

        preview.Templates[3].SelectCommand.Execute(null); // Category_Subcategory / Creator
        await preview.Planning;

        Assert.Equal("Mods/{Cat}_{Subcategory}/{Creator}/", preview.AfterPath);
        var names = preview.After.Rows.Select(r => r.Name).ToList();
        Assert.Contains("CAS_Hair", names);
        Assert.Contains("CAS_Tops", names);
        Assert.Contains("BB", names); // Build/Buy has no subcategory yet: no trailing "_"
        Assert.DoesNotContain(names, n => n.EndsWith('_'));
    }

    [Fact]
    public async Task ACustomPattern_IsCheckedThenBecomesACard()
    {
        using var harness = new ShellHarness();
        var (_, wizard) = await OpenPreviewAsync(harness);
        var preview = wizard.Preview;

        preview.StartCustomCommand.Execute(null);
        Assert.Equal("{Category}/{Creator}", preview.CustomPattern);
        preview.CustomPattern = "CC/{Colour}";
        preview.UseCustomCommand.Execute(null);
        Assert.NotNull(preview.CustomError);
        Assert.True(preview.IsEditingCustom);

        preview.CustomPattern = @"CC\{Category}";
        preview.UseCustomCommand.Execute(null);
        await preview.Planning;

        Assert.False(preview.IsEditingCustom);
        Assert.Equal(5, preview.Templates.Count); // the four built-ins, then the custom one
        Assert.True(preview.Templates[4].IsSelected);
        Assert.Equal("Mods/CC/{Category}/", preview.AfterPath);
        Assert.Contains("    ▸Create-a-Sim [3] NEW", Lines(preview.After)); // third level: starts closed
    }

    [Fact]
    public async Task NameConflicts_AreCounted_AndReviewShowsOnlyThem()
    {
        using var harness = new ShellHarness();
        await harness.CreateSandboxAsync();
        await new PackageBuilder().AddObject().SaveAsync(Path.Combine(harness.Game.Mods, @"more\sofa.package"));
        var (_, wizard) = await OpenPreviewAsync(harness, sandbox: false);
        var preview = wizard.Preview;

        Assert.Equal("1", preview.ConflictCountText);
        Assert.True(preview.HasConflicts);
        Assert.StartsWith("1 name is already taken", preview.NoticeText, StringComparison.Ordinal);

        preview.ToggleReviewCommand.Execute(null);

        Assert.Equal("Show all", preview.ReviewText);
        Assert.Equal(["▾Mods [5]", "  ▾more [emptied] removed", "    sofa.package [→ conflict] conflict"], Lines(preview.Before));
        Assert.Equal(["▾Mods [5]", "  ▾Build-Buy [2] NEW", "    ▾_Unknown Creator [2] NEW", "      sofa (2).package [conflict] conflict"], Lines(preview.After));
    }

    [Fact]
    public async Task Apply_MovesTheFiles_InOneBatch_ThatOneUndoReverses()
    {
        using var harness = new ShellHarness();
        var (shell, wizard) = await OpenPreviewAsync(harness);
        wizard.Preview.BackupFirst = false;

        wizard.ApplyPlanCommand.Execute(null);
        await wizard.Working;

        Assert.Equal(ApplyPhase.Done, wizard.Apply.Phase);
        Assert.Equal("Your Mods folder is organized", wizard.Apply.Heading);
        Assert.Equal([true, true, true, true], wizard.Steps.Select(s => s.IsDone));
        Assert.True(File.Exists(Path.Combine(harness.Game.Mods, @"Create-a-Sim\simsTrouble\simsTrouble_WavyBob_Hair.package")));
        Assert.True(File.Exists(Path.Combine(harness.Game.Mods, @"Build-Buy\_Unknown Creator\sofa.package")));
        Assert.False(Directory.Exists(Path.Combine(harness.Game.Mods, "CAS")));
        Assert.False(Directory.Exists(harness.BackupRoot), "no backup unless asked");
        Assert.False(wizard.BackCommand.CanExecute(null));

        wizard.CloseCommand.Execute(null);
        await shell.WizardClosing;

        Assert.Null(shell.Overlay);
        Assert.Equal("Organized 4 files (Category / Creator)", shell.LastUndoable?.Description);
        Assert.Contains(shell.Library.Groups.SelectMany(g => g.Items), i => i.Folder == @"Create-a-Sim\simsTrouble");

        var organizeStates = new List<bool>();
        shell.OrganizeCommand.CanExecuteChanged += (_, _) => organizeStates.Add(shell.OrganizeCommand.CanExecute(null));
        shell.UndoLastCommand.Execute(null);
        await shell.LastOperation;

        Assert.Contains(false, organizeStates); // the button greys out while the batch runs, not only when asked
        Assert.True(shell.OrganizeCommand.CanExecute(null));
        Assert.True(File.Exists(Path.Combine(harness.Game.Mods, @"CAS\simsTrouble_WavyBob_Hair.package")));
        Assert.False(Directory.Exists(Path.Combine(harness.Game.Mods, "Create-a-Sim")));
    }

    [Fact]
    public async Task Apply_WithBackup_ZipsModsFirst()
    {
        using var harness = new ShellHarness();
        var (_, wizard) = await OpenPreviewAsync(harness);
        Assert.True(wizard.Preview.BackupFirst);
        Assert.StartsWith("(zip · ~", wizard.Preview.BackupText, StringComparison.Ordinal);

        wizard.ApplyPlanCommand.Execute(null);
        await wizard.Working;

        Assert.Equal(ApplyPhase.Done, wizard.Apply.Phase);
        var zip = Assert.Single(Directory.GetFiles(harness.BackupRoot));
        Assert.Equal(zip, wizard.Apply.BackupPath);
        Assert.StartsWith("Mods backup ", Path.GetFileName(zip), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Apply_WhileTheGameRuns_ChangesNothing_AndCanGoBack()
    {
        using var harness = new ShellHarness();
        var (_, wizard) = await OpenPreviewAsync(harness);
        var plan = wizard.Preview.Plan ?? throw new InvalidOperationException("no plan");

        wizard.GameState = GameState.Running;
        Assert.False(wizard.ApplyPlanCommand.CanExecute(null));
        Assert.Equal("Close The Sims 4 to apply", wizard.GameStatusText);

        harness.GameCheck = () => true; // started after the last check: Apply's own check catches it
        await wizard.Apply.RunAsync(plan, backupFirst: true);

        Assert.Equal(ApplyPhase.NotStarted, wizard.Apply.Phase);
        Assert.Equal("The Sims 4 is running", wizard.Apply.Heading);
        Assert.True(File.Exists(Path.Combine(harness.Game.Mods, @"CAS\simsTrouble_WavyBob_Hair.package")));
        Assert.False(Directory.Exists(harness.BackupRoot));
        Assert.False(wizard.Apply.Applied);
    }

    [Fact]
    public async Task TheWizard_CantBeClosed_FromTheMomentApplyStarts()
    {
        using var harness = new ShellHarness();
        var (_, wizard) = await OpenPreviewAsync(harness);
        wizard.Preview.BackupFirst = false;
        using var release = new ManualResetEventSlim();
        harness.GameCheck = () => release.Wait(TimeSpan.FromSeconds(10)) && false; // a slow process lookup

        wizard.ApplyPlanCommand.Execute(null);

        // Still checking that the game is closed: closing now would leave the batch running with no window.
        Assert.False(wizard.CanClose);
        Assert.False(wizard.CloseCommand.CanExecute(null));
        release.Set();
        await wizard.Working;
        Assert.Equal(ApplyPhase.Done, wizard.Apply.Phase);
        Assert.True(wizard.CloseCommand.CanExecute(null));
    }

    [Fact]
    public async Task Back_ReturnsToTheReview()
    {
        using var harness = new ShellHarness();
        var (_, wizard) = await OpenPreviewAsync(harness);

        wizard.BackCommand.Execute(null);

        Assert.Equal(WizardPage.Review, wizard.Page);
        Assert.Same(wizard.Review, wizard.Current);
        Assert.Equal("Review detected creators", wizard.Title);
    }

    [Fact]
    public async Task RemoveUnneeded_SendsReadmesToTheTrash_RemovesEmptyFolders_AndOneUndoBringsThemBack()
    {
        using var harness = new ShellHarness();
        await harness.CreateSandboxAsync();
        await File.WriteAllTextAsync(Path.Combine(harness.Game.Mods, @"BB\readme.txt"), "Thanks for downloading!");
        await File.WriteAllTextAsync(Path.Combine(harness.Game.Mods, @"CAS\preview.png"), "not really a picture");
        Directory.CreateDirectory(Path.Combine(harness.Game.Mods, @"old\empty"));
        var (shell, wizard) = await OpenPreviewAsync(harness, sandbox: false);
        var preview = wizard.Preview;
        Assert.False(preview.RemoveUnneeded); // off until ticked
        Assert.False(preview.HasTrash);

        preview.RemoveUnneeded = true;
        await preview.Planning;

        Assert.True(preview.HasTrash);
        Assert.Equal("2", preview.TrashCountText);
        Assert.Equal("to trash · 4 folders", preview.TrashLabel); // emptied: BB, CAS, old\empty and old
        Assert.Contains("    readme.txt [→ trash] removed", Lines(preview.Before));
        Assert.DoesNotContain(Lines(preview.After), l => l.Contains("readme.txt", StringComparison.Ordinal));
        Assert.Equal("Apply organize · 6 files", preview.ApplyText);

        preview.BackupFirst = false;
        wizard.ApplyPlanCommand.Execute(null);
        await wizard.Working;

        Assert.Equal(ApplyPhase.Done, wizard.Apply.Phase);
        Assert.Contains("2 unneeded files went to the app's trash.", wizard.Apply.Message, StringComparison.Ordinal);
        Assert.False(File.Exists(Path.Combine(harness.Game.Mods, @"BB\readme.txt")));
        Assert.False(Directory.Exists(Path.Combine(harness.Game.Mods, "old")));
        Assert.Single(Directory.GetFiles(harness.TrashRoot, "readme.txt", SearchOption.AllDirectories)); // trash, not deleted

        wizard.CloseCommand.Execute(null);
        await shell.WizardClosing;
        Assert.EndsWith(", 2 unneeded files to the trash", shell.LastUndoable?.Description, StringComparison.Ordinal);
        shell.UndoLastCommand.Execute(null);
        await shell.LastOperation;

        Assert.True(File.Exists(Path.Combine(harness.Game.Mods, @"BB\readme.txt")));
        Assert.True(File.Exists(Path.Combine(harness.Game.Mods, @"CAS\preview.png")));
        Assert.True(Directory.Exists(Path.Combine(harness.Game.Mods, @"old\empty")));
    }

    private static async Task<(MainWindowViewModel Shell, OrganizeWizardViewModel Wizard)> OpenPreviewAsync(ShellHarness harness, bool sandbox = true)
    {
        if (sandbox)
        {
            await harness.CreateSandboxAsync();
        }

        var shell = harness.CreateShell();
        await shell.StartAsync();
        var firstRun = Assert.IsType<FirstRunViewModel>(shell.Overlay);
        firstRun.FolderPath = harness.Game.Root;
        await firstRun.ScanCommand.ExecuteAsync(null);

        await shell.OrganizeCommand.ExecuteAsync(null);
        var wizard = Assert.IsType<OrganizeWizardViewModel>(shell.Overlay);
        wizard.ContinueCommand.Execute(null);
        await wizard.Working;
        return (shell, wizard);
    }
}
