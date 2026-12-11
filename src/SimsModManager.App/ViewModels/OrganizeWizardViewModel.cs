using System.ComponentModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace SimsModManager.App.ViewModels;

/// <summary>One step of the wizard's stepper: number, title, and whether it is done, current or still ahead.</summary>
public sealed record WizardStep(int Number, string Title, bool IsDone, bool IsCurrent)
{
    public string Badge => IsDone ? "✓" : Number.ToString(System.Globalization.CultureInfo.InvariantCulture);
}

/// <summary>The page the wizard shows.</summary>
public enum WizardPage
{
    Review,
    Preview,
    Apply,
}

/// <summary>
/// The Organize wizard (Figma frames 02–03): Review creators → Preview → Apply, shown as the shell's overlay. The
/// template is chosen on the Preview page (its left column), so the stepper's "Template" step counts as done.
/// <see cref="Closed"/> tells the shell to put the library back, and to reload it if rules changed or files moved.
/// </summary>
public sealed partial class OrganizeWizardViewModel : ViewModelBase
{
    public OrganizeWizardViewModel(CreatorReviewViewModel review, OrganizePreviewViewModel preview, OrganizeApplyViewModel apply)
    {
        Review = review;
        Preview = preview;
        Apply = apply;

        // The header shows the current page's subtitle; pass its changes on.
        review.PropertyChanged += (_, e) =>
        {
            Forward(e, WizardPage.Review);
            if (e.PropertyName == nameof(CreatorReviewViewModel.IsWorking))
            {
                ContinueCommand.NotifyCanExecuteChanged();
            }
        };
        preview.PropertyChanged += (_, e) =>
        {
            Forward(e, WizardPage.Preview);
            if (e.PropertyName == nameof(OrganizePreviewViewModel.CanApply))
            {
                ApplyPlanCommand.NotifyCanExecuteChanged();
            }
        };
        apply.PropertyChanged += (_, e) =>
        {
            Forward(e, WizardPage.Apply);
            if (e.PropertyName == nameof(OrganizeApplyViewModel.Phase))
            {
                OnPropertyChanged(nameof(CanClose));
                OnPropertyChanged(nameof(Steps));
                CloseCommand.NotifyCanExecuteChanged();
                BackCommand.NotifyCanExecuteChanged();
            }
        };
    }

    public CreatorReviewViewModel Review { get; }
    public OrganizePreviewViewModel Preview { get; }
    public OrganizeApplyViewModel Apply { get; }

    /// <summary>A screen shown over the wizard (Categories, from the preview's "Category names…"), or null.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasSheet))]
    public partial ViewModelBase? Sheet { get; set; }

    public bool HasSheet => Sheet is not null;

    /// <summary>Category names were saved from the wizard: closing it reloads the library with them.</summary>
    public bool CategoriesChanged { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Current), nameof(Steps), nameof(Title), nameof(Subtitle), nameof(IsReview), nameof(IsPreview), nameof(IsApply))]
    [NotifyCanExecuteChangedFor(nameof(BackCommand))]
    public partial WizardPage Page { get; private set; }

    /// <summary>The page's ViewModel; the view shows it through the ViewLocator.</summary>
    public ViewModelBase Current => Page switch
    {
        WizardPage.Preview => Preview,
        WizardPage.Apply => Apply,
        _ => Review,
    };

    public bool IsReview => Page == WizardPage.Review;
    public bool IsPreview => Page == WizardPage.Preview;
    public bool IsApply => Page == WizardPage.Apply;

    public IReadOnlyList<WizardStep> Steps =>
    [
        new(1, "Template", IsDone: true, IsCurrent: false),
        new(2, "Review creators", IsDone: Page > WizardPage.Review, IsCurrent: Page == WizardPage.Review),
        new(3, "Preview", IsDone: Page > WizardPage.Preview, IsCurrent: Page == WizardPage.Preview),
        new(4, "Apply", IsDone: Apply.IsDone, IsCurrent: Page == WizardPage.Apply && !Apply.IsDone),
    ];

    public string Title => Page == WizardPage.Review ? "Review detected creators" : "Organize Mods folder";

    public string Subtitle => Page switch
    {
        WizardPage.Preview => Preview.Subtitle,
        WizardPage.Apply => Apply.Subtitle,
        _ => Review.Subtitle,
    };

    /// <summary>What the shell's game check last saw; Apply waits while the game runs.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(GameStatusText), nameof(IsGameRunning))]
    [NotifyCanExecuteChangedFor(nameof(ApplyPlanCommand))]
    public partial GameState GameState { get; set; } = GameState.Checking;

    public bool IsGameRunning => GameState == GameState.Running;

    public string GameStatusText => GameState switch
    {
        GameState.Running => "Close The Sims 4 to apply",
        GameState.NotRunning => "Game not running ✓",
        GameState.Unknown => "Couldn't check for the game",
        _ => "Checking for the game…",
    };

    /// <summary>Not while files are moving: the window stays until the batch is over.</summary>
    public bool CanClose => !Apply.IsRunning;

    /// <summary>Raised when the user closes the wizard.</summary>
    public event EventHandler? Closed;

    /// <summary>For tests: loading the preview, or applying.</summary>
    internal Task Working { get; private set; } = Task.CompletedTask;

    [RelayCommand(CanExecute = nameof(CanClose))]
    private void Close() => Closed?.Invoke(this, EventArgs.Empty);

    /// <summary>Review → Preview: plans with the creators as the review left them, so not while it is still saving one.</summary>
    [RelayCommand(CanExecute = nameof(CanContinue))]
    private void Continue()
    {
        if (Page != WizardPage.Review)
        {
            return;
        }

        Page = WizardPage.Preview;
        Working = Preview.LoadAsync();
    }

    private bool CanContinue() => !Review.IsWorking;

    [RelayCommand(CanExecute = nameof(CanGoBack))]
    private void Back()
    {
        if (Page == WizardPage.Apply)
        {
            Apply.Reset();
            Page = WizardPage.Preview;
        }
        else if (Page == WizardPage.Preview)
        {
            Page = WizardPage.Review;
        }
    }

    private bool CanGoBack() => Page == WizardPage.Preview || (Page == WizardPage.Apply && Apply.CanGoBack);

    [RelayCommand(CanExecute = nameof(CanApply))]
    private void ApplyPlan()
    {
        if (Preview.Plan is not { } plan || !CanApply())
        {
            return;
        }

        Page = WizardPage.Apply;
        Working = Apply.RunAsync(plan, Preview.BackupFirst && Preview.CanBackup);
    }

    private bool CanApply() => Preview.CanApply && !IsGameRunning;

    private void Forward(PropertyChangedEventArgs e, WizardPage page)
    {
        if (Page == page && e.PropertyName == nameof(Subtitle))
        {
            OnPropertyChanged(nameof(Subtitle));
        }
    }
}
