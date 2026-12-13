using System.Globalization;
using System.Windows;
using System.Windows.Media;

using WpfColor = System.Windows.Media.Color;
using WpfPen = System.Windows.Media.Pen;
using WpfPoint = System.Windows.Point;

namespace AudioCrossfader.Wpf;

public sealed class FloatingPillsStyle : ICarouselStyle
{
    public string DisplayName => "3D Floating Pills";
    public CarouselCategory Category => CarouselCategory.Full;
    public int SortOrder => 10;

    public void Render(CrossfadeOverlayWindow host, DrawingContext dc, Rect heroRect, double baseH, double scale)
    {
        int[] drawOrder = { -2, 2, -1, 1 };
        foreach (int offset in drawOrder)
        {
            int itemIdx = host.GetCarouselItemIndexForSlot(offset);
            float visualOffset = offset - host._wheelScrollOffset;
            DrawFloatingCarouselPill(host, dc, host._cycleItems[itemIdx], visualOffset, heroRect, baseH, scale);
        }

        if (host._wheelExpansion > 0.02f)
        {
            byte shadowAlpha = (byte)Math.Clamp(115 * host._wheelExpansion, 0, 125);
            for (int s = 3; s >= 1; s--)
            {
                Rect shadowRect = heroRect;
                shadowRect.Inflate(s * 1.5, s * 2.2);
                dc.DrawRoundedRectangle(
                    new SolidColorBrush(WpfColor.FromArgb((byte)(shadowAlpha / s), 0, 0, 0)),
                    null, shadowRect, 11 * scale, 11 * scale);
            }
        }

        double heroCornerRadius = CrossfadeOverlayWindow.GetWin11CornerRadius(scale);
        var heroGeo = new RectangleGeometry(heroRect, heroCornerRadius, heroCornerRadius);
        host.FillRoundedCardGradient(dc, heroGeo, heroRect, host._renderedBgLeft, host._renderedBgRight);
        host.DrawActiveHUDContent(dc, heroRect, host._app1Label, host._app2Label, host._rawSource1, host._rawSource2, host._app1Vol, host._app2Vol, scale, 1.0);

        byte rimAlpha = (byte)Math.Clamp(105 + Math.Round(90 * host._wheelExpansion), 0, 220);
        dc.DrawGeometry(null, new WpfPen(new SolidColorBrush(WpfColor.FromArgb(rimAlpha, 255, 255, 255)), 1.3), heroGeo);
    }

