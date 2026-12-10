using SimsModManager.Core.Files;
using SimsModManager.Core.Packages;
using SimsModManager.TestKit;

namespace SimsModManager.Core.Tests.Packages;

/// <summary>
/// Reading a file must never block the journal: the details pane, a thumbnail or a check may still be reading the
/// package the user just picked when they press Delete. (A test may move files directly; app code never does.)
/// </summary>
public sealed class PackageFileTests : IDisposable
{
    private readonly TempDirectory _temp = new();

    public void Dispose() => _temp.Dispose();

    [Fact]
    public async Task APackageBeingRead_CanStillBeMoved()
    {
        var path = Path.Combine(_temp.Path, "a.package");
        await new PackageBuilder().AddCasPart(bodyType: 2).SaveAsync(path);

        var opened = await PackageFile.OpenReadAsync(path);
        await using (opened)
        {
            Assert.NotEmpty(await opened.Package.GetKeysAsync());
            File.Move(path, Path.Combine(_temp.Path, "b.package"));
        }

        Assert.True(File.Exists(Path.Combine(_temp.Path, "b.package")));
    }

    [Fact]
    public async Task AFileBeingHashed_CanStillBeMoved()
    {
        var path = Path.Combine(_temp.Path, "a.package");
        await new PackageBuilder().AddCasPart(bodyType: 2).SaveAsync(path);

        var stream = ContentHasher.OpenRead(path);
        await using (stream)
        {
            File.Move(path, Path.Combine(_temp.Path, "b.package"));
        }

        Assert.True(File.Exists(Path.Combine(_temp.Path, "b.package")));
    }
}
