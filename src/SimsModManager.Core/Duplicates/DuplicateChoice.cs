using SimsModManager.Core.Data;

namespace SimsModManager.Core.Duplicates;

/// <summary>The user's decision for one set: <paramref name="Keep"/> stays, the set's other files go to the trash.</summary>
public sealed record DuplicateChoice(DuplicateSet Set, IndexedFile Keep);