    private static void DrawFloatingCarouselPill(
        CrossfadeOverlayWindow host, DrawingContext dc, CycleDisplayItem item,
        float signedVisualOffset, Rect heroCardRect, double baseH, double scale)
    {
        float dist = Math.Abs(signedVisualOffset);
        if (dist < 0.15f || dist > 2.35f) return;

        double pillWidthRatio = Math.Clamp(0.89 - (dist - 1.0) * 0.10, 0.74, 0.92);
        double pillW = heroCardRect.Width * pillWidthRatio;
        double pillH = Math.Clamp(baseH * 0.50, 28, 64);
        double pillX = heroCardRect.X + (heroCardRect.Width - pillW) / 2.0;

        double heroCenterY = heroCardRect.Y + heroCardRect.Height / 2.0;
        double minOrbitDist = (heroCardRect.Height / 2.0) + (pillH / 2.0) + (6.0 * scale);
        double orbitSpacing = minOrbitDist + (dist - 1.0) * (pillH + 5.0 * scale);

        bool alwaysPreviews = string.Equals(host._settings.NeighborPreviewVisibility, "Always", StringComparison.OrdinalIgnoreCase);
        double pillCenterY = heroCenterY + Math.Sign(signedVisualOffset) * (orbitSpacing * host._wheelExpansion);
        Rect fullPillRect = new Rect(pillX, pillCenterY - pillH / 2.0, pillW, pillH);
        Rect pillRect = host.ApplyAlwaysPreviewBlendIfActive(fullPillRect, signedVisualOffset, heroCardRect, scale);

        if (pillRect.Bottom < 0 || pillRect.Top > host.ActualHeight) return;

        double baseVis = (alwaysPreviews && dist <= 1.25f) ? Math.Max(host._wheelExpansion, 0.92) : host._wheelExpansion;
        double visibility = Math.Clamp((1.0 - Math.Max(0.0, dist - 1.0) * 0.55) * baseVis, 0.0, 1.0);
        byte cardAlpha = (byte)Math.Clamp(visibility * 235.0, 0, 235);
        if (cardAlpha < 12) return;

        WpfColor rawC1 = CrossfadeOverlayWindow.ParseOverlayColor(item.Color1Hex, WpfColor.FromRgb(40, 80, 120));
        WpfColor rawC2 = CrossfadeOverlayWindow.ParseOverlayColor(item.Color2Hex, WpfColor.FromRgb(95, 45, 85));
        WpfColor surfaceBase = WpfColor.FromRgb(30, 31, 36);

        WpfColor tintLeft = host._settings.UseSourceBackgroundColors ? CrossfadeOverlayWindow.ColorLerp(surfaceBase, rawC1, 0.48) : surfaceBase;
        WpfColor tintRight = host._settings.UseSourceBackgroundColors ? CrossfadeOverlayWindow.ColorLerp(surfaceBase, rawC2, 0.48) : surfaceBase;

        WpfColor finalLeft = CrossfadeOverlayWindow.WithAlpha(tintLeft, cardAlpha);
        WpfColor finalRight = item.IsSingleSource ? finalLeft : CrossfadeOverlayWindow.WithAlpha(tintRight, cardAlpha);

        double radius = Math.Min(pillRect.Height / 2.0, 12.0 * scale);
        var pillGeo = new RectangleGeometry(pillRect, radius, radius);
        host.FillRoundedCardGradient(dc, pillGeo, pillRect, finalLeft, finalRight);
        dc.DrawGeometry(null, new WpfPen(new SolidColorBrush(WpfColor.FromArgb((byte)(cardAlpha * 0.45), 255, 255, 255)), 1.0), pillGeo);

        byte textAlpha = (byte)Math.Clamp(visibility * 240.0, 0, 240);
        bool showName = host._settings.OverlayIdentityMode is "Name" or "Both";
        bool showIcon = host._settings.OverlayIdentityMode is "Icon" or "Both";

        if (item.IsSingleSource)
        {
            Rect centerZone = new Rect(pillRect.X + 14 * scale, pillRect.Y + 2, Math.Max(4, pillRect.Width - 28 * scale), Math.Max(4, pillRect.Height - 4));
            host.DrawCenteredPillIdentity(dc, centerZone, item.Label1, item.RawSource1, textAlpha, scale * 0.85, showName, showIcon);
            return;
        }

        double centerX = pillRect.X + pillRect.Width / 2.0;
        double centerY = pillRect.Y + pillRect.Height / 2.0;

        var arrowFt = new FormattedText(
            "⇄", CultureInfo.CurrentUICulture, System.Windows.FlowDirection.LeftToRight,
            new Typeface(new System.Windows.Media.FontFamily("Segoe UI Symbol"), FontStyles.Normal, FontWeights.Bold, FontStretches.Normal),
            Math.Clamp(11.5 * scale, 8, 20),
            new SolidColorBrush(WpfColor.FromArgb((byte)(textAlpha * 0.65), 200, 210, 225)),
            VisualTreeHelper.GetDpi(host).PixelsPerDip);
        dc.DrawText(arrowFt, new WpfPoint(centerX - arrowFt.Width / 2.0, centerY - arrowFt.Height / 2.0));

        Rect leftZone = new Rect(pillRect.X + 12 * scale, pillRect.Y + 2, Math.Max(4, pillRect.Width / 2.0 - 24 * scale), Math.Max(4, pillRect.Height - 4));
        Rect rightZone = new Rect(centerX + 12 * scale, pillRect.Y + 2, Math.Max(4, pillRect.Width / 2.0 - 24 * scale), Math.Max(4, pillRect.Height - 4));

        host.DrawPillSideIdentity(dc, leftZone, item.Label1, item.RawSource1, textAlpha, scale * 0.85, showName, showIcon, isRightSide: false);
        host.DrawPillSideIdentity(dc, rightZone, item.Label2, item.RawSource2, textAlpha, scale * 0.85, showName, showIcon, isRightSide: true);
    }
}