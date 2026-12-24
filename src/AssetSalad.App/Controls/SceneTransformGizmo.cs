using System.Numerics;
using AssetSalad.Core.Services;

namespace AssetSalad.App.Controls;

internal enum TransformToolMode
{
    Select = 0,
    Move = 1,
    Rotate = 2,
    Scale = 3
}

internal enum GizmoPart
{
    None,
    AxisX,
    AxisY,
    AxisZ,
    PlaneXY,
    PlaneXZ,
    PlaneYZ,
    Center
}

/// <summary>
/// Interactive 3D OpenGL Move/Rotate/Scale gizmo with screen-space hit-testing and smooth dragging.
/// </summary>
internal sealed class SceneTransformGizmo
{
    private const int RingSegments = 48;
    private const float RingRadiusFactor = 1.05f;
    private const float AxisHitRadiusPx = 11f;
    private const float CenterHitRadiusPx = 12f;

    private static readonly Vector4 ColorX = new(0.95f, 0.26f, 0.26f, 1f);
    private static readonly Vector4 ColorY = new(0.30f, 0.88f, 0.42f, 1f);
    private static readonly Vector4 ColorZ = new(0.28f, 0.58f, 0.98f, 1f);
    private static readonly Vector4 ColorCenter = new(0.95f, 0.97f, 1.0f, 1f);
    private static readonly Vector4 ColorActive = new(1.0f, 0.88f, 0.22f, 1f);

    private bool _isDragging;
    private GizmoPart _activePart = GizmoPart.None;
    private TransformToolMode _dragMode;
    private Vector3 _dragOrigin;
    private Vector3 _dragStartTransformWorldGl;
    private Vector3 _dragAxisX = Vector3.UnitX;
    private Vector3 _dragAxisY = Vector3.UnitY;
    private Vector3 _dragAxisZ = Vector3.UnitZ;
    private Vector3 _dragAxisDir = Vector3.UnitX;
    private Vector3 _dragPlaneNormal = Vector3.UnitY;
    private Vector3 _dragStartHit = Vector3.Zero;
    private float _dragStartAxisT;
    private float _dragGizmoScale = 1f;
    private Point _dragStartMouse;
    private Point _dragLastMouse;
    private bool _dragRotateEdgeOn;
    private Vector3 _dragRotateStartVec = Vector3.UnitX;
    private float _dragCurrentAngleRad;
    private float _dragLastUnwrappedAngle;
    private Vector2 _dragScreenTangent = Vector2.UnitX;

    private Vector3 _startLocalPos;
    private Quaternion _startLocalRot = Quaternion.Identity;
    private Vector3 _startLocalScale = Vector3.One;

    public bool IsDragging => _isDragging;
    public GizmoPart ActivePart => _activePart;
    public GizmoPart HoveredPart { get; set; } = GizmoPart.None;
    public Vector3 StartLocalPosition => _startLocalPos;
    public Quaternion StartLocalRotation => _startLocalRot;
    public Vector3 StartLocalScale => _startLocalScale;

    public static Vector3 GetGizmoOrigin(SceneRenderObject obj)
        => obj.IsStaticBatched ? (obj.BoundsMin + obj.BoundsMax) * 0.5f : obj.TransformPosition;

    public static float GetGizmoScale(Vector3 origin, Vector3 eye)
        => Math.Max(0.28f, Vector3.Distance(origin, eye) * 0.16f);

    public static void GetGizmoAxes(
        SceneRenderObject obj,
        TransformToolMode mode,
        bool localSpace,
        out Vector3 axisX,
        out Vector3 axisY,
        out Vector3 axisZ)
    {
        // Scale always operates along the object's local Unity axes because m_LocalScale is local.
        if (mode == TransformToolMode.Scale)
        {
            var r = SceneViewerService.ExtractPureRotationMatrix(obj.WorldMatrix);
            axisX = SafeNormalize(Vector3.TransformNormal(-Vector3.UnitX, r), -Vector3.UnitX);
            axisY = SafeNormalize(Vector3.TransformNormal(Vector3.UnitY, r), Vector3.UnitY);
            axisZ = SafeNormalize(Vector3.TransformNormal(Vector3.UnitZ, r), Vector3.UnitZ);
            return;
        }

        if (localSpace)
        {
            var r = SceneViewerService.ExtractPureRotationMatrix(obj.WorldMatrix);
            axisX = SafeNormalize(Vector3.TransformNormal(Vector3.UnitX, r), Vector3.UnitX);
            axisY = SafeNormalize(Vector3.TransformNormal(Vector3.UnitY, r), Vector3.UnitY);
            axisZ = SafeNormalize(Vector3.TransformNormal(Vector3.UnitZ, r), Vector3.UnitZ);
        }
        else
        {
            axisX = Vector3.UnitX;
            axisY = Vector3.UnitY;
            axisZ = Vector3.UnitZ;
        }
    }

