using SimsModManager.Core.Data;
using SimsModManager.Core.Problems;

namespace SimsModManager.App.ViewModels;

/// <summary>
/// Everything the Problems page shows, gathered by the shell after each load: the files, the "Fix all" plans
/// (already checked against the Organize rules), the conflicts the user hasn't dismissed, and the duplicates count.
/// </summary>
public sealed record ProblemsSnapshot(
    IReadOnlyList<LibraryItem> Items,
    FixPlan ScriptsUp,
    FixPlan PackagesUp,
    FixPlan TrayFiles,
    IReadOnlyList<IndexedFile> Damaged,
    IReadOnlyList<ConflictGroup> Conflicts,
    int DuplicateGroups,
    int DuplicateFiles,
    long DuplicateBytes,
    int MaxPackageDepth,
    DateTime? LastScanUtc);
