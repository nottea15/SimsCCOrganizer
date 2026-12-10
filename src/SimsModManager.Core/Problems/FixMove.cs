namespace SimsModManager.Core.Problems;

/// <summary>One file a fix moves, root-relative ("Mods\SCRIPTS\old\x.ts4script" → "Mods\SCRIPTS\x.ts4script"), for the preview.</summary>
public sealed record FixMove(string From, string To);
