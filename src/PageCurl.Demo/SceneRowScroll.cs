namespace PageCurl.Demo;

// The compact layout's scene row scrolls horizontally. When a scene is
// selected (by a tap, a command or a launch variable) the row scrolls the
// least distance that shows the whole selected button, plus a small margin,
// so no scene button stays partly behind an edge.
internal static class SceneRowScroll
{
    public const double Margin = 8;

    public static double OffsetToReveal(double scrollX, double viewportWidth, double contentWidth, double left, double width)
    {
        var maximum = Math.Max(0, contentWidth - viewportWidth);
        var target = scrollX;
        if (left + width + Margin > scrollX + viewportWidth) target = left + width + Margin - viewportWidth;
        if (left - Margin < target) target = left - Margin;
        return Math.Clamp(target, 0, maximum);
    }
}
