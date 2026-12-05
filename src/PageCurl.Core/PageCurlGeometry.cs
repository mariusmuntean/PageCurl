using System.Diagnostics.CodeAnalysis;
using System.Numerics;

namespace PageCurl.Core;

/// <summary>Builds a reusable, shaded developable page curl mesh.</summary>
[SuppressMessage("Naming", "CA1720", Justification =
    "Existing pointer parameters describe input coordinates and retain named-argument compatibility.")]
public static partial class PageCurlGeometry
{
    private const float Epsilon = 0.0001f;

    public static CurlPose ComputePose(
        Vector2 pageSize,
        Vector2 dragStart,
        Vector2 pointer,
        PageTurnDirection direction,
        float progress,
        PageCurlOptions options)
    {
        var hingeEdge = direction == PageTurnDirection.Forward ? PageEdge.Left : PageEdge.Right;
        var freeEdge = direction == PageTurnDirection.Forward ? PageEdge.Right : PageEdge.Left;
        return ComputePose(pageSize, dragStart, pointer, hingeEdge, freeEdge, direction, progress, options);
    }

    /// <summary>
    /// Computes a curl in the frame of the selected free edge while retaining
    /// the physical hinge for renderers that need to anchor that edge.
    /// </summary>
    public static CurlPose ComputePose(
        Vector2 pageSize,
        Vector2 dragStart,
        Vector2 pointer,
        PageEdge hingeEdge,
        PageEdge freeEdge,
        PageTurnDirection direction,
        float progress,
        PageCurlOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        options.Validate();

        if (!IsValidPageSize(pageSize) || !IsFinite(dragStart) || !IsFinite(pointer))
        {
            return CurlPose.Inactive(direction);
        }

        var resolvedFreeEdge = ResolveFreeEdge(hingeEdge, freeEdge, direction);
        var resolvedHingeEdge = ResolveHingeEdge(hingeEdge, resolvedFreeEdge, direction);
        var localPageSize = ToLocalPageSize(pageSize, resolvedFreeEdge);
        var localDragStart = ToFreeLocal(dragStart, pageSize, resolvedFreeEdge);
        var localPointer = ToFreeLocal(pointer, pageSize, resolvedFreeEdge);
        var clampedProgress = Math.Clamp(progress, 0, 1);
        // Continue along the release trajectory while settling. Animating only
        // the edge-normal coordinate makes a diagonal corner pull rotate toward
        // the adjacent edge just before it closes, producing a second snap.
        var travelScale = options.TurnAcrossHinge ? 2f : 1f;
        var pointerProgress = Math.Clamp(
            (localDragStart.X - localPointer.X) / MathF.Max(localDragStart.X * travelScale, Epsilon),
            0,
            1);
        var animatedPointer = pointerProgress > Epsilon
            ? localDragStart
                + ((localPointer - localDragStart) * (clampedProgress / pointerProgress))
            : new Vector2(
                localDragStart.X * (1f - (clampedProgress * travelScale)),
                localDragStart.Y);
        var delta = animatedPointer - localDragStart;
        var distance = delta.Length();
        var curlDirection = distance > Epsilon
            ? Vector2.Normalize(delta)
            : -Vector2.UnitX;

        var baseRadius = MathF.Max(localPageSize.X * options.RadiusScale, 1f);
        var flatRadius = MathF.Max(localPageSize.X * 4f, baseRadius);
        var curlAmount = MathF.Sin(MathF.PI * clampedProgress);
        var radius = baseRadius + ((flatRadius - baseRadius) * (1f - curlAmount));
        var curlLength = MathF.PI * radius;

        var position = animatedPointer;
        if (!options.TurnAcrossHinge && distance > curlLength)
        {
            position -= curlDirection * ((distance - curlLength) * 0.5f);
        }

        var screenPosition = FromFreeLocal(position, pageSize, resolvedFreeEdge);
        var screenDirection = FromFreeLocalVector(curlDirection, resolvedFreeEdge);
        return new(
            screenPosition,
            screenDirection,
            radius,
            clampedProgress,
            direction,
            clampedProgress > Epsilon)
        {
            HingeEdge = resolvedHingeEdge,
            FreeEdge = resolvedFreeEdge,
            DragStart = dragStart,
            HasDragStart = true,
        };
    }

