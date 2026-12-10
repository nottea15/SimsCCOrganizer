using CommunityToolkit.Mvvm.Input;
using SimsModManager.Core.Data;

namespace SimsModManager.App.ViewModels;

/// <summary>"Disable neon_set01.package" in a conflict row's menu.</summary>
public sealed partial class ConflictFileOption(ConflictRowViewModel row, IndexedFile file) : ViewModelBase
{
    public string Text => $"Disable {Path.GetFileName(file.RelativePath)}";

    [RelayCommand]
    private void Disable() => row.Disable(file);
}
