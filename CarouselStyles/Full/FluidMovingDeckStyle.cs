using System.Windows;
using System.Windows.Media;

using WpfColor = System.Windows.Media.Color;
using WpfPen = System.Windows.Media.Pen;

namespace AudioCrossfader.Wpf;

public sealed class FluidMovingDeckStyle : ICarouselStyle
{
    public string DisplayName => "Fluid Moving Deck";
    public CarouselCategory Category => CarouselCategory.Full;
    public int SortOrder => 20;

    public void Render(CrossfadeOverlayWindow host, DrawingContext dc, Rect heroRect, double baseH, double scale) =>
        host.RenderWideDeckOrder(dc, heroRect, baseH, scale,
            (d, item, isActive, off, hr, bh, sc) => DrawFluidDeckCard(host, d, item, isActive, off, hr, bh, sc),
            drawHeroDropShadow: true);

    private static void DrawFluidDeckCard(
        CrossfadeOverlayWindow host, DrawingContext dc, CycleDisplayItem item,
        bool isActiveSlot, float signedVisualOffset, Rect heroCardRect, double baseH, double scale)
    {
        float dist = Math.Abs(signedVisualOffset);
        if (dist > 2.35f) return;

        double activeBlend = Math.Clamp(1.0 - dist, 0.0, 1.0);
        double pillH = Math.Clamp(baseH * 0.50, 28, 64);
        double cardH = pillH + (heroCardRect.Height - pillH) * activeBlend;

        double pillWidthRatio = dist <= 1.0f
            ? (1.0 - 0.11 * dist)
            : Math.Clamp(0.89 - (dist - 1.0) * 0.10, 0.74, 0.92);

        double cardW = heroCardRect.Width * pillWidthRatio;
        double cardX = heroCardRect.X + (heroCardRect.Width - cardW) / 2.0;

        double heroCenterY = heroCardRect.Y + heroCardRect.Height / 2.0;
        double minOrbitDist = (heroCardRect.Height / 2.0) + (pillH / 2.0) + (6.0 * scale);
        double orbitSpacing = dist <= 1.0f
            ? dist * minOrbitDist
            : minOrbitDist + (dist - 1.0) * (pillH + 5.0 * scale);

        bool alwaysPreviews = string.Equals(host._settings.NeighborPreviewVisibility, "Always", StringComparison.OrdinalIgnoreCase);
        double orbitExpansion = alwaysPreviews ? 1.0 : host._wheelExpansion;
        double cardCenterY = heroCenterY + Math.Sign(signedVisualOffset) * (orbitSpacing * orbitExpansion);

        Rect fullCardRect = new Rect(cardX, cardCenterY - cardH / 2.0, cardW, cardH);
        Rect cardRect = isActiveSlot ? fullCardRect : host.ApplyAlwaysPreviewBlendIfActive(fullCardRect, signedVisualOffset, heroCardRect, scale);

        if (cardRect.Bottom < 0 || cardRect.Top > host.ActualHeight) return;

        double baseVis = (alwaysPreviews && dist <= 1.25f) ? Math.Max(host._wheelExpansion, 0.92) : host._wheelExpansion;
        double visibility = isActiveSlot ? 1.0 : Math.Clamp((1.0 - Math.Max(0.0, dist - 1.0) * 0.55) * baseVis, 0.0, 1.0);
        byte cardAlpha = (byte)Math.Clamp(visibility * (235.0 + 20.0 * activeBlend), 0, 255);
        if (cardAlpha < 10) return;

        WpfColor surfaceBase = WpfColor.FromRgb(30, 31, 36);
        WpfColor pillLeft = host._settings.UseSourceBackgroundColors
            ? CrossfadeOverlayWindow.ColorLerp(surfaceBase, CrossfadeOverlayWindow.ParseOverlayColor(item.Color1Hex, WpfColor.FromRgb(40, 80, 120)), 0.48)
            : surfaceBase;
        WpfColor pillRight = host._settings.UseSourceBackgroundColors
            ? CrossfadeOverlayWindow.ColorLerp(surfaceBase, CrossfadeOverlayWindow.ParseOverlayColor(item.Color2Hex, WpfColor.FromRgb(95, 45, 85)), 0.48)
            : surfaceBase;

        var (activeHeroLeft, activeHeroRight) = host.ComputeItemHeroColors(item.Color1Hex, item.Color2Hex, item.IsSingleSource);
        WpfColor bgLeft = CrossfadeOverlayWindow.ColorLerp(pillLeft, activeHeroLeft, activeBlend);
        WpfColor bgRight = item.IsSingleSource ? bgLeft : CrossfadeOverlayWindow.ColorLerp(pillRight, activeHeroRight, activeBlend);

        double pillRadius = Math.Min(cardRect.Height / 2.0, 12.0 * scale);
        double heroRadius = CrossfadeOverlayWindow.GetWin11CornerRadius(scale);
        double radius = pillRadius + (heroRadius - pillRadius) * activeBlend;

        var cardGeo = new RectangleGeometry(cardRect, radius, radius);
        host.FillRoundedCardGradient(dc, cardGeo, cardRect, CrossfadeOverlayWindow.WithAlpha(bgLeft, cardAlpha), CrossfadeOverlayWindow.WithAlpha(bgRight, cardAlpha));

        host.DrawActiveHUDContent(dc, cardRect, item.Label1, item.Label2, item.RawSource1, item.RawSource2, host._app1Vol, host._app2Vol, scale, activeBlend, cardAlpha);

        double pillRimAlpha = cardAlpha * 0.45;
        double heroRimAlpha = 105 + Math.Round(90 * host._wheelExpansion);
        byte rimAlpha = (byte)Math.Clamp(pillRimAlpha + (heroRimAlpha - pillRimAlpha) * activeBlend, 0, 220);
        dc.DrawGeometry(null, new WpfPen(new SolidColorBrush(WpfColor.FromArgb(rimAlpha, 255, 255, 255)), 1.0 + 0.3 * activeBlend), cardGeo);
    }
}