    public static void Build(
        PageMeshBuffer buffer,
        Vector2 pageSize,
        CurlPose pose,
        PageCurlOptions options)
    {
        ArgumentNullException.ThrowIfNull(buffer);
        ArgumentNullException.ThrowIfNull(options);
        options.Validate();

        var mapping = PrepareMappingCore(pageSize, pose, options);
        switch (mapping.Kind)
        {
            case CurlMappingKind.Cone:
                BuildCornerCone(buffer, in mapping);
                return;
            case CurlMappingKind.Cylinder:
                BuildCylinder(buffer, in mapping);
                return;
            default:
                WriteFlatPage(buffer, pageSize);
                return;
        }
    }

    /// <summary>
    /// Prepares the reference mapping of material page points for one pose.
    /// <see cref="Build"/> uses the same mapping for every mesh vertex.
    /// </summary>
    internal static CurlMapping PrepareMapping(Vector2 pageSize, CurlPose pose, PageCurlOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        options.Validate();
        return PrepareMappingCore(pageSize, pose, options);
    }

    /// <summary>
    /// Maps one material point, in page coordinates, to its rendered position,
    /// depth, clamped shade and facing. Facing is positive on the front, negative
    /// on the underside, and zero for cones, whose triangles are classified by
    /// surface orientation instead.
    /// </summary>
    internal static MappedPoint MapPoint(in CurlMapping mapping, Vector2 source)
    {
        switch (mapping.Kind)
        {
            case CurlMappingKind.Cylinder:
                var point = MapCylinderSurface(in mapping, source);
                return mapping.TurnAcrossHinge ? RotateAcrossHinge(in mapping, point) : point;
            case CurlMappingKind.Cone:
                return MapCone(in mapping, source);
            default:
                return new MappedPoint(source, 0, 1, 1);
        }
    }

    private static CurlMapping PrepareMappingCore(Vector2 pageSize, CurlPose pose, PageCurlOptions options)
    {
        if (!IsValidPageSize(pageSize)
            || !pose.IsActive
            || !IsFinite(pose.Position)
            || !IsFinite(pose.Direction)
            || pose.Direction.LengthSquared() <= Epsilon
            || !float.IsFinite(pose.Progress)
            || pose.Progress is <= Epsilon or > 1
            || !float.IsFinite(pose.Radius)
            || pose.Radius <= Epsilon)
        {
            return CurlMapping.Flat(pageSize);
        }

        if (pose.LockedAnchor.IsCorner())
        {
            return PrepareCone(pageSize, pose);
        }

        var freeEdge = ResolveFreeEdge(pose.HingeEdge, pose.FreeEdge, pose.TurnDirection);
        var hingeEdge = ResolveHingeEdge(pose.HingeEdge, freeEdge, pose.TurnDirection);
        var grabSource = pose.HasDragStart && IsFinite(pose.DragStart)
            ? pose.DragStart
            : EdgeCenter(freeEdge, pageSize);
        var drag = grabSource - pose.Position;
        if (drag.LengthSquared() <= Epsilon)
        {
            drag = -pose.Direction;
        }

        var direction = Vector2.Normalize(drag);
        var axis = new Vector2(-direction.Y, direction.X);
        var minimumRadius = MathF.Min(pageSize.X, pageSize.Y) * 0.06f;
        var radius = MathF.Max(pose.Radius, minimumRadius);
        var grabProjection = Vector2.Dot(grabSource, direction);
        var requestedTravel = Vector2.Distance(grabSource, pose.Position);
        var hingeProjection = MaximumEdgeProjection(hingeEdge, pageSize, direction);
        var maximumArcLength = MathF.Max(0, grabProjection - hingeProjection);
        var hingeRotation = 0f;
        var tangentAngle = MathF.PI * .5f;
        var facingSign = 1f;
        float curlStart;
        if (options.TurnAcrossHinge)
        {
            // Keep the entire spine in the unbent region. A rigid rotation
            // about that spine provides the remaining travel, so an angled
            // cylinder can follow the hand without stretching its attachment.
            var sheetProjection = MathF.Max(0, direction.X * pageSize.X) + MathF.Max(0, direction.Y * pageSize.Y);
            var bendLength = (sheetProjection - hingeProjection) * MathF.Sin(MathF.PI * pose.Progress);
            curlStart = sheetProjection - MathF.Max(0, bendLength);
            var bentGrab = CylinderPoint(grabProjection, curlStart, radius);
            var grabWorld = direction * bentGrab.X + axis * Vector2.Dot(grabSource, axis);
            var localGrab = ToFreeLocal(grabWorld, pageSize, freeEdge);
            var target = ToFreeLocal(pose.Position, pageSize, freeEdge).X;
            var reach = MathF.Sqrt(localGrab.X * localGrab.X + bentGrab.Y * bentGrab.Y);
            hingeRotation = reach > Epsilon
                ? Math.Clamp(MathF.Acos(Math.Clamp(target / reach, -1, 1)) - MathF.Atan2(bentGrab.Y, localGrab.X), 0, MathF.PI)
                : MathF.PI * pose.Progress;
            var outward = FromFreeLocalVector(Vector2.UnitX, freeEdge);
            var normalPull = Vector2.Dot(direction, outward);
            tangentAngle = MathF.Atan2(MathF.Cos(hingeRotation), normalPull * MathF.Sin(hingeRotation));
            if (tangentAngle < 0) tangentAngle += MathF.PI;
            facingSign = hingeRotation <= MathF.PI * .5f ? 1 : -1;
        }
        else
        {
            radius = FitRadiusToTravel(maximumArcLength, requestedTravel, radius, minimumRadius);
            var arcLength = MathF.Min(SolveArcLength(requestedTravel, radius), maximumArcLength);
            curlStart = grabProjection - arcLength;
            // A pull nearly parallel to the hinge can put the grab behind it,
            // leaving no arc. Start the fold at the hinge so it never bends;
            // this meets the limit of poses with the grab just in front.
            if (grabProjection < hingeProjection)
            {
                curlStart = hingeProjection;
            }
        }

        return new CurlMapping
        {
            Kind = CurlMappingKind.Cylinder,
            PageSize = pageSize,
            Direction = direction,
            Axis = axis,
            CurlStart = curlStart,
            Radius = radius,
            CurlLength = MathF.PI * radius,
            TangentAngle = tangentAngle,
            FacingSign = facingSign,
            TurnAcrossHinge = options.TurnAcrossHinge,
            FreeEdge = freeEdge,
            HingeCosine = MathF.Cos(hingeRotation),
            HingeSine = MathF.Sin(hingeRotation),
        };
    }

