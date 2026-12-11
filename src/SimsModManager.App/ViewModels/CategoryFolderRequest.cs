using SimsModManager.Core.Categories;

namespace SimsModManager.App.ViewModels;

/// <summary>
/// From a library folder header: <paramref name="Folder"/> to give a category ("Use as category folder…"), or the
/// category whose folder it is, to change it (<paramref name="Focus"/>).
/// </summary>
public sealed record CategoryFolderRequest(string? Folder, CategoryKey? Focus);
