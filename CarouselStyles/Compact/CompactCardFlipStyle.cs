using System.Windows;
using System.Windows.Media;

using WpfColor = System.Windows.Media.Color;
using WpfPen = System.Windows.Media.Pen;

namespace AudioCrossfader.Wpf;

public sealed class CompactCardFlipStyle : ICarouselStyle
{
    public string DisplayName => "Card Flip";
    public CarouselCategory Category => CarouselCategory.Compact;
    public int SortOrder => 20;

    public void Render(CrossfadeOverlayWindow host, DrawingContext dc, Rect heroRect, double baseH, double scale) =>
        RenderCardFlip(host, dc, heroRect, scale);

    internal static void RenderCardFlip(CrossfadeOverlayWindow host, DrawingContext dc, Rect heroRect, double scale)
    {
        double t = 1.0 - Math.Clamp(host._compactTransitionProgress, 0f, 1f);
        double ease = 0.5 - 0.5 * Math.Cos(t * Math.PI);
        bool showNewHalf = ease >= 0.5;
        double flipScaleY = Math.Max(0.04, Math.Abs(Math.Cos(ease * Math.PI)));

        int shadeDelta = (int)((1.0 - flipScaleY) * 145.0) * (host._compactTransitionDir >= 0 ? (showNewHalf ? 1 : -1) : (showNewHalf ? -1 : 1));
        double radius = CrossfadeOverlayWindow.GetWin11CornerRadius(scale);

        if (!host._suppressCarousel && host._neighborPreviewVisibility > 0.01f && host._cycleItems.Count > 1)
        {
            for (int s = 2; s >= 1; s--)
            {
                Rect shadowRect = heroRect;
                shadowRect.Inflate(s * 1.8, s * 1.8 * flipScaleY);
                dc.DrawRoundedRectangle(new SolidColorBrush(WpfColor.FromArgb((byte)((75 * host._neighborPreviewVisibility) / s), 0, 0, 0)), null, shadowRect, radius + s, radius + s);
            }
        }

        double heroCy = heroRect.Y + heroRect.Height / 2.0;
        dc.PushTransform(new ScaleTransform(1.0, flipScaleY, heroRect.X + heroRect.Width / 2.0, heroCy));

        var heroGeo = new RectangleGeometry(heroRect, radius, radius);
        if (showNewHalf)
        {
            host.FillRoundedCardGradient(dc, heroGeo, heroRect, host._renderedBgLeft, host._renderedBgRight);
            host.DrawActiveHUDContent(dc, heroRect, host._app1Label, host._app2Label, host._rawSource1, host._rawSource2, host._app1Vol, host._app2Vol, scale, 1.0);
        }
        else
        {
            var (oldLeft, oldRight) = host.ComputeItemHeroColors(host._outgoingCompactItem.Color1Hex, host._outgoingCompactItem.Color2Hex, host._outgoingCompactItem.IsSingleSource);
            host.FillRoundedCardGradient(dc, heroGeo, heroRect, oldLeft, oldRight);
            host.DrawActiveHUDContent(dc, heroRect, host._outgoingCompactItem.Label1, host._outgoingCompactItem.Label2, host._outgoingCompactItem.RawSource1, host._outgoingCompactItem.RawSource2, host._app1Vol, host._app2Vol, scale, 1.0);
        }

        if (Math.Abs(shadeDelta) > 4)
        {
            WpfColor shadeCol = shadeDelta > 0
                ? WpfColor.FromArgb((byte)Math.Clamp(shadeDelta, 0, 110), 255, 255, 255)
                : WpfColor.FromArgb((byte)Math.Clamp(-shadeDelta, 0, 165), 0, 0, 0);
            dc.DrawGeometry(new SolidColorBrush(shadeCol), null, heroGeo);
        }

        dc.DrawGeometry(null, new WpfPen(new SolidColorBrush(WpfColor.FromArgb(220, 255, 255, 255)), 1.5), heroGeo);
        dc.Pop();
    }
}