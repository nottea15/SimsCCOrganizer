namespace SimsModManager.Core.Game;

/// <summary>
/// Reads Mods\Resource.cfg, which tells the game how many folder levels deep to load .package files.
/// Each level is a line like <c>PackedFile */*/*.package</c>; the number of "*/" segments is the depth.
/// </summary>
public static class ResourceCfg
{
    /// <summary>Depth the game ships with when Resource.cfg is missing or unreadable.</summary>
    public const int DefaultMaxPackageDepth = 5;

    /// <summary>Script mods (.ts4script) only load at most this many folders below Mods. Not configurable.</summary>
    public const int MaxScriptDepth = 1;

    public static int ParseMaxPackageDepth(string content)
    {
        var max = -1;
        foreach (var rawLine in content.Split('\n'))
        {
            var line = rawLine.Trim();
            if (!line.StartsWith("PackedFile", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            var pattern = line["PackedFile".Length..].Trim();
            var depth = CountOccurrences(pattern.Replace('\\', '/'), "*/");
            max = Math.Max(max, depth);
        }

        return max >= 0 ? max : DefaultMaxPackageDepth;
    }

    public static async Task<int> ReadMaxPackageDepthAsync(GamePaths paths, CancellationToken ct = default)
    {
        if (!File.Exists(paths.ResourceCfg))
        {
            return DefaultMaxPackageDepth;
        }

        try
        {
            var content = await File.ReadAllTextAsync(paths.ResourceCfg, ct).ConfigureAwait(false);
            return ParseMaxPackageDepth(content);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // A locked or protected Resource.cfg must not abort the scan; the game default is the safe guess.
            return DefaultMaxPackageDepth;
        }
    }

    private static int CountOccurrences(string text, string token)
    {
        var count = 0;
        for (var i = text.IndexOf(token, StringComparison.Ordinal); i >= 0; i = text.IndexOf(token, i + token.Length, StringComparison.Ordinal))
        {
            count++;
        }

        return count;
    }
}
