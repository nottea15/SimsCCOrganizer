using SimsModManager.Core.Operations;
using SimsModManager.TestKit;

namespace SimsModManager.Core.Tests.Operations;

/// <summary>Each step type: execute, inverse, and an idempotent second execution (the resume-after-crash case).</summary>
public sealed class StepExecutorTests : IDisposable
{
    private readonly TempDirectory _temp = new();
    private readonly StepExecutor _sameVolume = new(StepExecutor.IsSameVolume);
    private readonly StepExecutor _otherVolume = new((_, _) => false);

    public void Dispose() => _temp.Dispose();

    private string File1(string content = "cc")
    {
        var path = _temp.Combine("a.package");
        File.WriteAllText(path, content);
        return path;
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Move_Inverse_AndRepeat(bool sameVolume)
    {
        var executor = sameVolume ? _sameVolume : _otherVolume;
        var source = File1();
        var target = _temp.Combine("sub", "b.package");

        Assert.Equal(StepStatus.Done, await executor.ExecuteAsync(StepAction.Move, source, target, CancellationToken.None));
        Assert.False(File.Exists(source));
        Assert.Equal("cc", await File.ReadAllTextAsync(target));
        Assert.False(File.Exists(target + ".ccpartial"));

        // Again, as after a crash before the step was recorded: already done, nothing changes.
        Assert.Equal(StepStatus.Done, await executor.ExecuteAsync(StepAction.Move, source, target, CancellationToken.None));

        var inverse = new JournalStep(1, 0, StepAction.Move, source, target, StepStatus.Done, null).Inverse();
        Assert.Equal(StepStatus.Done, await executor.ExecuteAsync(inverse.Action, inverse.Source, inverse.Target, CancellationToken.None));
        Assert.Equal("cc", await File.ReadAllTextAsync(source));
        Assert.False(File.Exists(target));
    }

    [Fact]
    public async Task Move_NeverOverwrites_AndReportsAMissingSource()
    {
        var source = File1();
        var target = _temp.Combine("b.package");
        await File.WriteAllTextAsync(target, "someone else's file");

        await Assert.ThrowsAsync<IOException>(() => _sameVolume.ExecuteAsync(StepAction.Move, source, target, CancellationToken.None));
        Assert.Equal("someone else's file", await File.ReadAllTextAsync(target));
        Assert.True(File.Exists(source));

        await Assert.ThrowsAsync<FileNotFoundException>(() => _sameVolume.ExecuteAsync(StepAction.Move, _temp.Combine("gone"), _temp.Combine("c"), CancellationToken.None));
    }

    [Fact]
    public async Task CrossVolumeMove_InterruptedAfterTheCopy_IsFinishedWhenBothCopiesMatch()
    {
        var source = File1();
        var target = _temp.Combine("b.package");
        File.Copy(source, target); // the copy was verified and renamed; the crash came before deleting the source

        Assert.Equal(StepStatus.Done, await _otherVolume.ExecuteAsync(StepAction.Move, source, target, CancellationToken.None));
        Assert.False(File.Exists(source));
        Assert.Equal("cc", await File.ReadAllTextAsync(target));
    }

    [Fact]
    public async Task CrossVolumeMove_NeverReplacesADifferentFileAtTheTarget()
    {
        var source = File1("mine");
        var target = _temp.Combine("b.package");
        await File.WriteAllTextAsync(target, "someone else's file");

        await Assert.ThrowsAsync<IOException>(() => _otherVolume.ExecuteAsync(StepAction.Move, source, target, CancellationToken.None));

        Assert.Equal("mine", await File.ReadAllTextAsync(source));
        Assert.Equal("someone else's file", await File.ReadAllTextAsync(target));
    }

    [Fact]
    public async Task DiscardIncompleteMove_RemovesOnlyOurLeftovers()
    {
        var source = File1();
        var target = _temp.Combine("b.package");
        File.Copy(source, target);
        await File.WriteAllTextAsync(target + ".ccpartial", "half");

        await _otherVolume.DiscardIncompleteMoveAsync(source, target, CancellationToken.None);
        Assert.False(File.Exists(target), "an identical copy is a leftover");
        Assert.False(File.Exists(target + ".ccpartial"));
        Assert.True(File.Exists(source));

        await File.WriteAllTextAsync(target, "a different file");
        await _otherVolume.DiscardIncompleteMoveAsync(source, target, CancellationToken.None);
        Assert.Equal("a different file", await File.ReadAllTextAsync(target));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Trash_Inverse_AndRepeat(bool sameVolume)
    {
        var executor = sameVolume ? _sameVolume : _otherVolume;
        var source = File1();
        var target = _temp.Combine("trash", "1-x", "a.package");

        Assert.Equal(StepStatus.Done, await executor.ExecuteAsync(StepAction.Trash, source, target, CancellationToken.None));
        Assert.Equal(StepStatus.Done, await executor.ExecuteAsync(StepAction.Trash, source, target, CancellationToken.None));

        var inverse = new JournalStep(1, 0, StepAction.Trash, source, target, StepStatus.Done, null).Inverse();
        Assert.Equal((StepAction.Move, target, source), (inverse.Action, inverse.Source, inverse.Target));
        Assert.Equal(StepStatus.Done, await executor.ExecuteAsync(inverse.Action, inverse.Source, inverse.Target, CancellationToken.None));
        Assert.Equal("cc", await File.ReadAllTextAsync(source));
    }
    [Fact]
    public async Task CrossVolumeMove_ClearsALeftoverPartialCopy()
    {
        var source = File1();
        var target = _temp.Combine("b.package");
        await File.WriteAllTextAsync(target + ".ccpartial", "half a cop");

        await _otherVolume.ExecuteAsync(StepAction.Move, source, target, CancellationToken.None);

        Assert.Equal("cc", await File.ReadAllTextAsync(target));
        Assert.False(File.Exists(target + ".ccpartial"));
    }

    [Fact]
    public async Task CreateDirectory_Inverse_AndRepeat()
    {
        var folder = _temp.Combine("New Folder");

        Assert.Equal(StepStatus.Done, await _sameVolume.ExecuteAsync(StepAction.CreateDirectory, folder, null, CancellationToken.None));
        Assert.True(Directory.Exists(folder));
        Assert.Equal(StepStatus.Skipped, await _sameVolume.ExecuteAsync(StepAction.CreateDirectory, folder, null, CancellationToken.None));

        var inverse = new JournalStep(1, 0, StepAction.CreateDirectory, folder, null, StepStatus.Done, null).Inverse();
        Assert.Equal(StepAction.DeleteDirectoryIfEmpty, inverse.Action);
        Assert.Equal(StepStatus.Done, await _sameVolume.ExecuteAsync(inverse.Action, inverse.Source, null, CancellationToken.None));
        Assert.False(Directory.Exists(folder));
    }

    [Fact]
    public async Task DeleteDirectoryIfEmpty_NeverRemovesAFolderWithFiles_AndRepeatIsSkipped()
    {
        var folder = _temp.Combine("Hair");
        Directory.CreateDirectory(folder);
        await File.WriteAllTextAsync(Path.Combine(folder, "keep.package"), "x");

        Assert.Equal(StepStatus.Skipped, await _sameVolume.ExecuteAsync(StepAction.DeleteDirectoryIfEmpty, folder, null, CancellationToken.None));
        Assert.True(File.Exists(Path.Combine(folder, "keep.package")));

        File.Move(Path.Combine(folder, "keep.package"), _temp.Combine("keep.package"));
        Assert.Equal(StepStatus.Done, await _sameVolume.ExecuteAsync(StepAction.DeleteDirectoryIfEmpty, folder, null, CancellationToken.None));
        Assert.Equal(StepStatus.Skipped, await _sameVolume.ExecuteAsync(StepAction.DeleteDirectoryIfEmpty, folder, null, CancellationToken.None));

        var inverse = new JournalStep(1, 0, StepAction.DeleteDirectoryIfEmpty, folder, null, StepStatus.Done, null).Inverse();
        Assert.Equal(StepStatus.Done, await _sameVolume.ExecuteAsync(inverse.Action, inverse.Source, null, CancellationToken.None));
        Assert.True(Directory.Exists(folder));
    }
}
