namespace SimsModManager.Core.Organizing;

/// <summary>
/// One file organize moves, for the preview: root-relative <paramref name="From"/> and <paramref name="To"/>
/// ("Mods\new stuff\a.package" → "Mods\Create-a-Sim\simsTrouble\a.package"). <paramref name="Renamed"/> when the
/// name was taken there and it got a number ("a (2).package").
/// </summary>
public sealed record OrganizeMove(OrganizeItem Item, string From, string To, MoveReason Reason, bool Renamed);
