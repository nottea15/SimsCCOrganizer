using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.LogicalTree;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Microsoft.Extensions.Logging.Abstractions;
using SimsModManager.App.Services;
using SimsModManager.App.ViewModels;
using SimsModManager.App.Views;
using SimsModManager.Core.Thumbnails;
using SimsModManager.TestKit;

namespace SimsModManager.App.Tests.Headless;

/// <summary>
/// The screenshots on the landing page (site/images): the real app, rendered headless, on a sample library of
/// synthetic packages with invented creators, so no one's CC is shown. Set SMM_SITE_SHOTS to a folder to save them;
/// without it the test still walks every screen and checks it rendered.
/// </summary>
[Collection("Avalonia")]
public sealed class SiteScreenshots(AvaloniaSession avalonia)
{
    [Fact]
    public Task TheLandingPageScreens_RenderOnASampleLibrary() => avalonia.RunAsync(async () =>
    {
        using var harness = new ShellHarness();
        await CreateSampleLibraryAsync(harness.Game.Mods);
        using var thumbnails = new ThumbnailCache(new ThumbnailStore(harness.Combine("thumbs")), NullLogger<ThumbnailCache>.Instance);
        harness.Thumbnails = thumbnails;
        var shell = harness.CreateShell();
        var window = new MainWindow { DataContext = shell, Width = 1440, Height = 900 };
        window.Show();
        await shell.StartAsync();
        var firstRun = Assert.IsType<FirstRunViewModel>(shell.Overlay);
        Shot(window, "first-run");
        firstRun.FolderPath = harness.Game.Root;
        await firstRun.ScanCommand.ExecuteAsync(null);
        Dispatcher.UIThread.RunJobs();

        // The library, with a card selected and its details.
        await SettleAsync(shell);
        var gown = shell.Library.Rows.OfType<CardRow>().SelectMany(r => r.Cards).First(c => c.Item.FileName == "VelvetCC_evening_gown.package");
        shell.Library.Click(gown, toggle: false, range: false);
        await shell.Details.Loading;
        Dispatcher.UIThread.RunJobs();
        Assert.Contains("Velvet Evening Gown", Texts(window.GetVisualDescendants().OfType<DetailsView>().Single()));
        Shot(window, "library");

        // A header filter, open.
        var creatorChip = window.GetVisualDescendants().OfType<Button>().Single(b => b.DataContext is FilterChipViewModel { Title: "Category" });
        creatorChip.Flyout?.ShowAt(creatorChip);
        shell.Library.CategoryFilter.Options.Single(o => o.Label == "Hair").IsChecked = true;
        await SettleAsync(shell);
        Shot(window, "filters");
        creatorChip.Flyout?.Hide();
        shell.Library.ClearFiltersCommand.Execute(null);
        Dispatcher.UIThread.RunJobs();

        // Problems and duplicates, before organizing fixes some of them.
        shell.Sidebar.Statuses.Single(s => s.Scope.Kind == ScopeKind.Problems).SelectCommand.Execute(null);
        Dispatcher.UIThread.RunJobs();
        Assert.Contains("Script mods too deep", Texts(window.GetVisualDescendants().OfType<ProblemsView>().Single()));
        Shot(window, "problems");

        shell.Sidebar.Statuses.Single(s => s.Scope.Kind == ScopeKind.Duplicates).SelectCommand.Execute(null);
        await Task.Delay(300); // thumbnails decode on the thread pool
        Dispatcher.UIThread.RunJobs();
        Assert.Contains("EXACT COPIES", Texts(window.GetVisualDescendants().OfType<DuplicatesView>().Single()));
        Shot(window, "duplicates");

        // The organize wizard: creators, the before/after preview, done.
        shell.Sidebar.Statuses[0].SelectCommand.Execute(null);
        await shell.OrganizeCommand.ExecuteAsync(null);
        var wizard = Assert.IsType<OrganizeWizardViewModel>(shell.Overlay);
        await wizard.Working;
        Dispatcher.UIThread.RunJobs();
        Assert.Single(window.GetVisualDescendants().OfType<CreatorReviewView>());
        Shot(window, "creator-review");

        wizard.ContinueCommand.Execute(null);
        await wizard.Working;
        Dispatcher.UIThread.RunJobs();
        Assert.Single(window.GetVisualDescendants().OfType<OrganizePreviewView>());
        Shot(window, "organize-preview");

        wizard.Preview.BackupFirst = false;
        wizard.ApplyPlanCommand.Execute(null);
        await wizard.Working;
        Dispatcher.UIThread.RunJobs();
        Assert.Contains("Your Mods folder is organized", window.GetLogicalDescendants().OfType<TextBlock>().Select(t => t.Text));
        Shot(window, "organize-done");
        wizard.CloseCommand.Execute(null);
        await shell.WizardClosing;
        Dispatcher.UIThread.RunJobs();

        // History, with the organize ready to undo.
        shell.Sidebar.Pages[0].SelectCommand.Execute(null);
        Dispatcher.UIThread.RunJobs();
        Assert.True(window.GetVisualDescendants().OfType<HistoryView>().Single().IsEffectivelyVisible);
        Shot(window, "history");

        // The categories screen.
        shell.Sidebar.Categories.Single(e => e.Label == "Hair").EditCommand.Execute(null);
        for (var wait = 0; shell.Overlay is not CategoriesViewModel && wait < 400; wait++)
        {
            await Task.Delay(5); // the names are read from the database first
            Dispatcher.UIThread.RunJobs();
        }

        Assert.Single(window.GetVisualDescendants().OfType<CategoriesView>());
        Shot(window, "categories");
        window.Close();
    });

