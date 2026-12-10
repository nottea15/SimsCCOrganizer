namespace SimsModManager.Core.Files;

/// <summary>
/// The "mark of the web" Windows keeps in a file's <c>Zone.Identifier</c> stream. <see cref="HostUrl"/> is where a
/// browser downloaded it from; <see cref="ReferrerUrl"/> is the page that linked it, or, for files Explorer
/// extracted from a zip, the zip's own path on disk (then there is no host). Both are untrusted text.
/// </summary>
public sealed record ZoneInfo(string? HostUrl, string? ReferrerUrl);
