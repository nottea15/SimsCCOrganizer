namespace SimsModManager.App.ViewModels;

/// <summary>The creator review's "Sort:" dropdown.</summary>
public enum CreatorSort
{
    /// <summary>Most files first: the biggest decisions on top.</summary>
    Files,

    /// <summary>Least sure first: what needs a look on top.</summary>
    LeastSure,

    /// <summary>Most sure first: the quick confirms on top.</summary>
    MostSure,

    /// <summary>A–Z.</summary>
    Name,
}
