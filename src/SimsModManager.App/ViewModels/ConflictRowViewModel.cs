using CommunityToolkit.Mvvm.Input;
using SimsModManager.Core.Data;
using SimsModManager.Core.Problems;

namespace SimsModManager.App.ViewModels;

/// <summary>One group of packages that override each other: who, how much they share, and two ways to settle it.</summary>
public sealed partial class ConflictRowViewModel : ViewModelBase
{
    private readonly ProblemsViewModel _owner;

    internal ConflictRowViewModel(ProblemsViewModel owner, ConflictGroup group, IReadOnlyDictionary<long, LibraryItem> items)
    {
        _owner = owner;
        Group = group;

        var names = group.Files.Select(f => Path.GetFileNameWithoutExtension(f.RelativePath)).ToList();
        FilesText = names.Count <= 2 ? string.Join(" ↔ ", names) : $"{names[0]} ↔ {names[1]} ↔ {names.Count - 2} more";

        var shared = group.Keys.Count == 1 ? "1 shared resource" : $"{group.Keys.Count:N0} shared resources";
        var types = string.Join(", ", group.Keys.Select(k => InSentence(Labels.ResourceTypeName(k.Type))).Distinct().Order(StringComparer.Ordinal).Take(3));
        var creators = group.Files.Select(f => items.GetValueOrDefault(f.Id)?.Creator?.Key).Distinct().ToList();
        DetailText = $"{shared} · {types}" + (creators is [{ } _] ? " · same creator" : "");

        DisableOptions = [.. group.Files.Select(f => new ConflictFileOption(this, f))];
    }

    public ConflictGroup Group { get; }
    public string FilesText { get; }
    public string DetailText { get; }
    public string ToolTip => string.Join("\n", Group.Files.Select(f => f.RelativePath));
    public IReadOnlyList<ConflictFileOption> DisableOptions { get; }

    [RelayCommand]
    private void Dismiss() => _owner.RequestDismiss(Group);

    internal void Disable(IndexedFile file) => _owner.RequestDisable(file);

    /// <summary>"Object tuning" → "object tuning" inside a sentence; names with inner capitals ("SimData", "CAS part") stay.</summary>
    private static string InSentence(string label)
    {
        var firstWord = label.Split(' ')[0];
        return firstWord.Skip(1).Any(char.IsUpper) ? label : char.ToLowerInvariant(label[0]) + label[1..];
    }
}