    public GizmoPart HitTest(
        SceneRenderObject obj,
        TransformToolMode mode,
        bool localSpace,
        Vector3 eye,
        Point mouse,
        int viewW,
        int viewH,
        Matrix4x4 viewProj)
    {
        if (mode == TransformToolMode.Select || viewW <= 0 || viewH <= 0)
            return GizmoPart.None;

        Vector3 origin = GetGizmoOrigin(obj);
        float scale = GetGizmoScale(origin, eye);
        GetGizmoAxes(obj, mode, localSpace, out var ax, out var ay, out var az);

        var mouseVec = new Vector2(mouse.X, mouse.Y);

        // Center handle has priority in Move and Scale modes.
        if (mode is TransformToolMode.Move or TransformToolMode.Scale)
        {
            if (TryProject(origin, viewProj, viewW, viewH, out var c2) &&
                Vector2.Distance(mouseVec, c2) <= CenterHitRadiusPx)
            {
                return GizmoPart.Center;
            }
        }

        if (mode == TransformToolMode.Move)
        {
            // Plane handles next (XY, XZ, YZ)
            float p0 = 0.22f * scale;
            float p1 = 0.44f * scale;
            if (HitPlaneQuad(origin, ax, ay, p0, p1, viewProj, viewW, viewH, mouseVec)) return GizmoPart.PlaneXY;
            if (HitPlaneQuad(origin, ax, az, p0, p1, viewProj, viewW, viewH, mouseVec)) return GizmoPart.PlaneXZ;
            if (HitPlaneQuad(origin, ay, az, p0, p1, viewProj, viewW, viewH, mouseVec)) return GizmoPart.PlaneYZ;

            return HitClosestAxis(origin, ax, ay, az, scale * 1.24f, viewProj, viewW, viewH, mouseVec);
        }

        if (mode == TransformToolMode.Scale)
        {
            return HitClosestAxis(origin, ax, ay, az, scale * 1.12f, viewProj, viewW, viewH, mouseVec);
        }

        if (mode == TransformToolMode.Rotate)
        {
            float r = scale * RingRadiusFactor;
            float bestDist = AxisHitRadiusPx;
            GizmoPart best = GizmoPart.None;

            CheckRing(origin, ay, az, r, GizmoPart.AxisX, ref best, ref bestDist, viewProj, viewW, viewH, mouseVec);
            CheckRing(origin, ax, az, r, GizmoPart.AxisY, ref best, ref bestDist, viewProj, viewW, viewH, mouseVec);
            CheckRing(origin, ax, ay, r, GizmoPart.AxisZ, ref best, ref bestDist, viewProj, viewW, viewH, mouseVec);
            return best;
        }

        return GizmoPart.None;
    }

