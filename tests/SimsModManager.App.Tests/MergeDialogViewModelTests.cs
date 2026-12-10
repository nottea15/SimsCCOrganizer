using SimsModManager.App.ViewModels;
using SimsModManager.Core.Merging;

namespace SimsModManager.App.Tests;

public sealed class MergeDialogViewModelTests
{
    [Fact]
    public async Task AFailedCheck_IsShownInTheDialog_AndMergeStaysOff()
    {
        var dialog = new MergeDialogViewModel(
            [],
            (_, _) => throw new IOException("The folder is gone."),
            (_, _) => Task.CompletedTask,
            freeSpaceText: "");

        await dialog.LoadAsync();
        await dialog.SetPolicyCommand.ExecuteAsync(CollisionPolicy.NewerWins); // a re-check that fails doesn't throw either

        Assert.Equal("The folder is gone.", dialog.CheckError);
        Assert.Equal("Couldn't check these files", Assert.Single(dialog.Lines).Bold);
        Assert.False(dialog.IsChecking);
        Assert.False(dialog.MergeCommand.CanExecute(null));
        Assert.Equal("Nothing to merge", dialog.FooterText);
    }
}
