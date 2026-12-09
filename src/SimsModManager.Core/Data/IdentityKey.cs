namespace SimsModManager.Core.Data;

/// <summary>
/// The case-insensitive identity of a path or name, as stored in the <c>*_key</c> columns.
/// Windows treats file names as case-insensitive for all of Unicode ("ВОЛОСЫ" = "волосы"), but SQLite's NOCASE
/// only folds A-Z. So the key is computed here, in .NET, and SQLite compares keys byte for byte.
/// </summary>
internal static class IdentityKey
{
    public static string Of(string value) => value.ToUpperInvariant();
}
