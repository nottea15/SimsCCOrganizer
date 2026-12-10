namespace SimsModManager.App.ViewModels;

/// <summary>Two cards side by side: the page's grid rows, so cards in one row share its height as in the design.</summary>
public sealed record ProblemCardRow(IReadOnlyList<ProblemCardViewModel> Cards);
