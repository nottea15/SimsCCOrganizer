using SimsModManager.Core.Operations;
using SimsModManager.Core.Scanning;

namespace SimsModManager.Core.Tests.Operations;

/// <summary>Disable, enable, trash and undo end to end: files on disk, journal rows and the index.</summary>
public sealed class OperationJournalTests : IDisposable
{
    private readonly JournalFixture _f = new();

    public void Dispose() => _f.Dispose();

    private async Task<OperationResult> DisableAsync(params string[] files) =>
        await _f.Journal.RunAsync(_f.Library, OperationPlanner.Disable(_f.Paths, await _f.FilesAsync(files)));

    [Fact]
    public async Task Disable_MirrorsIntoModsDisabled_AndTheIndexKeepsEachFilesIdentity()
    {
        await _f.BuildAsync();
        var before = await _f.FileAsync(@"CC\Hair\bob.package");

        var result = await DisableAsync(@"CC\Hair\bob.package", "lamp.package");

        Assert.Equal(OperationStatus.Done, result.Status);
        Assert.False(File.Exists(_f.Mods(@"CC\Hair\bob.package")));
        Assert.True(File.Exists(_f.Disabled(@"CC\Hair\bob.package")));
        Assert.True(File.Exists(_f.Disabled("lamp.package")));
        Assert.True(Directory.Exists(_f.Mods(@"CC\Hair")), "folders the user made in Mods stay");

        var after = await _f.FileAsync(@"CC\Hair\bob.package", disabled: true);
        Assert.Equal(before.Id, after.Id);
        Assert.Equal(before.FirstSeenUtc, after.FirstSeenUtc);

        var record = Assert.Single(await _f.Operations.ListAsync(_f.Library.Id));
        Assert.Equal("Disabled 2 items", record.Description);
        Assert.Equal(2, record.Files);
        Assert.True(record.CanUndo);

        // A rescan agrees with the journal: nothing new, nothing removed.
        await _f.RescanAsync();
        Assert.Equal(before.Id, (await _f.FileAsync(@"CC\Hair\bob.package", disabled: true)).Id);
    }

    [Fact]
    public async Task Enable_MovesBack_AndRemovesTheMirrorFoldersItEmptied()
    {
        await _f.BuildAsync();
        await DisableAsync(@"CC\Hair\bob.package", @"CC\Hair\braids.package", @"CC\sofa.package");

        var disabled = (await _f.Files.ListAsync(_f.Library.Id)).Where(f => f.Disabled).ToList();
        var result = await _f.Journal.RunAsync(_f.Library, OperationPlanner.Enable(_f.Paths, disabled.Where(f => f.RelativePath != @"CC\sofa.package")));

        Assert.Equal(OperationStatus.Done, result.Status);
        Assert.True(File.Exists(_f.Mods(@"CC\Hair\bob.package")));
        Assert.False(Directory.Exists(_f.Disabled(@"CC\Hair")), "emptied mirror folder is tidied up");
        Assert.True(File.Exists(_f.Disabled(@"CC\sofa.package")), "a folder that still holds files stays");
        Assert.False((await _f.FileAsync(@"CC\Hair\bob.package")).Disabled);
    }

    [Fact]
    public async Task Undo_ReversesABatch_WithANewBatch_AndOnlyOnce()
    {
        await _f.BuildAsync();
        var disable = await DisableAsync(@"CC\Hair\bob.package");

        var undo = await _f.Journal.UndoAsync(_f.Library, disable.OperationId);

        Assert.Equal(OperationStatus.Done, undo.Status);
        Assert.True(File.Exists(_f.Mods(@"CC\Hair\bob.package")));
        Assert.False(Directory.Exists(_f.Paths.ModsDisabled), "the folders the disable created are gone again");
        Assert.False((await _f.FileAsync(@"CC\Hair\bob.package")).Disabled);

        var original = await _f.Operations.GetAsync(disable.OperationId);
        Assert.Equal(undo.OperationId, original?.UndoneBy);
        Assert.False(original?.CanUndo);
        await Assert.ThrowsAsync<OperationRefusedException>(() => _f.Journal.UndoAsync(_f.Library, disable.OperationId));
    }

