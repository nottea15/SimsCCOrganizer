using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using SimsModManager.Core.Scanning;

namespace SimsModManager.App.ViewModels;

/// <summary>The "Scanning your CC…" overlay. Owns the cancellation for one scan.</summary>
public sealed partial class ScanProgressViewModel(string folder) : ViewModelBase, IDisposable
{
    private readonly CancellationTokenSource _cancellation = new();

    public string Folder { get; } = folder;

    /// <summary>Passed to the scan; cancelled by <see cref="CancelCommand"/>.</summary>
    public CancellationToken Token => _cancellation.Token;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Percent), nameof(CountText))]
    public partial int FilesFound { get; private set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Percent), nameof(CountText))]
    public partial int FilesProcessed { get; private set; }

    /// <summary>True until the folder walk is complete; the total isn't known yet, so the bar can't show a percentage.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CountText), nameof(IsIndeterminate))]
    public partial bool IsCounting { get; private set; } = true;

    /// <summary>
    /// Every file is read; the library screen is being built. The dialog stays up meanwhile, so the window never
    /// sits frozen with nothing on it. Too short and too late to cancel.
    /// </summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CountText), nameof(IsIndeterminate))]
    [NotifyCanExecuteChangedFor(nameof(CancelCommand))]
    public partial bool IsPreparing { get; private set; }

    /// <summary>The bar moves without a percentage: while counting files, and while preparing the library.</summary>
    public bool IsIndeterminate => IsCounting || IsPreparing;

    /// <summary>Called when the scan has finished reading, before the library is loaded.</summary>
    public void ShowPreparing()
    {
        IsPreparing = true;
        CurrentFile = null;
    }

    [ObservableProperty]
    public partial string? CurrentFile { get; private set; }

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(CancelCommand))]
    [NotifyPropertyChangedFor(nameof(CancelText))]
    public partial bool IsCancelling { get; private set; }

    public string CancelText => IsCancelling ? "Cancelling…" : "Cancel";

    public double Percent => FilesFound == 0 ? 0 : 100.0 * FilesProcessed / FilesFound;

    public string CountText => IsPreparing ? "Preparing your library…" : IsCounting
        ? $"Looking for files… {FilesFound:N0} so far"
        : $"{FilesProcessed:N0} of {FilesFound:N0} files";

    /// <summary>Progress callback. Called on the UI thread because the <see cref="Progress{T}"/> was created there.</summary>
    public void Report(ScanProgress progress)
    {
        FilesFound = progress.FilesFound;
        FilesProcessed = progress.FilesInspected;
        IsCounting = !progress.EnumerationComplete;
        CurrentFile = progress.CurrentPath is null ? null : Path.GetFileName(progress.CurrentPath);
    }

    // [RelayCommand] generates a CancelCommand property (an ICommand the Cancel button binds to);
    // CanExecute makes the button disable itself once pressed.
    [RelayCommand(CanExecute = nameof(CanCancel))]
    private void Cancel()
    {
        IsCancelling = true;
        _cancellation.Cancel();
    }

    private bool CanCancel() => !IsCancelling && !IsPreparing;

    public void Dispose() => _cancellation.Dispose();
}