    private static CurlMapping PrepareCone(Vector2 pageSize, CurlPose pose)
    {
        const float minimumConeSine = 0.08f;
        var apex = pose.LockedAnchor.GetPosition(pageSize);
        var grabSource = pose.HasDragStart && IsFinite(pose.DragStart)
            ? pose.DragStart
            : OppositeCorner(pose.LockedAnchor, pageSize);
        var grabVector = grabSource - apex;
        var grabLength = grabVector.Length();
        if (grabLength <= Epsilon)
        {
            return CurlMapping.Flat(pageSize);
        }

        var pointerVector = pose.Position - apex;
        var pointerLength = pointerVector.Length();
        var baseDirection = pointerLength > Epsilon
            ? pointerVector / pointerLength
            : SafeConeDirection(pose.Direction, grabVector);
        var coneSine = Math.Clamp(pointerLength / grabLength, minimumConeSine, 1f);
        return new CurlMapping
        {
            Kind = CurlMappingKind.Cone,
            PageSize = pageSize,
            Anchor = pose.LockedAnchor,
            Apex = apex,
            GrabVector = grabVector,
            BaseDirection = baseDirection,
            ConeSine = coneSine,
            ConeCosine = MathF.Sqrt(MathF.Max(0, 1f - (coneSine * coneSine))),
        };
    }

    // The unrotated developable cylinder. Spread turns apply RotateAcrossHinge
    // afterwards, so seam intersections are found before the rigid rotation.
    private static MappedPoint MapCylinderSurface(in CurlMapping mapping, Vector2 source)
    {
        var curlStart = mapping.CurlStart;
        var radius = mapping.Radius;
        var sourceProjection = Vector2.Dot(source, mapping.Direction);
        var axisProjection = Vector2.Dot(source, mapping.Axis);
        var distanceIntoCurl = sourceProjection - curlStart;
        var transformedProjection = sourceProjection;
        var depth = 0f;
        var shade = 1f;
        var facing = mapping.FacingSign * (curlStart + radius * mapping.TangentAngle - sourceProjection);

        if (distanceIntoCurl >= mapping.CurlLength)
        {
            transformedProjection = curlStart - (distanceIntoCurl - mapping.CurlLength);
            depth = radius * 2f;
            shade = ComputeCylinderShade(MathF.PI);
        }
        else if (distanceIntoCurl > 0)
        {
            var theta = distanceIntoCurl / radius;
            transformedProjection = curlStart + (radius * MathF.Sin(theta));
            depth = radius - (radius * MathF.Cos(theta));
            shade = ComputeCylinderShade(theta);
        }

        var world = (mapping.Direction * transformedProjection) + (mapping.Axis * axisProjection);
        return new MappedPoint(world, depth, Math.Clamp(shade, 0.1f, 1f), facing);
    }

