using System.Windows;
using System.Windows.Media;

namespace AudioCrossfader.Wpf;

public sealed class CompactInstantCutStyle : ICarouselStyle
{
    public string DisplayName => "Instant Cut";
    public CarouselCategory Category => CarouselCategory.Compact;
    public int SortOrder => 70;
    public bool IsInstantCut => true;

    public void Render(CrossfadeOverlayWindow host, DrawingContext dc, Rect heroRect, double baseH, double scale) =>
        host.DrawStandardHeroCard(dc, heroRect, scale);
}