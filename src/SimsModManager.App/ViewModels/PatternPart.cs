namespace SimsModManager.App.ViewModels;

/// <summary>A piece of a template's pattern as the card shows it (mockup .pattern: tokens green, {Creator} pink).</summary>
public sealed record PatternPart(string Text, bool IsToken, bool IsCreator);