    private static MappedPoint RotateAcrossHinge(in CurlMapping mapping, MappedPoint point)
    {
        var local = ToFreeLocal(point.Position, mapping.PageSize, mapping.FreeEdge);
        var rotated = new Vector2(local.X * mapping.HingeCosine - point.Depth * mapping.HingeSine, local.Y);
        return new MappedPoint(
            FromFreeLocal(rotated, mapping.PageSize, mapping.FreeEdge),
            local.X * mapping.HingeSine + point.Depth * mapping.HingeCosine,
            point.Shade,
            point.Facing);
    }

    private static MappedPoint MapCone(in CurlMapping mapping, Vector2 source)
    {
        var sourceVector = source - mapping.Apex;
        var slantDistance = sourceVector.Length();
        if (slantDistance <= Epsilon)
        {
            return new MappedPoint(mapping.Apex, 0, 1, 0);
        }

        return MapConeGenerator(in mapping, slantDistance, SignedAngle(mapping.GrabVector, sourceVector));
    }

    // One cone generator: the material ray at the given signed angle from the
    // grab vector, at the given distance from the apex.
    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.AggressiveInlining)]
    private static MappedPoint MapConeGenerator(in CurlMapping mapping, float slantDistance, float materialAngle)
    {
        var angle = materialAngle / mapping.ConeSine;
        var screenDirection = Rotate(mapping.BaseDirection, angle);
        var world = mapping.Apex + (screenDirection * (slantDistance * mapping.ConeSine));
        var depth = slantDistance * mapping.ConeCosine;
        var shade = 0.3f + (0.7f * MathF.Abs(MathF.Cos(angle * 0.55f)));
        return new MappedPoint(world, depth, Math.Clamp(shade, 0.1f, 1f), 0);
    }

    private static void BuildCylinder(PageMeshBuffer buffer, in CurlMapping mapping)
    {
        var pageSize = mapping.PageSize;
        var columns = buffer.Columns;
        var rows = buffer.Rows;

        for (var row = 0; row <= rows; row++)
        {
            var v = row / (float)rows;
            var sourceY = pageSize.Y * v;
            for (var column = 0; column <= columns; column++)
            {
                var u = column / (float)columns;
                var source = new Vector2(pageSize.X * u, sourceY);
                var point = MapCylinderSurface(in mapping, source);
                var texture = new Vector2(
                    Math.Clamp(source.X / pageSize.X, 0, 1),
                    Math.Clamp(source.Y / pageSize.Y, 0, 1));
                buffer.Grid[(row * (columns + 1)) + column] =
                    new PageMeshBuffer.GridVertex(
                        point.Position,
                        texture,
                        point.Shade,
                        point.Depth,
                        point.Facing);
            }
        }

        var gridVertexCount = buffer.BaseGridVertexCount;
        var orderCount = 0;
        for (var row = 0; row < rows; row++)
        {
            for (var column = 0; column < columns; column++)
            {
                var topLeft = (row * (columns + 1)) + column;
                var topRight = topLeft + 1;
                var bottomLeft = topLeft + columns + 1;
                var bottomRight = bottomLeft + 1;
                AddClippedTriangle(buffer, ref gridVertexCount, ref orderCount, topLeft, topRight, bottomLeft, in mapping);
                AddClippedTriangle(buffer, ref gridVertexCount, ref orderCount, topRight, bottomRight, bottomLeft, in mapping);
            }
        }

        if (mapping.TurnAcrossHinge)
        {
            for (var i = 0; i < gridVertexCount; i++)
            {
                var vertex = buffer.Grid[i];
                var rotated = RotateAcrossHinge(
                    in mapping,
                    new MappedPoint(vertex.Position, vertex.Depth, vertex.Shade, vertex.Facing));
                buffer.Grid[i] = new(rotated.Position, vertex.TextureCoordinate,
                    vertex.Shade, rotated.Depth, vertex.Facing);
            }
            // Depth order is evaluated after the rigid hinge rotation.
            for (var i = 0; i < orderCount; i++)
            {
                ref var order = ref buffer.Orders[i];
                order.Depth = (buffer.Grid[order.A].Depth + buffer.Grid[order.B].Depth + buffer.Grid[order.C].Depth) / 3;
            }
        }
        WriteOrderedTriangles(buffer, orderCount);
    }

    private static void BuildCornerCone(PageMeshBuffer buffer, in CurlMapping mapping)
    {
        var pageSize = mapping.PageSize;
        var columns = buffer.Columns;
        var rows = buffer.Rows;

        for (var row = 0; row <= rows; row++)
        {
            var v = row / (float)rows;
            var sourceY = pageSize.Y * v;
            for (var column = 0; column <= columns; column++)
            {
                var u = column / (float)columns;
                var source = new Vector2(pageSize.X * u, sourceY);
                var point = MapCone(in mapping, source);
                var texture = new Vector2(u, v);
                buffer.Grid[(row * (columns + 1)) + column] =
                    new PageMeshBuffer.GridVertex(
                        point.Position,
                        texture,
                        point.Shade,
                        point.Depth,
                        0);
            }
        }

        var orderCount = 0;
        for (var row = 0; row < rows; row++)
        {
            for (var column = 0; column < columns; column++)
            {
                var topLeft = (row * (columns + 1)) + column;
                var topRight = topLeft + 1;
                var bottomLeft = topLeft + columns + 1;
                var bottomRight = bottomLeft + 1;
                if (mapping.Anchor is PageAnchor.TopLeft or PageAnchor.BottomRight)
                {
                    AddOrientedTriangle(buffer, ref orderCount, topLeft, topRight, bottomRight);
                    AddOrientedTriangle(buffer, ref orderCount, topLeft, bottomRight, bottomLeft);
                }
                else
                {
                    AddOrientedTriangle(buffer, ref orderCount, topLeft, topRight, bottomLeft);
                    AddOrientedTriangle(buffer, ref orderCount, topRight, bottomRight, bottomLeft);
                }
            }
        }

        WriteOrderedTriangles(buffer, orderCount);
    }

    private static void AddOrientedTriangle(
        PageMeshBuffer buffer,
        ref int orderCount,
        int a,
        int b,
        int c)
    {
        var first = buffer.Grid[a];
        var second = buffer.Grid[b];
        var third = buffer.Grid[c];
        var first3 = new Vector3(first.Position, first.Depth);
        var second3 = new Vector3(second.Position, second.Depth);
        var third3 = new Vector3(third.Position, third.Depth);
        var normalZ = Vector3.Cross(second3 - first3, third3 - first3).Z;
        AddTriangleOrder(buffer, ref orderCount, a, b, c, normalZ < 0);
    }

    private static void WriteOrderedTriangles(PageMeshBuffer buffer, int orderCount)
    {
        SortOrders(buffer.Orders, orderCount);
        buffer.FrontVertexCount = 0;
        buffer.BackVertexCount = 0;
        for (var i = 0; i < orderCount; i++)
        {
            ref var order = ref buffer.Orders[i];
            var target = order.IsBack ? buffer.BackVertices : buffer.FrontVertices;
            var count = order.IsBack ? buffer.BackVertexCount : buffer.FrontVertexCount;
            target[count++] = ToMeshVertex(buffer.Grid[order.A]);
            target[count++] = ToMeshVertex(buffer.Grid[order.B]);
            target[count++] = ToMeshVertex(buffer.Grid[order.C]);
            if (order.IsBack)
            {
                buffer.BackVertexCount = count;
            }
            else
            {
                buffer.FrontVertexCount = count;
            }
        }
    }

    private static Vector2 OppositeCorner(PageAnchor anchor, Vector2 pageSize) => anchor switch
    {
        PageAnchor.TopLeft => pageSize,
        PageAnchor.TopRight => new Vector2(0, pageSize.Y),
        PageAnchor.BottomRight => Vector2.Zero,
        PageAnchor.BottomLeft => new Vector2(pageSize.X, 0),
        _ => pageSize * 0.5f,
    };

    private static Vector2 SafeConeDirection(Vector2 poseDirection, Vector2 grabVector)
    {
        var direction = -poseDirection;
        if (direction.LengthSquared() <= Epsilon || !IsFinite(direction))
        {
            direction = grabVector;
        }

        return Vector2.Normalize(direction);
    }

    private static float SignedAngle(Vector2 first, Vector2 second) =>
        MathF.Atan2(Cross(first, second), Vector2.Dot(first, second));

    private static float Cross(Vector2 first, Vector2 second) =>
        (first.X * second.Y) - (first.Y * second.X);

    private static Vector2 Rotate(Vector2 vector, float radians)
    {
        var cosine = MathF.Cos(radians);
        var sine = MathF.Sin(radians);
        return new(
            (vector.X * cosine) - (vector.Y * sine),
            (vector.X * sine) + (vector.Y * cosine));
    }

    private static Vector2 CylinderPoint(float projection, float start, float radius)
    {
        var length = projection - start;
        if (length <= 0) return new(projection, 0);
        if (length >= MathF.PI * radius)
            return new(start - (length - MathF.PI * radius), 2 * radius);
        var angle = length / radius;
        return new(start + radius * MathF.Sin(angle), radius * (1 - MathF.Cos(angle)));
    }

    private static float SolveArcLength(float screenTravel, float radius)
    {
        var halfTurnLength = MathF.PI * radius;
        if (screenTravel >= halfTurnLength)
        {
            return (screenTravel + halfTurnLength) * 0.5f;
        }

        var lower = 0f;
        var upper = halfTurnLength;
        for (var iteration = 0; iteration < 16; iteration++)
        {
            var candidate = (lower + upper) * 0.5f;
            var projectedTravel = candidate - (radius * MathF.Sin(candidate / radius));
            if (projectedTravel < screenTravel)
            {
                lower = candidate;
            }
            else
            {
                upper = candidate;
            }
        }

        return (lower + upper) * 0.5f;
    }

    private static float FitRadiusToTravel(
        float availableArcLength,
        float requestedTravel,
        float preferredRadius,
        float minimumRadius)
    {
        if (ProjectedTravel(availableArcLength, preferredRadius) >= requestedTravel)
        {
            return preferredRadius;
        }

        if (ProjectedTravel(availableArcLength, minimumRadius) <= requestedTravel)
        {
            return minimumRadius;
        }

        var lower = minimumRadius;
        var upper = preferredRadius;
        for (var iteration = 0; iteration < 16; iteration++)
        {
            var candidate = (lower + upper) * 0.5f;
            if (ProjectedTravel(availableArcLength, candidate) > requestedTravel)
            {
                lower = candidate;
            }
            else
            {
                upper = candidate;
            }
        }

        return (lower + upper) * 0.5f;
    }

    private static float ProjectedTravel(float arcLength, float radius)
    {
        var halfTurnLength = MathF.PI * radius;
        return arcLength <= halfTurnLength
            ? arcLength - (radius * MathF.Sin(arcLength / radius))
            : (2f * arcLength) - halfTurnLength;
    }

    private static float MaximumEdgeProjection(PageEdge edge, Vector2 pageSize, Vector2 direction)
    {
        var (first, second) = EdgeEndpoints(edge, pageSize);
        return MathF.Max(Vector2.Dot(first, direction), Vector2.Dot(second, direction));
    }

    private static (Vector2 First, Vector2 Second) EdgeEndpoints(PageEdge edge, Vector2 pageSize) => edge switch
    {
        PageEdge.Top => (Vector2.Zero, new Vector2(pageSize.X, 0)),
        PageEdge.Right => (new Vector2(pageSize.X, 0), pageSize),
        PageEdge.Bottom => (new Vector2(0, pageSize.Y), pageSize),
        PageEdge.Left => (Vector2.Zero, new Vector2(0, pageSize.Y)),
        _ => (Vector2.Zero, Vector2.Zero),
    };

    private static Vector2 EdgeCenter(PageEdge edge, Vector2 pageSize)
    {
        var (first, second) = EdgeEndpoints(edge, pageSize);
        return (first + second) * 0.5f;
    }

    private static PageEdge ResolveFreeEdge(PageEdge hingeEdge, PageEdge freeEdge, PageTurnDirection direction)
    {
        if (IsPhysicalEdge(freeEdge))
        {
            return freeEdge;
        }

        if (IsPhysicalEdge(hingeEdge))
        {
            return Opposite(hingeEdge);
        }

        return direction == PageTurnDirection.Forward ? PageEdge.Right : PageEdge.Left;
    }

    private static PageEdge ResolveHingeEdge(PageEdge hingeEdge, PageEdge freeEdge, PageTurnDirection direction)
    {
        if (IsPhysicalEdge(hingeEdge))
        {
            return hingeEdge;
        }

        if (IsPhysicalEdge(freeEdge))
        {
            return Opposite(freeEdge);
        }

        return direction == PageTurnDirection.Forward ? PageEdge.Left : PageEdge.Right;
    }

    private static Vector2 ToLocalPageSize(Vector2 pageSize, PageEdge freeEdge) => freeEdge switch
    {
        PageEdge.Top or PageEdge.Bottom => new(pageSize.Y, pageSize.X),
        _ => pageSize,
    };

    private static Vector2 ToFreeLocal(Vector2 point, Vector2 pageSize, PageEdge freeEdge) => freeEdge switch
    {
        PageEdge.Right => point,
        PageEdge.Left => new(pageSize.X - point.X, point.Y),
        PageEdge.Top => new(pageSize.Y - point.Y, point.X),
        PageEdge.Bottom => new(point.Y, point.X),
        _ => point,
    };

    private static Vector2 FromFreeLocal(Vector2 point, Vector2 pageSize, PageEdge freeEdge) => freeEdge switch
    {
        PageEdge.Right => point,
        PageEdge.Left => new(pageSize.X - point.X, point.Y),
        PageEdge.Top => new(point.Y, pageSize.Y - point.X),
        PageEdge.Bottom => new(point.Y, point.X),
        _ => point,
    };

    private static Vector2 ToFreeLocalVector(Vector2 vector, PageEdge freeEdge) => freeEdge switch
    {
        PageEdge.Right => vector,
        PageEdge.Left => new(-vector.X, vector.Y),
        PageEdge.Top => new(-vector.Y, vector.X),
        PageEdge.Bottom => new(vector.Y, vector.X),
        _ => vector,
    };

    private static Vector2 FromFreeLocalVector(Vector2 vector, PageEdge freeEdge) => freeEdge switch
    {
        PageEdge.Right => vector,
        PageEdge.Left => new(-vector.X, vector.Y),
        PageEdge.Top => new(vector.Y, -vector.X),
        PageEdge.Bottom => new(vector.Y, vector.X),
        _ => vector,
    };

    private static bool IsPhysicalEdge(PageEdge edge) => edge is
        PageEdge.Top or PageEdge.Right or PageEdge.Bottom or PageEdge.Left;

    private static PageEdge Opposite(PageEdge edge) => edge switch
    {
        PageEdge.Top => PageEdge.Bottom,
        PageEdge.Right => PageEdge.Left,
        PageEdge.Bottom => PageEdge.Top,
        PageEdge.Left => PageEdge.Right,
        _ => PageEdge.Auto,
    };

    private static void AddClippedTriangle(
        PageMeshBuffer buffer,
        ref int gridVertexCount,
        ref int orderCount,
        int a,
        int b,
        int c,
        in CurlMapping mapping)
    {
        AddClippedSide(buffer, ref gridVertexCount, ref orderCount, a, b, c, isBack: false, in mapping);
        AddClippedSide(buffer, ref gridVertexCount, ref orderCount, a, b, c, isBack: true, in mapping);
    }

    private static void AddClippedSide(
        PageMeshBuffer buffer,
        ref int gridVertexCount,
        ref int orderCount,
        int a,
        int b,
        int c,
        bool isBack,
        in CurlMapping mapping)
    {
        Span<int> input = stackalloc int[3] { a, b, c };
        Span<int> output = stackalloc int[4];
        var outputCount = 0;
        var previousIndex = input[^1];
        var previousInside = IsInside(buffer.Grid[previousIndex].Facing, isBack);

        for (var index = 0; index < input.Length; index++)
        {
            var currentIndex = input[index];
            var currentInside = IsInside(buffer.Grid[currentIndex].Facing, isBack);
            if (currentInside != previousInside)
            {
                AppendUnique(
                    output,
                    ref outputCount,
                    AddFacingIntersection(
                        buffer,
                        ref gridVertexCount,
                        previousIndex,
                        currentIndex,
                        in mapping));
            }

            if (currentInside)
            {
                AppendUnique(output, ref outputCount, currentIndex);
            }

            previousIndex = currentIndex;
            previousInside = currentInside;
        }

        if (outputCount > 1 && output[0] == output[outputCount - 1])
        {
            outputCount--;
        }

        for (var index = 1; index < outputCount - 1; index++)
        {
            AddTriangleOrder(
                buffer,
                ref orderCount,
                output[0],
                output[index],
                output[index + 1],
                isBack);
        }
    }

    private static bool IsInside(float facing, bool isBack) =>
        isBack ? facing < 0 : facing >= 0;

    private static void AppendUnique(Span<int> output, ref int count, int index)
    {
        if (count == 0 || output[count - 1] != index)
        {
            output[count++] = index;
        }
    }

    private static int AddFacingIntersection(
        PageMeshBuffer buffer,
        ref int gridVertexCount,
        int firstIndex,
        int secondIndex,
        in CurlMapping mapping)
    {
        var first = buffer.Grid[firstIndex];
        var second = buffer.Grid[secondIndex];
        if (first.Facing == 0)
        {
            return firstIndex;
        }

        if (second.Facing == 0)
        {
            return secondIndex;
        }

        var pageSize = mapping.PageSize;
        var radius = mapping.Radius;
        var amount = Math.Clamp(first.Facing / (first.Facing - second.Facing), 0, 1);
        var texture = Vector2.Lerp(first.TextureCoordinate, second.TextureCoordinate, amount);
        var source = new Vector2(texture.X * pageSize.X, texture.Y * pageSize.Y);
        var axisProjection = Vector2.Dot(source, mapping.Axis);
        var tangent = CylinderPoint(mapping.CurlStart + radius * mapping.TangentAngle, mapping.CurlStart, radius);
        var tangentShade = ComputeCylinderShade(mapping.TangentAngle);
        var intersection = new PageMeshBuffer.GridVertex(
            (mapping.Direction * tangent.X) + (mapping.Axis * axisProjection),
            texture,
            tangentShade,
            tangent.Y,
            0);
        buffer.Grid[gridVertexCount] = intersection;
        return gridVertexCount++;
    }

    private static float ComputeCylinderShade(float theta) =>
        0.55f + (0.45f * MathF.Abs(MathF.Cos(theta * 0.5f)));

    private static void AddTriangleOrder(
        PageMeshBuffer buffer,
        ref int orderCount,
        int a,
        int b,
        int c,
        bool isBack)
    {
        var first = buffer.Grid[a];
        var second = buffer.Grid[b];
        var third = buffer.Grid[c];
        var depth = (first.Depth + second.Depth + third.Depth) / 3f;
        buffer.Orders[orderCount++] = new PageMeshBuffer.TriangleOrder
        {
            A = a,
            B = b,
            C = c,
            Depth = depth,
            IsBack = isBack,
        };
    }

    private static void SortOrders(PageMeshBuffer.TriangleOrder[] orders, int count)
    {
        for (var root = (count / 2) - 1; root >= 0; root--)
        {
            SiftDown(orders, root, count);
        }

        for (var end = count - 1; end > 0; end--)
        {
            (orders[0], orders[end]) = (orders[end], orders[0]);
            SiftDown(orders, 0, end);
        }
    }

    private static void SiftDown(PageMeshBuffer.TriangleOrder[] orders, int root, int count)
    {
        while (true)
        {
            var child = (root * 2) + 1;
            if (child >= count)
            {
                return;
            }

            if (child + 1 < count && orders[child].Depth < orders[child + 1].Depth)
            {
                child++;
            }

            if (orders[root].Depth >= orders[child].Depth)
            {
                return;
            }

            (orders[root], orders[child]) = (orders[child], orders[root]);
            root = child;
        }
    }

    private static MeshVertex ToMeshVertex(PageMeshBuffer.GridVertex vertex) =>
        new(vertex.Position, vertex.TextureCoordinate, vertex.Shade, vertex.Depth);

    private static void WriteFlatPage(PageMeshBuffer buffer, Vector2 pageSize)
    {
        WriteFlatQuad(buffer.FrontVertices, pageSize);
        buffer.FrontVertexCount = 6;
        buffer.BackVertexCount = 0;
    }

    private static void WriteFlatQuad(MeshVertex[] target, Vector2 pageSize)
    {
        var safePageSize = IsValidPageSize(pageSize) ? pageSize : Vector2.Zero;
        var bottomRight = new Vector2(safePageSize.X, safePageSize.Y);
        var bottomLeft = new Vector2(0, safePageSize.Y);
        target[0] = new(new Vector2(0, 0), new(0, 0), 1, 0);
        target[1] = new(new Vector2(safePageSize.X, 0), new(1, 0), 1, 0);
        target[2] = new(bottomLeft, new(0, 1), 1, 0);
        target[3] = new(bottomLeft, new(0, 1), 1, 0);
        target[4] = new(new Vector2(safePageSize.X, 0), new(1, 0), 1, 0);
        target[5] = new(bottomRight, new(1, 1), 1, 0);
    }

    private static bool IsValidPageSize(Vector2 value) =>
        IsFinite(value) && value.X > 0 && value.Y > 0;

    private static bool IsFinite(Vector2 value) =>
        float.IsFinite(value.X) && float.IsFinite(value.Y);
}