    /// <summary>
    /// A messy Mods folder like a real player's: CAS and Build/Buy items with pictures and in-game names, script
    /// mods, tuning, poses, files of unknown creators, duplicates, a newer version, and a few problems.
    /// All creators and items are invented.
    /// </summary>
    private static async Task CreateSampleLibraryAsync(string mods)
    {
        (string Path, int BodyType, string Name, (byte, byte, byte) Top, (byte, byte, byte) Bottom, string? Site)[] cas =
        [
            (@"new stuff dec\simsTrouble_WavyBob_Hair.package", 2, "Wavy Bob Hair", (233, 196, 160), (176, 122, 84), "patreon.com/simstrouble"),
            (@"new stuff dec\[PixelPeach] Ribbon Ponytail.package", 2, "Ribbon Ponytail", (92, 64, 51), (46, 30, 24), "pixelpeach.tumblr.com"),
            (@"new stuff dec\VelvetCC_evening_gown.package", 5, "Velvet Evening Gown", (139, 30, 63), (74, 14, 36), "patreon.com/velvetcc"),
            (@"new stuff dec\velvetcc_strappy_heels.package", 8, "Strappy Heels", (230, 190, 170), (190, 140, 120), "patreon.com/velvetcc"),
            (@"hair stuff\luxe_chignon_paris.package", 2, "Chignon Paris", (60, 42, 33), (25, 18, 14), "luxeatelier.tumblr.com"),
            (@"hair stuff\simsTrouble_Curtain_Bangs.package", 2, "Curtain Bangs", (199, 150, 99), (140, 96, 58), "patreon.com/simstrouble"),
            (@"downloads\simsTrouble_Cargo_Pants.package", 7, "Cargo Pants", (120, 128, 98), (80, 88, 64), "patreon.com/simstrouble"),
            (@"downloads\simsTrouble_Ribbon_Crop_Top.package", 6, "Ribbon Crop Top", (246, 214, 222), (226, 170, 186), "patreon.com/simstrouble"),
            (@"downloads\PixelPeach_Chunky_Sneakers.package", 8, "Chunky Sneakers", (245, 245, 240), (200, 205, 214), "pixelpeach.tumblr.com"),
            (@"downloads\PixelPeach_Pearl_Earrings.package", 10, "Pearl Earrings", (250, 246, 236), (214, 204, 186), "pixelpeach.tumblr.com"),
            (@"downloads\luxeAtelier_Knit_Cardigan.package", 6, "Knit Cardigan", (214, 192, 160), (170, 142, 104), "luxeatelier.tumblr.com"),
            (@"downloads\luxeAtelier_Pleated_Skirt.package", 7, "Pleated Skirt", (64, 80, 120), (36, 46, 76), "luxeatelier.tumblr.com"),
            (@"CC\VelvetCC\VelvetCC_Glossy_Lips.package", 29, "Glossy Lips", (232, 120, 140), (190, 70, 96), "patreon.com/velvetcc"),
            (@"CC\VelvetCC\VelvetCC_Satin_Slip_Dress.package", 5, "Satin Slip Dress", (220, 200, 230), (170, 140, 190), "patreon.com/velvetcc"),
            (@"CC\cozyBunnySims\cozyBunnySims_Bunny_Beanie.package", 1, "Bunny Beanie", (250, 220, 230), (232, 180, 196), "cozybunnysims.tumblr.com"),
            (@"CC\cozyBunnySims\cozyBunnySims_Freckles.package", 39, "Soft Freckles", (236, 200, 176), (214, 168, 140), "cozybunnysims.tumblr.com"),
            (@"new hair FINAL.package", 2, "Long Waves", (130, 88, 60), (84, 54, 36), null),
            (@"untitled(3).package", 8, "Ankle Boots", (90, 60, 44), (52, 34, 24), null),
        ];
        foreach (var (path, bodyType, name, top, bottom, site) in cas)
        {
            await new PackageBuilder().AddCasPart(bodyType, titleKey: 0x100, thumbnail: TestImages.Swatch(96, 96, top, bottom))
                .AddStringTable(new Dictionary<uint, string> { [0x100] = name })
                .SaveAsync(Path.Combine(mods, path));
            MarkDownloaded(Path.Combine(mods, path), site);
        }

        (string Path, string Name, (byte, byte, byte) Top, (byte, byte, byte) Bottom, string? Site)[] objects =
        [
            (@"moonlitbuilds stuff\mb_rattan_chair.package", "Rattan Chair", (214, 176, 120), (160, 120, 70), "patreon.com/moonlitbuilds"),
            (@"moonlitbuilds stuff\moonlit_kitchen_set_v2.package", "Sage Kitchen Set", (168, 190, 160), (110, 136, 104), "patreon.com/moonlitbuilds"),
            (@"moonlitbuilds stuff\mb_boho_rug.package", "Boho Rug", (226, 170, 120), (180, 110, 76), "patreon.com/moonlitbuilds"),
            (@"moonlitbuilds stuff\mb_vintage_lamp.package", "Vintage Lamp", (250, 226, 170), (214, 170, 96), "patreon.com/moonlitbuilds"),
            (@"greenWillow\gw_pothos_plant.package", "Pothos Plant", (150, 200, 140), (70, 130, 76), "greenwillowcc.tumblr.com"),
            (@"greenWillow\gw_terrarium.package", "Glass Terrarium", (190, 226, 210), (120, 170, 150), "greenwillowcc.tumblr.com"),
            (@"greenWillow\gw_velvet_sofa.package", "Velvet Sofa", (76, 110, 120), (40, 70, 80), "greenwillowcc.tumblr.com"),
        ];
        foreach (var (path, name, top, bottom, site) in objects)
        {
            await new PackageBuilder().AddObject(nameKey: 0x200, thumbnail: TestImages.Swatch(96, 96, top, bottom))
                .AddStringTable(new Dictionary<uint, string> { [0x200] = name })
                .SaveAsync(Path.Combine(mods, path));
            MarkDownloaded(Path.Combine(mods, path), site);
        }

        // Script mods: one loads, one is too deep and separated from its package.
        ScriptBuilder.Save(Path.Combine(mods, "cozyBunnySims", "cozyBunnySims_BetterBakery.ts4script"), "cozybunny_betterbakery");
        await new PackageBuilder().AddTuning(creatorPrefix: "cozyBunnySims").SaveAsync(Path.Combine(mods, "cozyBunnySims", "cozyBunnySims_BetterBakery.package"));
        ScriptBuilder.Save(Path.Combine(mods, "SCRIPTS!!", "old", "pp_hairphysics.ts4script"), "pp_hairphysics");
        await new PackageBuilder().AddTuning(creatorPrefix: "PixelPeach").SaveAsync(Path.Combine(mods, "SCRIPTS!!", "old", "pp_hairphysics.package"));

        // Gameplay tuning and poses.
        await new PackageBuilder().AddTuning(creatorPrefix: "greenWillowCC").AddTuning().SaveAsync(Path.Combine(mods, "Gameplay", "gw_more_traits.package"));
        await new PackageBuilder().AddClip().AddClip().AddClip().AddStringTable().SaveAsync(Path.Combine(mods, "Poses", "luxeAtelier_couple_poses.package"));

        // Duplicates: the same hair twice, and an older and a newer version of the same cardigan.
        File.Copy(Path.Combine(mods, @"new stuff dec\simsTrouble_WavyBob_Hair.package"), Path.Combine(mods, @"hair stuff\simsTrouble_WavyBob_Hair (1).package"));
        var cardigan = PackageBuilder.NextInstance();
        await new PackageBuilder().AddCasPart(6, instance: cardigan, titleKey: 0x100, thumbnail: TestImages.Swatch(96, 96, (214, 192, 160), (170, 142, 104)))
            .AddStringTable(new Dictionary<uint, string> { [0x100] = "Knit Cardigan" })
            .SaveAsync(Path.Combine(mods, @"downloads\luxeAtelier_KnitCardigan.package"));
        await new PackageBuilder().AddCasPart(7, instance: cardigan, titleKey: 0x100, thumbnail: TestImages.Swatch(96, 96, (226, 206, 176), (180, 150, 110)))
            .AddStringTable(new Dictionary<uint, string> { [0x100] = "Knit Cardigan" })
            .SaveAsync(Path.Combine(mods, @"downloads\luxeAtelier_KnitCardigan_v2.package"));
        File.SetLastWriteTimeUtc(Path.Combine(mods, @"downloads\luxeAtelier_KnitCardigan.package"), DateTime.UtcNow.AddDays(-90));

        // Problems: too deep, damaged, tray files in Mods, two sofas replacing the same object, a readme.
        await new PackageBuilder().AddCasPart(6, thumbnail: TestImages.Swatch(96, 96, (200, 220, 240), (150, 176, 210)))
            .SaveAsync(Path.Combine(mods, @"a\b\c\d\e\f\way_too_deep_top.package"));
        await File.WriteAllBytesAsync(Path.Combine(mods, "dress download.package"), "DBPF"u8.ToArray());
        await File.WriteAllTextAsync(Path.Combine(mods, "0x00000000!0x8a2f4b.householdbinary"), "household data");
        await File.WriteAllTextAsync(Path.Combine(mods, "0x00000002!0x8a2f4b.trayitem"), "lot data");
        var sofa = PackageBuilder.NextInstance();
        await new PackageBuilder().AddObject(sofa).SaveAsync(Path.Combine(mods, "Defaults", "Grey Sofa Default.package"));
        await new PackageBuilder().AddObject(sofa).AddStringTable().SaveAsync(Path.Combine(mods, "Blue Sofa Default.package"));
        await File.WriteAllTextAsync(Path.Combine(mods, "new stuff dec", "Terms of use.txt"), "Do not reupload.");
    }