    [Fact]
    public async Task Disable_IntoATakenName_GetsASuffixDecidedWhilePlanning()
    {
        await _f.BuildAsync();
        Directory.CreateDirectory(_f.Paths.ModsDisabled);
        await File.WriteAllTextAsync(_f.Disabled("lamp.package"), "an older lamp the user disabled by hand");

        var plan = OperationPlanner.Disable(_f.Paths, await _f.FilesAsync("lamp.package"));
        Assert.Contains(plan.Steps, s => s.Target == @"Mods_Disabled\lamp (2).package");

        await _f.Journal.RunAsync(_f.Library, plan);
        Assert.Equal("an older lamp the user disabled by hand", await File.ReadAllTextAsync(_f.Disabled("lamp.package")));
        Assert.True(File.Exists(_f.Disabled("lamp (2).package")));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)] // the trash on another drive: copy, verify, then delete
    public async Task Trash_MovesIntoTheAppTrash_AndUndoBringsItBack(bool sameVolume)
    {
        await _f.BuildAsync();
        using var journal = _f.NewJournal(sameVolume: sameVolume);
        var sofa = await _f.FileAsync(@"CC\sofa.package");
        var bytes = await File.ReadAllBytesAsync(_f.Mods(@"CC\sofa.package"));

        var trash = await journal.RunAsync(_f.Library, OperationPlanner.Trash([sofa]));

        Assert.Equal(OperationStatus.Done, trash.Status);
        Assert.False(File.Exists(_f.Mods(@"CC\sofa.package")));
        var step = Assert.Single(await _f.Operations.GetStepsAsync(trash.OperationId));
        Assert.StartsWith(_f.TrashRoot, step.Target, StringComparison.OrdinalIgnoreCase);
        Assert.Equal(bytes, await File.ReadAllBytesAsync(step.Target!));
        Assert.DoesNotContain(await _f.Files.ListAsync(_f.Library.Id), f => f.Id == sofa.Id);

        await journal.UndoAsync(_f.Library, trash.OperationId);

        Assert.Equal(bytes, await File.ReadAllBytesAsync(_f.Mods(@"CC\sofa.package")));
        Assert.Equal(sofa.Id, (await _f.FileAsync(@"CC\sofa.package")).Id);
    }

    [Fact]
    public async Task ClearThumbnailCache_TrashesTheGamesCache_OnlyWhenThereIsOne()
    {
        await _f.BuildAsync();
        Assert.Null(OperationPlanner.ClearThumbnailCache(_f.Paths));

        await File.WriteAllTextAsync(_f.Paths.LocalThumbCache, "thumbs");
        var plan = OperationPlanner.ClearThumbnailCache(_f.Paths);
        Assert.NotNull(plan);

        await _f.Journal.RunAsync(_f.Library, plan);
        Assert.False(File.Exists(_f.Paths.LocalThumbCache));
    }

    [Fact]
    public async Task CrashInTheMiddle_LeavesTheBatchRunning_AndResumeFinishesIt()
    {
        await _f.BuildAsync();
        var moves = 0;
        using var crashing = _f.NewJournal(afterStep: s =>
        {
            if (s.Action == StepAction.Move && ++moves == 2)
            {
                throw new SimulatedCrashException(); // the second file moved, but the app died before recording it
            }
        });
        var plan = OperationPlanner.Disable(_f.Paths, await _f.FilesAsync(@"CC\Hair\bob.package", @"CC\Hair\braids.package", "lamp.package"));

        await Assert.ThrowsAsync<SimulatedCrashException>(() => crashing.RunAsync(_f.Library, plan));

        // "Restart": the batch is found, and resuming treats the moved-but-unrecorded file as done.
        var interrupted = Assert.Single(await _f.Operations.ListNeedingAttentionAsync(_f.Library.Id));
        Assert.Equal(OperationStatus.Running, interrupted.Status);
        using var restarted = _f.NewJournal();
        var result = await restarted.ResumeAsync(_f.Library, interrupted.Id);

        Assert.Equal(OperationStatus.Done, result.Status);
        Assert.All(await _f.Operations.GetStepsAsync(interrupted.Id), s => Assert.Contains(s.Status, new[] { StepStatus.Done, StepStatus.Skipped }));
        Assert.True(File.Exists(_f.Disabled("lamp.package")));
        Assert.Equal(3, (await _f.Files.ListAsync(_f.Library.Id)).Count(f => f.Disabled));
        Assert.Empty(await _f.Operations.ListNeedingAttentionAsync(_f.Library.Id));
    }

    [Fact]
    public async Task CrashInTheMiddle_RollBack_PutsEverythingBack_IncludingTheUnrecordedMove()
    {
        await _f.BuildAsync();
        var moves = 0;
        using var crashing = _f.NewJournal(afterStep: s =>
        {
            if (s.Action == StepAction.Move && ++moves == 2)
            {
                throw new SimulatedCrashException();
            }
        });
        var plan = OperationPlanner.Disable(_f.Paths, await _f.FilesAsync(@"CC\Hair\bob.package", @"CC\Hair\braids.package", "lamp.package"));
        await Assert.ThrowsAsync<SimulatedCrashException>(() => crashing.RunAsync(_f.Library, plan));
        var id = (await _f.Operations.ListNeedingAttentionAsync(_f.Library.Id))[0].Id;

        // The crash left braids in the mirror with its step still Planned. Rolling back must bring it home too:
        // the step is re-examined, found done, recorded, and then reversed with the others.
        using var restarted = _f.NewJournal();
        var result = await restarted.RollBackAsync(_f.Library, id);

        Assert.Equal(OperationStatus.RolledBack, result.Status);
        Assert.True(File.Exists(_f.Mods(@"CC\Hair\bob.package")));
        Assert.True(File.Exists(_f.Mods(@"CC\Hair\braids.package")));
        Assert.True(File.Exists(_f.Mods("lamp.package")));
        Assert.False(Directory.Exists(_f.Paths.ModsDisabled));
        Assert.All(await _f.Files.ListAsync(_f.Library.Id), f => Assert.False(f.Disabled));
    }

    [Fact]
    public async Task CrashDuringRollBack_CanBeContinued()
    {
        await _f.BuildAsync();
        var disable = await DisableAsync(@"CC\Hair\bob.package", "lamp.package");
        await _f.Operations.SetStatusAsync(disable.OperationId, OperationStatus.Failed, DateTime.UtcNow, CancellationToken.None); // as if it had stopped

        var reversed = 0;
        using var crashing = _f.NewJournal(afterStep: _ =>
        {
            if (++reversed == 2)
            {
                throw new SimulatedCrashException();
            }
        });
        await Assert.ThrowsAsync<SimulatedCrashException>(() => crashing.RollBackAsync(_f.Library, disable.OperationId));
        Assert.Equal(OperationStatus.RollingBack, (await _f.Operations.GetAsync(disable.OperationId))?.Status);

        using var restarted = _f.NewJournal();
        var result = await restarted.RollBackAsync(_f.Library, disable.OperationId);

        Assert.Equal(OperationStatus.RolledBack, result.Status);
        Assert.True(File.Exists(_f.Mods(@"CC\Hair\bob.package")));
        Assert.True(File.Exists(_f.Mods("lamp.package")));
        Assert.False(Directory.Exists(_f.Paths.ModsDisabled));
    }

    [Fact]
    public async Task FailedStep_StopsTheBatch_ThenRetryOrRollBack()
    {
        await _f.BuildAsync();
        var files = await _f.FilesAsync(@"CC\Hair\bob.package", "lamp.package");

        // Another program locks the lamp after the checks passed: its move fails, the batch stops.
        using var journal = _f.NewJournal(afterStep: s =>
        {
            if (s.Action == StepAction.Move && s.Source.EndsWith("bob.package", StringComparison.Ordinal))
            {
                File.Move(_f.Mods("lamp.package"), _f.Mods("lamp.moved-away"));
            }
        });
        var result = await journal.RunAsync(_f.Library, OperationPlanner.Disable(_f.Paths, files));

        Assert.Equal(OperationStatus.Failed, result.Status);
        Assert.Contains("missing", result.Error, StringComparison.Ordinal);
        var failed = Assert.Single(await _f.Operations.GetStepsAsync(result.OperationId), s => s.Status == StepStatus.Failed);
        Assert.NotNull(failed.Error);

        // The cause goes away; Retry carries on from the failed step.
        File.Move(_f.Mods("lamp.moved-away"), _f.Mods("lamp.package"));
        Assert.Equal(OperationStatus.Done, (await _f.Journal.ResumeAsync(_f.Library, result.OperationId)).Status);
        Assert.True(File.Exists(_f.Disabled("lamp.package")));
    }

    [Fact]
    public async Task FailedStep_RollBack_UndoesTheStepsThatWereDone()
    {
        await _f.BuildAsync();
        using var journal = _f.NewJournal(afterStep: s =>
        {
            if (s.Action == StepAction.Move && s.Source.EndsWith("bob.package", StringComparison.Ordinal))
            {
                File.Delete(_f.Mods("lamp.package"));
            }
        });
        var result = await journal.RunAsync(_f.Library, OperationPlanner.Disable(_f.Paths, await _f.FilesAsync(@"CC\Hair\bob.package", "lamp.package")));
        Assert.Equal(OperationStatus.Failed, result.Status);

        var rollBack = await _f.Journal.RollBackAsync(_f.Library, result.OperationId);

        Assert.Equal(OperationStatus.RolledBack, rollBack.Status);
        Assert.True(File.Exists(_f.Mods(@"CC\Hair\bob.package")));
        Assert.False(Directory.Exists(_f.Paths.ModsDisabled));
    }

    [Fact]
    public async Task Abandon_KeepsAPartialResult_AndClearsTheAttentionFlag()
    {
        await _f.BuildAsync();
        var disable = await DisableAsync("lamp.package");
        await _f.Operations.SetStatusAsync(disable.OperationId, OperationStatus.Failed, DateTime.UtcNow, CancellationToken.None);

        await _f.Journal.AbandonAsync(disable.OperationId);

        Assert.Empty(await _f.Operations.ListNeedingAttentionAsync(_f.Library.Id));
        Assert.True(File.Exists(_f.Disabled("lamp.package")));
        Assert.False((await _f.Operations.GetAsync(disable.OperationId))?.CanUndo);
    }

    [Fact]
    public async Task GameRunning_RefusesBeforeAnythingIsPersistedOrMoved()
    {
        await _f.BuildAsync();
        _f.GameRunning = true;

        var refused = await Assert.ThrowsAsync<OperationRefusedException>(() => DisableAsync("lamp.package"));

        Assert.Contains("Sims 4 is running", refused.Message, StringComparison.Ordinal);
        Assert.True(File.Exists(_f.Mods("lamp.package")));
        Assert.Empty(await _f.Operations.ListAsync(_f.Library.Id));
    }

    [Fact]
    public async Task Preflight_RefusesMissingSources_TakenTargets_EscapingPaths_AndResourceCfg()
    {
        await _f.BuildAsync();
        await File.WriteAllTextAsync(_f.Mods("Resource.cfg"), "Priority 500");
        await File.WriteAllTextAsync(_f.Mods("taken.package"), "x");
        OperationPlan Plan(params PlannedStep[] steps) => new(OperationKind.Disable, "test", steps);

        foreach (var (plan, expected) in new[]
        {
            (Plan(new PlannedStep(StepAction.Move, @"Mods\nope.package", @"Mods\x.package")), "missing"),
            (Plan(new PlannedStep(StepAction.Move, @"Mods\lamp.package", @"Mods\taken.package")), "already exists"),
            (Plan(new PlannedStep(StepAction.Move, @"Mods\lamp.package", @"..\..\escaped.package")), "outside"),
            (Plan(new PlannedStep(StepAction.Move, @"Mods\lamp.package", @"C:\Windows\lamp.package")), "outside"),
            (Plan(new PlannedStep(StepAction.Move, @"Mods\Resource.cfg", @"Mods_Disabled\Resource.cfg")), "never moved"),
            // Two steps that want the same name: caught by the walk over the "virtual" file system.
            (Plan(new PlannedStep(StepAction.Move, @"Mods\lamp.package", @"Mods\new.package"),
                  new PlannedStep(StepAction.Move, @"Mods\CC\sofa.package", @"Mods\new.package")), "already exists"),
        })
        {
            var refused = await Assert.ThrowsAsync<OperationRefusedException>(() => _f.Journal.RunAsync(_f.Library, plan));
            Assert.Contains(expected, refused.Message, StringComparison.Ordinal);
        }

        Assert.Empty(await _f.Operations.ListAsync(_f.Library.Id));
        Assert.True(File.Exists(_f.Mods("lamp.package")));
    }

    [Fact]
    public async Task Disable_WorksOnPathsLongerThan260Characters()
    {
        await _f.BuildAsync();
        var deep = Path.Combine(Enumerable.Repeat("a_rather_long_folder_name_for_cc", 9).ToArray());
        var relative = Path.Combine(deep, "long.package");
        Directory.CreateDirectory(Path.GetDirectoryName(_f.Mods(relative))!);
        File.Copy(_f.Mods("lamp.package"), _f.Mods(relative));
        Assert.True(_f.Mods(relative).Length > 260);
        await _f.RescanAsync();

        var result = await DisableAsync(relative);

        Assert.Equal(OperationStatus.Done, result.Status);
        Assert.True(File.Exists(_f.Disabled(relative)));
    }

    [Fact]
    public async Task DisabledFiles_HaveNoPlacementProblems_UntilTheyAreEnabledAgain()
    {
        await _f.BuildAsync();
        var relative = @"a\b\c\d\e\f\deep.package";
        Directory.CreateDirectory(Path.GetDirectoryName(_f.Mods(relative))!);
        File.Copy(_f.Mods("lamp.package"), _f.Mods(relative));
        await _f.RescanAsync();
        Assert.True((await _f.FileAsync(relative)).Problems.HasFlag(FileProblems.PackageTooDeep));

        var disable = await DisableAsync(relative);
        Assert.Equal(FileProblems.None, (await _f.FileAsync(relative, disabled: true)).Problems);

        await _f.Journal.UndoAsync(_f.Library, disable.OperationId);
        Assert.True((await _f.FileAsync(relative)).Problems.HasFlag(FileProblems.PackageTooDeep));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task CrashDuringATrashAcrossDrives_ResumeOrRollBack(bool rollBack)
    {
        await _f.BuildAsync();
        var sofa = await _f.FileAsync(@"CC\sofa.package");
        using var crashing = _f.NewJournal(sameVolume: false, afterStep: _ => throw new SimulatedCrashException());
        await Assert.ThrowsAsync<SimulatedCrashException>(() => crashing.RunAsync(_f.Library, OperationPlanner.Trash([sofa])));
        var id = (await _f.Operations.ListNeedingAttentionAsync(_f.Library.Id))[0].Id;
        var trashed = (await _f.Operations.GetStepsAsync(id))[0].Target!;

        // The worst moment across drives: the copy was verified and renamed, but the original wasn't deleted yet.
        File.Copy(trashed, _f.Mods(@"CC\sofa.package"));
        using var restarted = _f.NewJournal(sameVolume: false);

        if (rollBack)
        {
            Assert.Equal(OperationStatus.RolledBack, (await restarted.RollBackAsync(_f.Library, id)).Status);
            Assert.True(File.Exists(_f.Mods(@"CC\sofa.package")));
            Assert.False(File.Exists(trashed), "the identical copy left in the trash is tidied up");
            Assert.Equal(sofa.Id, (await _f.FileAsync(@"CC\sofa.package")).Id);
        }
        else
        {
            Assert.Equal(OperationStatus.Done, (await restarted.ResumeAsync(_f.Library, id)).Status);
            Assert.False(File.Exists(_f.Mods(@"CC\sofa.package")), "finishing the move deletes the original only now");
            Assert.True(File.Exists(trashed));
            Assert.DoesNotContain(await _f.Files.ListAsync(_f.Library.Id), f => f.Id == sofa.Id);
        }
    }

    [Fact]
    public async Task CrashDuringATrash_RollBack_RestoresTheFileAndItsRow()
    {
        await _f.BuildAsync();
        var sofa = await _f.FileAsync(@"CC\sofa.package");
        using var crashing = _f.NewJournal(afterStep: _ => throw new SimulatedCrashException());
        await Assert.ThrowsAsync<SimulatedCrashException>(() => crashing.RunAsync(_f.Library, OperationPlanner.Trash([sofa])));
        Assert.False(File.Exists(_f.Mods(@"CC\sofa.package")));

        var id = (await _f.Operations.ListNeedingAttentionAsync(_f.Library.Id))[0].Id;
        await _f.Journal.RollBackAsync(_f.Library, id);

        Assert.True(File.Exists(_f.Mods(@"CC\sofa.package")));
        Assert.Equal(sofa.Id, (await _f.FileAsync(@"CC\sofa.package")).Id);
    }

    [Fact]
    public async Task Cancelling_StopsBetweenSteps_AndRetryFinishes()
    {
        await _f.BuildAsync();
        using var cancel = new CancellationTokenSource();
        using var journal = _f.NewJournal(afterStep: s =>
        {
            if (s.Action == StepAction.Move)
            {
                cancel.Cancel();
            }
        });
        var plan = OperationPlanner.Disable(_f.Paths, await _f.FilesAsync("lamp.package", @"CC\sofa.package"));

        var result = await journal.RunAsync(_f.Library, plan, ct: cancel.Token);

        Assert.Equal(OperationStatus.Failed, result.Status);
        Assert.Contains("Cancelled", result.Error, StringComparison.Ordinal);
        Assert.Single(Directory.GetFiles(_f.Paths.ModsDisabled, "*.package", SearchOption.AllDirectories));
        Assert.Equal(OperationStatus.Done, (await _f.Journal.ResumeAsync(_f.Library, result.OperationId)).Status);
        Assert.Equal(2, Directory.GetFiles(_f.Paths.ModsDisabled, "*.package", SearchOption.AllDirectories).Length);
    }

    [Fact]
    public async Task Undo_IsRefused_WhenAFileWasMovedAgainSince()
    {
        await _f.BuildAsync();
        var disable = await DisableAsync("lamp.package");
        File.Move(_f.Disabled("lamp.package"), _f.Disabled("renamed by hand.package"));

        var refused = await Assert.ThrowsAsync<OperationRefusedException>(() => _f.Journal.UndoAsync(_f.Library, disable.OperationId));

        Assert.Contains("missing", refused.Message, StringComparison.Ordinal);
        Assert.True(File.Exists(_f.Disabled("renamed by hand.package")));
        Assert.True((await _f.Operations.GetAsync(disable.OperationId))?.CanUndo, "nothing happened, so it can still be undone later");
    }

    [Fact]
    public async Task NewBatches_WaitUntilAStoppedOneIsSettled()
    {
        await _f.BuildAsync();
        var disable = await DisableAsync("lamp.package");
        await _f.Operations.SetStatusAsync(disable.OperationId, OperationStatus.Failed, DateTime.UtcNow, CancellationToken.None);

        var refused = await Assert.ThrowsAsync<OperationRefusedException>(() => DisableAsync(@"CC\sofa.package"));
        Assert.Contains("didn't finish", refused.Message, StringComparison.Ordinal);
        Assert.True(File.Exists(_f.Mods(@"CC\sofa.package")));

        await _f.Journal.AbandonAsync(disable.OperationId);
        Assert.Equal(OperationStatus.Done, (await DisableAsync(@"CC\sofa.package")).Status);
    }

    [Fact]
    public async Task ASecondJournal_IsRefusedWhileTheFirstRunsABatch()
    {
        await _f.BuildAsync();
        using var other = _f.NewJournal(); // as a second copy of the app: same trash folder, same lock file
        OperationRefusedException? refused = null;
        using var first = _f.NewJournal(afterStep: _ =>
            refused ??= Assert.ThrowsAsync<OperationRefusedException>(() => other.RollBackAsync(_f.Library, 1)).GetAwaiter().GetResult());

        await first.RunAsync(_f.Library, OperationPlanner.Disable(_f.Paths, await _f.FilesAsync("lamp.package")));

        Assert.Contains("Another copy", refused?.Message, StringComparison.Ordinal);
        Assert.Equal(OperationStatus.Done, (await _f.Operations.GetAsync(1))?.Status);
    }

    [Fact]
    public async Task ARollBackInProgress_CanOnlyBeContinued_AndBatchesStayWithTheirLibrary()
    {
        await _f.BuildAsync();
        var disable = await DisableAsync("lamp.package");
        await _f.Operations.SetStatusAsync(disable.OperationId, OperationStatus.RollingBack, DateTime.UtcNow, CancellationToken.None);

        await Assert.ThrowsAsync<OperationRefusedException>(() => _f.Journal.AbandonAsync(disable.OperationId));
        var otherLibrary = _f.Library with { Id = _f.Library.Id + 1 };
        var refused = await Assert.ThrowsAsync<OperationRefusedException>(() => _f.Journal.RollBackAsync(otherLibrary, disable.OperationId));
        Assert.Contains("another Sims 4 folder", refused.Message, StringComparison.Ordinal);

        Assert.Equal(OperationStatus.RolledBack, (await _f.Journal.RollBackAsync(_f.Library, disable.OperationId)).Status);
    }

    private sealed class SimulatedCrashException : Exception;
}
