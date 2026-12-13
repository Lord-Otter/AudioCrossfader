using System.Windows;
using System.Windows.Media;

using WpfColor = System.Windows.Media.Color;
using WpfPen = System.Windows.Media.Pen;

namespace AudioCrossfader.Wpf;

public sealed class SidePreviewMorphStyle : ICarouselStyle
{
    public string DisplayName => "Side Preview Morph";
    public CarouselCategory Category => CarouselCategory.Minimal;
    public int SortOrder => 10;
    public bool DrawsOwnNeighborPreviews => true;

    public void Render(CrossfadeOverlayWindow host, DrawingContext dc, Rect heroRect, double baseH, double scale)
    {
        double t = 1.0 - Math.Clamp(host._compactTransitionProgress, 0f, 1f);
        double ease = 0.5 - 0.5 * Math.Cos(t * Math.PI);

        var (leftPreviewRect, rightPreviewRect) = host.GetMinimalSidePreviewBoxRects(heroRect, scale);
        Rect incomingStartRect = host._compactTransitionDir >= 0 ? leftPreviewRect : rightPreviewRect;
        Rect outgoingEndRect = host._compactTransitionDir >= 0 ? rightPreviewRect : leftPreviewRect;

        if (!host._suppressCarousel && host._neighborPreviewVisibility > 0.01f && host._cycleItems.Count > 1)
        {
            byte inPreviewAlpha = (byte)(230 * ease * host._neighborPreviewVisibility);
            if (host._compactTransitionDir >= 0)
                host.DrawSingleNeighborPreviewBox(dc, leftPreviewRect, host._cycleItems[host.GetCarouselItemIndexForSlot(-1)], scale, true, inPreviewAlpha);
            else
                host.DrawSingleNeighborPreviewBox(dc, rightPreviewRect, host._cycleItems[host.GetCarouselItemIndexForSlot(1)], scale, false, inPreviewAlpha);

            double recedeFade = Math.Clamp(1.0 - ease * 1.15, 0.0, 1.0);
            byte outPreviewAlpha = (byte)(230 * recedeFade * host._neighborPreviewVisibility);
            if (outPreviewAlpha > 8)
            {
                int oldIdx = host._compactTransitionDir >= 0 ? host.GetCarouselItemIndexForSlot(2) : host.GetCarouselItemIndexForSlot(-2);
                double shiftOutX = (host._compactTransitionDir >= 0 ? 1.0 : -1.0) * (14.0 * scale * ease);
                double shrinkH = outgoingEndRect.Height * (1.0 - 0.25 * ease);
                double shrinkW = outgoingEndRect.Width * (1.0 - 0.20 * ease);
                Rect recedingRect = new Rect(
                    outgoingEndRect.X + shiftOutX + (outgoingEndRect.Width - shrinkW) / 2.0,
                    outgoingEndRect.Y + (outgoingEndRect.Height - shrinkH) / 2.0,
                    shrinkW, shrinkH);
                host.DrawSingleNeighborPreviewBox(dc, recedingRect, host._cycleItems[oldIdx], scale * (1.0 - 0.15 * ease), host._compactTransitionDir < 0, outPreviewAlpha);
            }
        }

        Rect outRect = CrossfadeOverlayWindow.LerpRect(heroRect, outgoingEndRect, ease);
        double outEmphasis = Math.Clamp(1.0 - ease * 1.25, 0.0, 1.0);
        var (oldLeft, oldRight) = host.ComputeItemHeroColors(host._outgoingCompactItem.Color1Hex, host._outgoingCompactItem.Color2Hex, host._outgoingCompactItem.IsSingleSource);
        double outRadius = Math.Clamp(6 * scale + (CrossfadeOverlayWindow.GetWin11CornerRadius(scale) - 6 * scale) * (1.0 - ease), 4, 16);

        var outGeo = new RectangleGeometry(outRect, outRadius, outRadius);
        host.FillRoundedCardGradient(dc, outGeo, outRect, oldLeft, oldRight);
        if (outEmphasis > 0.08)
            host.DrawActiveHUDContent(dc, outRect, host._outgoingCompactItem.Label1, host._outgoingCompactItem.Label2, host._outgoingCompactItem.RawSource1, host._outgoingCompactItem.RawSource2, host._app1Vol, host._app2Vol, scale * (0.65 + 0.35 * (1.0 - ease)), outEmphasis, 240);
        dc.DrawGeometry(null, new WpfPen(new SolidColorBrush(WpfColor.FromArgb(170, 255, 255, 255)), 1.2), outGeo);

        Rect inRect = CrossfadeOverlayWindow.LerpRect(incomingStartRect, heroRect, ease);
        double inRadius = Math.Clamp(6 * scale + (CrossfadeOverlayWindow.GetWin11CornerRadius(scale) - 6 * scale) * ease, 4, 16);

        for (int s = 2; s >= 1; s--)
        {
            Rect shadowRect = inRect;
            shadowRect.Inflate(s * 1.8, s * 1.8);
            dc.DrawRoundedRectangle(new SolidColorBrush(WpfColor.FromArgb((byte)((80 * ease) / s), 0, 0, 0)), null, shadowRect, inRadius + s, inRadius + s);
        }

        var inGeo = new RectangleGeometry(inRect, inRadius, inRadius);
        host.FillRoundedCardGradient(dc, inGeo, inRect, host._renderedBgLeft, host._renderedBgRight);
        host.DrawActiveHUDContent(dc, inRect, host._app1Label, host._app2Label, host._rawSource1, host._rawSource2, host._app1Vol, host._app2Vol, scale * (0.65 + 0.35 * ease), ease, 255);
        dc.DrawGeometry(null, new WpfPen(new SolidColorBrush(WpfColor.FromArgb(220, 255, 255, 255)), 1.4), inGeo);
    }
}