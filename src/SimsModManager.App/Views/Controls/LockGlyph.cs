using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Media;

namespace SimsModManager.App.Views.Controls;

/// <summary>
/// A padlock, closed or (with <see cref="IsOpen"/>) open: the lock icon on cards, folder headers, the sidebar and the
/// organize trees. Drawn rather than built from a Viewbox, Canvas and two Paths, because every locked card has one.
/// Size it with Width / Height and colour it with Foreground; <see cref="IsOutlined"/> draws the body as an outline
/// (on buttons) instead of filled (badges).
/// </summary>
public sealed class LockGlyph : Control
{
    public static readonly StyledProperty<IBrush?> ForegroundProperty =
        TemplatedControl.ForegroundProperty.AddOwner<LockGlyph>();

    public static readonly StyledProperty<bool> IsOpenProperty =
        AvaloniaProperty.Register<LockGlyph, bool>(nameof(IsOpen));

    public static readonly StyledProperty<bool> IsOutlinedProperty =
        AvaloniaProperty.Register<LockGlyph, bool>(nameof(IsOutlined));

    static LockGlyph() => AffectsRender<LockGlyph>(ForegroundProperty, IsOpenProperty, IsOutlinedProperty);

    public IBrush? Foreground
    {
        get => GetValue(ForegroundProperty);
        set => SetValue(ForegroundProperty, value);
    }

    /// <summary>The shackle swung open: "Unlock".</summary>
    public bool IsOpen
    {
        get => GetValue(IsOpenProperty);
        set => SetValue(IsOpenProperty, value);
    }

    public bool IsOutlined
    {
        get => GetValue(IsOutlinedProperty);
        set => SetValue(IsOutlinedProperty, value);
    }

    public override void Render(DrawingContext context)
    {
        if (Foreground is not { } brush || Bounds.Width <= 0 || Bounds.Height <= 0)
        {
            return;
        }

        // Drawn on a 24×24 grid (the design's SVG), scaled to fit and centred.
        var scale = Math.Min(Bounds.Width, Bounds.Height) / 24;
        var offset = new Vector((Bounds.Width - (24 * scale)) / 2, (Bounds.Height - (24 * scale)) / 2);
        using var _ = context.PushTransform(Matrix.CreateScale(scale, scale) * Matrix.CreateTranslation(offset));

        var pen = new Pen(brush, 2.4, lineCap: PenLineCap.Round);
        var shackle = new StreamGeometry();
        using (var g = shackle.Open())
        {
            g.BeginFigure(new Point(8, 11), false);
            g.LineTo(new Point(8, 8));
            if (IsOpen)
            {
                g.ArcTo(new Point(15.6, 6.2), new Size(4, 4), 0, false, SweepDirection.Clockwise);
            }
            else
            {
                g.ArcTo(new Point(16, 8), new Size(4, 4), 0, false, SweepDirection.Clockwise);
                g.LineTo(new Point(16, 11));
            }

            g.EndFigure(false);
        }

        context.DrawGeometry(null, pen, shackle);
        var body = new Rect(5, 11, 14, 10);
        context.DrawRectangle(IsOutlined ? null : brush, IsOutlined ? new Pen(brush, 2) : null, body, 2, 2);
    }
}
