using System.ComponentModel;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Numerics;
using System.Runtime.InteropServices;
using AssetSalad.App.Services;
using AssetSalad.Core.Services;

namespace AssetSalad.App.Controls;

/// <summary>
/// Interactive software 3D viewport for previewing Unity Mesh assets.
/// Supports left-drag orbit and mouse-wheel zoom.
/// </summary>
internal sealed class MeshPreviewControl : Control
{
    private MeshPreviewData? _mesh;
    private Vector3[] _normalizedVerts = Array.Empty<Vector3>();
    private float _yaw = 0.6f;
    private float _pitch = 0.35f;
    private float _zoom = 1.0f;
    private float _panX;
    private float _panY;
    private bool _wireframe = true;
    private bool _solid = true;
    private bool _enableLighting = true;
    private readonly List<(int[]? Pixels, int Width, int Height)> _subMeshTextures = new();
    private bool _hasAnyTexture;
    private Bitmap? _frameBitmap;
    private int[]? _colorBuf;
    private float[]? _zBuf;
    private Point _lastMouse;
    private bool _orbiting;
    private bool _panning;

    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public bool ShowWireframe
    {
        get => _wireframe;
        set { _wireframe = value; Invalidate(); }
    }

    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public bool ShowSolid
    {
        get => _solid;
        set { _solid = value; Invalidate(); }
    }

    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public bool EnableLighting
    {
        get => _enableLighting;
        set { _enableLighting = value; Invalidate(); }
    }

    public MeshPreviewControl()
    {
        DoubleBuffered = true;
        BackColor = ThemeManager.Palette.ViewportBack;
        ForeColor = Color.FromArgb(200, 220, 200);
    }

    public void SetMesh(MeshPreviewData? mesh, byte[]? texturePng = null)
        => SetMesh(mesh, texturePng != null ? new[] { texturePng } : null);

    public void SetMesh(MeshPreviewData? mesh, IReadOnlyList<byte[]?>? subMeshTexturePngs)
    {
        _mesh = mesh;
        SetTextures(subMeshTexturePngs, invalidate: false);
        if (mesh == null || mesh.Vertices.Length == 0)
        {
            _normalizedVerts = Array.Empty<Vector3>();
            Invalidate();
            return;
        }

        // Center and normalize to [-1, 1] unit sphere using vertices referenced by triangles
        var min = new Vector3(float.MaxValue);
        var max = new Vector3(float.MinValue);
        if (mesh.TriangleIndices.Length > 0)
        {
            foreach (int idx in mesh.TriangleIndices)
            {
                if ((uint)idx < (uint)mesh.Vertices.Length)
                {
                    var v = mesh.Vertices[idx];
                    min = Vector3.Min(min, v);
                    max = Vector3.Max(max, v);
                }
            }
        }
        if (min.X == float.MaxValue)
        {
            foreach (var v in mesh.Vertices)
            {
                min = Vector3.Min(min, v);
                max = Vector3.Max(max, v);
            }
        }

        var center = (min + max) * 0.5f;
        float extent = (max - min).Length() * 0.5f;
        if (extent < 1e-5f) extent = 1f;

        _normalizedVerts = new Vector3[mesh.Vertices.Length];
        for (int i = 0; i < mesh.Vertices.Length; i++)
            _normalizedVerts[i] = (mesh.Vertices[i] - center) / extent;

        ResetView();
    }

    public void SetTextures(IReadOnlyList<byte[]?>? pngList, bool invalidate = true)
    {
        _subMeshTextures.Clear();
        _hasAnyTexture = false;

        if (pngList != null)
        {
            var cache = new Dictionary<byte[], (int[]? Pixels, int Width, int Height)>(ReferenceEqualityComparer.Instance);
            foreach (var pngBytes in pngList)
            {
                if (pngBytes == null)
                {
                    _subMeshTextures.Add((null, 0, 0));
                    continue;
                }

                if (!cache.TryGetValue(pngBytes, out var decoded))
                {
                    decoded = DecodeTexture(pngBytes);
                    cache[pngBytes] = decoded;
                }
                if (decoded.Pixels != null)
                    _hasAnyTexture = true;
                _subMeshTextures.Add(decoded);
            }
        }

        if (invalidate)
            Invalidate();
    }

