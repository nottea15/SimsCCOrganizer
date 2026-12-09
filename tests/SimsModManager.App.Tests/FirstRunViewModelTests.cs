using NSubstitute;
using SimsModManager.App.Services;
using SimsModManager.App.ViewModels;
using SimsModManager.Core.Game;
using SimsModManager.TestKit;

namespace SimsModManager.App.Tests;

public sealed class FirstRunViewModelTests : IDisposable
{
    private readonly TempDirectory _temp = new();
    private readonly IDialogService _dialogs = Substitute.For<IDialogService>();
    private readonly List<GamePaths> _started = [];
    private readonly FirstRunViewModel _vm;

    public FirstRunViewModelTests()
    {
        _vm = new FirstRunViewModel(_dialogs, paths =>
        {
            _started.Add(paths);
            return Task.CompletedTask;
        });
    }

    public void Dispose() => _temp.Dispose();

    [Fact]
    public void Scan_IsDisabled_UntilThereIsAPath()
    {
        Assert.False(_vm.ScanCommand.CanExecute(null));
        _vm.FolderPath = "   ";
        Assert.False(_vm.ScanCommand.CanExecute(null));
        _vm.FolderPath = _temp.Path;
        Assert.True(_vm.ScanCommand.CanExecute(null));
    }

    [Fact]
    public async Task MissingFolder_IsRejected()
    {
        _vm.FolderPath = _temp.Combine("nope");
        await _vm.ScanCommand.ExecuteAsync(null);

        Assert.Equal("That folder doesn't exist.", _vm.Error);
        Assert.Empty(_started);
    }

    [Fact]
    public async Task FolderWithoutMods_IsRejected_WithAHint()
    {
        _vm.FolderPath = _temp.Path;
        await _vm.ScanCommand.ExecuteAsync(null);

        Assert.Contains("no Mods folder", _vm.Error, StringComparison.Ordinal);
        Assert.Empty(_started);
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)] // the Mods folder itself
    [InlineData(false, true)] // pasted from Explorer's "Copy as path", with quotes
    public async Task GameFolder_StartsTheScan_WithTheRoot(bool pickMods, bool quoted)
    {
        var game = new GamePaths(_temp.Combine("The Sims 4"));
        Directory.CreateDirectory(game.Mods);
        var path = pickMods ? game.Mods : game.Root;
        _vm.FolderPath = quoted ? $"\"{path}\"" : path;
        _vm.Notice = "The scan was cancelled.";

        await _vm.ScanCommand.ExecuteAsync(null);

        Assert.Null(_vm.Error);
        Assert.Null(_vm.Notice);
        Assert.Equal(game.Root, Assert.Single(_started).Root);
    }

    [Fact]
    public async Task Browse_FillsThePath_AndClearsTheError()
    {
        _vm.Error = "That folder doesn't exist.";
        _dialogs.PickFolderAsync(Arg.Any<string>(), Arg.Any<string?>()).Returns(_temp.Path);

        await _vm.BrowseCommand.ExecuteAsync(null);

        Assert.Equal(_temp.Path, _vm.FolderPath);
        Assert.Null(_vm.Error);
    }

    [Fact]
    public async Task CancelledBrowse_KeepsThePath()
    {
        _vm.FolderPath = @"D:\Games\The Sims 4";
        _dialogs.PickFolderAsync(Arg.Any<string>(), Arg.Any<string?>()).Returns((string?)null);

        await _vm.BrowseCommand.ExecuteAsync(null);

        Assert.Equal(@"D:\Games\The Sims 4", _vm.FolderPath);
        await _dialogs.Received(1).PickFolderAsync(Arg.Any<string>(), @"D:\Games\The Sims 4");
    }
}
