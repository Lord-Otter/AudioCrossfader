using System.Windows;
using System.Windows.Media;

using WpfColor = System.Windows.Media.Color;
using WpfPen = System.Windows.Media.Pen;
using WpfPoint = System.Windows.Point;

namespace AudioCrossfader.Wpf;

public sealed class SquashStretchPushStyle : ICarouselStyle
{
    public string DisplayName => "Squash & Stretch Push";
    public CarouselCategory Category => CarouselCategory.Minimal;
    public int SortOrder => 50;

    public void Render(CrossfadeOverlayWindow host, DrawingContext dc, Rect heroRect, double baseH, double scale)
    {
        double t = 1.0 - Math.Clamp(host._compactTransitionProgress, 0f, 1f);
        double ease = 0.5 - 0.5 * Math.Cos(t * Math.PI);
        double radius = CrossfadeOverlayWindow.GetWin11CornerRadius(scale);

        var (oldLeft, oldRight) = host.ComputeItemHeroColors(host._outgoingCompactItem.Color1Hex, host._outgoingCompactItem.Color2Hex, host._outgoingCompactItem.IsSingleSource);

        double inRatio = Math.Clamp(ease, 0.001, 1.0);
        double outRatio = Math.Clamp(1.0 - inRatio, 0.001, 1.0);
        double splitX = host._compactTransitionDir < 0 ? heroRect.Left + heroRect.Width * outRatio : heroRect.Left + heroRect.Width * inRatio;

        Rect leftSlice = new Rect(heroRect.Left, heroRect.Y, Math.Max(0, splitX - heroRect.Left), heroRect.Height);
        Rect rightSlice = new Rect(splitX, heroRect.Y, Math.Max(0, heroRect.Right - splitX), heroRect.Height);
        Rect inRect = host._compactTransitionDir < 0 ? rightSlice : leftSlice;
        Rect outRect = host._compactTransitionDir < 0 ? leftSlice : rightSlice;

        var outerGeo = new RectangleGeometry(heroRect, radius, radius);
        dc.DrawGeometry(new SolidColorBrush(host.BackdropCharcoal), null, outerGeo);
        dc.PushClip(outerGeo);

        void DrawSquashedCard(Rect targetBox, double scaleX, bool isIncoming, byte alpha)
        {
            if (targetBox.Width < 0.5 || scaleX < 0.005 || alpha < 4) return;
            dc.PushClip(new RectangleGeometry(targetBox));

            var tg = new TransformGroup();
            tg.Children.Add(new TranslateTransform(-heroRect.X, 0));
            tg.Children.Add(new ScaleTransform(scaleX, 1.0));
            tg.Children.Add(new TranslateTransform(targetBox.X, 0));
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
        if (outRatio > 0.005) DrawSquashedCard(outRect, outRatio, false, outAlpha);
        DrawSquashedCard(inRect, inRatio, true, 255);

        if (ease > 0.02 && ease < 0.98)
        {
            byte seamAlpha = (byte)(Math.Sin(ease * Math.PI) * 210.0);
            dc.DrawLine(new WpfPen(new SolidColorBrush(WpfColor.FromArgb(seamAlpha, 255, 255, 255)), 1.6 * scale),
                new WpfPoint(splitX, heroRect.Top + 1), new WpfPoint(splitX, heroRect.Bottom - 1));
        }

        dc.Pop();
        dc.DrawGeometry(null, new WpfPen(new SolidColorBrush(WpfColor.FromArgb(220, 255, 255, 255)), 1.5), outerGeo);
    }
}