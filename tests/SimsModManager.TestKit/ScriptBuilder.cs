using System.IO.Compression;

namespace SimsModManager.TestKit;

/// <summary>Writes a fake .ts4script: a ZIP whose entries look like compiled Python modules (contents are junk bytes).</summary>
public static class ScriptBuilder
{
    public static void Save(string path, params string[] modules)
    {
        var full = Path.GetFullPath(path);
        Directory.CreateDirectory(Path.GetDirectoryName(full) ?? full);
        using var zip = ZipFile.Open(path, ZipArchiveMode.Create);
        foreach (var module in modules.Length > 0 ? modules : ["synthetic_mod"])
        {
            foreach (var file in new[] { "__init__.pyc", "main.pyc" })
            {
                var entry = zip.CreateEntry($"{module}/{file}");
                using var stream = entry.Open();
                stream.Write([0x6F, 0x0D, 0x0D, 0x0A, 0, 0, 0, 0]); // .pyc-like magic header, nothing executable
            }
        }
    }
}
