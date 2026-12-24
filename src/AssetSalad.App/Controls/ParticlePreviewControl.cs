using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Numerics;
using AssetSalad.App.Services;
using AssetSalad.Core.Services;

namespace AssetSalad.App.Controls;

/// <summary>
/// Live 3D software particle simulation viewport for previewing Unity ParticleSystem assets.
/// </summary>
internal sealed class ParticlePreviewControl : Control
{
    private struct Particle
    {
        public Vector3 Pos;
        public Vector3 Vel;
        public float Age;
        public float Lifetime;
        public float Size;
    }

    private readonly System.Windows.Forms.Timer _timer;
    private readonly List<Particle> _particles = new();
    private readonly Random _rng = new();

    private ParticleSystemInfo? _info;
    private Bitmap? _spriteBitmap;
    private float _emitAccum;
    private float _elapsed;
    private int _nextBurstIdx;
    private bool _paused;

    private float _yaw = 0.5f;
    private float _pitch = 0.3f;
    private float _zoom = 1.0f;
    private float _panX;
    private float _panY;
    private Point _lastMouse;
    private bool _orbiting;
    private bool _panning;

    public ParticlePreviewControl()
    {
        SetStyle(ControlStyles.Selectable, true);
        TabStop = true;
        DoubleBuffered = true;
        BackColor = ThemeManager.Palette.ViewportBack;
        ForeColor = Color.FromArgb(215, 225, 235);
        AccessibleName = "Particle system preview";
        AccessibleDescription = "Live 3D particle system preview. Arrow keys orbit, Shift plus arrow keys pan, plus and minus zoom, Space pauses or resumes, and R resets the view.";

        _timer = new System.Windows.Forms.Timer { Interval = 16 };
        _timer.Tick += (_, _) => StepSimulation(0.016f);
    }

    public void SetParticleSystem(ParticleSystemInfo? info)
    {
        _info = info;
        _spriteBitmap?.Dispose();
        _spriteBitmap = null;

        if (info?.TexturePngBytes is { Length: > 0 } png)
        {
            try
            {
                using var ms = new MemoryStream(png);
                using var raw = new Bitmap(ms);
                _spriteBitmap = PrepareParticleBitmap(raw);
            }
            catch
            {
                _spriteBitmap = null;
            }
        }

        Restart();
    }

    private static Bitmap PrepareParticleBitmap(Bitmap raw)
    {
        var bmp = raw.Clone(new Rectangle(0, 0, raw.Width, raw.Height), PixelFormat.Format32bppArgb);
        var corner = bmp.GetPixel(0, 0);
        // If opaque black background (typical additive sprite sheet), key out black using luminance as alpha
        if (corner.A > 240 && corner.R < 15 && corner.G < 15 && corner.B < 15)
        {
            var rect = new Rectangle(0, 0, bmp.Width, bmp.Height);
            var bd = bmp.LockBits(rect, ImageLockMode.ReadWrite, PixelFormat.Format32bppArgb);
            try
            {
                int count = bmp.Width * bmp.Height;
                var pixels = new int[count];
                System.Runtime.InteropServices.Marshal.Copy(bd.Scan0, pixels, 0, count);
                for (int i = 0; i < count; i++)
                {
                    int p = pixels[i];
                    int r = (p >> 16) & 0xFF;
                    int g = (p >> 8) & 0xFF;
                    int b = p & 0xFF;
                    int lum = Math.Max(r, Math.Max(g, b));
                    pixels[i] = (lum << 24) | (p & 0x00FFFFFF);
                }
                System.Runtime.InteropServices.Marshal.Copy(pixels, 0, bd.Scan0, count);
            }
            finally
            {
                bmp.UnlockBits(bd);
            }
        }
        return bmp;
    }

    public void Restart()
    {
        _particles.Clear();
        _emitAccum = 0f;
        _elapsed = 0f;
        _nextBurstIdx = 0;
        _paused = false;

        if (_info != null && Visible)
        {
            // Trigger t=0 bursts immediately; otherwise pre-warm continuous emitters
            if (_info.Bursts.Count > 0)
            {
                StepSimulation(0.016f, invalidate: false);
            }
            else
            {
                for (int i = 0; i < 20; i++)
                    StepSimulation(0.025f, invalidate: false);
            }
            _timer.Start();
        }
        else
        {
            _timer.Stop();
        }

        Invalidate();
    }

    public void TogglePause()
    {
        _paused = !_paused;
        Invalidate();
    }

    protected override void OnVisibleChanged(EventArgs e)
    {
        base.OnVisibleChanged(e);
        if (Visible && _info != null)
            _timer.Start();
        else
            _timer.Stop();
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
        _yaw = 0.5f;
        _pitch = 0.3f;
        _zoom = 1.0f;
        _panX = 0f;
        _panY = 0f;
        Invalidate();
    }

