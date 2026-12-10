using System.Globalization;
using Avalonia.Media;

namespace SimsModManager.App.ViewModels;

/// <summary>
/// One row of the virtualized library list. Avalonia has no virtualizing wrap panel with group headers, so the
/// grouped grid is flattened into rows: a header per group, then rows of up to N cards. Only the rows on screen
/// get controls, which keeps 20k items smooth.
/// </summary>
public abstract class LibraryRow
{
    /// <summary>Called by the view when the row's controls are created or recycled. Cards load thumbnails then.</summary>
    public virtual void Realize()
    {
    }

    public virtual void Unrealize()
    {
    }
}

public sealed class GroupHeaderRow(LibraryGroup group, LibraryViewModel owner, bool isFirst) : LibraryRow
{
    public LibraryGroup Group { get; } = group;
    public LibraryViewModel Owner { get; } = owner;
    public string Title => Group.Title;

    /// <summary>The first header sits flush with the top; later ones get space above to separate the groups.</summary>
    public bool IsFirst { get; } = isFirst;

    public string CountText => Group.Items.Count == 1 ? "1 item" : $"{Group.Items.Count.ToString("N0", CultureInfo.CurrentCulture)} items";

    public bool IsCreatorGroup => Group.Kind == GroupBy.Creator;
    public bool IsUnknownCreator => IsCreatorGroup && Group.Key.Length == 0;
    public string Initials => IsUnknownCreator ? "?" : Labels.Initials(Group.Title);
    public Color AvatarColor => IsUnknownCreator ? Labels.UnknownCreatorColor : Labels.AvatarColor(Group.Key);

    /// <summary>How sure the detector is about this creator: the average over the group's files ("● 92% confident").</summary>
    public int? ConfidencePercent { get; } = group.Kind == GroupBy.Creator && group.Key.Length > 0 && group.Items.Count > 0
        ? (int)Math.Round(group.Items.Average(i => i.Creator?.Confidence ?? 0) * 100, MidpointRounding.AwayFromZero)
        : null;

    public string? ConfidenceText => ConfidencePercent is { } p ? $"● {p}% confident" : null;
    public bool IsMidConfidence => ConfidencePercent < Labels.HighConfidencePercent;
}

public sealed class CardRow(IReadOnlyList<CardViewModel> cards, int columns) : LibraryRow
{
    public IReadOnlyList<CardViewModel> Cards { get; } = cards;

    /// <summary>Cards per row. The last row of a group may hold fewer cards but keeps the same column width.</summary>
    public int Columns { get; } = columns;

    public override void Realize()
    {
        foreach (var card in Cards)
        {
            card.Realize();
        }
    }

    public override void Unrealize()
    {
        foreach (var card in Cards)
        {
            card.Unrealize();
        }
    }
}
