using System.Windows;
using System.Windows.Media;

using WpfColor = System.Windows.Media.Color;
using WpfPen = System.Windows.Media.Pen;

namespace AudioCrossfader.Wpf;

public sealed class StackedRolodexStyle : ICarouselStyle
{
    public string DisplayName => "Stacked Rolodex";
    public CarouselCategory Category => CarouselCategory.Full;
    public int SortOrder => 40;

    public void Render(CrossfadeOverlayWindow host, DrawingContext dc, Rect heroRect, double baseH, double scale) =>
        host.RenderWideDeckOrder(dc, heroRect, baseH, scale,
            (d, item, isActive, off, hr, bh, sc) => DrawStackedRolodexCard(host, d, item, isActive, off, hr, bh, sc));

    private static void DrawStackedRolodexCard(
        CrossfadeOverlayWindow host, DrawingContext dc, CycleDisplayItem item,
        bool isActiveSlot, float signedVisualOffset, Rect heroCardRect, double baseH, double scale)
    {
        float dist = Math.Abs(signedVisualOffset);
        if (dist > 2.35f) return;

        double activeBlend = Math.Clamp(1.0 - dist, 0.0, 1.0);
        double cardH = heroCardRect.Height * (0.72 + 0.28 * activeBlend);
        double widthRatio = Math.Clamp(1.0 - dist * 0.09, 0.76, 1.0);
        double cardW = heroCardRect.Width * widthRatio;
        double cardX = heroCardRect.X + (heroCardRect.Width - cardW) / 2.0;

        double heroCenterY = heroCardRect.Y + heroCardRect.Height / 2.0;
        double peekStep = Math.Clamp(baseH * 0.42, 22, 52);
        double cardCenterY = heroCenterY + signedVisualOffset * peekStep * host._wheelExpansion;

        Rect fullCardRect = new Rect(cardX, cardCenterY - cardH / 2.0, cardW, cardH);
        Rect cardRect = isActiveSlot ? fullCardRect : host.ApplyAlwaysPreviewBlendIfActive(fullCardRect, signedVisualOffset, heroCardRect, scale);
        if (cardRect.Bottom < 0 || cardRect.Top > host.ActualHeight) return;

        bool alwaysPreviews = string.Equals(host._settings.NeighborPreviewVisibility, "Always", StringComparison.OrdinalIgnoreCase);
        double baseVis = (alwaysPreviews && dist <= 1.25f) ? Math.Max(host._wheelExpansion, 0.92) : host._wheelExpansion;
        double visibility = isActiveSlot ? 1.0 : Math.Clamp((1.0 - Math.Max(0.0, dist - 1.0) * 0.50) * baseVis, 0.0, 1.0);
        byte cardAlpha = (byte)Math.Clamp(visibility * (230.0 + 25.0 * activeBlend), 0, 255);
        if (cardAlpha < 10) return;

        WpfColor darkDeckBase = WpfColor.FromRgb(20, 21, 25);
        double deckStrength = Math.Clamp(0.38 - dist * 0.08, 0.18, 0.45);
        WpfColor deckLeft = host._settings.UseSourceBackgroundColors
            ? CrossfadeOverlayWindow.ColorLerp(darkDeckBase, CrossfadeOverlayWindow.ParseOverlayColor(item.Color1Hex, WpfColor.FromRgb(40, 80, 120)), deckStrength)
            : darkDeckBase;
        WpfColor deckRight = host._settings.UseSourceBackgroundColors
            ? CrossfadeOverlayWindow.ColorLerp(darkDeckBase, CrossfadeOverlayWindow.ParseOverlayColor(item.Color2Hex, WpfColor.FromRgb(95, 45, 85)), deckStrength)
            : darkDeckBase;

        var (activeHeroLeft, activeHeroRight) = host.ComputeItemHeroColors(item.Color1Hex, item.Color2Hex, item.IsSingleSource);
        WpfColor bgLeft = CrossfadeOverlayWindow.ColorLerp(deckLeft, activeHeroLeft, activeBlend);
        WpfColor bgRight = item.IsSingleSource ? bgLeft : CrossfadeOverlayWindow.ColorLerp(deckRight, activeHeroRight, activeBlend);

        double radius = CrossfadeOverlayWindow.GetWin11CornerRadius(scale);

        if (activeBlend > 0.1 && host._wheelExpansion > 0.05f)
        {
            byte shadowAlpha = (byte)Math.Clamp(110 * activeBlend * host._wheelExpansion, 0, 120);
            for (int s = 2; s >= 1; s--)
            {
                Rect shadowRect = cardRect;
                shadowRect.Inflate(s * 1.5, s * 2.5);
                dc.DrawRoundedRectangle(new SolidColorBrush(WpfColor.FromArgb((byte)(shadowAlpha / s), 0, 0, 0)), null, shadowRect, radius + s, radius + s);
            }
        }

        var cardGeo = new RectangleGeometry(cardRect, radius, radius);
        host.FillRoundedCardGradient(dc, cardGeo, cardRect, CrossfadeOverlayWindow.WithAlpha(bgLeft, cardAlpha), CrossfadeOverlayWindow.WithAlpha(bgRight, cardAlpha));

        if (dist > 0.35f)
        {
            double lipH = Math.Min(cardRect.Height * 0.45, peekStep * 0.92);
            double lipY = signedVisualOffset < 0 ? cardRect.Top + 2 : cardRect.Bottom - lipH - 2;
            Rect lipRect = new Rect(cardRect.X, lipY, cardRect.Width, lipH);

            byte textAlpha = (byte)Math.Clamp(visibility * 235.0, 0, 235);
            bool showName = host._settings.OverlayIdentityMode is "Name" or "Both";
            bool showIcon = host._settings.OverlayIdentityMode is "Icon" or "Both";

            if (item.IsSingleSource)
                host.DrawCenteredPillIdentity(dc, new Rect(lipRect.X + 14 * scale, lipRect.Y, Math.Max(4, lipRect.Width - 28 * scale), lipRect.Height), item.Label1, item.RawSource1, textAlpha, scale * 0.82, showName, showIcon);
            else
            {
                double cx = lipRect.X + lipRect.Width / 2.0;
                host.DrawPillSideIdentity(dc, new Rect(lipRect.X + 12 * scale, lipRect.Y, Math.Max(4, lipRect.Width / 2.0 - 20 * scale), lipRect.Height), item.Label1, item.RawSource1, textAlpha, scale * 0.82, showName, showIcon, false);
                host.DrawPillSideIdentity(dc, new Rect(cx + 8 * scale, lipRect.Y, Math.Max(4, lipRect.Width / 2.0 - 20 * scale), lipRect.Height), item.Label2, item.RawSource2, textAlpha, scale * 0.82, showName, showIcon, true);
            }
        }
        else
        {
            host.DrawActiveHUDContent(dc, cardRect, item.Label1, item.Label2, item.RawSource1, item.RawSource2, host._app1Vol, host._app2Vol, scale, activeBlend, cardAlpha);
        }

        byte rimAlpha = (byte)Math.Clamp(cardAlpha * (0.38 + 0.50 * activeBlend), 0, 225);
        dc.DrawGeometry(null, new WpfPen(new SolidColorBrush(WpfColor.FromArgb(rimAlpha, 255, 255, 255)), 1.0 + 0.4 * activeBlend), cardGeo);
    }
}