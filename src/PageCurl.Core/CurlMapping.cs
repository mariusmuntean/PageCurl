using System.Numerics;

namespace PageCurl.Core;

internal enum CurlMappingKind
{
    Flat,
    Cylinder,
    Cone,
}

/// <summary>
/// Per-pose parameters of the material-point mapping shared by
/// <see cref="PageCurlGeometry.Build"/> and <see cref="PageCurlGeometry.MapPoint"/>.
/// </summary>
internal readonly struct CurlMapping
{
    public CurlMappingKind Kind { get; init; }

    public Vector2 PageSize { get; init; }

    // Cylinder: unit pull direction, curl axis and arc parameters.
    public Vector2 Direction { get; init; }

    public Vector2 Axis { get; init; }

    public float CurlStart { get; init; }

    public float Radius { get; init; }

    public float CurlLength { get; init; }

    public float TangentAngle { get; init; }

    public float FacingSign { get; init; }

    // Spreads: rigid rotation around the hinge in the free-edge frame.
    public bool TurnAcrossHinge { get; init; }

    public PageEdge FreeEdge { get; init; }

    public float HingeCosine { get; init; }

    public float HingeSine { get; init; }

    // Cone: pinned apex and developable-cone parameters.
    public PageAnchor Anchor { get; init; }

    public Vector2 Apex { get; init; }

    public Vector2 GrabVector { get; init; }

    public Vector2 BaseDirection { get; init; }

    public float ConeSine { get; init; }

    public float ConeCosine { get; init; }

    public static CurlMapping Flat(Vector2 pageSize) => new()
    {
        Kind = CurlMappingKind.Flat,
        PageSize = pageSize,
    };
}

/// <summary>One mapped material point: rendered position, depth, shade and facing.</summary>
internal readonly record struct MappedPoint(Vector2 Position, float Depth, float Shade, float Facing);
