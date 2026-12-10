using System.Text;

namespace SimsModManager.Core.Files;

/// <summary>
/// Reads the <c>Zone.Identifier</c> NTFS alternate data stream: a hidden second "file" attached to a file, opened
/// as <c>path:Zone.Identifier</c>. Browsers write it on download, and Explorer copies it onto files it extracts
/// from a downloaded zip. Windows only; elsewhere, and on FAT/exFAT drives, there is never one.
/// </summary>
public static class ZoneIdentifierReader
{
    /// <summary>Real streams are a few hundred bytes. The content is untrusted, so read no more than this.</summary>
    public const int MaxBytes = 4096;

    /// <summary>Longer values are cut: a URL is only used for its host and first path segments.</summary>
    public const int MaxUrlLength = 2048;

    /// <summary>The file's zone info, or null when it has none (or it can't be read: that is never an error).</summary>
    public static ZoneInfo? TryRead(string path)
    {
        if (!OperatingSystem.IsWindows())
        {
            return null;
        }

        try
        {
            using var stream = new FileStream(path + ":Zone.Identifier", FileMode.Open, FileAccess.Read,
                FileShare.ReadWrite | FileShare.Delete, bufferSize: 1);
            var buffer = new byte[MaxBytes];
            var read = stream.ReadAtLeast(buffer, MaxBytes, throwOnEndOfStream: false);
            return Parse(Encoding.UTF8.GetString(buffer, 0, read));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or NotSupportedException or ArgumentException)
        {
            return null; // no stream (FileNotFound), a file system without streams, or a path Windows rejects
        }
    }

    /// <summary>Parses the stream's INI-style text ("[ZoneTransfer]", "ZoneId=3", "HostUrl=…", "ReferrerUrl=…").</summary>
    public static ZoneInfo? Parse(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        string? host = null, referrer = null;
        foreach (var raw in text.Split('\n'))
        {
            var line = raw.Trim();
            if (line.StartsWith("HostUrl=", StringComparison.OrdinalIgnoreCase))
            {
                host = Clean(line["HostUrl=".Length..]);
            }
            else if (line.StartsWith("ReferrerUrl=", StringComparison.OrdinalIgnoreCase))
            {
                referrer = Clean(line["ReferrerUrl=".Length..]);
            }
        }

        return host is null && referrer is null ? null : new ZoneInfo(host, referrer);
    }

    private static string? Clean(string value)
    {
        value = value.Trim().TrimStart('﻿');

        // "about:internet" is what some browsers write when they don't know the source: no information.
        if (value.Length == 0 || value.StartsWith("about:", StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        return value.Length > MaxUrlLength ? value[..MaxUrlLength] : value;
    }
}
