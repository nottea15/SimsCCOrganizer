namespace SimsModManager.App.ViewModels;

/// <summary>What happens to one copy on the Duplicates screen.</summary>
public enum DuplicateCardState
{
    /// <summary>Stays where it is.</summary>
    Keep,

    /// <summary>Goes to the app's trash with the next "Trash N extra copies".</summary>
    Trash,

    /// <summary>A different version nobody has chosen between yet: nothing happens to it.</summary>
    Undecided,
}
