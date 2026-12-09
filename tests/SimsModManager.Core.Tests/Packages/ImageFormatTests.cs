using SimsModManager.Core.Packages;
using SimsModManager.TestKit;

namespace SimsModManager.Core.Tests.Packages;

public sealed class ImageFormatTests
{
    [Fact]
    public void Png_SizeComesFromTheHeader()
    {
        Assert.True(ImageFormat.TryGetSize(TestImages.Png(300, 200, 1, 2, 3), out var width, out var height));
        Assert.Equal((300, 200), (width, height));
    }

    [Fact]
    public void TranslucentJpeg_SizeComesFromTheFrameHeader_PastItsAlphaBlock()
    {
        Assert.True(ImageFormat.TryGetSize(TestImages.TranslucentJpeg(64, 48, 1, 2, 3), out var width, out var height));
        Assert.Equal((64, 48), (width, height));
    }

    [Theory]
    [InlineData(new byte[0])]
    [InlineData(new byte[] { 1, 2, 3, 4 })]
    [InlineData(new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 0, 0 })] // PNG cut off before its size
    [InlineData(new byte[] { 0xFF, 0xD8, 0xFF, 0xE0, 0x00, 0x40 })] // a JPEG segment claiming more than there is
    [InlineData(new byte[] { 0xFF, 0xD8, 0xFF, 0xDA, 0x00, 0x02, 0xFF, 0xD9 })] // scan data before any frame header
    public void Garbage_HasNoSize(byte[] data) => Assert.False(ImageFormat.TryGetSize(data, out _, out _));
}