    public bool BeginDrag(
        SceneRenderObject obj,
        TransformToolMode mode,
        bool localSpace,
        GizmoPart part,
        Vector3 eye,
        Vector3 cameraForward,
        Vector3 rayOrigin,
        Vector3 rayDir,
        Point mouse,
        int viewW,
        int viewH,
        Matrix4x4 viewProj)
    {
        if (part == GizmoPart.None || mode == TransformToolMode.Select)
            return false;

        _isDragging = true;
        _activePart = part;
        _dragMode = mode;
        _dragOrigin = GetGizmoOrigin(obj);
        _dragStartTransformWorldGl = obj.TransformPosition;
        _dragGizmoScale = GetGizmoScale(_dragOrigin, eye);
        GetGizmoAxes(obj, mode, localSpace, out _dragAxisX, out _dragAxisY, out _dragAxisZ);

        _startLocalPos = obj.LocalPosition;
        _startLocalRot = obj.LocalRotation;
        _startLocalScale = obj.LocalScale;
        _dragStartMouse = mouse;
        _dragLastMouse = mouse;
        _dragCurrentAngleRad = 0f;
        _dragLastUnwrappedAngle = 0f;

        Vector3 normRayDir = SafeNormalize(rayDir, Vector3.UnitZ);

        _dragAxisDir = part switch
        {
            GizmoPart.AxisX => _dragAxisX,
            GizmoPart.AxisY => _dragAxisY,
            GizmoPart.AxisZ => _dragAxisZ,
            _ => _dragAxisX
        };

        if (mode == TransformToolMode.Move)
        {
            if (part is GizmoPart.AxisX or GizmoPart.AxisY or GizmoPart.AxisZ)
            {
                _dragStartAxisT = ClosestParamOnAxis(_dragOrigin, _dragAxisDir, rayOrigin, normRayDir);
                return true;
            }

            _dragPlaneNormal = part switch
            {
                GizmoPart.PlaneXY => _dragAxisZ,
                GizmoPart.PlaneXZ => _dragAxisY,
                GizmoPart.PlaneYZ => _dragAxisX,
                _ => SafeNormalize(cameraForward, Vector3.UnitZ)
            };

            if (!RayIntersectsPlane(rayOrigin, normRayDir, _dragOrigin, _dragPlaneNormal, out _dragStartHit))
                _dragStartHit = _dragOrigin;
            return true;
        }

        if (mode == TransformToolMode.Scale)
        {
            if (part is GizmoPart.AxisX or GizmoPart.AxisY or GizmoPart.AxisZ)
                _dragStartAxisT = ClosestParamOnAxis(_dragOrigin, _dragAxisDir, rayOrigin, normRayDir);
            return true;
        }

        if (mode == TransformToolMode.Rotate)
        {
            float viewDot = MathF.Abs(Vector3.Dot(normRayDir, _dragAxisDir));
            _dragRotateEdgeOn = viewDot < 0.22f ||
                !RayIntersectsPlane(rayOrigin, normRayDir, _dragOrigin, _dragAxisDir, out var hitPt) ||
                (hitPt - _dragOrigin).LengthSquared() < 1e-6f;

            if (!_dragRotateEdgeOn && RayIntersectsPlane(rayOrigin, normRayDir, _dragOrigin, _dragAxisDir, out var rotHit))
            {
                _dragRotateStartVec = Vector3.Normalize(rotHit - _dragOrigin);
            }
            else
            {
                // Pick a stable screen-space tangent perpendicular to the axis for edge-on rotation.
                Vector3 fallbackUp = MathF.Abs(Vector3.Dot(_dragAxisDir, Vector3.UnitY)) > 0.9f ? Vector3.UnitX : Vector3.UnitY;
                Vector3 tangent3D = SafeNormalize(Vector3.Cross(_dragAxisDir, fallbackUp), Vector3.UnitX);
                if (TryProject(_dragOrigin, viewProj, viewW, viewH, out var p0) &&
                    TryProject(_dragOrigin + tangent3D * _dragGizmoScale, viewProj, viewW, viewH, out var p1))
                {
                    var d2 = p1 - p0;
                    _dragScreenTangent = d2.LengthSquared() > 1f ? Vector2.Normalize(d2) : Vector2.UnitX;
                }
                else
                {
                    _dragScreenTangent = Vector2.UnitX;
                }
            }
            return true;
        }

        _isDragging = false;
        _activePart = GizmoPart.None;
        return false;
    }