    protected override void OnMouseWheel(MouseEventArgs e)
    {
        base.OnMouseWheel(e);
        float factor = e.Delta > 0 ? 1.12f : 0.89f;
        _zoom = Math.Clamp(_zoom * factor, 0.2f, 6.0f);
        Invalidate();
    }

    protected override bool IsInputKey(Keys keyData)
    {
        var key = keyData & Keys.KeyCode;
        if (key is Keys.Left or Keys.Right or Keys.Up or Keys.Down or
            Keys.Add or Keys.Subtract or Keys.Oemplus or Keys.OemMinus or
            Keys.Space or Keys.Home or Keys.R)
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
                _zoom = Math.Clamp(_zoom * 1.12f, 0.2f, 6.0f);
                break;
            case Keys.Subtract:
            case Keys.OemMinus:
                _zoom = Math.Clamp(_zoom * 0.89f, 0.2f, 6.0f);
                break;
            case Keys.Space:
                TogglePause();
                e.Handled = true;
                return;
            case Keys.R:
            case Keys.Home:
                _yaw = 0.5f;
                _pitch = 0.3f;
                _zoom = 1.0f;
                _panX = 0f;
                _panY = 0f;
                break;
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

    private void StepSimulation(float dt, bool invalidate = true)
    {
        if (_info == null || _paused)
            return;

        _elapsed += dt;
        float gravY = -9.81f * _info.GravityModifier;

        for (int i = _particles.Count - 1; i >= 0; i--)
        {
            var p = _particles[i];
            p.Age += dt;
            if (p.Age >= p.Lifetime)
            {
                _particles.RemoveAt(i);
                continue;
            }
            p.Vel.Y += gravY * dt;
            p.Pos += p.Vel * dt;
            _particles[i] = p;
        }

        bool canEmit = _info.Looping || _elapsed <= _info.LengthInSec;
        int maxCap = Math.Min(_info.MaxParticles, 800);

        // Trigger bursts
        while (_nextBurstIdx < _info.Bursts.Count && _elapsed >= _info.Bursts[_nextBurstIdx].Time)
        {
            int count = _info.Bursts[_nextBurstIdx].Count;
            for (int i = 0; i < count && _particles.Count < maxCap; i++)
                _particles.Add(SpawnParticle(_info));
            _nextBurstIdx++;
        }

        if (canEmit && _info.RateOverTime > 0f)
        {
            _emitAccum += _info.RateOverTime * dt;
            int toSpawn = Math.Min((int)_emitAccum, 25);
            _emitAccum -= toSpawn;

            for (int i = 0; i < toSpawn && _particles.Count < maxCap; i++)
                _particles.Add(SpawnParticle(_info));
        }

        // Auto-replay one-shot effects (like explosions) after a brief pause
        if (!_info.Looping && _particles.Count == 0 && _elapsed > _info.LengthInSec + 0.6f)
        {
            _elapsed = 0f;
            _nextBurstIdx = 0;
        }

        if (invalidate)
            Invalidate();
    }

    private Particle SpawnParticle(ParticleSystemInfo info)
    {
        float r = info.ShapeRadius;
        Vector3 pos = Vector3.Zero;
        Vector3 dir = Vector3.UnitY;

        switch (info.ShapeType)
        {
            case 0: // Sphere
            case 1: // Hemisphere
            {
                float theta = (float)(_rng.NextDouble() * Math.PI * 2.0);
                float u = info.ShapeType == 1 ? (float)_rng.NextDouble() : (float)(_rng.NextDouble() * 2.0 - 1.0);
                float s = MathF.Sqrt(Math.Max(0f, 1f - u * u));
                dir = new Vector3(s * MathF.Cos(theta), u, s * MathF.Sin(theta));
                pos = dir * (r * MathF.Pow((float)_rng.NextDouble(), 1f / 3f));
                break;
            }
            case 3: // Box
            {
                pos = new Vector3(
                    (float)(_rng.NextDouble() - 0.5) * r * 2f,
                    (float)(_rng.NextDouble() - 0.5) * r * 2f,
                    (float)(_rng.NextDouble() - 0.5) * r * 2f);
                dir = Vector3.UnitY;
                break;
            }
            case 10: // Circle
            {
                float theta = (float)(_rng.NextDouble() * Math.PI * 2.0);
                float rad = r * MathF.Sqrt((float)_rng.NextDouble());
                dir = new Vector3(MathF.Cos(theta), 0f, MathF.Sin(theta));
                pos = dir * rad;
                break;
            }
            default: // Cone (2) & fallback
            {
                float theta = (float)(_rng.NextDouble() * Math.PI * 2.0);
                float rad = r * MathF.Sqrt((float)_rng.NextDouble());
                pos = new Vector3(MathF.Cos(theta) * rad, 0f, MathF.Sin(theta) * rad);
                float halfAngle = Math.Clamp(info.ShapeAngle, 0f, 89f) * (MathF.PI / 180f);
                float spread = MathF.Tan(halfAngle) * (rad / Math.Max(0.01f, r));
                dir = Vector3.Normalize(new Vector3(MathF.Cos(theta) * spread, 1f, MathF.Sin(theta) * spread));
                break;
            }
        }

        return new Particle
        {
            Pos = pos,
            Vel = dir * info.StartSpeed,
            Age = 0f,
            Lifetime = info.StartLifetime,
            Size = info.StartSize
        };
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;

        if (_info == null)
            return;

        int w = ClientSize.Width;
        int h = ClientSize.Height;
        if (w <= 4 || h <= 4) return;

        float cx = w * 0.5f + _panX;
        float cy = h * 0.62f + _panY;
        float scale = Math.Min(w, h) * 0.08f * _zoom;
        var rot = Matrix4x4.CreateRotationY(_yaw) * Matrix4x4.CreateRotationX(_pitch);

        // Draw emitter origin crosshair
        using (var axisPen = new Pen(Color.FromArgb(80, 140, 160, 180), 1f))
        {
            g.DrawLine(axisPen, cx - 10, cy, cx + 10, cy);
            g.DrawLine(axisPen, cx, cy - 10, cx, cy + 10);
        }

        // Depth-sort particles back-to-front
        var sorted = new List<(float z, float sx, float sy, float sizePx, float alpha, float lifeT)>(_particles.Count);
        foreach (var p in _particles)
        {
            var tp = Vector3.Transform(p.Pos, rot);
            float persp = 8f / Math.Max(0.8f, 8f - tp.Z);
            float sx = cx + tp.X * scale * persp;
            float sy = cy - tp.Y * scale * persp;
            float sizePx = Math.Clamp(p.Size * scale * 0.6f * persp, 2f, 96f);

            float lifeT = p.Age / p.Lifetime;
            float fade = lifeT > 0.7f ? Math.Max(0f, (1f - lifeT) / 0.3f) : 1f;
            sorted.Add((tp.Z, sx, sy, sizePx, fade * _info.ColorA, lifeT));
        }
        sorted.Sort((a, b) => a.z.CompareTo(b.z));

        int baseR = (int)(_info.ColorR * 255f);
        int baseG = (int)(_info.ColorG * 255f);
        int baseB = (int)(_info.ColorB * 255f);

        if (_spriteBitmap != null)
        {
            int txCount = Math.Max(1, _info.TilesX);
            int tyCount = Math.Max(1, _info.TilesY);
            int totalFrames = txCount * tyCount;
            int frameW = Math.Max(1, _spriteBitmap.Width / txCount);
            int frameH = Math.Max(1, _spriteBitmap.Height / tyCount);

            using var ia = new ImageAttributes();
            var cm = new ColorMatrix
            {
                Matrix00 = _info.ColorR,
                Matrix11 = _info.ColorG,
                Matrix22 = _info.ColorB,
                Matrix44 = 1f
            };
            foreach (var sp in sorted)
            {
                cm.Matrix33 = sp.alpha;
                ia.SetColorMatrix(cm, ColorMatrixFlag.Default, ColorAdjustType.Bitmap);
                float half = sp.sizePx * 0.5f;
                var dest = new Rectangle((int)(sp.sx - half), (int)(sp.sy - half), Math.Max(1, (int)sp.sizePx), Math.Max(1, (int)sp.sizePx));

                int frameIdx = totalFrames > 1 ? Math.Clamp((int)(sp.lifeT * totalFrames), 0, totalFrames - 1) : 0;
                int srcX = (frameIdx % txCount) * frameW;
                int srcY = (frameIdx / txCount) * frameH;
                g.DrawImage(_spriteBitmap, dest, srcX, srcY, frameW, frameH, GraphicsUnit.Pixel, ia);
            }
        }
        else
        {
            using var brush = new SolidBrush(Color.White);
            foreach (var sp in sorted)
            {
                int a = Math.Clamp((int)(sp.alpha * 255f), 0, 255);
                if (a <= 2) continue;
                brush.Color = Color.FromArgb(a, baseR, baseG, baseB);
                float half = sp.sizePx * 0.5f;
                g.FillEllipse(brush, sp.sx - half, sp.sy - half, sp.sizePx, sp.sizePx);
            }
        }

        using var hudBrush = new SolidBrush(Color.FromArgb(200, 218, 228));
        string state = _paused ? "Paused" : "Playing";
        g.DrawString($"{state}  •  Particles: {_particles.Count}  •  Rate: {_info.RateOverTime:0.#}/s  •  LMB: Rotate  RMB: Pan  Wheel: Zoom", Font, hudBrush, 10, h - 22);

        if (Focused)
        {
            using var focusPen = new Pen(ThemeManager.Palette.Accent, 2f);
            g.DrawRectangle(focusPen, 1, 1, Math.Max(0, w - 3), Math.Max(0, h - 3));
        }
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _timer.Stop();
            _timer.Dispose();
            _spriteBitmap?.Dispose();
            _spriteBitmap = null;
        }
        base.Dispose(disposing);
    }
}
