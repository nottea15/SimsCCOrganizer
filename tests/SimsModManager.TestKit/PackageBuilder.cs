using System.Text;
using LlamaLogic.Packages;
using SimsModManager.Core.Packages;

namespace SimsModManager.TestKit;

/// <summary>
/// Fluent builder for synthetic .package files with exactly the resources a test needs:
/// <c>await new PackageBuilder().AddCasPart(bodyType: 2).AddStringTable().SaveAsync(path);</c>
/// Uses LlamaLogic to write a real DBPF file, so Core reads it through the same code path as real CC.
/// </summary>
public sealed class PackageBuilder
{
    private static long _nextInstance = 0x1000;
    private readonly List<(ResourceKey Key, byte[] Content)> _resources = [];

    /// <summary>Unique instance IDs across the test run, unless a test passes its own to force a conflict.</summary>
    public static ulong NextInstance() => (ulong)Interlocked.Increment(ref _nextInstance);

    public PackageBuilder AddCasPart(int bodyType, ulong? instance = null, uint version = CasPartWriter.CurrentVersion) =>
        Add(ResourceTypes.CasPart, 0, instance, CasPartWriter.Write(bodyType, version))
            .Add(ResourceTypes.CasPartThumbnail, 0, instance, FakeImage());

    public PackageBuilder AddObject(ulong? instance = null)
    {
        var id = instance ?? NextInstance();
        return Add(ResourceTypes.ObjectDefinition, 0, id, Filler("OBJD"))
            .Add(ResourceTypes.ObjectCatalog, 0, id, Filler("COBJ"))
            .Add((uint)ResourceType.ObjectTuning, 0, id, Xml("<I c=\"Object\" i=\"object\" />"))
            .Add(ResourceTypes.BuyBuildThumbnail, 0, id, FakeImage());
    }

    public PackageBuilder AddTuning(ulong? instance = null, string creatorPrefix = "synthetic") =>
        Add((uint)ResourceType.InteractionTuning, 0, instance, Xml($"<I c=\"SuperInteraction\" n=\"{creatorPrefix}:Interaction\" />"))
            .Add(ResourceTypes.SimData, 0, instance, Filler("DATA"));

    public PackageBuilder AddClip(ulong? instance = null) =>
        Add(ResourceTypes.Clip, 0, instance, Filler("CLIP"));

    public PackageBuilder AddStringTable(ulong? instance = null) =>
        Add(ResourceTypes.StringTable, 0, instance, Filler("STBL"));

    public PackageBuilder Add(uint type, uint group, ulong? instance, byte[] content)
    {
        _resources.Add((new ResourceKey((ResourceType)type, group, instance ?? NextInstance()), content));
        return this;
    }

    public async Task SaveAsync(string path, CancellationToken ct = default)
    {
        var full = Path.GetFullPath(path);
        Directory.CreateDirectory(Path.GetDirectoryName(full) ?? full);
        await using var package = new DataBasePackedFile();
        foreach (var (key, content) in _resources)
        {
            await package.SetAsync(key, content, CompressionMode.ForceOff, ct);
        }

        await package.SaveAsAsync(path, cancellationToken: ct);
    }

    private static byte[] Filler(string tag) => Encoding.ASCII.GetBytes(tag + new string('.', 60));

    private static byte[] Xml(string body) => Encoding.UTF8.GetBytes($"<?xml version=\"1.0\" encoding=\"utf-8\"?>{body}");

    private static byte[] FakeImage() => [0xFF, 0xD8, 0xFF, 0xE0, .. new byte[60]];
}
