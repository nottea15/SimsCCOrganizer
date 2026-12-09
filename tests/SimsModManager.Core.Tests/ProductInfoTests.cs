namespace SimsModManager.Core.Tests;

public sealed class ProductInfoTests
{
    [Fact]
    public void Name_IsSet() => Assert.Equal("CC Organizer", ProductInfo.Name);
}
