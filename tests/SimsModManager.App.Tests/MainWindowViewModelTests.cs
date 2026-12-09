using System.ComponentModel;
using SimsModManager.App.ViewModels;

namespace SimsModManager.App.Tests;

public sealed class MainWindowViewModelTests
{
    [Fact]
    public void Title_IsProductName() => Assert.Equal("CC Organizer", new MainWindowViewModel().Title);

    [Fact]
    public void SettingStatusText_RaisesPropertyChanged()
    {
        var vm = new MainWindowViewModel();
        string? changed = null;
        ((INotifyPropertyChanged)vm).PropertyChanged += (_, e) => changed = e.PropertyName;

        vm.StatusText = "Scanning…";

        Assert.Equal(nameof(MainWindowViewModel.StatusText), changed);
    }
}
