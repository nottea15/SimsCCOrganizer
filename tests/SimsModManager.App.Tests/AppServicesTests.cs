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
            .AddCcOrganizer(dbPath, () => null, temp.Combine("thumbs"))
            .BuildServiceProvider(new ServiceProviderOptions { ValidateOnBuild = true, ValidateScopes = true }))
        {
            Assert.NotNull(services.GetRequiredService<MainWindowViewModel>());
            Assert.Equal(Path.GetFullPath(dbPath), services.GetRequiredService<Database>().FilePath);
            Assert.Same(services.GetRequiredService<Database>(), services.GetRequiredService<Database>());
            Assert.Same(services.GetRequiredService<MainWindowViewModel>(), services.GetRequiredService<MainWindowViewModel>());

            // The shell's panes are the container's singletons, so other services see the same instances.
            var shell = services.GetRequiredService<MainWindowViewModel>();
            Assert.Same(services.GetRequiredService<LibraryViewModel>(), shell.Library);
            Assert.Same(services.GetRequiredService<SidebarViewModel>(), shell.Sidebar);
            Assert.Same(services.GetRequiredService<DetailsViewModel>(), shell.Details);
        }
    }
}
