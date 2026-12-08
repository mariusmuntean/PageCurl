using SkiaSharp.Views.Maui;
using SkiaSharp.Views.Maui.Controls;

namespace PageCurl.Demo.Views;

// One page of the Book scene (plan item D7), drawn as text at the view's
// size, so it stays sharp at any page size. Past the last page it is a blank
// sheet: the paper under an odd final page as it turns in. Screen readers get
// the page number and its text; a blank sheet is left out.
internal sealed class BookPageView : SKCanvasView
{
    private readonly BookPageStyle _style;

    public BookPageView(BookPageStyle style, int pageIndex)
    {
        _style = style ?? throw new ArgumentNullException(nameof(style));
        ArgumentOutOfRangeException.ThrowIfNegative(pageIndex);
        PageIndex = pageIndex;
        EnableTouchEvents = false;
        InputTransparent = true;
        if (IsBlank)
            AutomationProperties.SetIsInAccessibleTree(this, false);
        else
            SemanticProperties.SetDescription(this, style.Book.Pages[pageIndex].AccessibleText);
    }

    public int PageIndex { get; }

    public bool IsBlank => PageIndex >= _style.Book.PageCount;

    protected override void OnPaintSurface(SKPaintSurfaceEventArgs e)
    {
        base.OnPaintSurface(e);
        _style.Draw(e.Surface.Canvas, e.Info.Width, e.Info.Height, PageIndex);
    }
}
