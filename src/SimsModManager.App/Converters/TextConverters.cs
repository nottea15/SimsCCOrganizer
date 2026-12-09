using System.Globalization;
using Avalonia.Data.Converters;

namespace SimsModManager.App.Converters;

/// <summary>Display-only text converters for bindings (<c>Converter={x:Static conv:TextConverters.Upper}</c>).</summary>
public static class TextConverters
{
    /// <summary>The mockup's small caps labels ("PACKAGE CONTENTS · 49 RESOURCES"), like CSS text-transform: uppercase.</summary>
    public static IValueConverter Upper { get; } =
        new FuncValueConverter<string?, string>(text => text?.ToUpper(CultureInfo.CurrentCulture) ?? "");
}
