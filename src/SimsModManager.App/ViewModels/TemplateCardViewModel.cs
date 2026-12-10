using System.Text.RegularExpressions;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using SimsModManager.Core.Organizing;

namespace SimsModManager.App.ViewModels;

/// <summary>A folder template card in the organize preview (mockup .tpl): radio, name, description, pattern.</summary>
public sealed partial class TemplateCardViewModel : ViewModelBase
{
    private readonly Action<TemplateCardViewModel> _select;

    internal TemplateCardViewModel(FolderTemplate template, string description, bool isRecommended, Action<TemplateCardViewModel> select)
    {
        Template = template;
        Description = description;
        IsRecommended = isRecommended;
        _select = select;
        Parts = PartsOf(template.Pattern);
    }

    public FolderTemplate Template { get; }
    public string Name => Template.DisplayName;
    public string Description { get; }
    public bool IsRecommended { get; }

    /// <summary>"Mods/", "{Category}", "/", "{Creator}", "/": rendered as one line of coloured runs.</summary>
    public IReadOnlyList<PatternPart> Parts { get; }

    [ObservableProperty]
    public partial bool IsSelected { get; set; }

    [RelayCommand]
    private void Select() => _select(this);

    internal static IReadOnlyList<PatternPart> PartsOf(string pattern)
    {
        var parts = new List<PatternPart> { new("Mods/", false, false) };
        var at = 0;
        foreach (Match token in TokenPattern().Matches(pattern))
        {
            if (token.Index > at)
            {
                parts.Add(new PatternPart(pattern[at..token.Index], false, false));
            }

            var isCreator = token.Value.Equals("{Creator}", StringComparison.OrdinalIgnoreCase);
            parts.Add(new PatternPart(token.Value, true, isCreator));
            at = token.Index + token.Length;
        }

        parts.Add(new PatternPart(pattern[at..] + "/", false, false));
        return parts;
    }

    [GeneratedRegex(@"\{[^{}]+\}")]
    private static partial Regex TokenPattern();
}
