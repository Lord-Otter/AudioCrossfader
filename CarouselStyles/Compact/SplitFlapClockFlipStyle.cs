using System.Windows;
using System.Windows.Media;

using WpfColor = System.Windows.Media.Color;
using WpfPen = System.Windows.Media.Pen;
using WpfPoint = System.Windows.Point;

namespace AudioCrossfader.Wpf;

public sealed class SplitFlapClockFlipStyle : ICarouselStyle
{
    public string DisplayName => "Split-Flap Clock Flip";
    public CarouselCategory Category => CarouselCategory.Compact;
    public int SortOrder => 30;

    public void Render(CrossfadeOverlayWindow host, DrawingContext dc, Rect heroRect, double baseH, double scale)
    {
        double t = 1.0 - Math.Clamp(host._compactTransitionProgress, 0f, 1f);
        double ease = 1.0 - Math.Pow(1.0 - t, 3.0);
        double radius = CrossfadeOverlayWindow.GetWin11CornerRadius(scale);
        double midY = heroRect.Y + heroRect.Height / 2.0;
        double halfH = heroRect.Height / 2.0;

        var (oldLeft, oldRight) = host.ComputeItemHeroColors(host._outgoingCompactItem.Color1Hex, host._outgoingCompactItem.Color2Hex, host._outgoingCompactItem.IsSingleSource);
        var heroGeo = new RectangleGeometry(heroRect, radius, radius);

        void DrawCardHalf(Rect clipHalf, bool isIncoming, int shadeDelta)
        {
            dc.PushClip(new RectangleGeometry(clipHalf));
            if (isIncoming)
            {
                host.FillRoundedCardGradient(dc, heroGeo, heroRect, host._renderedBgLeft, host._renderedBgRight);
                host.DrawActiveHUDContent(dc, heroRect, host._app1Label, host._app2Label, host._rawSource1, host._rawSource2, host._app1Vol, host._app2Vol, scale, 1.0);
            }
            else
            {
                host.FillRoundedCardGradient(dc, heroGeo, heroRect, oldLeft, oldRight);
                host.DrawActiveHUDContent(dc, heroRect, host._outgoingCompactItem.Label1, host._outgoingCompactItem.Label2, host._outgoingCompactItem.RawSource1, host._outgoingCompactItem.RawSource2, host._app1Vol, host._app2Vol, scale, 1.0);
            }

            if (shadeDelta != 0)
            {
                WpfColor shadeCol = shadeDelta > 0
                    ? WpfColor.FromArgb((byte)Math.Clamp(shadeDelta, 0, 140), 255, 255, 255)
                    : WpfColor.FromArgb((byte)Math.Clamp(-shadeDelta, 0, 180), 0, 0, 0);
                dc.DrawGeometry(new SolidColorBrush(shadeCol), null, heroGeo);
            }

            dc.DrawGeometry(null, new WpfPen(new SolidColorBrush(WpfColor.FromArgb(200, 255, 255, 255)), 1.4), heroGeo);
            dc.Pop();
        }

        Rect topHalfRect = new Rect(heroRect.X - 2, heroRect.Y - 2, heroRect.Width + 4, halfH + 2);
        Rect botHalfRect = new Rect(heroRect.X - 2, midY, heroRect.Width + 4, halfH + 2);

        if (host._compactTransitionDir >= 0)
        {
            DrawCardHalf(topHalfRect, isIncoming: true, 0);
            DrawCardHalf(botHalfRect, isIncoming: false, -35);

            double flapScaleY = ease < 0.5 ? Math.Max(0.04, 1.0 - ease * 2.0) : Math.Max(0.04, (ease - 0.5) * 2.0);
            dc.PushTransform(new ScaleTransform(1.0, flapScaleY, heroRect.X + heroRect.Width / 2.0, midY));
            if (ease < 0.5) DrawCardHalf(topHalfRect, false, -(int)((1.0 - flapScaleY) * 130));
            else DrawCardHalf(botHalfRect, true, (int)((1.0 - flapScaleY) * 90));
            dc.Pop();
        }
        else
        {
            DrawCardHalf(topHalfRect, isIncoming: false, -35);
            DrawCardHalf(botHalfRect, isIncoming: true, 0);

            double flapScaleY = ease < 0.5 ? Math.Max(0.04, 1.0 - ease * 2.0) : Math.Max(0.04, (ease - 0.5) * 2.0);
            dc.PushTransform(new ScaleTransform(1.0, flapScaleY, heroRect.X + heroRect.Width / 2.0, midY));
            if (ease < 0.5) DrawCardHalf(botHalfRect, false, (int)((1.0 - flapScaleY) * 90));
            else DrawCardHalf(topHalfRect, true, -(int)((1.0 - flapScaleY) * 130));
            dc.Pop();
        }

        dc.DrawLine(new WpfPen(new SolidColorBrush(WpfColor.FromArgb(190, 10, 10, 14)), Math.Max(1.5, 1.8 * scale)),
            new WpfPoint(heroRect.Left + 1, midY), new WpfPoint(heroRect.Right - 1, midY));
    }
}