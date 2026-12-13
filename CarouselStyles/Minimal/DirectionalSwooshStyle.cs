using System.Windows;
using System.Windows.Media;

using WpfColor = System.Windows.Media.Color;
using WpfPen = System.Windows.Media.Pen;

namespace AudioCrossfader.Wpf;

public sealed class DirectionalSwooshStyle : ICarouselStyle
{
    public string DisplayName => "Directional Swoosh";
    public CarouselCategory Category => CarouselCategory.Minimal;
    public int SortOrder => 30;

    public void Render(CrossfadeOverlayWindow host, DrawingContext dc, Rect heroRect, double baseH, double scale)
    {
        double t = 1.0 - Math.Clamp(host._compactTransitionProgress, 0f, 1f);
        double ease = 1.0 - Math.Pow(1.0 - t, 3.0);
        double radius = CrossfadeOverlayWindow.GetWin11CornerRadius(scale);

        var (oldLeft, oldRight) = host.ComputeItemHeroColors(host._outgoingCompactItem.Color1Hex, host._outgoingCompactItem.Color2Hex, host._outgoingCompactItem.IsSingleSource);
        var clipGeo = new RectangleGeometry(heroRect, radius, radius);

        dc.DrawGeometry(new SolidColorBrush(host.BackdropCharcoal), null, clipGeo);
        dc.PushClip(clipGeo);

        double travel = heroRect.Width * 0.92;
        double outShiftX = host._compactTransitionDir * travel * ease;
        double inShiftX = -host._compactTransitionDir * travel * (1.0 - ease);

        byte outAlpha = (byte)Math.Clamp((1.0 - ease) * 255.0, 0, 255);
        if (outAlpha > 8)
        {
            Rect outRect = new Rect(heroRect.X + outShiftX, heroRect.Y, heroRect.Width, heroRect.Height);
            var outGeo = new RectangleGeometry(outRect, radius, radius);
            host.FillRoundedCardGradient(dc, outGeo, outRect, CrossfadeOverlayWindow.WithAlpha(oldLeft, outAlpha), CrossfadeOverlayWindow.WithAlpha(oldRight, outAlpha));
            host.DrawActiveHUDContent(dc, outRect, host._outgoingCompactItem.Label1, host._outgoingCompactItem.Label2, host._outgoingCompactItem.RawSource1, host._outgoingCompactItem.RawSource2, host._app1Vol, host._app2Vol, scale, 1.0, outAlpha);
        }

        byte inAlpha = (byte)Math.Clamp(ease * 255.0, 0, 255);
        if (inAlpha > 8)
        {
            Rect inRect = new Rect(heroRect.X + inShiftX, heroRect.Y, heroRect.Width, heroRect.Height);
            var inGeo = new RectangleGeometry(inRect, radius, radius);
            host.FillRoundedCardGradient(dc, inGeo, inRect, CrossfadeOverlayWindow.WithAlpha(host._renderedBgLeft, inAlpha), CrossfadeOverlayWindow.WithAlpha(host._renderedBgRight, inAlpha));
            host.DrawActiveHUDContent(dc, inRect, host._app1Label, host._app2Label, host._rawSource1, host._rawSource2, host._app1Vol, host._app2Vol, scale, 1.0, inAlpha);
        }

        dc.Pop();
        dc.DrawGeometry(null, new WpfPen(new SolidColorBrush(WpfColor.FromArgb(220, 255, 255, 255)), 1.5), clipGeo);
    }
}