using System.Windows;
using System.Windows.Media;

using WpfColor = System.Windows.Media.Color;
using WpfPen = System.Windows.Media.Pen;
using WpfPoint = System.Windows.Point;

namespace AudioCrossfader.Wpf;

public sealed class FacetedCylinderStyle : ICarouselStyle
{
    public string DisplayName => "3D Faceted Cylinder";
    public CarouselCategory Category => CarouselCategory.Full;
    public int SortOrder => 50;

    public void Render(CrossfadeOverlayWindow host, DrawingContext dc, Rect heroRect, double baseH, double scale) =>
        host.RenderWideDeckOrder(dc, heroRect, baseH, scale,
            (d, item, isActive, off, hr, bh, sc) => DrawCylinderFacetCard(host, d, item, isActive, off, hr, bh, sc));

    private static void DrawCylinderFacetCard(
        CrossfadeOverlayWindow host, DrawingContext dc, CycleDisplayItem item,
        bool isActiveSlot, float signedVisualOffset, Rect heroCardRect, double baseH, double scale)
    {
        float dist = Math.Abs(signedVisualOffset);
        if (dist > 2.55f) return;

        bool alwaysPreviews = string.Equals(host._settings.NeighborPreviewVisibility, "Always", StringComparison.OrdinalIgnoreCase);
        double activeBlend = Math.Clamp(1.0 - dist, 0.0, 1.0);

        const double stepAngleRad = 27.0 * (Math.PI / 180.0);
        const double maxHorizonRad = 55.0 * (Math.PI / 180.0);
        const double maxGeomRad = 86.0 * (Math.PI / 180.0);
        double halfStep = stepAngleRad * 0.5;

        double rawThetaTop = (signedVisualOffset - 0.5) * stepAngleRad;
        double rawThetaBot = (signedVisualOffset + 0.5) * stepAngleRad;
        if (rawThetaTop >= maxHorizonRad - 0.005 || rawThetaBot <= -maxHorizonRad + 0.005) return;

        double geomThetaTop = Math.Clamp(rawThetaTop, -maxGeomRad, maxGeomRad);
        double geomThetaBot = Math.Clamp(rawThetaBot, -maxGeomRad, maxGeomRad);
        if (geomThetaBot - geomThetaTop <= 0.015) return;

        double visThetaTop = Math.Clamp(rawThetaTop, -maxHorizonRad, maxHorizonRad);
        double visThetaBot = Math.Clamp(rawThetaBot, -maxHorizonRad, maxHorizonRad);
        double cosCenter = Math.Cos((visThetaTop + visThetaBot) * 0.5);

        double pillH = Math.Clamp(baseH * 0.50, 28, 64);
        double maxOrbitDist = (baseH / 2.0) + (pillH / 2.0) + (6.0 * scale);
        double targetMaxWing = (maxOrbitDist - baseH / 2.0) + (pillH * 0.74);

        double heroCenterY = heroCardRect.Y + heroCardRect.Height / 2.0;
        double sinHalf0 = Math.Sin(halfStep);
        double sinHorizon = Math.Sin(maxHorizonRad);

        double MapCylinderY(double theta)
        {
            double s = Math.Sin(theta);
            double absS = Math.Abs(s);
            if (absS <= sinHalf0) return heroCenterY + (s / sinHalf0) * (heroCardRect.Height * 0.5);
            double tWing = (absS - sinHalf0) / Math.Max(0.05, sinHorizon - sinHalf0);
            return heroCenterY + Math.Sign(s) * ((heroCardRect.Height * 0.5) + tWing * targetMaxWing);
        }

        double yTopFull = MapCylinderY(geomThetaTop);
        double yBotFull = MapCylinderY(geomThetaBot);
        double yHorizonTop = MapCylinderY(-maxHorizonRad);
        double yHorizonBot = MapCylinderY(maxHorizonRad);

        double baseW = heroCardRect.Width;
        double centerX = heroCardRect.X + baseW / 2.0;

        double cosHorizon = Math.Cos(maxHorizonRad);
        double normTop = Math.Clamp((Math.Cos(geomThetaTop) - cosHorizon * 0.65) / (1.0 - cosHorizon * 0.65), 0.0, 1.0);
        double normBot = Math.Clamp((Math.Cos(geomThetaBot) - cosHorizon * 0.65) / (1.0 - cosHorizon * 0.65), 0.0, 1.0);

        double wTopFull = baseW * (0.78 + 0.22 * Math.Pow(normTop, 0.70));
        double wBotFull = baseW * (0.78 + 0.22 * Math.Pow(normBot, 0.70));

        double exp = Math.Clamp(host._wheelExpansion, 0f, 1f);
        if (!isActiveSlot)
        {
            Rect startRect = heroCardRect;
            if (alwaysPreviews)
            {
                var (topBox, bottomBox) = host.GetCompactTopBottomPreviewBoxRects(heroCardRect, scale);
                startRect = signedVisualOffset < 0 ? topBox : bottomBox;
            }
            yTopFull = startRect.Top + (yTopFull - startRect.Top) * exp;
            yBotFull = startRect.Bottom + (yBotFull - startRect.Bottom) * exp;
            wTopFull = startRect.Width + (wTopFull - startRect.Width) * exp;
            wBotFull = startRect.Width + (wBotFull - startRect.Width) * exp;
            yHorizonTop = startRect.Top + (yHorizonTop - startRect.Top) * exp;
            yHorizonBot = startRect.Bottom + (yHorizonBot - startRect.Bottom) * exp;
        }

        double fullFacetH = Math.Max(1.0, yBotFull - yTopFull);
        double visTopY = Math.Clamp(yTopFull, yHorizonTop, yHorizonBot);
        double visBotY = Math.Clamp(yBotFull, yHorizonTop, yHorizonBot);
        double visFacetH = visBotY - visTopY;
        if (visFacetH <= 1.5 || visBotY < 0 || visTopY > host.ActualHeight) return;

        double tTopSlice = Math.Clamp((visTopY - yTopFull) / fullFacetH, 0.0, 1.0);
        double tBotSlice = Math.Clamp((visBotY - yTopFull) / fullFacetH, 0.0, 1.0);
        double wVisTop = wTopFull + (wBotFull - wTopFull) * tTopSlice;
        double wVisBot = wTopFull + (wBotFull - wTopFull) * tBotSlice;

        double horizonVisibility = Math.Clamp((2.52 - dist) / 0.48, 0.0, 1.0);
        double baseVis = (alwaysPreviews && dist <= 1.25f) ? Math.Max(exp, 0.92) : exp;
        double visibility = isActiveSlot ? 1.0 : Math.Clamp(horizonVisibility * baseVis, 0.0, 1.0);
        byte cardAlpha = (byte)Math.Clamp(visibility * (240.0 + 15.0 * activeBlend), 0, 255);
        if (cardAlpha < 6) return;

        double realCardMorph = host._cycleItems.Count <= 2 ? Math.Clamp(2.0 - dist, 0.0, 1.0) : Math.Clamp((2.35 - dist) / 0.65, 0.0, 1.0);

        WpfPoint[] trapPts =
        {
            new WpfPoint(centerX - wVisTop / 2.0, visTopY),
            new WpfPoint(centerX + wVisTop / 2.0, visTopY),
            new WpfPoint(centerX + wVisBot / 2.0, visBotY),
            new WpfPoint(centerX - wVisBot / 2.0, visBotY)
        };

        Geometry facetGeo = CrossfadeOverlayWindow.CreateRoundedTrapezoidGeometry(trapPts, 0);

        WpfColor cylinderBase = WpfColor.FromRgb(20, 22, 28);
        WpfColor genericEmptyGray = WpfColor.FromRgb(42, 45, 54);
        double lighting = Math.Clamp(Math.Pow(cosCenter, 0.85), 0.35, 1.0);
        WpfColor emptyLitGray = CrossfadeOverlayWindow.ColorLerp(cylinderBase, genericEmptyGray, lighting);

        WpfColor sourceFacetLeft = host._settings.UseSourceBackgroundColors
            ? CrossfadeOverlayWindow.ColorLerp(cylinderBase, CrossfadeOverlayWindow.ParseOverlayColor(item.Color1Hex, WpfColor.FromRgb(40, 80, 120)), 0.78 * lighting)
            : CrossfadeOverlayWindow.ColorLerp(cylinderBase, CrossfadeOverlayWindow.DefaultDarkGrey, lighting);
        WpfColor sourceFacetRight = item.IsSingleSource ? sourceFacetLeft
            : (host._settings.UseSourceBackgroundColors
                ? CrossfadeOverlayWindow.ColorLerp(cylinderBase, CrossfadeOverlayWindow.ParseOverlayColor(item.Color2Hex, WpfColor.FromRgb(95, 45, 85)), 0.78 * lighting)
                : CrossfadeOverlayWindow.ColorLerp(cylinderBase, CrossfadeOverlayWindow.DefaultDarkGrey, lighting));

        WpfColor facetLeft = CrossfadeOverlayWindow.ColorLerp(emptyLitGray, sourceFacetLeft, realCardMorph);
        WpfColor facetRight = CrossfadeOverlayWindow.ColorLerp(emptyLitGray, sourceFacetRight, realCardMorph);

        var (activeHeroLeft, activeHeroRight) = host.ComputeItemHeroColors(item.Color1Hex, item.Color2Hex, item.IsSingleSource);
        WpfColor bgLeft = CrossfadeOverlayWindow.ColorLerp(facetLeft, activeHeroLeft, activeBlend);
        WpfColor bgRight = item.IsSingleSource ? bgLeft : CrossfadeOverlayWindow.ColorLerp(facetRight, activeHeroRight, activeBlend);

        double maxW = Math.Max(wVisTop, wVisBot);
        host.FillRoundedCardGradient(dc, facetGeo, new Rect(centerX - maxW / 2.0, visTopY, maxW, visFacetH),
            CrossfadeOverlayWindow.WithAlpha(bgLeft, cardAlpha), CrossfadeOverlayWindow.WithAlpha(bgRight, cardAlpha));

        byte horizonDarkAlpha = (byte)Math.Clamp((1.0 - cosCenter) * 210.0 * exp, 0, 155);
        if (horizonDarkAlpha > 4)
        {
            WpfColor nearShade = WpfColor.FromArgb((byte)(horizonDarkAlpha * 0.15), 0, 0, 0);
            WpfColor farShade = WpfColor.FromArgb(horizonDarkAlpha, 0, 0, 0);
            var depthBrush = new LinearGradientBrush(
                signedVisualOffset < 0 ? farShade : nearShade,
                signedVisualOffset < 0 ? nearShade : farShade,
                new WpfPoint(0.5, 0), new WpfPoint(0.5, 1));
            dc.DrawGeometry(depthBrush, null, facetGeo);
        }

        if (visFacetH >= 5 && realCardMorph > 0.04)
        {
            dc.PushClip(facetGeo);
            double unclampedMidY = (yTopFull + yBotFull) / 2.0;
            double scaleY = Math.Clamp(fullFacetH / Math.Max(1.0, heroCardRect.Height), 0.25, 1.0);
            double scaleX = Math.Clamp(((wTopFull + wBotFull) * 0.5) / Math.Max(1.0, heroCardRect.Width), 0.78, 1.0);

            var tg = new TransformGroup();
            tg.Children.Add(new TranslateTransform(-centerX, -(heroCardRect.Y + heroCardRect.Height / 2.0)));
            tg.Children.Add(new ScaleTransform(scaleX, scaleY));
            tg.Children.Add(new TranslateTransform(centerX, unclampedMidY));
            dc.PushTransform(tg);

            byte contentAlpha = (byte)Math.Clamp(cardAlpha * realCardMorph * Math.Clamp(cosCenter * 1.15, 0.45, 1.0), 0, 255);
            if (contentAlpha > 6)
            {
                host.DrawActiveHUDContent(dc, heroCardRect, item.Label1, item.Label2, item.RawSource1, item.RawSource2, host._app1Vol, host._app2Vol, scale, activeBlend, contentAlpha);
            }

            dc.Pop();
            dc.Pop();
        }

        byte sidePenAlpha = (byte)Math.Clamp(cardAlpha * (0.38 + 0.52 * activeBlend), 0, 225);
        dc.DrawGeometry(null, new WpfPen(new SolidColorBrush(WpfColor.FromArgb(sidePenAlpha, 255, 255, 255)), 1.0 + 0.5 * activeBlend), facetGeo);
    }
}