    public bool UpdateDrag(
        SceneRenderObject obj,
        Vector3 rayOrigin,
        Vector3 rayDir,
        Point mouse,
        bool snap,
        out Vector3 newLocalPos,
        out Quaternion newLocalRot,
        out Vector3 newLocalScale)
    {
        newLocalPos = _startLocalPos;
        newLocalRot = _startLocalRot;
        newLocalScale = _startLocalScale;

        if (!_isDragging)
            return false;

        Vector3 normRayDir = SafeNormalize(rayDir, Vector3.UnitZ);

        if (_dragMode == TransformToolMode.Move)
        {
            Vector3 deltaGl = Vector3.Zero;
            if (_activePart is GizmoPart.AxisX or GizmoPart.AxisY or GizmoPart.AxisZ)
            {
                float tCur = ClosestParamOnAxis(_dragOrigin, _dragAxisDir, rayOrigin, normRayDir);
                float dt = tCur - _dragStartAxisT;
                if (snap)
                    dt = MathF.Round(dt / 0.25f) * 0.25f;
                deltaGl = _dragAxisDir * dt;
            }
            else if (RayIntersectsPlane(rayOrigin, normRayDir, _dragOrigin, _dragPlaneNormal, out var hit))
            {
                deltaGl = hit - _dragStartHit;
                if (snap)
                {
                    deltaGl = new Vector3(
                        MathF.Round(deltaGl.X / 0.25f) * 0.25f,
                        MathF.Round(deltaGl.Y / 0.25f) * 0.25f,
                        MathF.Round(deltaGl.Z / 0.25f) * 0.25f);
                }
            }

            Vector3 newWorldGl = _dragStartTransformWorldGl + deltaGl;
            newLocalPos = SceneViewerService.WorldGlPositionToLocalUnity(obj, newWorldGl);
            return true;
        }

        if (_dragMode == TransformToolMode.Rotate)
        {
            float angleRad;
            if (!_dragRotateEdgeOn && RayIntersectsPlane(rayOrigin, normRayDir, _dragOrigin, _dragAxisDir, out var hit))
            {
                Vector3 vCur = hit - _dragOrigin;
                if (vCur.LengthSquared() < 1e-6f)
                    return false;
                vCur = Vector3.Normalize(vCur);
                float raw = MathF.Atan2(
                    Vector3.Dot(Vector3.Cross(_dragRotateStartVec, vCur), _dragAxisDir),
                    Vector3.Dot(_dragRotateStartVec, vCur));
                float prevMod = MathF.IEEERemainder(_dragLastUnwrappedAngle, 2f * MathF.PI);
                float diff = MathF.IEEERemainder(raw - prevMod, 2f * MathF.PI);
                _dragLastUnwrappedAngle += diff;
                angleRad = _dragLastUnwrappedAngle;
            }
            else
            {
                var dMouse = new Vector2(mouse.X - _dragLastMouse.X, mouse.Y - _dragLastMouse.Y);
                _dragLastMouse = mouse;
                _dragLastUnwrappedAngle += Vector2.Dot(dMouse, _dragScreenTangent) * 0.014f;
                angleRad = _dragLastUnwrappedAngle;
            }

            if (snap)
            {
                const float step = MathF.PI / 12f; // 15 degrees
                angleRad = MathF.Round(angleRad / step) * step;
            }

            _dragCurrentAngleRad = angleRad;
            newLocalRot = SceneViewerService.ApplyGlWorldRotationDelta(obj, _startLocalRot, _dragAxisDir, angleRad);
            return true;
        }

        if (_dragMode == TransformToolMode.Scale)
        {
            if (_activePart == GizmoPart.Center)
            {
                float delta = ((mouse.X - _dragStartMouse.X) - (mouse.Y - _dragStartMouse.Y)) * 0.0075f;
                float factor = delta >= 0f ? 1f + delta : 1f / (1f - delta);
                if (snap)
                    factor = Math.Max(0.1f, MathF.Round(factor / 0.1f) * 0.1f);
                newLocalScale = ClampScale(_startLocalScale * factor);
                return true;
            }

            if (_activePart is GizmoPart.AxisX or GizmoPart.AxisY or GizmoPart.AxisZ)
            {
                float tCur = ClosestParamOnAxis(_dragOrigin, _dragAxisDir, rayOrigin, normRayDir);
                float ratio = (tCur - _dragStartAxisT) / Math.Max(0.1f, _dragGizmoScale);
                float factor = Math.Max(0.02f, 1f + ratio);
                if (snap)
                    factor = Math.Max(0.1f, MathF.Round(factor / 0.1f) * 0.1f);

                newLocalScale = _activePart switch
                {
                    GizmoPart.AxisX => ClampScale(new Vector3(_startLocalScale.X * factor, _startLocalScale.Y, _startLocalScale.Z)),
                    GizmoPart.AxisY => ClampScale(new Vector3(_startLocalScale.X, _startLocalScale.Y * factor, _startLocalScale.Z)),
                    GizmoPart.AxisZ => ClampScale(new Vector3(_startLocalScale.X, _startLocalScale.Y, _startLocalScale.Z * factor)),
                    _ => _startLocalScale
                };
                return true;
            }
        }

        return false;
    }

    public void EndDrag()
    {
        _isDragging = false;
        _activePart = GizmoPart.None;
        _dragCurrentAngleRad = 0f;
    }

