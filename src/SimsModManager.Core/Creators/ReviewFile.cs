using SimsModManager.Core.Classification;
using SimsModManager.Core.Files;

namespace SimsModManager.Core.Creators;

/// <summary>One file as the creator review sees it: where it is, where it came from, and what the detector made of it.</summary>
public sealed record ReviewFile(string RelativePath, ZoneInfo? Zone, CreatorMatch? Match, FileClassification Classification);
