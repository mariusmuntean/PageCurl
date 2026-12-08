namespace PageCurl.Core;

/// <summary>
/// Reusable, fixed-size storage for the adaptive front and back triangle
/// streams written by <see cref="PageCurlGeometry.BuildAdaptive"/>.
/// </summary>
/// <remarks>
/// Unlike <see cref="PageMeshBuffer"/>, the vertex count does not depend on
/// <see cref="PageCurlOptions.MeshColumns"/> or <see cref="PageCurlOptions.MeshRows"/>:
/// the mesh follows the curl itself. Both streams are plain triangle lists
/// ordered far to near, so they can be drawn without sorting. The arrays are
/// allocated once; their length is the capacity.
/// </remarks>
public sealed class PageAdaptiveMeshBuffer
{
    public PageAdaptiveMeshBuffer()
    {
        FrontVertices = new MeshVertex[PageCurlGeometry.AdaptiveStreamCapacity];
        BackVertices = new MeshVertex[PageCurlGeometry.AdaptiveStreamCapacity];
        FrontStrips = new AdaptiveStrip[PageCurlGeometry.AdaptiveMaximumStrips];
        BackStrips = new AdaptiveStrip[PageCurlGeometry.AdaptiveMaximumStrips];
        ReorderScratch = new MeshVertex[PageCurlGeometry.AdaptiveStreamCapacity];
    }

    /// <summary>Front-facing triangles, three vertices each, far to near.</summary>
    public MeshVertex[] FrontVertices { get; }

    /// <summary>Underside triangles, three vertices each, far to near.</summary>
    public MeshVertex[] BackVertices { get; }

    public int FrontVertexCount { get; internal set; }

    public int BackVertexCount { get; internal set; }

    // Spread turns: per-strip ranges and depths of each stream, used to check
    // strip order after the hinge rotation and to reorder strips if needed.
    internal AdaptiveStrip[] FrontStrips { get; }

    internal AdaptiveStrip[] BackStrips { get; }

    internal MeshVertex[] ReorderScratch { get; }

    internal int FrontStripCount { get; set; }

    internal int BackStripCount { get; set; }

    /// <summary>Whether the last build reordered strips by depth (spreads only).</summary>
    internal bool LastBuildReorderedStrips { get; set; }

    internal struct AdaptiveStrip
    {
        public int Start;
        public int Count;
        public float Depth;
    }
}
