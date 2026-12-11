using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Media;

namespace SimsModManager.App.Views.Controls;

/// <summary>
/// A thin rounded bar filled to <see cref="Value"/> (0–1): the creator review's confidence column. It draws itself
/// instead of using the Fluent <see cref="ProgressBar"/>, whose template (indeterminate animations, layout transforms)
/// cost about 8 ms per instance: a long creator list spent a second building progress bars alone.
/// Size it with Height / MinWidth and colour it with Background (track) and Foreground (fill) from styles.
/// </summary>
public sealed class MeterBar : Control
{
    public static readonly StyledProperty<double> ValueProperty =
        AvaloniaProperty.Register<MeterBar, double>(nameof(Value));

    public static readonly StyledProperty<IBrush?> BackgroundProperty =
        TemplatedControl.BackgroundProperty.AddOwner<MeterBar>();

    public static readonly StyledProperty<IBrush?> ForegroundProperty =
        TemplatedControl.ForegroundProperty.AddOwner<MeterBar>();

    static MeterBar() => AffectsRender<MeterBar>(ValueProperty, BackgroundProperty, ForegroundProperty);

    /// <summary>How full the bar is, from 0 to 1 (clamped when drawn).</summary>
    public double Value
    {
        get => GetValue(ValueProperty);
        set => SetValue(ValueProperty, value);
    }

    public IBrush? Background
    {
        get => GetValue(BackgroundProperty);
        set => SetValue(BackgroundProperty, value);
    }

    public IBrush? Foreground
    {
        get => GetValue(ForegroundProperty);
        set => SetValue(ForegroundProperty, value);
    }

    public override void Render(DrawingContext context)
    {
        var size = Bounds.Size;
        var radius = size.Height / 2;
        if (Background is { } track)
        {
            context.DrawRectangle(track, null, new Rect(size), radius, radius);
        }

        var width = size.Width * Math.Clamp(Value, 0, 1);
        if (width > 0 && Foreground is { } fill)
        {
            context.DrawRectangle(fill, null, new Rect(0, 0, width, size.Height), radius, radius);
        }
    }
}
