using SimsModManager.Core.Files;

namespace SimsModManager.Core.Creators;

/// <summary>What the detector looks at for one file: its path relative to Mods (or Mods_Disabled) and its zone info.</summary>
public sealed record CreatorInput(string RelativePath, ZoneInfo? Zone = null);
