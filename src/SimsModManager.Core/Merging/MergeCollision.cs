using SimsModManager.Core.Data;
using SimsModManager.Core.Packages;

namespace SimsModManager.Core.Merging;

/// <summary>A resource more than one selected package holds; <paramref name="Winner"/> is the copy a merge would keep.</summary>
public sealed record MergeCollision(Tgi Key, IReadOnlyList<IndexedFile> Files, IndexedFile Winner);
