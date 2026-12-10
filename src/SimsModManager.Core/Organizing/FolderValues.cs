using SimsModManager.Core.Classification;

namespace SimsModManager.Core.Organizing;

/// <summary>
/// What a folder pattern can say about one file. <paramref name="Creator"/> is null when the planner has no
/// creator to give: that level is then left out (or the planner passes <see cref="FolderNames.UnknownCreator"/>).
/// </summary>
public sealed record FolderValues(Category Category, CasSubcategory? Subcategory, string? Creator);
