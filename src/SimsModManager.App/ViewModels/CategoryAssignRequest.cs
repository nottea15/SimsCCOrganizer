using SimsModManager.Core.Categories;

namespace SimsModManager.App.ViewModels;

/// <summary>
/// Put files in a category (Feature D): an existing one (<paramref name="Key"/>), a new category of the user's own
/// (<paramref name="NewName"/>), or, with neither, back in what was detected.
/// </summary>
public sealed record CategoryAssignRequest(IReadOnlyList<long> FileIds, CategoryKey? Key, string? NewName = null);
