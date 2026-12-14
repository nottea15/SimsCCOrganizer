using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using SimsModManager.Core.Creators;

namespace SimsModManager.App.ViewModels;

/// <summary>
/// A group of unattributed files in the review's Unknown panel ("PC-*", "folder “iStudy”"): who the detector
/// suggests and how sure it is, and the moves: "Move to {suggestion}", "Move to…" (any creator, an existing one or a
/// new one, with or without a rule for later scans), "Open" (its files), and a tick box for moving several at once.
/// </summary>
public sealed partial class UnknownClusterViewModel(UnknownCluster cluster, CreatorReviewViewModel owner) : ViewModelBase
{
    public UnknownCluster Cluster { get; } = cluster;
    public string Label => Cluster.Label;

    public string CountText => (Cluster.Files.Count == 1 ? "1 file" : $"{Cluster.Files.Count.ToString("N0", CultureInfo.CurrentCulture)} files")
        + (Cluster.Kinds.Count == 0 ? "" : " · " + string.Join(", ", Cluster.Kinds.Select(owner.Names.Tag)));

    public bool HasSuggestion => Cluster.Suggestion is not null;
    public bool HasNoSuggestion => !HasSuggestion;

    /// <summary>Why the suggestion: "folder name", "same zip as Peachy's files", "naming".</summary>
    public string SuggestionWhy => Cluster.SuggestionSignal switch
    {
        CreatorSignal.SameArchive => $"same zip as {Cluster.Suggestion}'s files",
        CreatorSignal.Folder => "folder name",
        CreatorSignal.ArchiveName => "zip name",
        _ => "naming",
    };

    /// <summary>The same confidence badge as a creator's row: a bar and a percentage.</summary>
    public double Fill => Cluster.SuggestionPercent / 100.0;
    public string PercentText => $"{Cluster.SuggestionPercent}%";
    public bool IsMid => Cluster.SuggestionPercent is >= 50 and < Labels.HighConfidencePercent;
    public bool IsLow => Cluster.SuggestionPercent < 50;

    /// <summary>A suggestion "Tick ≥ 85%" ticks.</summary>
    public bool IsSure => HasSuggestion && Cluster.SuggestionPercent >= Labels.HighConfidencePercent;

    public string MoveToSuggestionText => $"Move to {Cluster.Suggestion}";

    /// <summary>A rule can claim the group ("files starting PC_", "folder iStudy"): the picker offers to save one.</summary>
    public bool CanMakeRule => Cluster is { RuleKind: not null, RulePattern: not null };

    public string RuleText => Cluster.RuleKind == CreatorRuleKind.Folder
        ? $"Make a rule: files in folder “{Cluster.RulePattern}” go here in later scans too"
        : $"Make a rule: files starting “{Cluster.RulePattern}” go here in later scans too";

    /// <summary>Ticked, for the panel's "Move N groups" bar.</summary>
    [ObservableProperty]
    public partial bool IsChecked { get; set; }

    partial void OnIsCheckedChanged(bool value) => owner.OnClusterChecked(this, value);

    /// <summary>"Move to {suggestion}": with a rule when one can claim the group, so later downloads follow.</summary>
    [RelayCommand]
    private Task MoveToSuggestionAsync() =>
        Cluster.Suggestion is { } suggestion ? owner.MoveClustersAsync([this], suggestion, makeRule: true) : Task.CompletedTask;

    [RelayCommand]
    private void MoveTo() => owner.OpenMoveClusters([this]);

    /// <summary>Shows the group's files in the panel, to tick some of them.</summary>
    [RelayCommand]
    private void Open() => owner.OpenCluster(this);
}
