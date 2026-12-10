using SimsModManager.Core.Creators;
using SimsModManager.Core.Files;
using SimsModManager.Core.Packages;

namespace SimsModManager.ScanCli;

/// <summary>
/// For each .package under a path: the detected creator (with confidence and evidence), the in-game name and the thumbnail format. Used to check the
/// on-demand readers against real CC; reads only, never writes.
/// </summary>
internal static class DetailsReport
{
    public static async Task<int> PrintAsync(TextWriter output, string path)
    {
        var files = File.Exists(path)
            ? [path]
            : Directory.Exists(path)
                ? Directory.EnumerateFiles(path, "*.package", SearchOption.AllDirectories).ToList()
                : [];

        if (files.Count == 0)
        {
            Console.Error.WriteLine($"No .package files at {path}");
            return 2;
        }

        // Detected over all the files at once, as the library does: shared names and same-zip groups need them all.
        var root = File.Exists(path) ? Path.GetDirectoryName(Path.GetFullPath(path)) ?? "" : path;
        var creators = CreatorDetector.Detect([.. files.Select(f => new CreatorInput(Path.GetRelativePath(root, f), ZoneIdentifierReader.TryRead(f)))]);

        int named = 0, withThumbnail = 0;
        for (var i = 0; i < files.Count; i++)
        {
            var file = files[i];
            string title, thumbnail;
            try
            {
                var name = await PackageDetailsReader.ReadTitleAsync(file);
                var image = await PackageDetailsReader.ReadThumbnailAsync(file);
                named += name is null ? 0 : 1;
                withThumbnail += image is null ? 0 : 1;
                title = name ?? "(no name)";
                thumbnail = image is null ? "none"
                    : $"{(ImageFormat.IsPng(image) ? "PNG" : ImageFormat.IsJpeg(image) ? "JPEG" : "unknown")} {image.Length / 1024.0:0.#} KB";
            }
            catch (Exception e)
            {
                title = $"(error: {e.Message})";
                thumbnail = "-";
            }

            var creator = creators[i] is { } c
                ? $"{c.Name} {c.Percent}%{(c.IsConfident ? "" : " (suggestion)")} from {string.Join(", ", c.Evidence.Select(e => $"{e.Signal}: {e.Detail}"))}"
                : "?";
            await output.WriteLineAsync($"{Path.GetFileName(file)}\n    name: {title}\n    creator: {creator}\n    thumbnail: {thumbnail}");
        }

        await output.WriteLineAsync($"\n{files.Count} packages: {named} named, {withThumbnail} with a thumbnail");
        return 0;
    }
}
