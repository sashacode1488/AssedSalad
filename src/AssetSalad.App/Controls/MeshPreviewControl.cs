using System.ComponentModel;
using System.Drawing.Imaging;
using System.Numerics;
using System.Runtime.InteropServices;
using AssetSalad.App.Services;
using AssetSalad.Core.Services;

namespace AssetSalad.App.Controls;

/// <summary>
/// Hardware-accelerated OpenGL 3D viewport for previewing Unity Mesh assets.
/// Compiles geometry and per-submesh textures onto the GPU for instant orbit/pan/zoom.
/// </summary>
internal sealed class MeshPreviewControl : Control
{
    private MeshPreviewData? _mesh;
    private Vector3[] _normalizedVerts = Array.Empty<Vector3>();
    private readonly List<byte[]?> _rawTexturePngs = new();
    private readonly List<uint> _glTextureIds = new();
    private uint _glDisplayList;
    private uint _glWireDisplayList;
    private bool _glDirty = true;

    private IntPtr _hdc;
    private IntPtr _hglrc;
    private bool _glReady;

    private float _yaw = 0.6f;
    private float _pitch = 0.35f;
    private float _zoom = 1.0f;
    private float _panX;
    private float _panY;
    private bool _wireframe = true;
    private bool _solid = true;
    private bool _enableLighting = true;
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
        SetStyle(
            ControlStyles.Opaque |
            ControlStyles.UserPaint |
            ControlStyles.AllPaintingInWmPaint |
            ControlStyles.ResizeRedraw |
            ControlStyles.Selectable,
            true);
        TabStop = true;
        BackColor = ThemeManager.Palette.ViewportBack;
        ForeColor = Color.FromArgb(200, 220, 200);
        AccessibleName = "3D mesh preview";
        AccessibleDescription = "Interactive 3D preview of the selected mesh. Arrow keys orbit, Shift plus arrow keys pan, plus and minus zoom, and R resets the view.";
    }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        InitOpenGl();
    }

    protected override void OnHandleDestroyed(EventArgs e)
    {
        DestroyOpenGl();
        base.OnHandleDestroyed(e);
    }

    private void InitOpenGl()
    {
        DestroyOpenGl();
        try
        {
            _hdc = GlNative.GetDC(Handle);
            if (_hdc == IntPtr.Zero)
                return;

            var pfd = new GlNative.PIXELFORMATDESCRIPTOR
            {
                nSize = (ushort)Marshal.SizeOf<GlNative.PIXELFORMATDESCRIPTOR>(),
                nVersion = 1,
                dwFlags = GlNative.PFD_DRAW_TO_WINDOW | GlNative.PFD_SUPPORT_OPENGL | GlNative.PFD_DOUBLEBUFFER,
                iPixelType = GlNative.PFD_TYPE_RGBA,
                cColorBits = 32,
                cDepthBits = 24,
                iLayerType = GlNative.PFD_MAIN_PLANE
            };

            int format = GlNative.ChoosePixelFormat(_hdc, ref pfd);
            if (format == 0 || !GlNative.SetPixelFormat(_hdc, format, ref pfd))
            {
                DestroyOpenGl();
                return;
            }

            _hglrc = GlNative.wglCreateContext(_hdc);
            if (_hglrc == IntPtr.Zero || !GlNative.wglMakeCurrent(_hdc, _hglrc))
            {
                DestroyOpenGl();
                return;
            }

            GlNative.glEnable(GlNative.GL_DEPTH_TEST);
            GlNative.glEnable(GlNative.GL_NORMALIZE);
            GlNative.glEnable(GlNative.GL_COLOR_MATERIAL);
            GlNative.glColorMaterial(GlNative.GL_FRONT_AND_BACK, GlNative.GL_AMBIENT_AND_DIFFUSE);
            GlNative.glLightModeli(GlNative.GL_LIGHT_MODEL_TWO_SIDE, 1);
            GlNative.glEnable(GlNative.GL_ALPHA_TEST);
            GlNative.glAlphaFunc(GlNative.GL_GREATER, 0.08f);
            GlNative.glEnable(GlNative.GL_BLEND);
            GlNative.glBlendFunc(GlNative.GL_SRC_ALPHA, GlNative.GL_ONE_MINUS_SRC_ALPHA);
            GlNative.glTexEnvi(GlNative.GL_TEXTURE_ENV, GlNative.GL_TEXTURE_ENV_MODE, (int)GlNative.GL_MODULATE);

            GlNative.glLightfv(GlNative.GL_LIGHT0, GlNative.GL_AMBIENT, new[] { 0.30f, 0.32f, 0.34f, 1.0f });
            GlNative.glLightfv(GlNative.GL_LIGHT0, GlNative.GL_DIFFUSE, new[] { 0.85f, 0.85f, 0.82f, 1.0f });
            GlNative.glLightfv(GlNative.GL_LIGHT0, GlNative.GL_POSITION, new[] { 0.4f, 0.7f, 0.9f, 0.0f });

            _glReady = true;
            _glDirty = true;
        }
        catch
        {
            DestroyOpenGl();
        }
    }

    private void DestroyOpenGl()
    {
        if (_hdc != IntPtr.Zero && _hglrc != IntPtr.Zero)
        {
            try
            {
                GlNative.wglMakeCurrent(_hdc, _hglrc);
                ClearGlResources();
                GlNative.wglMakeCurrent(IntPtr.Zero, IntPtr.Zero);
            }
            catch
            {
                // Ignore cleanup failure
            }
        }

        if (_hglrc != IntPtr.Zero)
        {
            try { GlNative.wglDeleteContext(_hglrc); } catch { /* ignore */ }
            _hglrc = IntPtr.Zero;
        }
        if (_hdc != IntPtr.Zero)
        {
            try { GlNative.ReleaseDC(Handle, _hdc); } catch { /* ignore */ }
            _hdc = IntPtr.Zero;
        }
        _glReady = false;
    }

    private void ClearGlResources()
    {
        if (_glDisplayList != 0)
        {
            GlNative.glDeleteLists(_glDisplayList, 1);
            _glDisplayList = 0;
        }
        if (_glWireDisplayList != 0)
        {
            GlNative.glDeleteLists(_glWireDisplayList, 1);
            _glWireDisplayList = 0;
        }
        if (_glTextureIds.Count > 0)
        {
            var unique = _glTextureIds.Where(id => id != 0).Distinct().ToArray();
            if (unique.Length > 0)
                GlNative.glDeleteTextures(unique.Length, unique);
            _glTextureIds.Clear();
        }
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
            _glDirty = true;
            Invalidate();
            return;
        }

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

        _glDirty = true;
        ResetView();
    }

    public void SetTextures(IReadOnlyList<byte[]?>? pngList, bool invalidate = true)
    {
        _rawTexturePngs.Clear();
        if (pngList != null)
            _rawTexturePngs.AddRange(pngList);
        _glDirty = true;
        if (invalidate)
            Invalidate();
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
        _zoom = Math.Clamp(_zoom * factor, 0.2f, 8.0f);
        Invalidate();
    }

    protected override bool IsInputKey(Keys keyData)
    {
        var key = keyData & Keys.KeyCode;
        if (key is Keys.Left or Keys.Right or Keys.Up or Keys.Down or
            Keys.Add or Keys.Subtract or Keys.Oemplus or Keys.OemMinus or
            Keys.Home or Keys.R)
            return true;
        return base.IsInputKey(keyData);
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        bool pan = (e.Modifiers & Keys.Shift) == Keys.Shift;
        switch (e.KeyCode)
        {
            case Keys.Left:
                if (pan) _panX -= 16f; else _yaw -= 0.12f;
                break;
            case Keys.Right:
                if (pan) _panX += 16f; else _yaw += 0.12f;
                break;
            case Keys.Up:
                if (pan) _panY -= 16f; else _pitch = Math.Clamp(_pitch - 0.12f, -1.5f, 1.5f);
                break;
            case Keys.Down:
                if (pan) _panY += 16f; else _pitch = Math.Clamp(_pitch + 0.12f, -1.5f, 1.5f);
                break;
            case Keys.Add:
            case Keys.Oemplus:
                _zoom = Math.Clamp(_zoom * 1.12f, 0.2f, 8.0f);
                break;
            case Keys.Subtract:
            case Keys.OemMinus:
                _zoom = Math.Clamp(_zoom * 0.89f, 0.2f, 8.0f);
                break;
            case Keys.R:
            case Keys.Home:
                ResetView();
                e.Handled = true;
                return;
            default:
                return;
        }
        e.Handled = true;
        Invalidate();
    }

    protected override void OnGotFocus(EventArgs e)
    {
        base.OnGotFocus(e);
        Invalidate();
    }

    protected override void OnLostFocus(EventArgs e)
    {
        base.OnLostFocus(e);
        Invalidate();
    }

    private void DrawFocusRing()
    {
        if (!Focused || !IsHandleCreated)
            return;
        using var g = Graphics.FromHwnd(Handle);
        using var pen = new Pen(ThemeManager.Palette.Accent, 2f);
        g.DrawRectangle(pen, 1, 1, Math.Max(0, ClientSize.Width - 3), Math.Max(0, ClientSize.Height - 3));
    }

    protected override void OnPaintBackground(PaintEventArgs pevent)
    {
        if (!_glReady)
            base.OnPaintBackground(pevent);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        int w = ClientSize.Width;
        int h = ClientSize.Height;
        if (w <= 2 || h <= 2)
            return;

        if (_mesh == null || _normalizedVerts.Length == 0 || _mesh.TriangleIndices.Length < 3)
        {
            using (var bg = new SolidBrush(BackColor))
                e.Graphics.FillRectangle(bg, ClientRectangle);
            using var sf = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center };
            using var brush = new SolidBrush(Color.FromArgb(159, 176, 192));
            e.Graphics.DrawString("Select a Mesh to preview in 3D", Font, brush, ClientRectangle, sf);
            DrawFocusRing();
            return;
        }

        if (!_glReady)
            InitOpenGl();

        if (!_glReady)
        {
            using (var bg = new SolidBrush(BackColor))
                e.Graphics.FillRectangle(bg, ClientRectangle);
            using var sf = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center };
            using var brush = new SolidBrush(Color.FromArgb(200, 140, 140));
            e.Graphics.DrawString("OpenGL context unavailable on this device.", Font, brush, ClientRectangle, sf);
            DrawFocusRing();
            return;
        }

        if (!GlNative.wglMakeCurrent(_hdc, _hglrc))
            return;

        if (_glDirty)
        {
            UploadMeshToGpu();
            _glDirty = false;
        }

        GlNative.glViewport(0, 0, w, h);
        GlNative.glClearColor(BackColor.R / 255f, BackColor.G / 255f, BackColor.B / 255f, 1f);
        GlNative.glClear(GlNative.GL_COLOR_BUFFER_BIT | GlNative.GL_DEPTH_BUFFER_BIT);

        // Perspective projection matrix
        float aspect = (float)w / Math.Max(1, h);
        float fovRad = 45f * (MathF.PI / 180f);
        var proj = Matrix4x4.CreatePerspectiveFieldOfView(fovRad, aspect, 0.05f, 50f);
        GlNative.glMatrixMode(GlNative.GL_PROJECTION);
        GlNative.glLoadMatrixf(ToColumnMajor(proj));

        // Model-View matrix (pan + zoom + orbit)
        float dist = 3.2f / Math.Max(0.15f, _zoom);
        float panScale = dist * 0.0022f;
        GlNative.glMatrixMode(GlNative.GL_MODELVIEW);
        GlNative.glLoadIdentity();
        GlNative.glTranslatef(_panX * panScale, -_panY * panScale, -dist);
        GlNative.glRotatef(_pitch * (180f / MathF.PI), 1f, 0f, 0f);
        GlNative.glRotatef(_yaw * (180f / MathF.PI), 0f, 1f, 0f);

        if (_enableLighting)
        {
            GlNative.glEnable(GlNative.GL_LIGHTING);
            GlNative.glEnable(GlNative.GL_LIGHT0);
        }
        else
        {
            GlNative.glDisable(GlNative.GL_LIGHTING);
            GlNative.glDisable(GlNative.GL_LIGHT0);
        }

        if (_solid && _glDisplayList != 0)
        {
            GlNative.glPolygonMode(GlNative.GL_FRONT_AND_BACK, GlNative.GL_FILL);
            GlNative.glCallList(_glDisplayList);
        }

        if (_wireframe && _glWireDisplayList != 0)
        {
            GlNative.glDisable(GlNative.GL_LIGHTING);
            GlNative.glDisable(GlNative.GL_TEXTURE_2D);
            GlNative.glEnable(GlNative.GL_POLYGON_OFFSET_LINE);
            GlNative.glPolygonOffset(-1f, -1f);
            GlNative.glPolygonMode(GlNative.GL_FRONT_AND_BACK, GlNative.GL_LINE);
            GlNative.glLineWidth(1f);
            GlNative.glColor4f(0.75f, 0.92f, 0.72f, _solid ? 0.35f : 0.85f);
            GlNative.glCallList(_glWireDisplayList);
            GlNative.glDisable(GlNative.GL_POLYGON_OFFSET_LINE);
            GlNative.glPolygonMode(GlNative.GL_FRONT_AND_BACK, GlNative.GL_FILL);
        }

        GlNative.SwapBuffers(_hdc);
        DrawFocusRing();
    }

    private void UploadMeshToGpu()
    {
        ClearGlResources();
        if (_mesh == null || _normalizedVerts.Length == 0 || _mesh.TriangleIndices.Length < 3)
            return;

        // Upload unique submesh textures once
        var texCache = new Dictionary<byte[], uint>(ReferenceEqualityComparer.Instance);
        foreach (var pngBytes in _rawTexturePngs)
        {
            if (pngBytes is not { Length: > 0 })
            {
                _glTextureIds.Add(0);
                continue;
            }
            if (!texCache.TryGetValue(pngBytes, out uint texId))
            {
                texId = CreateGlTextureFromPng(pngBytes);
                texCache[pngBytes] = texId;
            }
            _glTextureIds.Add(texId);
        }

        var indices = _mesh.TriangleIndices;
        var normals = _mesh.Normals;
        bool hasNormals = normals != null && normals.Length == _normalizedVerts.Length;
        var uv0 = _mesh.Uv0;
        bool hasUv = uv0 != null && uv0.Length == _normalizedVerts.Length;
        var smStarts = _mesh.SubMeshTriangleStarts.Length > 0 ? _mesh.SubMeshTriangleStarts : new[] { 0 };

        // Solid (textured or shaded) display list
        _glDisplayList = GlNative.glGenLists(1);
        GlNative.glNewList(_glDisplayList, GlNative.GL_COMPILE);
        for (int s = 0; s < smStarts.Length; s++)
        {
            int start = smStarts[s];
            int end = s + 1 < smStarts.Length ? smStarts[s + 1] : indices.Length;
            if (start >= end)
                continue;

            uint texId = s < _glTextureIds.Count ? _glTextureIds[s] : 0;
            bool useTex = hasUv && texId != 0;
            if (useTex)
            {
                GlNative.glEnable(GlNative.GL_TEXTURE_2D);
                GlNative.glBindTexture(GlNative.GL_TEXTURE_2D, texId);
                GlNative.glColor4f(1f, 1f, 1f, 1f);
            }
            else
            {
                GlNative.glDisable(GlNative.GL_TEXTURE_2D);
                GlNative.glColor4f(0.42f, 0.69f, 0.45f, 1f);
            }

            GlNative.glBegin(GlNative.GL_TRIANGLES);
            for (int t = start; t + 2 < end; t += 3)
            {
                int i0 = indices[t];
                int i1 = indices[t + 1];
                int i2 = indices[t + 2];
                if ((uint)i0 >= (uint)_normalizedVerts.Length ||
                    (uint)i1 >= (uint)_normalizedVerts.Length ||
                    (uint)i2 >= (uint)_normalizedVerts.Length)
                    continue;

                var v0 = _normalizedVerts[i0];
                var v1 = _normalizedVerts[i1];
                var v2 = _normalizedVerts[i2];
                var faceN = Vector3.Cross(v1 - v0, v2 - v0);
                float nLen = faceN.Length();
                faceN = nLen > 1e-6f ? faceN / nLen : Vector3.UnitY;

                var n0 = hasNormals && normals![i0].LengthSquared() > 1e-8f ? normals[i0] : faceN;
                var n1 = hasNormals && normals![i1].LengthSquared() > 1e-8f ? normals[i1] : faceN;
                var n2 = hasNormals && normals![i2].LengthSquared() > 1e-8f ? normals[i2] : faceN;

                GlNative.glNormal3f(n0.X, n0.Y, n0.Z);
                if (useTex) GlNative.glTexCoord2f(uv0![i0].X, uv0[i0].Y);
                GlNative.glVertex3f(v0.X, v0.Y, v0.Z);

                GlNative.glNormal3f(n1.X, n1.Y, n1.Z);
                if (useTex) GlNative.glTexCoord2f(uv0![i1].X, uv0[i1].Y);
                GlNative.glVertex3f(v1.X, v1.Y, v1.Z);

                GlNative.glNormal3f(n2.X, n2.Y, n2.Z);
                if (useTex) GlNative.glTexCoord2f(uv0![i2].X, uv0[i2].Y);
                GlNative.glVertex3f(v2.X, v2.Y, v2.Z);
            }
            GlNative.glEnd();
        }
        GlNative.glDisable(GlNative.GL_TEXTURE_2D);
        GlNative.glEndList();

        // Wireframe display list
        _glWireDisplayList = GlNative.glGenLists(1);
        GlNative.glNewList(_glWireDisplayList, GlNative.GL_COMPILE);
        GlNative.glBegin(GlNative.GL_TRIANGLES);
        for (int t = 0; t + 2 < indices.Length; t += 3)
        {
            int i0 = indices[t];
            int i1 = indices[t + 1];
            int i2 = indices[t + 2];
            if ((uint)i0 >= (uint)_normalizedVerts.Length ||
                (uint)i1 >= (uint)_normalizedVerts.Length ||
                (uint)i2 >= (uint)_normalizedVerts.Length)
                continue;

            var v0 = _normalizedVerts[i0];
            var v1 = _normalizedVerts[i1];
            var v2 = _normalizedVerts[i2];
            GlNative.glVertex3f(v0.X, v0.Y, v0.Z);
            GlNative.glVertex3f(v1.X, v1.Y, v1.Z);
            GlNative.glVertex3f(v2.X, v2.Y, v2.Z);
        }
        GlNative.glEnd();
        GlNative.glEndList();
    }

    private static uint CreateGlTextureFromPng(byte[] pngBytes)
    {
        try
        {
            using var ms = new MemoryStream(pngBytes, writable: false);
            using var raw = new Bitmap(ms);
            using var argb = raw.PixelFormat == PixelFormat.Format32bppArgb
                ? null
                : raw.Clone(new Rectangle(0, 0, raw.Width, raw.Height), PixelFormat.Format32bppArgb);
            var bmp = argb ?? raw;

            // Flip vertically so OpenGL (bottom-left UV origin) matches Unity UVs.
            bmp.RotateFlip(RotateFlipType.RotateNoneFlipY);

            var rect = new Rectangle(0, 0, bmp.Width, bmp.Height);
            var bd = bmp.LockBits(rect, ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
            try
            {
                var ids = new uint[1];
                GlNative.glGenTextures(1, ids);
                uint id = ids[0];
                GlNative.glBindTexture(GlNative.GL_TEXTURE_2D, id);
                GlNative.glTexParameteri(GlNative.GL_TEXTURE_2D, GlNative.GL_TEXTURE_MIN_FILTER, GlNative.GL_LINEAR);
                GlNative.glTexParameteri(GlNative.GL_TEXTURE_2D, GlNative.GL_TEXTURE_MAG_FILTER, GlNative.GL_LINEAR);
                GlNative.glTexParameteri(GlNative.GL_TEXTURE_2D, GlNative.GL_TEXTURE_WRAP_S, GlNative.GL_REPEAT);
                GlNative.glTexParameteri(GlNative.GL_TEXTURE_2D, GlNative.GL_TEXTURE_WRAP_T, GlNative.GL_REPEAT);
                GlNative.glPixelStorei(GlNative.GL_UNPACK_ALIGNMENT, 1);
                GlNative.glTexImage2D(
                    GlNative.GL_TEXTURE_2D,
                    0,
                    (int)GlNative.GL_RGBA,
                    bmp.Width,
                    bmp.Height,
                    0,
                    GlNative.GL_BGRA_EXT,
                    GlNative.GL_UNSIGNED_BYTE,
                    bd.Scan0);
                return id;
            }
            finally
            {
                bmp.UnlockBits(bd);
            }
        }
        catch
        {
            return 0;
        }
    }

    private static float[] ToColumnMajor(Matrix4x4 m) => new[]
    {
        m.M11, m.M12, m.M13, m.M14,
        m.M21, m.M22, m.M23, m.M24,
        m.M31, m.M32, m.M33, m.M34,
        m.M41, m.M42, m.M43, m.M44
    };

    protected override void Dispose(bool disposing)
    {
        if (disposing)
            DestroyOpenGl();
        base.Dispose(disposing);
    }
}
