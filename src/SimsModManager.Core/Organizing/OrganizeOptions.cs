using SimsModManager.Core.Categories;
using SimsModManager.Core.Game;
using SimsModManager.Core.Locking;

namespace SimsModManager.Core.Organizing;

/// <summary>
/// The organize screen's choices: the template, and its rules checklist (mockup frame 02). The script rules are
/// always on, so they aren't options. <paramref name="MaxPackageDepth"/> is the library's Resource.cfg limit.
/// </summary>
public sealed record OrganizeOptions(
    FolderTemplate Template,
    int MaxPackageDepth = ResourceCfg.DefaultMaxPackageDepth,
    bool UnknownCreatorFolder = true,
    bool MoveTrayFiles = true)
{
    /// <summary>What the user locked: locked files never move, locked folders are never removed (files may still move in).</summary>
    public LockSet Locks { get; init; } = LockSet.Empty;

    /// <summary>The library's category names (renames included): what {Category}, {Cat} and {Subcategory} become.</summary>
    public CategoryCatalog Categories { get; init; } = CategoryCatalog.Default;
}
