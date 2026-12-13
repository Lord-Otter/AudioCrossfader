using System.Windows;
using System.Windows.Media;

namespace AudioCrossfader.Wpf;

public sealed class MinimalCardFlipStyle : ICarouselStyle
{
    public string DisplayName => "Card Flip";
    public CarouselCategory Category => CarouselCategory.Minimal;
    public int SortOrder => 20;

    public void Render(CrossfadeOverlayWindow host, DrawingContext dc, Rect heroRect, double baseH, double scale) =>
        CompactCardFlipStyle.RenderCardFlip(host, dc, heroRect, scale);
}