    public void DrawGizmo(SceneRenderObject obj, TransformToolMode mode, bool localSpace, Vector3 eye)
    {
        if (mode == TransformToolMode.Select)
            return;

        Vector3 origin = _isDragging ? _dragOrigin : GetGizmoOrigin(obj);
        if (_isDragging && _dragMode == TransformToolMode.Move)
            origin = GetGizmoOrigin(obj);

        float scale = GetGizmoScale(origin, eye);
        GetGizmoAxes(obj, mode, localSpace, out var ax, out var ay, out var az);

        GlNative.glClear(GlNative.GL_DEPTH_BUFFER_BIT);
        GlNative.glDisable(GlNative.GL_LIGHTING);
        GlNative.glDisable(GlNative.GL_TEXTURE_2D);

        if (mode == TransformToolMode.Move)
        {
            DrawPlaneQuad(origin, ax, ay, 0.22f * scale, 0.44f * scale, ColorZ, IsHighlighted(GizmoPart.PlaneXY));
            DrawPlaneQuad(origin, ax, az, 0.22f * scale, 0.44f * scale, ColorY, IsHighlighted(GizmoPart.PlaneXZ));
            DrawPlaneQuad(origin, ay, az, 0.22f * scale, 0.44f * scale, ColorX, IsHighlighted(GizmoPart.PlaneYZ));

            DrawMoveAxis(origin, ax, ay, az, scale, ColorX, IsHighlighted(GizmoPart.AxisX));
            DrawMoveAxis(origin, ay, az, ax, scale, ColorY, IsHighlighted(GizmoPart.AxisY));
            DrawMoveAxis(origin, az, ax, ay, scale, ColorZ, IsHighlighted(GizmoPart.AxisZ));

            DrawCube(origin, 0.065f * scale, IsHighlighted(GizmoPart.Center) ? ColorActive : ColorCenter);
        }
        else if (mode == TransformToolMode.Rotate)
        {
            float r = scale * RingRadiusFactor;
            DrawRing(origin, ay, az, r, ColorX, IsHighlighted(GizmoPart.AxisX));
            DrawRing(origin, ax, az, r, ColorY, IsHighlighted(GizmoPart.AxisY));
            DrawRing(origin, ax, ay, r, ColorZ, IsHighlighted(GizmoPart.AxisZ));

            if (_isDragging && _dragMode == TransformToolMode.Rotate && !_dragRotateEdgeOn && MathF.Abs(_dragCurrentAngleRad) > 0.005f)
            {
                DrawRotationArc(origin, _dragRotateStartVec, _dragAxisDir, _dragCurrentAngleRad, r);
            }
        }
        else if (mode == TransformToolMode.Scale)
        {
            DrawScaleAxis(origin, ax, scale, ColorX, IsHighlighted(GizmoPart.AxisX));
            DrawScaleAxis(origin, ay, scale, ColorY, IsHighlighted(GizmoPart.AxisY));
            DrawScaleAxis(origin, az, scale, ColorZ, IsHighlighted(GizmoPart.AxisZ));

            DrawCube(origin, 0.09f * scale, IsHighlighted(GizmoPart.Center) ? ColorActive : ColorCenter);
        }

        GlNative.glLineWidth(1f);
    }

    private bool IsHighlighted(GizmoPart part)
        => (_isDragging && _activePart == part) || (!_isDragging && HoveredPart == part);

    private static void DrawMoveAxis(Vector3 origin, Vector3 dir, Vector3 perp1, Vector3 perp2, float scale, Vector4 baseColor, bool highlighted)
    {
        var c = highlighted ? ColorActive : baseColor;
        Vector3 tipBase = origin + dir * scale;
        Vector3 tip = origin + dir * (scale * 1.24f);

        GlNative.glColor4f(c.X, c.Y, c.Z, 1f);
        GlNative.glLineWidth(highlighted ? 4f : 2.8f);
        GlNative.glBegin(GlNative.GL_LINES);
        GlNative.glVertex3f(origin.X, origin.Y, origin.Z);
        GlNative.glVertex3f(tipBase.X, tipBase.Y, tipBase.Z);
        GlNative.glEnd();

        // 8-sided cone arrowhead
        const int segs = 8;
        float radius = scale * 0.075f;
        GlNative.glBegin(GlNative.GL_TRIANGLE_FAN);
        GlNative.glVertex3f(tip.X, tip.Y, tip.Z);
        for (int i = 0; i <= segs; i++)
        {
            float a = i * (2f * MathF.PI / segs);
            Vector3 p = tipBase + (perp1 * MathF.Cos(a) + perp2 * MathF.Sin(a)) * radius;
            GlNative.glVertex3f(p.X, p.Y, p.Z);
        }
        GlNative.glEnd();
    }