    private static (int[]? Pixels, int Width, int Height) DecodeTexture(byte[]? pngBytes)
    {
        if (pngBytes is not { Length: > 0 })
            return (null, 0, 0);

        try
        {
            using var ms = new MemoryStream(pngBytes);
            using var bmp = new Bitmap(ms);
            using var argb = bmp.PixelFormat == PixelFormat.Format32bppArgb
                ? null
                : bmp.Clone(new Rectangle(0, 0, bmp.Width, bmp.Height), PixelFormat.Format32bppArgb);
            var src = argb ?? bmp;
            var rect = new Rectangle(0, 0, src.Width, src.Height);
            var bd = src.LockBits(rect, ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
            try
            {
                int count = src.Width * src.Height;
                var pixels = new int[count];
                Marshal.Copy(bd.Scan0, pixels, 0, count);
                return (pixels, src.Width, src.Height);
            }
            finally
            {
                src.UnlockBits(bd);
            }
        }
        catch
        {
            return (null, 0, 0);
        }
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _frameBitmap?.Dispose();
            _frameBitmap = null;
        }
        base.Dispose(disposing);
    }

    public void ResetView()
    {
        _yaw = 0.6f;
        _pitch = 0.35f;
        _zoom = 1.0f;
        _panX = 0f;
        _panY = 0f;
        Invalidate();
    }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        if (e.Button == MouseButtons.Left)
        {
            _orbiting = true;
            _lastMouse = e.Location;
            Focus();
        }
        else if (e.Button == MouseButtons.Right || e.Button == MouseButtons.Middle)
        {
            _panning = true;
            _lastMouse = e.Location;
            Focus();
        }
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        if (!_orbiting && !_panning) return;

        int dx = e.X - _lastMouse.X;
        int dy = e.Y - _lastMouse.Y;
        _lastMouse = e.Location;

