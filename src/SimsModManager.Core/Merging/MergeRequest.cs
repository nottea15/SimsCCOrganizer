namespace SimsModManager.Core.Merging;

/// <summary>A checked merge and where its file goes: root-relative, e.g. "Mods\CAS\simsTrouble_Hair_merged.package".</summary>
public sealed record MergeRequest(MergeCheck Check, string TargetPath);