    private static void DrawScaleAxis(Vector3 origin, Vector3 dir, float scale, Vector4 baseColor, bool highlighted)
    {
        var c = highlighted ? ColorActive : baseColor;
        Vector3 end = origin + dir * scale;

        GlNative.glColor4f(c.X, c.Y, c.Z, 1f);
        GlNative.glLineWidth(highlighted ? 4f : 2.8f);
        GlNative.glBegin(GlNative.GL_LINES);
        GlNative.glVertex3f(origin.X, origin.Y, origin.Z);
        GlNative.glVertex3f(end.X, end.Y, end.Z);
        GlNative.glEnd();

        DrawCube(end, 0.08f * scale, c);
    }

    private static void DrawPlaneQuad(Vector3 origin, Vector3 u, Vector3 v, float p0, float p1, Vector4 baseColor, bool highlighted)
    {
        var c = highlighted ? ColorActive : baseColor;
        Vector3 a = origin + u * p0 + v * p0;
        Vector3 b = origin + u * p1 + v * p0;
        Vector3 d = origin + u * p1 + v * p1;
        Vector3 e = origin + u * p0 + v * p1;

        GlNative.glColor4f(c.X, c.Y, c.Z, highlighted ? 0.55f : 0.25f);
        GlNative.glBegin(GlNative.GL_QUADS);
        GlNative.glVertex3f(a.X, a.Y, a.Z);
        GlNative.glVertex3f(b.X, b.Y, b.Z);
        GlNative.glVertex3f(d.X, d.Y, d.Z);
        GlNative.glVertex3f(e.X, e.Y, e.Z);
        GlNative.glEnd();

        GlNative.glColor4f(c.X, c.Y, c.Z, highlighted ? 1f : 0.8f);
        GlNative.glLineWidth(highlighted ? 2.5f : 1.5f);
        GlNative.glBegin(GlNative.GL_LINE_LOOP);
        GlNative.glVertex3f(a.X, a.Y, a.Z);
        GlNative.glVertex3f(b.X, b.Y, b.Z);
        GlNative.glVertex3f(d.X, d.Y, d.Z);
        GlNative.glVertex3f(e.X, e.Y, e.Z);
        GlNative.glEnd();
    }

    private static void DrawRing(Vector3 origin, Vector3 u, Vector3 v, float radius, Vector4 baseColor, bool highlighted)
    {
        var c = highlighted ? ColorActive : baseColor;
        GlNative.glColor4f(c.X, c.Y, c.Z, 0.95f);
        GlNative.glLineWidth(highlighted ? 4f : 2.3f);
        GlNative.glBegin(GlNative.GL_LINE_LOOP);
        for (int i = 0; i < RingSegments; i++)
        {
            float a = i * (2f * MathF.PI / RingSegments);
            Vector3 p = origin + (u * MathF.Cos(a) + v * MathF.Sin(a)) * radius;
            GlNative.glVertex3f(p.X, p.Y, p.Z);
        }
        GlNative.glEnd();
    }

    private static void DrawRotationArc(Vector3 origin, Vector3 startVec, Vector3 axis, float angleRad, float radius)
    {
        Vector3 tangent = SafeNormalize(Vector3.Cross(axis, startVec), Vector3.UnitY);
        int steps = Math.Max(4, Math.Min(48, (int)(MathF.Abs(angleRad) * 16f)));

        GlNative.glColor4f(1.0f, 0.88f, 0.22f, 0.28f);
        GlNative.glBegin(GlNative.GL_TRIANGLE_FAN);
        GlNative.glVertex3f(origin.X, origin.Y, origin.Z);
        for (int i = 0; i <= steps; i++)
        {
            float a = angleRad * i / steps;
            Vector3 p = origin + (startVec * MathF.Cos(a) + tangent * MathF.Sin(a)) * radius;
            GlNative.glVertex3f(p.X, p.Y, p.Z);
        }
        GlNative.glEnd();

        GlNative.glColor4f(1.0f, 0.88f, 0.22f, 0.95f);
        GlNative.glLineWidth(2f);
        GlNative.glBegin(GlNative.GL_LINES);
        GlNative.glVertex3f(origin.X, origin.Y, origin.Z);
        Vector3 sEnd = origin + startVec * radius;
        GlNative.glVertex3f(sEnd.X, sEnd.Y, sEnd.Z);
        GlNative.glVertex3f(origin.X, origin.Y, origin.Z);
        Vector3 cEnd = origin + (startVec * MathF.Cos(angleRad) + tangent * MathF.Sin(angleRad)) * radius;
        GlNative.glVertex3f(cEnd.X, cEnd.Y, cEnd.Z);
        GlNative.glEnd();
    }

