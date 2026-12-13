using System.Windows;
using System.Windows.Media;

using WpfColor = System.Windows.Media.Color;
using WpfPen = System.Windows.Media.Pen;
using WpfPoint = System.Windows.Point;

namespace AudioCrossfader.Wpf;

public sealed class VerticalSquashStretchStyle : ICarouselStyle
{
    public string DisplayName => "Vertical Squash & Stretch";
    public CarouselCategory Category => CarouselCategory.Compact;
    public int SortOrder => 60;

    public void Render(CrossfadeOverlayWindow host, DrawingContext dc, Rect heroRect, double baseH, double scale)
    {
        double t = 1.0 - Math.Clamp(host._compactTransitionProgress, 0f, 1f);
        double ease = 0.5 - 0.5 * Math.Cos(t * Math.PI);
        double radius = CrossfadeOverlayWindow.GetWin11CornerRadius(scale);

        var (oldLeft, oldRight) = host.ComputeItemHeroColors(host._outgoingCompactItem.Color1Hex, host._outgoingCompactItem.Color2Hex, host._outgoingCompactItem.IsSingleSource);

        double inRatio = Math.Clamp(ease, 0.001, 1.0);
        double outRatio = Math.Clamp(1.0 - inRatio, 0.001, 1.0);
        double splitY = host._compactTransitionDir < 0 ? heroRect.Top + heroRect.Height * outRatio : heroRect.Top + heroRect.Height * inRatio;

        Rect topSlice = new Rect(heroRect.Left, heroRect.Top, heroRect.Width, Math.Max(0, splitY - heroRect.Top));
        Rect botSlice = new Rect(heroRect.Left, splitY, heroRect.Width, Math.Max(0, heroRect.Bottom - splitY));
        Rect inRect = host._compactTransitionDir < 0 ? botSlice : topSlice;
        Rect outRect = host._compactTransitionDir < 0 ? topSlice : botSlice;

        var outerGeo = new RectangleGeometry(heroRect, radius, radius);
        dc.DrawGeometry(new SolidColorBrush(host.BackdropCharcoal), null, outerGeo);
        dc.PushClip(outerGeo);

        void DrawVertSquashedCard(Rect targetBox, double scaleY, bool isIncoming, byte alpha)
        {
            if (targetBox.Height < 0.5 || scaleY < 0.005 || alpha < 4) return;
            dc.PushClip(new RectangleGeometry(targetBox));

            var tg = new TransformGroup();
            tg.Children.Add(new TranslateTransform(0, -heroRect.Y));
            tg.Children.Add(new ScaleTransform(1.0, scaleY));
            tg.Children.Add(new TranslateTransform(0, targetBox.Y));
            dc.PushTransform(tg);

            if (isIncoming)
            {
                host.FillRoundedCardGradient(dc, outerGeo, heroRect, CrossfadeOverlayWindow.WithAlpha(host._renderedBgLeft, alpha), CrossfadeOverlayWindow.WithAlpha(host._renderedBgRight, alpha));
                host.DrawActiveHUDContent(dc, heroRect, host._app1Label, host._app2Label, host._rawSource1, host._rawSource2, host._app1Vol, host._app2Vol, scale, 1.0, alpha);
            }
            else
            {
                host.FillRoundedCardGradient(dc, outerGeo, heroRect, CrossfadeOverlayWindow.WithAlpha(oldLeft, alpha), CrossfadeOverlayWindow.WithAlpha(oldRight, alpha));
                host.DrawActiveHUDContent(dc, heroRect, host._outgoingCompactItem.Label1, host._outgoingCompactItem.Label2, host._outgoingCompactItem.RawSource1, host._outgoingCompactItem.RawSource2, host._app1Vol, host._app2Vol, scale, 1.0, alpha);
            }

            dc.Pop();
            dc.Pop();
        }

        byte outAlpha = (byte)Math.Clamp((1.0 - ease * 0.65) * 255.0, 0, 255);
        if (outRatio > 0.005) DrawVertSquashedCard(outRect, outRatio, false, outAlpha);
        DrawVertSquashedCard(inRect, inRatio, true, 255);

        if (ease > 0.02 && ease < 0.98)
        {
            byte seamAlpha = (byte)(Math.Sin(ease * Math.PI) * 210.0);
            dc.DrawLine(new WpfPen(new SolidColorBrush(WpfColor.FromArgb(seamAlpha, 255, 255, 255)), 1.5 * scale),
                new WpfPoint(heroRect.Left + 1, splitY), new WpfPoint(heroRect.Right - 1, splitY));
        }

        dc.Pop();
        dc.DrawGeometry(null, new WpfPen(new SolidColorBrush(WpfColor.FromArgb(220, 255, 255, 255)), 1.5), outerGeo);
    }
}