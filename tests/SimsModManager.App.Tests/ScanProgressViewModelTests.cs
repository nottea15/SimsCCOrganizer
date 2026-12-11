using SimsModManager.App.ViewModels;
using SimsModManager.Core.Scanning;

namespace SimsModManager.App.Tests;

public sealed class ScanProgressViewModelTests
{
    [Fact]
    public void WhileCounting_ShowsFilesFoundSoFar()
    {
        using var vm = new ScanProgressViewModel(@"D:\The Sims 4");
        vm.Report(new ScanProgress(1200, 300, @"D:\The Sims 4\Mods\CAS\hair.package", EnumerationComplete: false));

        Assert.True(vm.IsCounting);
        Assert.Equal($"Looking for files… {1200:N0} so far", vm.CountText);
        Assert.Equal("hair.package", vm.CurrentFile);
    }

    [Fact]
    public void AfterCounting_ShowsAPercentage()
    {
        using var vm = new ScanProgressViewModel(@"D:\The Sims 4");
        vm.Report(new ScanProgress(10, 5, null, EnumerationComplete: true));

        Assert.False(vm.IsCounting);
        Assert.Equal(50, vm.Percent);
        Assert.Equal("5 of 10 files", vm.CountText);
        Assert.Null(vm.CurrentFile);
    }

    [Fact]
    public void Preparing_SaysSo_AndCanNoLongerBeCancelled()
    {
        using var vm = new ScanProgressViewModel(@"D:\The Sims 4");
        vm.Report(new ScanProgress(10, 10, @"D:\The Sims 4\Mods\CAS\hair.package", EnumerationComplete: true));

        vm.ShowPreparing();

        Assert.Equal("Preparing your library…", vm.CountText);
        Assert.True(vm.IsIndeterminate);
        Assert.Null(vm.CurrentFile);
        Assert.False(vm.CancelCommand.CanExecute(null));
    }

    [Fact]
    public void NoFilesYet_IsZeroPercent()
    {
        using var vm = new ScanProgressViewModel(@"D:\The Sims 4");
        Assert.Equal(0, vm.Percent);
    }

    [Fact]
    public void Cancel_CancelsTheToken_Once()
    {
        using var vm = new ScanProgressViewModel(@"D:\The Sims 4");
        Assert.Equal("Cancel", vm.CancelText);

        vm.CancelCommand.Execute(null);

        Assert.True(vm.Token.IsCancellationRequested);
        Assert.False(vm.CancelCommand.CanExecute(null));
        Assert.Equal("Cancelling…", vm.CancelText);
    }
}