    private static void DrawCube(Vector3 center, float half, Vector4 c)
    {
        float x0 = center.X - half, x1 = center.X + half;
        float y0 = center.Y - half, y1 = center.Y + half;
        float z0 = center.Z - half, z1 = center.Z + half;

        GlNative.glColor4f(c.X, c.Y, c.Z, 1f);
        GlNative.glBegin(GlNative.GL_QUADS);
        // Front / Back
        GlNative.glVertex3f(x0, y0, z1); GlNative.glVertex3f(x1, y0, z1); GlNative.glVertex3f(x1, y1, z1); GlNative.glVertex3f(x0, y1, z1);
        GlNative.glVertex3f(x1, y0, z0); GlNative.glVertex3f(x0, y0, z0); GlNative.glVertex3f(x0, y1, z0); GlNative.glVertex3f(x1, y1, z0);
        // Left / Right
        GlNative.glVertex3f(x0, y0, z0); GlNative.glVertex3f(x0, y0, z1); GlNative.glVertex3f(x0, y1, z1); GlNative.glVertex3f(x0, y1, z0);
        GlNative.glVertex3f(x1, y0, z1); GlNative.glVertex3f(x1, y0, z0); GlNative.glVertex3f(x1, y1, z0); GlNative.glVertex3f(x1, y1, z1);
        // Top / Bottom
        GlNative.glVertex3f(x0, y1, z1); GlNative.glVertex3f(x1, y1, z1); GlNative.glVertex3f(x1, y1, z0); GlNative.glVertex3f(x0, y1, z0);
        GlNative.glVertex3f(x0, y0, z0); GlNative.glVertex3f(x1, y0, z0); GlNative.glVertex3f(x1, y0, z1); GlNative.glVertex3f(x0, y0, z1);
        GlNative.glEnd();
    }

    private static GizmoPart HitClosestAxis(
        Vector3 origin, Vector3 ax, Vector3 ay, Vector3 az,
        float length, Matrix4x4 viewProj, int viewW, int viewH, Vector2 mouse)
    {
        if (!TryProject(origin, viewProj, viewW, viewH, out var o2))
            return GizmoPart.None;

        float bestDist = AxisHitRadiusPx;
        GizmoPart best = GizmoPart.None;

        if (TryProject(origin + ax * length, viewProj, viewW, viewH, out var x2))
        {
            float d = DistancePointToSegment(mouse, o2, x2);
            if (d < bestDist) { bestDist = d; best = GizmoPart.AxisX; }
        }
        if (TryProject(origin + ay * length, viewProj, viewW, viewH, out var y2))
        {
            float d = DistancePointToSegment(mouse, o2, y2);
            if (d < bestDist) { bestDist = d; best = GizmoPart.AxisY; }
        }
        if (TryProject(origin + az * length, viewProj, viewW, viewH, out var z2))
        {
            float d = DistancePointToSegment(mouse, o2, z2);
            if (d < bestDist) { best = GizmoPart.AxisZ; }
        }

        return best;
    }

    private static void CheckRing(
        Vector3 origin, Vector3 u, Vector3 v, float radius, GizmoPart part,
        ref GizmoPart bestPart, ref float bestDist,
        Matrix4x4 viewProj, int viewW, int viewH, Vector2 mouse)
    {
        bool hasPrev = false;
        Vector2 prev = Vector2.Zero;
        for (int i = 0; i <= RingSegments; i++)
        {
            float a = i * (2f * MathF.PI / RingSegments);
            Vector3 p = origin + (u * MathF.Cos(a) + v * MathF.Sin(a)) * radius;
            bool ok = TryProject(p, viewProj, viewW, viewH, out var cur);
            if (ok && hasPrev)
            {
                float d = DistancePointToSegment(mouse, prev, cur);
                if (d < bestDist)
                {
                    bestDist = d;
                    bestPart = part;
                }
            }
            prev = cur;
            hasPrev = ok;
        }
    }

