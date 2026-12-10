using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using SimsModManager.Core.Merging;

namespace SimsModManager.App.ViewModels;

/// <summary>
/// One merged package on the Merged page (design/phase8.html 08d): where it is, what it was made from, whether it's
/// still the file we wrote, the originals (Show files), and Unmerge, which asks first.
/// </summary>
public sealed partial class MergedRowViewModel : ViewModelBase
{
    public const int FilesShown = 12;

    private readonly Action<MergedRowViewModel> _unmerge;

    internal MergedRowViewModel(ActiveMerge merge, LibraryItem? item, IReadOnlyDictionary<string, string?> creators, TimeZoneInfo zone, Action<MergedRowViewModel> unmerge)
    {
        Merge = merge;
        _unmerge = unmerge;
        var culture = CultureInfo.CurrentCulture;
        Name = Path.GetFileName(merge.File.RelativePath);
        var folder = Path.GetDirectoryName(merge.File.RelativePath) ?? "";
        var where = merge.File.Disabled ? "Mods_Disabled\\" : "Mods\\";
        FolderText = $"{where}{(folder.Length == 0 ? "" : folder + "\\")} · {TimeZoneInfo.ConvertTimeFromUtc(merge.Record.CreatedUtc, zone).ToString("d", culture)}";

        var count = merge.Record.Files.Count;
        var names = merge.Record.Files.Select(f => creators.GetValueOrDefault(f.RelativePath)).Distinct().ToList();
        var who = names is [{ } one] ? one : names.Count(n => n is not null) > 1 ? $"{names.Count(n => n is not null)} creators" : "";
        FromText = $"{count:N0} files" + (who.Length > 0 ? $" · {who}" : "");
        SizeText = Formatting.FileSize(merge.File.SizeBytes, culture);
        IsChanged = merge.Changed;
        StateText = merge.Changed ? "⚠ changed since merging" : "✓ archive checked";
        Tag = item is null ? "Merged" : Labels.TagName(item.File.Classification);
        Style = item?.Style ?? CategoryStyle.For(Core.Classification.Category.Unknown);

        _files = [.. merge.Record.Files.Select(f => new MergedFileLine(Path.GetFileName(f.RelativePath), Formatting.FileSize(f.SizeBytes, culture), f.RelativePath))];
    }

    private readonly IReadOnlyList<MergedFileLine> _files;

    public ActiveMerge Merge { get; }
    public string Name { get; }
    public string FolderText { get; }
    public string FromText { get; }
    public string SizeText { get; }
    public string StateText { get; }
    public bool IsChanged { get; }
    public string Tag { get; }
    public CategoryStyle Style { get; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowFilesText))]
    public partial bool IsOpen { get; private set; }

    public string ShowFilesText => IsOpen ? "Hide files" : "Show files";
    public IReadOnlyList<MergedFileLine> Files => [.. _files.Take(FilesShown)];
    public bool HasMoreFiles => _files.Count > FilesShown;
    public string MoreFilesText => $"and {_files.Count - FilesShown:N0} more";

    [ObservableProperty]
    public partial bool IsConfirming { get; private set; }

    public string ConfirmTitle => $"Unmerge {Path.GetFileNameWithoutExtension(Name)}?";

    public string ConfirmText =>
        $"{_files.Count:N0} files come back exactly where they were, each checked against its original hash. The merged package goes to the app trash."
        + (IsChanged ? " It changed since merging: those changes are not kept in the originals." : "");

    [RelayCommand]
    private void ToggleFiles() => IsOpen = !IsOpen;

    [RelayCommand]
    private void AskUnmerge() => IsConfirming = true;

    [RelayCommand]
    private void Cancel() => IsConfirming = false;

    [RelayCommand]
    private void Unmerge()
    {
        IsConfirming = false;
        _unmerge(this);
    }
}
