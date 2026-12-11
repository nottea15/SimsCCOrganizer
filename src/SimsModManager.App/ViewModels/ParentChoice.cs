using SimsModManager.Core.Categories;

namespace SimsModManager.App.ViewModels;

/// <summary>An "Inside" choice for a new category: null for a category of its own, else the category it goes under.</summary>
public sealed record ParentChoice(CategoryKey? Key, string Label)
{
    public override string ToString() => Label;
}