    private static bool HitPlaneQuad(
        Vector3 origin, Vector3 u, Vector3 v, float p0, float p1,
        Matrix4x4 viewProj, int viewW, int viewH, Vector2 mouse)
    {
        if (!TryProject(origin + u * p0 + v * p0, viewProj, viewW, viewH, out var a) ||
            !TryProject(origin + u * p1 + v * p0, viewProj, viewW, viewH, out var b) ||
            !TryProject(origin + u * p1 + v * p1, viewProj, viewW, viewH, out var c) ||
            !TryProject(origin + u * p0 + v * p1, viewProj, viewW, viewH, out var d))
        {
            return false;
        }

        return PointInTriangle(mouse, a, b, c) || PointInTriangle(mouse, a, c, d);
    }

    private static bool PointInTriangle(Vector2 p, Vector2 a, Vector2 b, Vector2 c)
    {
        float d1 = Cross(p - b, a - b);
        float d2 = Cross(p - c, b - c);
        float d3 = Cross(p - a, c - a);
        bool hasNeg = d1 < 0 || d2 < 0 || d3 < 0;
        bool hasPos = d1 > 0 || d2 > 0 || d3 > 0;
        return !(hasNeg && hasPos);

        static float Cross(Vector2 v1, Vector2 v2) => v1.X * v2.Y - v1.Y * v2.X;
    }

    private static float DistancePointToSegment(Vector2 p, Vector2 a, Vector2 b)
    {
        Vector2 ab = b - a;
        float lenSq = ab.LengthSquared();
        if (lenSq < 1e-4f)
            return Vector2.Distance(p, a);
        float t = Math.Clamp(Vector2.Dot(p - a, ab) / lenSq, 0f, 1f);
        return Vector2.Distance(p, a + ab * t);
    }

    private static bool TryProject(Vector3 world, Matrix4x4 viewProj, int viewW, int viewH, out Vector2 screen)
    {
        Vector4 clip = Vector4.Transform(new Vector4(world, 1f), viewProj);
        if (clip.W <= 0.01f)
        {
            screen = Vector2.Zero;
            return false;
        }
        float ndcX = clip.X / clip.W;
        float ndcY = clip.Y / clip.W;
        screen = new Vector2((ndcX + 1f) * 0.5f * viewW, (1f - ndcY) * 0.5f * viewH);
        return true;
    }

    private static float ClosestParamOnAxis(Vector3 axisOrigin, Vector3 axisDir, Vector3 rayOrigin, Vector3 rayDir)
    {
        Vector3 w0 = axisOrigin - rayOrigin;
        float a = Vector3.Dot(axisDir, axisDir);
        float b = Vector3.Dot(axisDir, rayDir);
        float c = Vector3.Dot(rayDir, rayDir);
        float d = Vector3.Dot(axisDir, w0);
        float e = Vector3.Dot(rayDir, w0);
        float denom = a * c - b * b;
        if (MathF.Abs(denom) < 1e-6f)
            return 0f;
        return (b * e - c * d) / denom;
    }

    private static bool RayIntersectsPlane(Vector3 rayOrigin, Vector3 rayDir, Vector3 planePoint, Vector3 planeNormal, out Vector3 hit)
    {
        float denom = Vector3.Dot(rayDir, planeNormal);
        if (MathF.Abs(denom) < 1e-5f)
        {
            hit = planePoint;
            return false;
        }
        float t = Vector3.Dot(planePoint - rayOrigin, planeNormal) / denom;
        if (t < 0f)
        {
            hit = planePoint;
            return false;
        }
        hit = rayOrigin + rayDir * t;
        return true;
    }

    private static Vector3 ClampScale(Vector3 s)
        => new(
            Math.Clamp(s.X, -1000f, 1000f),
            Math.Clamp(s.Y, -1000f, 1000f),
            Math.Clamp(s.Z, -1000f, 1000f));

    private static Vector3 SafeNormalize(Vector3 v, Vector3 fallback)
        => v.LengthSquared() > 1e-8f ? Vector3.Normalize(v) : fallback;
}
