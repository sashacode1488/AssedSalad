using System.ComponentModel;
using AssetSalad.App.Services;
using NAudio.Wave;

namespace AssetSalad.App.Controls;

/// <summary>
/// Interactive waveform audio player for decoded PCM WAV clips.
/// Supports Play/Pause, Stop, Loop, click/drag seeking, volume control, and metadata display.
/// </summary>
internal sealed class AudioPlayerControl : UserControl
{
    private readonly Label _titleLabel;
    private readonly Label _metaLabel;
    private readonly WaveformSeekBar _waveform;
    private readonly Button _playPauseButton;
    private readonly Button _stopButton;
    private readonly CheckBox _loopCheck;
    private readonly Label _timeLabel;
    private readonly VolumeSlider _volumeSlider;
    private readonly Label _volumeLabel;
    private readonly System.Windows.Forms.Timer _uiTimer;

    private byte[]? _wavBytes;
    private MemoryStream? _waveStream;
    private WaveFileReader? _waveReader;
    private WaveOutEvent? _output;
    private bool _hasAudio;
    private bool _isPlaying;
    private bool _isPaused;
    private bool _ignoreStopEvent;
    private float _volume = 1.0f;
    private TimeSpan _totalDuration = TimeSpan.Zero;

    public AudioPlayerControl()
    {
        AutoSize = false;
        MinimumSize = new Size(320, 220);

        var layout = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 1,
            RowCount = 4,
            Margin = Padding.Empty,
            Padding = Padding.Empty
        };
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize)); // title
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize)); // meta
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 128F)); // waveform
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize)); // transport bar

        _titleLabel = new Label
        {
            AutoSize = true,
            Font = new Font("Segoe UI", 11F, FontStyle.Bold),
            Text = "No audio loaded",
            Margin = new Padding(0, 0, 0, 2)
        };

        _metaLabel = new Label
        {
            AutoSize = true,
            Font = new Font("Segoe UI", 9F),
            Text = string.Empty,
            Margin = new Padding(0, 0, 0, 12),
            Tag = "MutedLabel"
        };

        _waveform = new WaveformSeekBar
        {
            Dock = DockStyle.Fill,
            Margin = new Padding(0, 0, 0, 12),
            Cursor = Cursors.Hand
        };
        _waveform.SeekRequested += (_, ratio) => SeekToRatio(ratio);

        var transport = new TableLayoutPanel
        {
            Dock = DockStyle.Top,
            ColumnCount = 6,
            RowCount = 1,
            AutoSize = true,
            Margin = Padding.Empty,
            Padding = Padding.Empty
        };
        transport.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize)); // play/pause
        transport.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize)); // stop
        transport.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize)); // loop
        transport.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F)); // time
        transport.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize)); // vol slider
        transport.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize)); // vol %

        _playPauseButton = new Button
        {
            Text = "Play",
            Width = 84,
            Height = 30,
            Enabled = false,
            Margin = new Padding(0, 0, 6, 0),
            Tag = "PrimaryAccent"
        };
        _playPauseButton.Click += (_, _) => TogglePlayPause();

        _stopButton = new Button
        {
            Text = "Stop",
            Width = 72,
            Height = 30,
            Enabled = false,
            Margin = new Padding(0, 0, 12, 0)
        };
        _stopButton.Click += (_, _) => StopPlayback();

        _loopCheck = new CheckBox
        {
            Text = "Loop",
            AutoSize = true,
            Anchor = AnchorStyles.Left,
            Margin = new Padding(0, 4, 12, 0),
            Enabled = false
        };

        _timeLabel = new Label
        {
            Text = "00:00 / 00:00",
            AutoSize = true,
            Anchor = AnchorStyles.Left,
            Font = new Font("Consolas", 9.5F),
            Margin = new Padding(0, 5, 12, 0),
            Tag = "MutedLabel"
        };

        _volumeLabel = new Label
        {
            Text = "100%",
            AutoSize = false,
            Width = 40,
            Height = 22,
            Anchor = AnchorStyles.Right,
            TextAlign = ContentAlignment.MiddleRight,
            Font = new Font("Consolas", 8.5F),
            Margin = new Padding(0, 4, 0, 0),
            Tag = "MutedLabel"
        };

        _volumeSlider = new VolumeSlider
        {
            Width = 100,
            Height = 22,
            Anchor = AnchorStyles.Right,
            Value = 1.0f,
            Margin = new Padding(0, 4, 6, 0),
            Cursor = Cursors.Hand
        };
        _volumeSlider.ValueChanged += (_, val) =>
        {
            _volume = val;
            _volumeLabel.Text = $"{(int)Math.Round(val * 100f)}%";
            if (_output != null)
            {
                try { _output.Volume = val; } catch { /* ignore */ }
            }
        };

        transport.Controls.Add(_playPauseButton, 0, 0);
        transport.Controls.Add(_stopButton, 1, 0);
        transport.Controls.Add(_loopCheck, 2, 0);
        transport.Controls.Add(_timeLabel, 3, 0);
        transport.Controls.Add(_volumeSlider, 4, 0);
        transport.Controls.Add(_volumeLabel, 5, 0);

        layout.Controls.Add(_titleLabel, 0, 0);
        layout.Controls.Add(_metaLabel, 0, 1);
        layout.Controls.Add(_waveform, 0, 2);
        layout.Controls.Add(transport, 0, 3);
        Controls.Add(layout);

        _uiTimer = new System.Windows.Forms.Timer { Interval = 33 };
        _uiTimer.Tick += (_, _) => UpdateProgressUi();

        ThemeManager.ThemeChanged += OnThemeChanged;
        ThemeManager.ApplyTheme(this);
    }

    private void OnThemeChanged(object? sender, EventArgs e)
    {
        if (IsDisposed)
            return;
        ThemeManager.ApplyTheme(this);
        _waveform.Invalidate();
        _volumeSlider.Invalidate();
    }

    public void SetLoading(string clipName)
    {
        StopAndDisposePlayback();
        _wavBytes = null;
        _hasAudio = false;
        _totalDuration = TimeSpan.Zero;
        _titleLabel.Text = string.IsNullOrWhiteSpace(clipName) ? "AudioClip" : clipName;
        _metaLabel.Text = "Decoding audio...";
        _waveform.SetPeaks(Array.Empty<float>());
        _waveform.Progress = 0f;
        _playPauseButton.Enabled = false;
        _playPauseButton.Text = "Play";
        _stopButton.Enabled = false;
        _loopCheck.Enabled = false;
        _timeLabel.Text = "00:00 / 00:00";
    }

    public static float[] ComputePeaks(byte[] wavBytes, int buckets = 512)
    {
        if (wavBytes is not { Length: > 44 })
            return Array.Empty<float>();
        try
        {
            using var ms = new MemoryStream(wavBytes, writable: false);
            using var reader = new WaveFileReader(ms);
            return ExtractWaveformPeaks(reader, buckets);
        }
        catch
        {
            return Array.Empty<float>();
        }
    }

    public void SetAudio(byte[]? wavBytes, string clipName, string? errorMessage = null, float[]? precomputedPeaks = null)
    {
        StopAndDisposePlayback();
        _wavBytes = wavBytes;
        _hasAudio = false;
        _totalDuration = TimeSpan.Zero;
        _titleLabel.Text = string.IsNullOrWhiteSpace(clipName) ? "AudioClip" : clipName;

        if (wavBytes is not { Length: > 44 })
        {
            _metaLabel.Text = errorMessage ?? "Unable to decode audio stream.";
            _waveform.SetPeaks(Array.Empty<float>());
            _waveform.Progress = 0f;
            _playPauseButton.Enabled = false;
            _playPauseButton.Text = "Play";
            _stopButton.Enabled = false;
            _loopCheck.Enabled = false;
            _timeLabel.Text = "00:00 / 00:00";
            return;
        }

        try
        {
            using var probeStream = new MemoryStream(wavBytes, writable: false);
            using var probeReader = new WaveFileReader(probeStream);
            var wf = probeReader.WaveFormat;
            _totalDuration = probeReader.TotalTime;

            string chText = wf.Channels switch
            {
                1 => "Mono",
                2 => "Stereo",
                _ => $"{wf.Channels} ch"
            };
            string sizeText = wavBytes.Length < 1024 * 1024
                ? $"{wavBytes.Length / 1024.0:F1} KB"
                : $"{wavBytes.Length / (1024.0 * 1024.0):F2} MB";

            _metaLabel.Text = $"PCM WAV  •  {wf.SampleRate:N0} Hz  •  {chText}  •  {wf.BitsPerSample}-bit  •  {FormatDuration(_totalDuration)}  •  {sizeText}";
            _waveform.SetPeaks(precomputedPeaks ?? ExtractWaveformPeaks(probeReader, 512));
            _waveform.Progress = 0f;

            _hasAudio = true;
            _playPauseButton.Enabled = true;
            _playPauseButton.Text = "Play";
            _stopButton.Enabled = true;
            _loopCheck.Enabled = true;
            _timeLabel.Text = $"00:00 / {FormatDuration(_totalDuration)}";
        }
        catch (Exception ex)
        {
            _metaLabel.Text = $"Could not parse WAV audio: {ex.Message}";
            _waveform.SetPeaks(Array.Empty<float>());
            _waveform.Progress = 0f;
            _playPauseButton.Enabled = false;
            _stopButton.Enabled = false;
            _loopCheck.Enabled = false;
            _timeLabel.Text = "00:00 / 00:00";
        }
    }

    public void StopPlayback()
    {
        if (!_hasAudio)
        {
            StopAndDisposePlayback();
            return;
        }

        _ignoreStopEvent = true;
        try
        {
            _output?.Stop();
            if (_waveReader != null)
                _waveReader.CurrentTime = TimeSpan.Zero;
        }
        catch
        {
            // Ignore stop errors
        }
        finally
        {
            _ignoreStopEvent = false;
        }

        _isPlaying = false;
        _isPaused = false;
        _uiTimer.Stop();
        _playPauseButton.Text = "Play";
        _waveform.Progress = 0f;
        _timeLabel.Text = $"00:00 / {FormatDuration(_totalDuration)}";
    }

    private void TogglePlayPause()
    {
        if (!_hasAudio || _wavBytes == null)
            return;

        if (_isPlaying && !_isPaused)
        {
            try { _output?.Pause(); } catch { /* ignore */ }
            _isPaused = true;
            _uiTimer.Stop();
            _playPauseButton.Text = "Resume";
            return;
        }

        if (_isPlaying && _isPaused)
        {
            try { _output?.Play(); } catch { /* ignore */ }
            _isPaused = false;
            _uiTimer.Start();
            _playPauseButton.Text = "Pause";
            return;
        }

        StartPlaybackAt(TimeSpan.Zero);
    }

    private void StartPlaybackAt(TimeSpan position)
    {
        if (_wavBytes == null)
            return;

        try
        {
            StopAndDisposePlayback();
            _waveStream = new MemoryStream(_wavBytes, writable: false);
            _waveReader = new WaveFileReader(_waveStream);
            if (position > TimeSpan.Zero && position < _waveReader.TotalTime)
                _waveReader.CurrentTime = position;

            _output = new WaveOutEvent { Volume = _volume };
            _output.PlaybackStopped += OnPlaybackStopped;
            _output.Init(_waveReader);
            _output.Play();

            _isPlaying = true;
            _isPaused = false;
            _playPauseButton.Text = "Pause";
            _uiTimer.Start();
            UpdateProgressUi();
        }
        catch (Exception ex)
        {
            StopAndDisposePlayback();
            Localization.ShowMessageBox(this, $"Could not play audio:\n{ex.Message}", "Playback Error", MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }
    }

    private void SeekToRatio(float ratio)
    {
        if (!_hasAudio || _totalDuration <= TimeSpan.Zero)
            return;

        ratio = Math.Clamp(ratio, 0f, 1f);
        var target = TimeSpan.FromSeconds(_totalDuration.TotalSeconds * ratio);

        if (_waveReader != null && _output != null && (_isPlaying || _isPaused))
        {
            try
            {
                _waveReader.CurrentTime = target;
                UpdateProgressUi();
                return;
            }
            catch
            {
                // Fall back to restart at target
            }
        }

        StartPlaybackAt(target);
    }

    private void OnPlaybackStopped(object? sender, StoppedEventArgs e)
    {
        if (_ignoreStopEvent || IsDisposed || !IsHandleCreated)
            return;

        try
        {
            BeginInvoke(() =>
            {
                if (IsDisposed || _ignoreStopEvent)
                    return;

                if (_loopCheck.Checked && _hasAudio && e.Exception == null)
                {
                    StartPlaybackAt(TimeSpan.Zero);
                    return;
                }

                _isPlaying = false;
                _isPaused = false;
                _uiTimer.Stop();
                _playPauseButton.Text = "Play";
                _waveform.Progress = 0f;
                _timeLabel.Text = $"00:00 / {FormatDuration(_totalDuration)}";
            });
        }
        catch
        {
            // Control disposed mid-callback
        }
    }

    private void UpdateProgressUi()
    {
        if (_waveReader == null || _totalDuration <= TimeSpan.Zero)
            return;

        var cur = _waveReader.CurrentTime;
        if (cur > _totalDuration)
            cur = _totalDuration;

        _waveform.Progress = (float)(cur.TotalSeconds / _totalDuration.TotalSeconds);
        _timeLabel.Text = $"{FormatDuration(cur)} / {FormatDuration(_totalDuration)}";
    }

    private void StopAndDisposePlayback()
    {
        _uiTimer.Stop();
        _ignoreStopEvent = true;
        try
        {
            if (_output != null)
            {
                _output.PlaybackStopped -= OnPlaybackStopped;
                try { _output.Stop(); } catch { /* ignore */ }
                _output.Dispose();
                _output = null;
            }
            _waveReader?.Dispose();
            _waveReader = null;
            _waveStream?.Dispose();
            _waveStream = null;
        }
        finally
        {
            _ignoreStopEvent = false;
        }
        _isPlaying = false;
        _isPaused = false;
    }

    private static float[] ExtractWaveformPeaks(WaveFileReader reader, int buckets)
    {
        if (buckets <= 0 || reader.SampleCount <= 0)
            return Array.Empty<float>();

        var peaks = new float[buckets];
        try
        {
            var provider = reader.ToSampleProvider();
            int channels = Math.Max(1, reader.WaveFormat.Channels);
            long totalFrames = reader.SampleCount;
            long framesPerBucket = Math.Max(1, totalFrames / buckets);

            const int chunkFrames = 4096;
            var buffer = new float[chunkFrames * channels];
            long frameIndex = 0;

            while (frameIndex < totalFrames)
            {
                int read = provider.Read(buffer, 0, buffer.Length);
                if (read <= 0)
                    break;

                int framesRead = read / channels;
                for (int f = 0; f < framesRead; f++)
                {
                    int b = (int)Math.Min(buckets - 1, (frameIndex + f) / framesPerBucket);
                    float maxSample = 0f;
                    int offset = f * channels;
                    for (int ch = 0; ch < channels; ch++)
                    {
                        float s = MathF.Abs(buffer[offset + ch]);
                        if (s > maxSample)
                            maxSample = s;
                    }
                    if (maxSample > peaks[b])
                        peaks[b] = maxSample;
                }
                frameIndex += framesRead;
            }

            float globalMax = peaks.Max();
            if (globalMax > 0.0001f)
            {
                for (int i = 0; i < peaks.Length; i++)
                    peaks[i] = Math.Clamp(peaks[i] / globalMax, 0f, 1f);
            }
        }
        catch
        {
            return Array.Empty<float>();
        }
        return peaks;
    }

    private static string FormatDuration(TimeSpan ts)
    {
        if (ts.TotalHours >= 1)
            return $"{(int)ts.TotalHours}:{ts.Minutes:D2}:{ts.Seconds:D2}";
        return $"{ts.Minutes:D2}:{ts.Seconds:D2}";
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            ThemeManager.ThemeChanged -= OnThemeChanged;
            StopAndDisposePlayback();
            _uiTimer.Dispose();
        }
        base.Dispose(disposing);
    }

    private sealed class WaveformSeekBar : Control
    {
        private float[] _peaks = Array.Empty<float>();
        private float _progress;
        private bool _dragging;

        public event EventHandler<float>? SeekRequested;

        [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
        public float Progress
        {
            get => _progress;
            set
            {
                float clamped = Math.Clamp(value, 0f, 1f);
                if (Math.Abs(_progress - clamped) > 0.0005f)
                {
                    _progress = clamped;
                    Invalidate();
                }
            }
        }

        public WaveformSeekBar()
        {
            DoubleBuffered = true;
            SetStyle(ControlStyles.ResizeRedraw | ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint, true);
        }

        public void SetPeaks(float[] peaks)
        {
            _peaks = peaks;
            Invalidate();
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            if (e.Button == MouseButtons.Left && _peaks.Length > 0 && Width > 0)
            {
                _dragging = true;
                RaiseSeek(e.X);
            }
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            if (_dragging && Width > 0)
                RaiseSeek(e.X);
        }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            base.OnMouseUp(e);
            _dragging = false;
        }

        private void RaiseSeek(int x)
        {
            float ratio = Math.Clamp((float)x / Math.Max(1, Width - 1), 0f, 1f);
            _progress = ratio;
            Invalidate();
            SeekRequested?.Invoke(this, ratio);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var p = ThemeManager.Palette;
            var g = e.Graphics;
            var rect = ClientRectangle;

            using (var bg = new SolidBrush(p.InputSurface))
                g.FillRectangle(bg, rect);

            int midY = rect.Height / 2;
            using (var midPen = new Pen(p.Border))
                g.DrawLine(midPen, 0, midY, rect.Width, midY);

            if (_peaks.Length > 0 && rect.Width > 8)
            {
                int innerLeft = 6;
                int innerWidth = rect.Width - 12;
                int maxHalfH = Math.Max(4, midY - 10);
                int barCount = Math.Min(_peaks.Length, Math.Max(16, innerWidth / 3));
                float step = (float)innerWidth / barCount;
                int playheadX = innerLeft + (int)(innerWidth * _progress);

                using var playedBrush = new SolidBrush(p.Accent);
                using var unplayedBrush = new SolidBrush(p.ControlBorder);

                for (int i = 0; i < barCount; i++)
                {
                    int peakIdx = (int)((long)i * _peaks.Length / barCount);
                    float peak = _peaks[Math.Clamp(peakIdx, 0, _peaks.Length - 1)];
                    int halfH = Math.Max(2, (int)(peak * maxHalfH));
                    int x = innerLeft + (int)(i * step);
                    int w = Math.Max(1, (int)Math.Floor(step) - 1);
                    var brush = x <= playheadX ? playedBrush : unplayedBrush;
                    g.FillRectangle(brush, x, midY - halfH, w, halfH * 2);
                }

                using var headPen = new Pen(p.Text, 2f);
                g.DrawLine(headPen, playheadX, 4, playheadX, rect.Height - 5);
            }
            else
            {
                TextRenderer.DrawText(
                    g,
                    "No waveform data",
                    Font,
                    rect,
                    p.MutedText,
                    TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
            }

            using (var border = new Pen(p.Border))
                g.DrawRectangle(border, 0, 0, rect.Width - 1, rect.Height - 1);
        }
    }

    private sealed class VolumeSlider : Control
    {
        private float _value = 1.0f;
        private bool _dragging;

        public event EventHandler<float>? ValueChanged;

        [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
        public float Value
        {
            get => _value;
            set
            {
                _value = Math.Clamp(value, 0f, 1f);
                Invalidate();
            }
        }

        public VolumeSlider()
        {
            DoubleBuffered = true;
            SetStyle(ControlStyles.ResizeRedraw | ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint, true);
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            if (e.Button == MouseButtons.Left)
            {
                _dragging = true;
                UpdateValue(e.X);
            }
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            if (_dragging)
                UpdateValue(e.X);
        }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            base.OnMouseUp(e);
            _dragging = false;
        }

        private void UpdateValue(int x)
        {
            float v = Math.Clamp((float)(x - 6) / Math.Max(1, Width - 12), 0f, 1f);
            if (Math.Abs(v - _value) > 0.005f)
            {
                _value = v;
                Invalidate();
                ValueChanged?.Invoke(this, _value);
            }
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var p = ThemeManager.Palette;
            var g = e.Graphics;
            g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;

            int trackLeft = 6;
            int trackWidth = Math.Max(1, Width - 12);
            int trackY = Height / 2 - 2;

            using (var trackBg = new SolidBrush(p.Border))
                g.FillRectangle(trackBg, trackLeft, trackY, trackWidth, 4);

            int fillW = (int)(trackWidth * _value);
            if (fillW > 0)
            {
                using var fillBrush = new SolidBrush(p.Accent);
                g.FillRectangle(fillBrush, trackLeft, trackY, fillW, 4);
            }

            int thumbX = trackLeft + fillW;
            using var thumbBrush = new SolidBrush(p.Text);
            g.FillEllipse(thumbBrush, thumbX - 5, Height / 2 - 5, 10, 10);
        }
    }
}
