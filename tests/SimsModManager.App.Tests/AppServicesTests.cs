using Microsoft.Extensions.DependencyInjection;
using SimsModManager.App.ViewModels;
using SimsModManager.Core.Data;
using SimsModManager.TestKit;

namespace SimsModManager.App.Tests;

public sealed class AppServicesTests
{
    [Fact]
    public void Container_CanBuildEverything_TheAppAsksFor()
    {
        using var temp = new TempDirectory();
        var dbPath = temp.Combine("index.db");

        // ValidateOnBuild: fails here, not at app start, if any registered service has a dependency nobody provides.
        using (var services = new ServiceCollection()
            .AddCcOrganizer(dbPath, () => null)
            .BuildServiceProvider(new ServiceProviderOptions { ValidateOnBuild = true, ValidateScopes = true }))
        {
            Assert.NotNull(services.GetRequiredService<MainWindowViewModel>());
            Assert.Equal(Path.GetFullPath(dbPath), services.GetRequiredService<Database>().FilePath);
            Assert.Same(services.GetRequiredService<Database>(), services.GetRequiredService<Database>());
            Assert.Same(services.GetRequiredService<MainWindowViewModel>(), services.GetRequiredService<MainWindowViewModel>());
        }
    }
}
