using CommunityToolkit.Mvvm.ComponentModel;
using SimsModManager.Core;

namespace SimsModManager.App.ViewModels;

/// <summary>Root ViewModel for the main window. Becomes the shell (sidebar / library / details) in Phase 4.</summary>
public sealed partial class MainWindowViewModel : ViewModelBase
{
    public string Title { get; } = ProductInfo.Name;

    // [ObservableProperty] on a partial property: the MVVM Toolkit source generator writes the
    // backing field and the PropertyChanged plumbing (press F12 on it in the IDE to see the generated code).
    [ObservableProperty]
    public partial string StatusText { get; set; } = "Phase 1 skeleton: nothing scanned yet.";
}
