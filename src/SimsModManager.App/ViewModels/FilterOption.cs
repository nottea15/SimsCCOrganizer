using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;

namespace SimsModManager.App.ViewModels;

/// <summary>One tick box in a header filter chip's drop-down: "Hair · 412".</summary>
public sealed partial class FilterOption : ViewModelBase
{
    private readonly Action _changed;
    private readonly bool _ready;

    internal FilterOption(string key, string label, int count, bool isChecked, Action changed, bool isSub = false)
    {
        Key = key;
        Label = label;
        Count = count;
        IsSub = isSub;
        _changed = changed;
        IsChecked = isChecked; // before the callback is live: building the list doesn't refilter
        _ready = true;
    }

    /// <summary>What the filter compares: a category code, a creator key ("" unknown), a site, a status name.</summary>
    public string Key { get; }

    public string Label { get; }

    public int Count { get; }

    public string CountText => Count.ToString("N0", CultureInfo.CurrentCulture);

    /// <summary>A subcategory, indented under its category.</summary>
    public bool IsSub { get; }

    [ObservableProperty]
    public partial bool IsChecked { get; set; }

    /// <summary>Shown by the drop-down's search box.</summary>
    [ObservableProperty]
    public partial bool IsShown { get; internal set; } = true;

    partial void OnIsCheckedChanged(bool value)
    {
        if (_ready)
        {
            _changed();
        }
    }
}
