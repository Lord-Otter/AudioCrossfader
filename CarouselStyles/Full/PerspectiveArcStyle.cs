using System.Windows;
using System.Windows.Media;

using WpfColor = System.Windows.Media.Color;
using WpfPen = System.Windows.Media.Pen;

namespace AudioCrossfader.Wpf;

public sealed class PerspectiveArcStyle : ICarouselStyle
{
    public string DisplayName => "3D Perspective Arc";
    public CarouselCategory Category => CarouselCategory.Full;
    public int SortOrder => 30;

    public void Render(CrossfadeOverlayWindow host, DrawingContext dc, Rect heroRect, double baseH, double scale) =>
        host.RenderWideDeckOrder(dc, heroRect, baseH, scale,
            (d, item, isActive, off, hr, bh, sc) => DrawCoverflowArcCard(host, d, item, isActive, off, hr, bh, sc));

    private static void DrawCoverflowArcCard(
        CrossfadeOverlayWindow host, DrawingContext dc, CycleDisplayItem item,
        bool isActiveSlot, float signedVisualOffset, Rect heroCardRect, double baseH, double scale)
    {
        float dist = Math.Abs(signedVisualOffset);
        if (dist > 2.35f) return;

        double activeBlend = Math.Clamp(1.0 - dist, 0.0, 1.0);
        double pillH = Math.Clamp(baseH * 0.50, 28, 64);
        double cardH = pillH + (heroCardRect.Height - pillH) * activeBlend;

        double widthRatio = Math.Clamp(1.0 - dist * 0.24, 0.54, 1.0);
        double cardW = heroCardRect.Width * widthRatio;

        double arcSwingX = Math.Sin(signedVisualOffset * 1.05) * (58.0 * scale) * host._wheelExpansion;
        double cardX = heroCardRect.X + (heroCardRect.Width - cardW) / 2.0 + arcSwingX;

        double heroCenterY = heroCardRect.Y + heroCardRect.Height / 2.0;
        double minOrbitDist = (heroCardRect.Height / 2.0) + (pillH / 2.0) + (6.0 * scale);
        double orbitSpacing = dist <= 1.0f ? dist * minOrbitDist : minOrbitDist + (dist - 1.0) * (pillH + 5.0 * scale);

        bool alwaysPreviews = string.Equals(host._settings.NeighborPreviewVisibility, "Always", StringComparison.OrdinalIgnoreCase);
        double orbitExpansion = alwaysPreviews ? 1.0 : host._wheelExpansion;
        double cardCenterY = heroCenterY + Math.Sign(signedVisualOffset) * (orbitSpacing * orbitExpansion);

        Rect fullCardRect = new Rect(cardX, cardCenterY - cardH / 2.0, cardW, cardH);
        Rect cardRect = isActiveSlot ? fullCardRect : host.ApplyAlwaysPreviewBlendIfActive(fullCardRect, signedVisualOffset, heroCardRect, scale);
        if (cardRect.Bottom < 0 || cardRect.Top > host.ActualHeight) return;

        double baseVis = (alwaysPreviews && dist <= 1.25f) ? Math.Max(host._wheelExpansion, 0.92) : host._wheelExpansion;
        double visibility = isActiveSlot ? 1.0 : Math.Clamp((1.0 - Math.Max(0.0, dist - 1.0) * 0.52) * baseVis, 0.0, 1.0);
        byte cardAlpha = (byte)Math.Clamp(visibility * (225.0 + 30.0 * activeBlend), 0, 255);
        if (cardAlpha < 10) return;

        WpfColor surfaceBase = WpfColor.FromRgb(26, 28, 34);
        WpfColor pillLeft = host._settings.UseSourceBackgroundColors
            ? CrossfadeOverlayWindow.ColorLerp(surfaceBase, CrossfadeOverlayWindow.ParseOverlayColor(item.Color1Hex, WpfColor.FromRgb(40, 80, 120)), 0.50)
            : surfaceBase;
        WpfColor pillRight = host._settings.UseSourceBackgroundColors
            ? CrossfadeOverlayWindow.ColorLerp(surfaceBase, CrossfadeOverlayWindow.ParseOverlayColor(item.Color2Hex, WpfColor.FromRgb(95, 45, 85)), 0.50)
            : surfaceBase;

        var (activeHeroLeft, activeHeroRight) = host.ComputeItemHeroColors(item.Color1Hex, item.Color2Hex, item.IsSingleSource);
        WpfColor bgLeft = CrossfadeOverlayWindow.ColorLerp(pillLeft, activeHeroLeft, activeBlend);
        WpfColor bgRight = item.IsSingleSource ? bgLeft : CrossfadeOverlayWindow.ColorLerp(pillRight, activeHeroRight, activeBlend);

        double radius = CrossfadeOverlayWindow.GetWin11CornerRadius(scale) * (0.85 + 0.15 * activeBlend);

        dc.DrawRoundedRectangle(
            new SolidColorBrush(WpfColor.FromArgb((byte)(cardAlpha * 0.42), 0, 0, 0)),
            null, new Rect(cardRect.X + 3, cardRect.Y + 4, cardRect.Width, cardRect.Height), radius, radius);

        var cardGeo = new RectangleGeometry(cardRect, radius, radius);
        host.FillRoundedCardGradient(dc, cardGeo, cardRect, CrossfadeOverlayWindow.WithAlpha(bgLeft, cardAlpha), CrossfadeOverlayWindow.WithAlpha(bgRight, cardAlpha));
        host.DrawActiveHUDContent(dc, cardRect, item.Label1, item.Label2, item.RawSource1, item.RawSource2, host._app1Vol, host._app2Vol, scale, activeBlend, cardAlpha);

        byte rimAlpha = (byte)Math.Clamp(cardAlpha * (0.42 + 0.48 * activeBlend), 0, 235);
        dc.DrawGeometry(null, new WpfPen(new SolidColorBrush(WpfColor.FromArgb(rimAlpha, 255, 255, 255)), 1.0 + 0.4 * activeBlend), cardGeo);
    }
}