using SimsModManager.Core.Game;

namespace SimsModManager.Core.Organizing;

/// <summary>
/// The organize screen's choices: the template, and its rules checklist (mockup frame 02). The script rules are
/// always on, so they aren't options. <paramref name="MaxPackageDepth"/> is the library's Resource.cfg limit.
/// </summary>
public sealed record OrganizeOptions(
    FolderTemplate Template,
    int MaxPackageDepth = ResourceCfg.DefaultMaxPackageDepth,
    bool UnknownCreatorFolder = true,
    bool MoveTrayFiles = true);
