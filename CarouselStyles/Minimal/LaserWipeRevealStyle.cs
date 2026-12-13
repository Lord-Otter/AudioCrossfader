using System.Windows;
using System.Windows.Media;

using WpfColor = System.Windows.Media.Color;
using WpfPen = System.Windows.Media.Pen;
using WpfPoint = System.Windows.Point;

namespace AudioCrossfader.Wpf;

public sealed class LaserWipeRevealStyle : ICarouselStyle
{
    public string DisplayName => "Laser Wipe Reveal";
    public CarouselCategory Category => CarouselCategory.Minimal;
    public int SortOrder => 40;

    public void Render(CrossfadeOverlayWindow host, DrawingContext dc, Rect heroRect, double baseH, double scale)
    {
        double t = 1.0 - Math.Clamp(host._compactTransitionProgress, 0f, 1f);
        double ease = 0.5 - 0.5 * Math.Cos(t * Math.PI);
        double radius = CrossfadeOverlayWindow.GetWin11CornerRadius(scale);

        var (oldLeft, oldRight) = host.ComputeItemHeroColors(host._outgoingCompactItem.Color1Hex, host._outgoingCompactItem.Color2Hex, host._outgoingCompactItem.IsSingleSource);
        var cardGeo = new RectangleGeometry(heroRect, radius, radius);

        double lineX = host._compactTransitionDir >= 0 ? heroRect.Left + heroRect.Width * ease : heroRect.Right - heroRect.Width * ease;
        Rect newRegion = host._compactTransitionDir >= 0
            ? new Rect(heroRect.Left - 2, heroRect.Top - 2, Math.Max(0, (lineX - heroRect.Left) + 2), heroRect.Height + 4)
            : new Rect(lineX, heroRect.Top - 2, Math.Max(0, (heroRect.Right - lineX) + 2), heroRect.Height + 4);
        Rect oldRegion = host._compactTransitionDir >= 0
            ? new Rect(lineX, heroRect.Top - 2, Math.Max(0, (heroRect.Right - lineX) + 2), heroRect.Height + 4)
            : new Rect(heroRect.Left - 2, heroRect.Top - 2, Math.Max(0, (lineX - heroRect.Left) + 2), heroRect.Height + 4);

        dc.PushClip(cardGeo);

        if (oldRegion.Width > 1)
        {
            dc.PushClip(new RectangleGeometry(oldRegion));
            host.FillRoundedCardGradient(dc, cardGeo, heroRect, oldLeft, oldRight);
            host.DrawActiveHUDContent(dc, heroRect, host._outgoingCompactItem.Label1, host._outgoingCompactItem.Label2, host._outgoingCompactItem.RawSource1, host._outgoingCompactItem.RawSource2, host._app1Vol, host._app2Vol, scale, 1.0);
            dc.Pop();
        }

        if (newRegion.Width > 1)
        {
            dc.PushClip(new RectangleGeometry(newRegion));
            host.FillRoundedCardGradient(dc, cardGeo, heroRect, host._renderedBgLeft, host._renderedBgRight);
            host.DrawActiveHUDContent(dc, heroRect, host._app1Label, host._app2Label, host._rawSource1, host._rawSource2, host._app1Vol, host._app2Vol, scale, 1.0);
            dc.Pop();
        }

        WpfColor accentGlow = CrossfadeOverlayWindow.ParseOverlayColor(host._settings.UnmutedColor, WpfColor.FromRgb(0, 195, 255));
        for (int w = 3; w >= 1; w--)
        {
            dc.DrawLine(new WpfPen(new SolidColorBrush(CrossfadeOverlayWindow.WithAlpha(accentGlow, (byte)(75 / w))), w * 3.2 * scale),
                new WpfPoint(lineX, heroRect.Top), new WpfPoint(lineX, heroRect.Bottom));
        }
        dc.DrawLine(new WpfPen(new SolidColorBrush(WpfColor.FromArgb(245, 255, 255, 255)), 2.0 * scale),
            new WpfPoint(lineX, heroRect.Top), new WpfPoint(lineX, heroRect.Bottom));

        dc.Pop();
        dc.DrawGeometry(null, new WpfPen(new SolidColorBrush(WpfColor.FromArgb(220, 255, 255, 255)), 1.5), cardGeo);
    }
}