        if (_orbiting)
        {
            _yaw += dx * 0.01f;
            _pitch = Math.Clamp(_pitch + dy * 0.01f, -1.5f, 1.5f);
        }
        if (_panning)
        {
            _panX += dx;
            _panY += dy;
        }
        Invalidate();
    }

    protected override void OnMouseUp(MouseEventArgs e)
    {
        base.OnMouseUp(e);
        if (e.Button == MouseButtons.Left)
            _orbiting = false;
        else if (e.Button == MouseButtons.Right || e.Button == MouseButtons.Middle)
            _panning = false;
    }

    protected override void OnMouseDoubleClick(MouseEventArgs e)
    {
        base.OnMouseDoubleClick(e);
        ResetView();
    }

    protected override void OnMouseWheel(MouseEventArgs e)
    {
        base.OnMouseWheel(e);
        float factor = e.Delta > 0 ? 1.12f : 0.89f;
        _zoom = Math.Clamp(_zoom * factor, 0.25f, 6.0f);
        Invalidate();
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;

        if (_mesh == null || _normalizedVerts.Length == 0 || _mesh.TriangleIndices.Length < 3)
        {
            using var sf = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center };
            using var brush = new SolidBrush(Color.FromArgb(159, 176, 192));
            g.DrawString("Select a Mesh to preview in 3D", Font, brush, ClientRectangle, sf);
            return;
        }

        int w = ClientSize.Width;
        int h = ClientSize.Height;
        if (w <= 4 || h <= 4) return;

        float scale = Math.Min(w, h) * 0.38f * _zoom;
        float cx = w * 0.5f + _panX;
        float cy = h * 0.5f + _panY;

        var rot = Matrix4x4.CreateRotationY(_yaw) * Matrix4x4.CreateRotationX(_pitch);
        var transformed = new Vector3[_normalizedVerts.Length];
        var projected = new PointF[_normalizedVerts.Length];

        for (int i = 0; i < _normalizedVerts.Length; i++)
        {
            var p = Vector3.Transform(_normalizedVerts[i], rot);
            transformed[i] = p;
            float persp = 3.2f / Math.Max(0.4f, 3.2f - p.Z);
            projected[i] = new PointF(cx + p.X * scale * persp, cy - p.Y * scale * persp);
        }

        int[] indices = _mesh.TriangleIndices;
        int triCount = indices.Length / 3;
        var lightDir = Vector3.Normalize(new Vector3(0.4f, 0.7f, 0.6f));
        bool useTexturedRaster = _solid && _hasAnyTexture && _mesh.Uv0 != null && _mesh.Uv0.Length == _normalizedVerts.Length;

        if (useTexturedRaster)
        {
            RenderTextured(g, w, h, transformed, projected, indices, triCount, lightDir);
        }

        // Build depth-sorted visible triangles (for untextured solid or wireframe overlay)
        if (!useTexturedRaster || _wireframe)
        {
            int step = triCount > 120000 ? 2 : 1;
            var drawList = new List<(float depth, int i0, int i1, int i2, float shade)>(triCount / step);

            for (int t = 0; t + 2 < indices.Length; t += 3 * step)
            {
                int i0 = indices[t];
                int i1 = indices[t + 1];
                int i2 = indices[t + 2];

                var v0 = transformed[i0];
                var v1 = transformed[i1];
                var v2 = transformed[i2];

                var normal = Vector3.Cross(v1 - v0, v2 - v0);
                float len = normal.Length();
                if (len < 1e-6f) continue;
                normal /= len;

                float shade = _enableLighting
                    ? 0.28f + 0.72f * Math.Max(0f, Math.Abs(Vector3.Dot(normal, lightDir)))
                    : 1.0f;
                float depth = (v0.Z + v1.Z + v2.Z) / 3f;
                drawList.Add((depth, i0, i1, i2, shade));
            }

            drawList.Sort((a, b) => a.depth.CompareTo(b.depth));

            using var wirePen = new Pen(Color.FromArgb(useTexturedRaster ? 55 : 95, 190, 235, 180), 1f);
            using var fillBrush = new SolidBrush(Color.White);
            var triPts = new PointF[3];

            foreach (var item in drawList)
            {
                triPts[0] = projected[item.i0];
                triPts[1] = projected[item.i1];
                triPts[2] = projected[item.i2];

                if (_solid && !useTexturedRaster)
                {
                    int r = Math.Clamp((int)(95 * item.shade), 0, 255);
                    int gr = Math.Clamp((int)(165 * item.shade), 0, 255);
                    int b = Math.Clamp((int)(105 * item.shade), 0, 255);
                    fillBrush.Color = Color.FromArgb(r, gr, b);
                    g.FillPolygon(fillBrush, triPts);
                }

                if (_wireframe)
                {
                    g.DrawPolygon(wirePen, triPts);
                }
            }
        }

        using var hudBrush = new SolidBrush(Color.FromArgb(200, 220, 210));
        g.DrawString("LMB: Rotate   •   RMB: Pan   •   Wheel: Zoom   •   DblClick: Reset", Font, hudBrush, 10, h - 22);
    }

    private void RenderTextured(
        Graphics g,
        int w,
        int h,
        Vector3[] transformed,
        PointF[] projected,
        int[] indices,
        int triCount,
        Vector3 lightDir)
    {
        int pixelCount = w * h;
        if (_colorBuf == null || _colorBuf.Length != pixelCount)
            _colorBuf = new int[pixelCount];
        if (_zBuf == null || _zBuf.Length != pixelCount)
            _zBuf = new float[pixelCount];

        Array.Fill(_colorBuf, BackColor.ToArgb());
        Array.Fill(_zBuf, float.NegativeInfinity);

        var uv0 = _mesh!.Uv0!;
        var smStarts = _mesh.SubMeshTriangleStarts;
        int smIdx = 0;
        int step = triCount > 120000 ? 2 : 1;

        for (int t = 0; t + 2 < indices.Length; t += 3 * step)
        {
            while (smIdx + 1 < smStarts.Length && t >= smStarts[smIdx + 1])
                smIdx++;

            var texEntry = _subMeshTextures.Count > 0
                ? _subMeshTextures[Math.Min(smIdx, _subMeshTextures.Count - 1)]
                : (Pixels: (int[]?)null, Width: 0, Height: 0);
            int[]? tex = texEntry.Pixels;
            int tw = texEntry.Width;
            int th = texEntry.Height;
            if (tex == null || tw <= 0 || th <= 0)
                continue;

            int i0 = indices[t];
            int i1 = indices[t + 1];
            int i2 = indices[t + 2];

            var p0 = projected[i0];
            var p1 = projected[i1];
            var p2 = projected[i2];

            float area = (p1.X - p0.X) * (p2.Y - p0.Y) - (p1.Y - p0.Y) * (p2.X - p0.X);
            if (MathF.Abs(area) < 0.01f)
                continue;

            int minX = Math.Clamp((int)MathF.Floor(MathF.Min(p0.X, MathF.Min(p1.X, p2.X))), 0, w - 1);
            int maxX = Math.Clamp((int)MathF.Ceiling(MathF.Max(p0.X, MathF.Max(p1.X, p2.X))), 0, w - 1);
            int minY = Math.Clamp((int)MathF.Floor(MathF.Min(p0.Y, MathF.Min(p1.Y, p2.Y))), 0, h - 1);
            int maxY = Math.Clamp((int)MathF.Ceiling(MathF.Max(p0.Y, MathF.Max(p1.Y, p2.Y))), 0, h - 1);
            if (minX > maxX || minY > maxY)
                continue;

            float shade = 1.0f;
            if (_enableLighting)
            {
                var normal = Vector3.Cross(transformed[i1] - transformed[i0], transformed[i2] - transformed[i0]);
                float len = normal.Length();
                if (len > 1e-6f)
                    shade = 0.28f + 0.72f * Math.Max(0f, Math.Abs(Vector3.Dot(normal / len, lightDir)));
            }

            float invArea = 1f / area;
            float z0 = transformed[i0].Z;
            float z1 = transformed[i1].Z;
            float z2 = transformed[i2].Z;
            float iw0 = 1f / Math.Max(0.4f, 3.2f - z0);
            float iw1 = 1f / Math.Max(0.4f, 3.2f - z1);
            float iw2 = 1f / Math.Max(0.4f, 3.2f - z2);

            var t0 = uv0[i0];
            var t1 = uv0[i1];
            var t2 = uv0[i2];
            float u0w = t0.X * iw0, v0w = t0.Y * iw0;
            float u1w = t1.X * iw1, v1w = t1.Y * iw1;
            float u2w = t2.X * iw2, v2w = t2.Y * iw2;

            for (int y = minY; y <= maxY; y++)
            {
                float py = y + 0.5f;
                int rowOffset = y * w;
                for (int x = minX; x <= maxX; x++)
                {
                    float px = x + 0.5f;
                    float w0 = ((p1.X - px) * (p2.Y - py) - (p1.Y - py) * (p2.X - px)) * invArea;
                    float w1 = ((p2.X - px) * (p0.Y - py) - (p2.Y - py) * (p0.X - px)) * invArea;
                    float w2 = 1f - w0 - w1;

                    if (w0 < -0.001f || w1 < -0.001f || w2 < -0.001f)
                        continue;

                    float z = w0 * z0 + w1 * z1 + w2 * z2;
                    int idx = rowOffset + x;
                    if (z <= _zBuf[idx])
                        continue;

                    float iw = w0 * iw0 + w1 * iw1 + w2 * iw2;
                    if (iw <= 1e-6f)
                        continue;
                    float invIw = 1f / iw;
                    float u = (w0 * u0w + w1 * u1w + w2 * u2w) * invIw;
                    float v = (w0 * v0w + w1 * v1w + w2 * v2w) * invIw;
                    u -= MathF.Floor(u);
                    v -= MathF.Floor(v);

                    int tx = Math.Clamp((int)(u * (tw - 1)), 0, tw - 1);
                    int ty = Math.Clamp((int)((1f - v) * (th - 1)), 0, th - 1);
                    int argb = tex[ty * tw + tx];
                    byte a = (byte)(argb >> 24);
                    if (a < 16)
                        continue;

                    _zBuf[idx] = z;
                    if (shade < 0.999f)
                    {
                        int r = (int)(((argb >> 16) & 0xFF) * shade);
                        int gr = (int)(((argb >> 8) & 0xFF) * shade);
                        int b = (int)((argb & 0xFF) * shade);
                        _colorBuf[idx] = (0xFF << 24) | (r << 16) | (gr << 8) | b;
                    }
                    else
                    {
                        _colorBuf[idx] = (0xFF << 24) | (argb & 0x00FFFFFF);
                    }
                }
            }
        }

        if (_frameBitmap == null || _frameBitmap.Width != w || _frameBitmap.Height != h)
        {
            _frameBitmap?.Dispose();
            _frameBitmap = new Bitmap(w, h, PixelFormat.Format32bppArgb);
        }

        var bd = _frameBitmap.LockBits(new Rectangle(0, 0, w, h), ImageLockMode.WriteOnly, PixelFormat.Format32bppArgb);
        try
        {
            Marshal.Copy(_colorBuf, 0, bd.Scan0, pixelCount);
        }
        finally
        {
            _frameBitmap.UnlockBits(bd);
        }

        g.DrawImageUnscaled(_frameBitmap, 0, 0);
    }
}
