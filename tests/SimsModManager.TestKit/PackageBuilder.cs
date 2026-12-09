using System.Buffers.Binary;
using System.Text;
using LlamaLogic.Packages;
using LlamaLogic.Packages.Models;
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

    /// <summary>A CAS part and its thumbnail (same instance, as in real CC).</summary>
    /// <param name="bodyType">The game's body type number (2 = hair, 6 = top…).</param>
    /// <param name="instance">Pass one to force a conflict with another package; unique by default.</param>
    /// <param name="version">CASP format version, to test the reader across game versions.</param>
    /// <param name="titleKey">String-table key of the in-game name (pair it with <see cref="AddStringTable"/>).</param>
    /// <param name="thumbnail">Thumbnail bytes (e.g. <see cref="TestImages"/>); by default a fake that doesn't decode.</param>
    public PackageBuilder AddCasPart(
        int bodyType, ulong? instance = null, uint version = CasPartWriter.CurrentVersion, uint titleKey = 0, byte[]? thumbnail = null)
    {
        var id = instance ?? NextInstance();
        return Add(ResourceTypes.CasPart, 0, id, CasPartWriter.Write(bodyType, version, titleKey: titleKey))
            .Add(ResourceTypes.CasPartThumbnail, 0, id, thumbnail ?? FakeImage());
    }

    /// <summary>A Build/Buy object: definition, catalog entry, tuning and thumbnail, all with one instance.</summary>
    /// <param name="instance">Pass one to force a conflict with another package; unique by default.</param>
    /// <param name="nameKey">String-table key of the in-game name (pair it with <see cref="AddStringTable"/>).</param>
    /// <param name="thumbnail">Thumbnail bytes (e.g. <see cref="TestImages"/>); by default a fake that doesn't decode.</param>
    public PackageBuilder AddObject(ulong? instance = null, uint nameKey = 0, byte[]? thumbnail = null)
    {
        var id = instance ?? NextInstance();
        return Add(ResourceTypes.ObjectDefinition, 0, id, Filler("OBJD"))
            .Add(ResourceTypes.ObjectCatalog, 0, id, ObjectCatalog(nameKey))
            .Add((uint)ResourceType.ObjectTuning, 0, id, Xml("<I c=\"Object\" i=\"object\" />"))
            .Add(ResourceTypes.BuyBuildThumbnail, 0, id, thumbnail ?? FakeImage());
    }

    public PackageBuilder AddTuning(ulong? instance = null, string creatorPrefix = "synthetic") =>
        Add((uint)ResourceType.InteractionTuning, 0, instance, Xml($"<I c=\"SuperInteraction\" n=\"{creatorPrefix}:Interaction\" />"))
            .Add(ResourceTypes.SimData, 0, instance, Filler("DATA"));

    public PackageBuilder AddClip(ulong? instance = null) =>
        Add(ResourceTypes.Clip, 0, instance, Filler("CLIP"));

    /// <summary>
    /// A real string table holding <paramref name="strings"/> (key → text). Its instance starts with the
    /// <paramref name="locale"/> byte, as in the game: 0x00 is English.
    /// </summary>
    public PackageBuilder AddStringTable(IReadOnlyDictionary<uint, string>? strings = null, byte locale = 0, ulong? instance = null)
    {
        var table = new StringTableModel();
        foreach (var (key, text) in strings ?? new Dictionary<uint, string>())
        {
            table.Set(key, text);
        }

        var id = instance ?? (((ulong)locale << 56) | (NextInstance() & 0x00FF_FFFF_FFFF_FFFF));
        return Add(ResourceTypes.StringTable, 0, id, table.Encode().ToArray());
    }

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

    /// <summary>COBJ header as ObjectCatalogReader reads it: version, common block version, name key, then filler.</summary>
    private static byte[] ObjectCatalog(uint nameKey)
    {
        var data = new byte[64];
        BinaryPrimitives.WriteUInt32LittleEndian(data, 25);
        BinaryPrimitives.WriteUInt32LittleEndian(data.AsSpan(4), 11);
        BinaryPrimitives.WriteUInt32LittleEndian(data.AsSpan(8), nameKey);
        return data;
    }

    private static byte[] FakeImage() => [0xFF, 0xD8, 0xFF, 0xE0, .. new byte[60]];
}
