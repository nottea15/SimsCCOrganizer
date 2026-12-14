using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace SimsModManager.App.ViewModels;

/// <summary>
/// One file in the creator review that can be ticked for "Move to…" / "Move to Unknown", or moved on its own from the
/// buttons that show on hover: in a creator's opened file list (<see cref="Row"/> set), or in the Unknown panel's file
/// list (<see cref="Row"/> null).
/// </summary>
public sealed partial class CreatorFileViewModel(
    int index, string fileName, string kindText, string folder, string why, bool isSetByYou,
    CreatorRowViewModel? row, CreatorReviewViewModel owner) : ViewModelBase
{
    /// <summary>The file's position in the review's file list: the selection's identity across reloads.</summary>
    public int Index { get; } = index;
    public string FileName { get; } = fileName;
    public string KindText { get; } = kindText;
    public string Folder { get; } = folder;

    /// <summary>The clues that put the file under its creator ("file name + folder “PixelPeach”").</summary>
    public string Why { get; } = why;

    /// <summary>The user moved this file here; Reset hands it back to the detector.</summary>
    public bool IsSetByYou { get; } = isSetByYou;
    public bool IsDetected => !IsSetByYou;
    public CreatorRowViewModel? Row { get; } = row;

    [ObservableProperty]
    public partial bool IsSelected { get; set; }

    partial void OnIsSelectedChanged(bool value) => owner.OnFileSelected(this, value);

    /// <summary>In a creator's list: "Move to Unknown" is offered. An unknown file is there already.</summary>
    public bool CanMoveToUnknown => Row is not null;

    [RelayCommand]
    private Task ResetAsync() => owner.ResetFileAsync(this);

    /// <summary>The hover button: the picker, for this one file.</summary>
    [RelayCommand]
    private void MoveTo() => owner.OpenMoveFiles([this]);

    [RelayCommand]
    private Task MoveToUnknownAsync() => owner.MoveToUnknownAsync([Index]);
}
