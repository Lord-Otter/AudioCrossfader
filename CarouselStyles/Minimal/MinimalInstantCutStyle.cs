using System.Windows;
using System.Windows.Media;

namespace AudioCrossfader.Wpf;

public sealed class MinimalInstantCutStyle : ICarouselStyle
{
    public string DisplayName => "Instant Cut";
    public CarouselCategory Category => CarouselCategory.Minimal;
    public int SortOrder => 60;
    public bool IsInstantCut => true;

    public void Render(CrossfadeOverlayWindow host, DrawingContext dc, Rect heroRect, double baseH, double scale) =>
        host.DrawStandardHeroCard(dc, heroRect, scale);
}