    // The "Mark of the Web" a browser leaves on downloads: the creator detector and the Source filter read it.
    private static void MarkDownloaded(string path, string? site)
    {
        if (site is null)
        {
            return;
        }

        try
        {
            File.WriteAllText(path + ":Zone.Identifier", $"[ZoneTransfer]\r\nZoneId=3\r\nReferrerUrl=https://{site}\r\nHostUrl=https://{site}/download\r\n");
        }
        catch (Exception e) when (e is IOException or NotSupportedException or UnauthorizedAccessException)
        {
            // A drive without alternate data streams: the screenshots just lose the Source labels.
        }
    }

    private static async Task SettleAsync(MainWindowViewModel shell)
    {
        Dispatcher.UIThread.RunJobs();
        await Task.WhenAll(shell.Library.Rows.OfType<CardRow>().SelectMany(r => r.Cards).Select(c => c.Loading));
        Dispatcher.UIThread.RunJobs();
        AvaloniaHeadlessPlatform.ForceRenderTimerTick(5);
    }

    private static List<string?> Texts(Visual root) =>
        [.. root.GetVisualDescendants().OfType<TextBlock>().Where(t => t.IsEffectivelyVisible).Select(t => t.Text)];

    private static void Shot(Window window, string name)
    {
        if (Environment.GetEnvironmentVariable("SMM_SITE_SHOTS") is not { Length: > 0 } folder)
        {
            return;
        }

        Directory.CreateDirectory(folder);
        AvaloniaHeadlessPlatform.ForceRenderTimerTick(5);
        using var frame = window.CaptureRenderedFrame();
        frame?.Save(Path.Combine(folder, name + ".png"), PngBitmapEncoderOptions.Default);
    }
}
