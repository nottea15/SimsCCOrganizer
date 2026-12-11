using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using SimsModManager.Core.Creators;

namespace SimsModManager.App.ViewModels;

/// <summary>
/// A group of unattributed files in the review's Unknown panel ("PC-*", "folder “iStudy”"), with the detector's
/// suggestion ("Assign to …") and the rule that would claim them ("Create rule").
/// </summary>
public sealed partial class UnknownClusterViewModel(UnknownCluster cluster, CreatorReviewViewModel owner) : ViewModelBase
{
    public UnknownCluster Cluster { get; } = cluster;
    public string Label => Cluster.Label;

    public string CountText => (Cluster.Files.Count == 1 ? "1 file" : $"{Cluster.Files.Count.ToString("N0", CultureInfo.CurrentCulture)} files")
        + (Cluster.Kinds.Count == 0 ? "" : " · " + string.Join(", ", Cluster.Kinds.Select(owner.Names.Tag)));

    public bool HasSuggestion => Cluster.Suggestion is not null;

    public string SuggestionText => Cluster.SuggestionSignal switch
    {
        CreatorSignal.SameArchive => $"Same zip as {Cluster.Suggestion}'s files?",
        CreatorSignal.Folder => $"In a folder named {Cluster.Suggestion} ({Cluster.SuggestionPercent}%)",
        CreatorSignal.ArchiveName => $"From a zip named after {Cluster.Suggestion} ({Cluster.SuggestionPercent}%)",
        _ => $"Matches {Cluster.Suggestion} naming {Cluster.SuggestionPercent}%",
    };

    public string AssignText => $"Assign to {Cluster.Suggestion}";

    public bool CanCreateRule => Cluster.RuleKind is not null;

    public string RuleLabel => Cluster.RuleKind == CreatorRuleKind.Folder ? "Folder" : "File name prefix";

    public string CreateRuleText => $"Create rule · {Cluster.Files.Count.ToString("N0", CultureInfo.CurrentCulture)} files";

    [ObservableProperty]
    public partial bool IsCreatingRule { get; set; }

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(CreateRuleCommand))]
    public partial string NewCreatorName { get; set; } = "";

    [RelayCommand]
    private Task AssignAsync() => owner.AssignAsync(this);

    [RelayCommand]
    private void StartRule()
    {
        NewCreatorName = Cluster.Suggestion ?? "";
        IsCreatingRule = true;
    }

    [RelayCommand(CanExecute = nameof(CanSaveRule))]
    private Task CreateRuleAsync() => owner.CreateRuleAsync(this, NewCreatorName.Trim());

    private bool CanSaveRule() => !string.IsNullOrWhiteSpace(NewCreatorName);
}
