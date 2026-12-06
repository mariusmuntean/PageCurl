namespace PageCurl.Maui;

/// <summary>
/// How a <see cref="PageTurnView"/> lights a turning page.
/// </summary>
public enum PageLightingQuality
{
    /// <summary>
    /// The library's choice. Currently <see cref="Vertex"/>.
    /// </summary>
    Auto = 0,

    /// <summary>
    /// Per-vertex shading of the curl, the lighting of earlier releases. Used on
    /// every backend.
    /// </summary>
    Vertex = 1,

    /// <summary>
    /// Per-vertex shading plus an SkSL lighting effect evaluated per pixel on the
    /// GPU: a specular highlight along the bend, a soft shadow cast on the page
    /// underneath and a shadow along the turning sheet's edges. The view falls
    /// back to <see cref="Vertex"/> on the software backend and when the effect
    /// cannot be compiled.
    /// </summary>
    Shader = 2,
}
