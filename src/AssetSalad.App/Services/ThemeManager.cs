using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace AssetSalad.App.Services;

public enum AppThemeMode
{
    Dark,
    Light
}

public sealed record ThemePalette(
    Color Background,
    Color Surface,
    Color AltSurface,
    Color InputSurface,
    Color ButtonSurface,
    Color ButtonHover,
    Color ButtonPressed,
    Color DisabledSurface,
    Color Border,
    Color ControlBorder,
    Color Text,
    Color MutedText,
    Color DisabledText,
    Color Accent,
    Color AccentHover,
    Color AccentText,
    Color SelectionBack,
    Color SelectionText,
    Color ModifiedBack,
    Color ModifiedText,
    Color RemovedBack,
    Color RemovedText,
    Color NoticeBack,
    Color NoticeText,
    Color ViewportBack);

public static class ThemeManager
{
    private static readonly string ConfigPath = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
        "AssetSalad",
        "theme.txt");

    public static readonly ThemePalette DarkPalette = new(
        Background: ColorTranslator.FromHtml("#0f1419"),
        Surface: ColorTranslator.FromHtml("#171f27"),
        AltSurface: ColorTranslator.FromHtml("#131a21"),
        InputSurface: ColorTranslator.FromHtml("#111820"),
        ButtonSurface: ColorTranslator.FromHtml("#1e2934"),
        ButtonHover: ColorTranslator.FromHtml("#263544"),
        ButtonPressed: ColorTranslator.FromHtml("#2e4052"),
        DisabledSurface: ColorTranslator.FromHtml("#151c23"),
        Border: ColorTranslator.FromHtml("#263340"),
        ControlBorder: ColorTranslator.FromHtml("#587088"),
        Text: ColorTranslator.FromHtml("#e6edf3"),
        MutedText: ColorTranslator.FromHtml("#9fb0c0"),
        DisabledText: ColorTranslator.FromHtml("#788fa6"),
        Accent: ColorTranslator.FromHtml("#6cd97e"),
        AccentHover: ColorTranslator.FromHtml("#7ee38f"),
        AccentText: ColorTranslator.FromHtml("#0b120d"),
        SelectionBack: ColorTranslator.FromHtml("#223b2c"),
        SelectionText: ColorTranslator.FromHtml("#e6edf3"),
        ModifiedBack: ColorTranslator.FromHtml("#14291b"),
        ModifiedText: ColorTranslator.FromHtml("#7ce38b"),
        RemovedBack: ColorTranslator.FromHtml("#2a1619"),
        RemovedText: ColorTranslator.FromHtml("#f48771"),
        NoticeBack: ColorTranslator.FromHtml("#2c2410"),
        NoticeText: ColorTranslator.FromHtml("#f2cc60"),
        ViewportBack: ColorTranslator.FromHtml("#0b0f14"));

    public static readonly ThemePalette LightPalette = new(
        Background: ColorTranslator.FromHtml("#f6f8f6"),
        Surface: ColorTranslator.FromHtml("#ffffff"),
        AltSurface: ColorTranslator.FromHtml("#edf2ee"),
        InputSurface: ColorTranslator.FromHtml("#ffffff"),
        ButtonSurface: ColorTranslator.FromHtml("#edf2ee"),
        ButtonHover: ColorTranslator.FromHtml("#dfe8e1"),
        ButtonPressed: ColorTranslator.FromHtml("#cfdcd2"),
        DisabledSurface: ColorTranslator.FromHtml("#f0f3f0"),
        Border: ColorTranslator.FromHtml("#c5d1c7"),
        ControlBorder: ColorTranslator.FromHtml("#6a7d6e"),
        Text: ColorTranslator.FromHtml("#141c16"),
        MutedText: ColorTranslator.FromHtml("#425246"),
        DisabledText: ColorTranslator.FromHtml("#596a5d"),
        Accent: ColorTranslator.FromHtml("#1d7a36"),
        AccentHover: ColorTranslator.FromHtml("#18682d"),
        AccentText: ColorTranslator.FromHtml("#ffffff"),
        SelectionBack: ColorTranslator.FromHtml("#d8efe0"),
        SelectionText: ColorTranslator.FromHtml("#141c16"),
        ModifiedBack: ColorTranslator.FromHtml("#e4f6e8"),
        ModifiedText: ColorTranslator.FromHtml("#0f5a23"),
        RemovedBack: ColorTranslator.FromHtml("#f5e5e5"),
        RemovedText: ColorTranslator.FromHtml("#7a2626"),
        NoticeBack: ColorTranslator.FromHtml("#fff8dc"),
        NoticeText: ColorTranslator.FromHtml("#644b00"),
        ViewportBack: ColorTranslator.FromHtml("#1e252c"));

    private static AppThemeMode _current = LoadSavedTheme();
    private static readonly ConditionalWeakTable<Button, object> _hookedButtons = new();
    private static readonly ConditionalWeakTable<Form, object> _hookedForms = new();
    private static readonly ConditionalWeakTable<Control, object> _hookedThemedControls = new();
    private static readonly object _marker = new();

    public static AppThemeMode Current => _current;
    public static bool IsDark => _current == AppThemeMode.Dark;
    public static ThemePalette Palette => _current == AppThemeMode.Dark ? DarkPalette : LightPalette;

    public static event EventHandler? ThemeChanged;

    public static void InitializeStartupColorMode()
    {
        _current = LoadSavedTheme();
        Application.SetColorMode(_current == AppThemeMode.Dark ? SystemColorMode.Dark : SystemColorMode.Classic);
    }

    public static void SetTheme(AppThemeMode mode)
    {
        if (_current == mode)
            return;

        _current = mode;
        SaveTheme(mode);
        ThemeChanged?.Invoke(null, EventArgs.Empty);
    }

    public static void ToggleTheme()
    {
        SetTheme(_current == AppThemeMode.Dark ? AppThemeMode.Light : AppThemeMode.Dark);
    }

    public static void ApplyTheme(Control root)
    {
        var palette = Palette;

        if (root is Form form)
        {
            ApplyTitleBarTheme(form);
            if (!_hookedForms.TryGetValue(form, out _))
            {
                _hookedForms.Add(form, _marker);
                form.HandleCreated += (_, _) => ApplyTitleBarTheme(form);
            }
        }

        ApplyToControlRecursive(root, palette);
        Localization.ApplyToControlTree(root);
    }

    public static void StyleToggleButton(CheckBox cb)
    {
        var p = Palette;
        cb.FlatStyle = FlatStyle.Flat;
        cb.FlatAppearance.BorderSize = 1;
        cb.FlatAppearance.CheckedBackColor = p.SelectionBack;
        cb.FlatAppearance.MouseOverBackColor = p.ButtonHover;
        cb.FlatAppearance.MouseDownBackColor = p.ButtonPressed;
        if (cb.Checked)
        {
            cb.BackColor = p.SelectionBack;
            cb.ForeColor = p.Text;
            cb.FlatAppearance.BorderColor = p.Accent;
        }
        else
        {
            cb.BackColor = p.ButtonSurface;
            cb.ForeColor = p.Text;
            cb.FlatAppearance.BorderColor = p.ControlBorder;
        }
    }

    private static void ApplyToControlRecursive(Control c, ThemePalette p)
    {
        string? tag = c.Tag as string;

        if (string.Equals(tag, "ColorSwatch", StringComparison.Ordinal))
            return;

        if (c is ToolStrip ts)
        {
            ApplyToolStripTheme(ts, p);
        }
        else if (string.Equals(tag, "Viewport", StringComparison.Ordinal))
        {
            c.BackColor = p.ViewportBack;
            c.ForeColor = p.Text;
        }
        else if (string.Equals(tag, "HeaderBar", StringComparison.Ordinal))
        {
            c.BackColor = p.AltSurface;
            c.ForeColor = p.Text;
        }
        else if (string.Equals(tag, "NoticeBanner", StringComparison.Ordinal))
        {
            c.BackColor = p.NoticeBack;
            c.ForeColor = p.NoticeText;
        }
        else if (string.Equals(tag, "MutedLabel", StringComparison.Ordinal))
        {
            c.ForeColor = p.MutedText;
        }
        else if (c is Button btn)
        {
            StyleButton(btn, p, string.Equals(tag, "PrimaryAccent", StringComparison.Ordinal));
        }
        else if (c is CheckBox cb && string.Equals(tag, "ToggleButton", StringComparison.Ordinal))
        {
            StyleToggleButton(cb);
        }
        else if (c is CheckBox or RadioButton)
        {
            c.ForeColor = p.Text;
            c.BackColor = Color.Transparent;
        }
        else if (c is Label)
        {
            c.ForeColor = p.Text;
            if (c.BackColor != Color.Transparent)
                c.BackColor = Color.Transparent;
        }
        else if (c is TextBox tb)
        {
            tb.BackColor = tb.ReadOnly ? p.Surface : p.InputSurface;
            tb.ForeColor = p.Text;
            tb.BorderStyle = BorderStyle.FixedSingle;
            ApplyNativeWindowTheme(tb, IsDark ? "DarkMode_Explorer" : "Explorer");
        }
        else if (c is ComboBox cmb)
        {
            cmb.FlatStyle = FlatStyle.Flat;
            cmb.BackColor = p.InputSurface;
            cmb.ForeColor = p.Text;
            ApplyNativeWindowTheme(cmb, IsDark ? "DarkMode_CFD" : "Explorer");
            cmb.Invalidate(invalidateChildren: true);
        }
        else if (c is ListBox lb)
        {
            lb.BackColor = p.Surface;
            lb.ForeColor = p.Text;
            lb.BorderStyle = BorderStyle.FixedSingle;
            ApplyNativeWindowTheme(lb, IsDark ? "DarkMode_Explorer" : "Explorer");
        }
        else if (c is TreeView tv)
        {
            tv.BackColor = p.Surface;
            tv.ForeColor = p.Text;
            tv.LineColor = p.Border;
            tv.BorderStyle = BorderStyle.FixedSingle;
            ApplyNativeWindowTheme(tv, IsDark ? "DarkMode_Explorer" : "Explorer");
        }
        else if (c is ListView lv)
        {
            lv.BackColor = p.Surface;
            lv.ForeColor = p.Text;
            lv.BorderStyle = BorderStyle.FixedSingle;
            ApplyNativeWindowTheme(lv, IsDark ? "DarkMode_Explorer" : "Explorer");
            lv.Invalidate();
        }
        else if (c is DataGridView dgv)
        {
            dgv.EnableHeadersVisualStyles = false;
            dgv.BackgroundColor = p.Surface;
            dgv.GridColor = p.Border;
            dgv.BorderStyle = BorderStyle.FixedSingle;
            dgv.CellBorderStyle = DataGridViewCellBorderStyle.SingleHorizontal;
            dgv.DefaultCellStyle.BackColor = p.Surface;
            dgv.DefaultCellStyle.ForeColor = p.Text;
            dgv.DefaultCellStyle.SelectionBackColor = p.SelectionBack;
            dgv.DefaultCellStyle.SelectionForeColor = p.SelectionText;
            dgv.AlternatingRowsDefaultCellStyle.BackColor = p.Surface;
            dgv.AlternatingRowsDefaultCellStyle.ForeColor = p.Text;
            dgv.AlternatingRowsDefaultCellStyle.SelectionBackColor = p.SelectionBack;
            dgv.AlternatingRowsDefaultCellStyle.SelectionForeColor = p.SelectionText;
            dgv.ColumnHeadersDefaultCellStyle.BackColor = p.AltSurface;
            dgv.ColumnHeadersDefaultCellStyle.ForeColor = p.MutedText;
            dgv.ColumnHeadersDefaultCellStyle.SelectionBackColor = p.AltSurface;
            dgv.ColumnHeadersDefaultCellStyle.SelectionForeColor = p.MutedText;
            dgv.ColumnHeadersBorderStyle = DataGridViewHeaderBorderStyle.Single;
            dgv.RowHeadersDefaultCellStyle.BackColor = p.AltSurface;
            dgv.RowHeadersDefaultCellStyle.ForeColor = p.MutedText;
            foreach (Control child in dgv.Controls)
            {
                if (child is ScrollBar sb)
                {
                    ApplyNativeWindowTheme(sb, IsDark ? "DarkMode_Explorer" : "Explorer");
                    sb.Invalidate();
                }
            }
            dgv.Invalidate(invalidateChildren: true);
        }
        else if (c is SplitContainer sc)
        {
            sc.BackColor = p.Border;
            sc.Panel1.BackColor = p.Background;
            sc.Panel2.BackColor = p.Background;
        }
        else if (c is TabControl tc)
        {
            tc.BackColor = p.Background;
            tc.ForeColor = p.Text;
            tc.Invalidate();
        }
        else if (c is TabPage tp)
        {
            tp.BackColor = p.Background;
            tp.ForeColor = p.Text;
            tp.UseVisualStyleBackColor = false;
        }
        else if (c is Form or UserControl)
        {
            c.BackColor = p.Background;
            c.ForeColor = p.Text;
        }
        else if (c is TableLayoutPanel or FlowLayoutPanel)
        {
            c.BackColor = Color.Transparent;
            c.ForeColor = p.Text;
        }
        else if (c is Panel panel)
        {
            panel.BackColor = p.Background;
            panel.ForeColor = p.Text;
            ApplyNativeWindowTheme(panel, IsDark ? "DarkMode_Explorer" : "Explorer");
        }
        else if (c is ScrollBar sb)
        {
            ApplyNativeWindowTheme(sb, IsDark ? "DarkMode_Explorer" : "Explorer");
            sb.Invalidate();
        }
        else if (c is Controls.MeshPreviewControl or Controls.ParticlePreviewControl)
        {
            c.BackColor = p.ViewportBack;
            c.ForeColor = p.Text;
            c.Invalidate();
        }
        else if (c is PictureBox)
        {
            // Leave transparent unless explicitly tagged Viewport above
        }
        else
        {
            c.BackColor = p.Background;
            c.ForeColor = p.Text;
        }

        if (c.ContextMenuStrip != null)
            ApplyToolStripTheme(c.ContextMenuStrip, p);

        foreach (Control child in c.Controls)
            ApplyToControlRecursive(child, p);
    }

    private static void StyleButton(Button btn, ThemePalette p, bool isPrimary)
    {
        btn.UseVisualStyleBackColor = false;
        btn.FlatStyle = FlatStyle.Flat;
        if (isPrimary)
        {
            btn.BackColor = p.Accent;
            btn.ForeColor = p.AccentText;
            btn.FlatAppearance.BorderSize = 0;
            btn.FlatAppearance.BorderColor = p.Accent;
            btn.FlatAppearance.MouseOverBackColor = p.AccentHover;
            btn.FlatAppearance.MouseDownBackColor = p.Accent;
        }
        else
        {
            btn.BackColor = p.ButtonSurface;
            btn.ForeColor = p.Text;
            btn.FlatAppearance.BorderSize = 1;
            btn.FlatAppearance.BorderColor = p.ControlBorder;
            btn.FlatAppearance.MouseOverBackColor = p.ButtonHover;
            btn.FlatAppearance.MouseDownBackColor = p.ButtonPressed;
        }

        if (!_hookedButtons.TryGetValue(btn, out _))
        {
            _hookedButtons.Add(btn, _marker);
            btn.Paint += OnButtonPaintDisabled;
            btn.EnabledChanged += (_, _) => btn.Invalidate();
        }
        btn.Invalidate();
    }

    private static void OnButtonPaintDisabled(object? sender, PaintEventArgs e)
    {
        if (sender is not Button btn || btn.Enabled)
            return;

        var p = Palette;
        var rect = btn.ClientRectangle;
        using var bg = new SolidBrush(p.DisabledSurface);
        e.Graphics.FillRectangle(bg, rect);

        if (btn.FlatAppearance.BorderSize > 0)
        {
            using var pen = new Pen(p.Border);
            e.Graphics.DrawRectangle(pen, 0, 0, rect.Width - 1, rect.Height - 1);
        }

        var flags = TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis;
        TextRenderer.DrawText(e.Graphics, btn.Text, btn.Font, rect, p.DisabledText, flags);
    }

    public static void ApplyToolStripTheme(ToolStrip ts, ThemePalette p)
    {
        bool isDropDown = ts is ToolStripDropDown;
        ts.Renderer = new ThemedToolStripRenderer(p);
        ts.BackColor = isDropDown ? p.Surface : p.AltSurface;
        ts.ForeColor = p.Text;

        foreach (ToolStripItem item in ts.Items)
        {
            if (!string.Equals(item.Tag as string, "CustomColor", StringComparison.Ordinal))
                item.ForeColor = item.Enabled ? p.Text : p.DisabledText;
            if (item is ToolStripDropDownItem ddItem && ddItem.HasDropDownItems)
                ApplyToolStripTheme(ddItem.DropDown, p);
        }
    }

    private static void ApplyNativeWindowTheme(Control c, string themeName)
    {
        void Set()
        {
            try
            {
                if (c.IsHandleCreated && !c.IsDisposed)
                    SetWindowTheme(c.Handle, themeName, null);
            }
            catch
            {
                // Ignore on unsupported Windows versions
            }
        }

        if (c.IsHandleCreated)
        {
            Set();
        }
        else if (!_hookedThemedControls.TryGetValue(c, out _))
        {
            _hookedThemedControls.Add(c, _marker);
            c.HandleCreated += (_, _) =>
            {
                string currentTheme = c is ComboBox
                    ? (IsDark ? "DarkMode_CFD" : "Explorer")
                    : (IsDark ? "DarkMode_Explorer" : "Explorer");
                try
                {
                    if (!c.IsDisposed)
                        SetWindowTheme(c.Handle, currentTheme, null);
                }
                catch
                {
                    // Ignore
                }
            };
        }
    }

    private static void ApplyTitleBarTheme(Form form)
    {
        if (!form.IsHandleCreated || form.IsDisposed)
            return;

        try
        {
            var p = Palette;
            int useDark = IsDark ? 1 : 0;
            const int DWMWA_USE_IMMERSIVE_DARK_MODE = 20;
            const int DWMWA_USE_IMMERSIVE_DARK_MODE_OLD = 19;
            if (DwmSetWindowAttribute(form.Handle, DWMWA_USE_IMMERSIVE_DARK_MODE, ref useDark, sizeof(int)) != 0)
                DwmSetWindowAttribute(form.Handle, DWMWA_USE_IMMERSIVE_DARK_MODE_OLD, ref useDark, sizeof(int));

            const int DWMWA_CAPTION_COLOR = 35;
            const int DWMWA_TEXT_COLOR = 36;
            int captionColor = ToColorRef(p.AltSurface);
            int textColor = ToColorRef(p.Text);
            DwmSetWindowAttribute(form.Handle, DWMWA_CAPTION_COLOR, ref captionColor, sizeof(int));
            DwmSetWindowAttribute(form.Handle, DWMWA_TEXT_COLOR, ref textColor, sizeof(int));

            const uint SWP_NOSIZE = 0x0001;
            const uint SWP_NOMOVE = 0x0002;
            const uint SWP_NOZORDER = 0x0004;
            const uint SWP_NOACTIVATE = 0x0010;
            const uint SWP_FRAMECHANGED = 0x0020;
            SetWindowPos(form.Handle, IntPtr.Zero, 0, 0, 0, 0,
                SWP_NOSIZE | SWP_NOMOVE | SWP_NOZORDER | SWP_NOACTIVATE | SWP_FRAMECHANGED);
        }
        catch
        {
            // Ignore on older Windows builds
        }
    }

    private static int ToColorRef(Color c) => c.R | (c.G << 8) | (c.B << 16);

    private static AppThemeMode LoadSavedTheme()
    {
        try
        {
            if (File.Exists(ConfigPath))
            {
                string raw = File.ReadAllText(ConfigPath).Trim().ToLowerInvariant();
                if (raw == "light")
                    return AppThemeMode.Light;
                if (raw == "dark")
                    return AppThemeMode.Dark;
            }
        }
        catch
        {
            // Fall back to Dark theme default
        }
        return AppThemeMode.Dark;
    }

    private static void SaveTheme(AppThemeMode mode)
    {
        try
        {
            string? dir = Path.GetDirectoryName(ConfigPath);
            if (!string.IsNullOrEmpty(dir))
                Directory.CreateDirectory(dir);
            File.WriteAllText(ConfigPath, mode == AppThemeMode.Light ? "light" : "dark");
        }
        catch
        {
            // Ignore write errors
        }
    }

    [DllImport("dwmapi.dll", PreserveSig = true)]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attribute, ref int value, int valueSize);

    [DllImport("uxtheme.dll", CharSet = CharSet.Unicode)]
    private static extern int SetWindowTheme(IntPtr hWnd, string? pszSubAppName, string? pszSubIdList);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool SetWindowPos(IntPtr hWnd, IntPtr hWndInsertAfter, int X, int Y, int cx, int cy, uint uFlags);
}

internal sealed class ThemedToolStripRenderer : ToolStripProfessionalRenderer
{
    private readonly ThemePalette _p;

    public ThemedToolStripRenderer(ThemePalette palette)
        : base(new ThemedColorTable(palette))
    {
        _p = palette;
        RoundedEdges = false;
    }

    protected override void OnRenderToolStripBackground(ToolStripRenderEventArgs e)
    {
        Color bg = e.ToolStrip is ToolStripDropDown ? _p.Surface : _p.AltSurface;
        using var brush = new SolidBrush(bg);
        e.Graphics.FillRectangle(brush, e.AffectedBounds);
    }

    protected override void OnRenderToolStripBorder(ToolStripRenderEventArgs e)
    {
        if (e.ToolStrip is ToolStripDropDown)
        {
            using var pen = new Pen(_p.Border);
            e.Graphics.DrawRectangle(pen, 0, 0, e.ToolStrip.Width - 1, e.ToolStrip.Height - 1);
            return;
        }

        if (e.ToolStrip is StatusStrip)
        {
            using var pen = new Pen(_p.Border);
            e.Graphics.DrawLine(pen, 0, 0, e.ToolStrip.Width, 0);
            return;
        }

        using (var pen = new Pen(_p.Border))
        {
            int y = e.ToolStrip.Height - 1;
            e.Graphics.DrawLine(pen, 0, y, e.ToolStrip.Width, y);
        }
    }

    protected override void OnRenderItemText(ToolStripItemTextRenderEventArgs e)
    {
        if (e.Item.Enabled && string.Equals(e.Item.Tag as string, "CustomColor", StringComparison.Ordinal))
            e.TextColor = e.Item.ForeColor;
        else if (e.Item.Enabled && string.Equals(e.Item.Tag as string, "SavePending", StringComparison.Ordinal))
            e.TextColor = _p.AccentText;
        else
            e.TextColor = e.Item.Enabled ? _p.Text : _p.DisabledText;
        base.OnRenderItemText(e);
    }

    protected override void OnRenderArrow(ToolStripArrowRenderEventArgs e)
    {
        e.ArrowColor = e.Item is { Enabled: false } ? _p.DisabledText : _p.MutedText;
        base.OnRenderArrow(e);
    }

    protected override void OnRenderItemCheck(ToolStripItemImageRenderEventArgs e)
    {
        var rect = e.ImageRectangle;
        rect.Inflate(-2, -2);
        using var bg = new SolidBrush(_p.SelectionBack);
        using var border = new Pen(_p.Accent);
        e.Graphics.FillRectangle(bg, rect);
        e.Graphics.DrawRectangle(border, rect);

        using var checkPen = new Pen(_p.Accent, 2f);
        int x = rect.Left;
        int y = rect.Top;
        int w = rect.Width;
        int h = rect.Height;
        e.Graphics.DrawLines(checkPen, new[]
        {
            new Point(x + (int)(w * 0.2f), y + (int)(h * 0.52f)),
            new Point(x + (int)(w * 0.44f), y + (int)(h * 0.76f)),
            new Point(x + (int)(w * 0.82f), y + (int)(h * 0.26f))
        });
    }

    protected override void OnRenderSeparator(ToolStripSeparatorRenderEventArgs e)
    {
        using var pen = new Pen(_p.Border);
        if (e.Vertical)
        {
            int x = e.Item.Width / 2;
            e.Graphics.DrawLine(pen, x, 4, x, e.Item.Height - 5);
        }
        else
        {
            int y = e.Item.Height / 2;
            e.Graphics.DrawLine(pen, 28, y, e.Item.Width - 6, y);
        }
    }

    protected override void OnRenderMenuItemBackground(ToolStripItemRenderEventArgs e)
    {
        var rect = new Rectangle(Point.Empty, e.Item.Size);
        if (!e.Item.Enabled)
            return;

        if (e.Item.Selected || (e.Item is ToolStripMenuItem mi && mi.Pressed))
        {
            using var brush = new SolidBrush(_p.ButtonHover);
            e.Graphics.FillRectangle(brush, rect);
        }
    }

    protected override void OnRenderButtonBackground(ToolStripItemRenderEventArgs e)
    {
        var rect = new Rectangle(1, 1, e.Item.Width - 3, e.Item.Height - 3);
        if (e.Item.Enabled && string.Equals(e.Item.Tag as string, "SavePending", StringComparison.Ordinal))
        {
            Color fill = e.Item.Pressed || e.Item.Selected ? _p.AccentHover : _p.Accent;
            using var brush = new SolidBrush(fill);
            using var pen = new Pen(_p.Accent);
            e.Graphics.FillRectangle(brush, rect);
            e.Graphics.DrawRectangle(pen, rect);
        }
        else if (e.Item.Pressed)
        {
            using var brush = new SolidBrush(_p.ButtonPressed);
            using var pen = new Pen(_p.ControlBorder);
            e.Graphics.FillRectangle(brush, rect);
            e.Graphics.DrawRectangle(pen, rect);
        }
        else if (e.Item is ToolStripButton { Checked: true })
        {
            using var brush = new SolidBrush(e.Item.Selected ? _p.ButtonHover : _p.SelectionBack);
            using var pen = new Pen(_p.Accent);
            e.Graphics.FillRectangle(brush, rect);
            e.Graphics.DrawRectangle(pen, rect);
        }
        else if (e.Item.Selected && e.Item.Enabled)
        {
            using var brush = new SolidBrush(_p.ButtonHover);
            using var pen = new Pen(_p.Border);
            e.Graphics.FillRectangle(brush, rect);
            e.Graphics.DrawRectangle(pen, rect);
        }
    }
}

internal sealed class ThemedColorTable : ProfessionalColorTable
{
    private readonly ThemePalette _p;

    public ThemedColorTable(ThemePalette palette)
    {
        _p = palette;
        UseSystemColors = false;
    }

    public override Color MenuStripGradientBegin => _p.AltSurface;
    public override Color MenuStripGradientEnd => _p.AltSurface;
    public override Color ToolStripGradientBegin => _p.AltSurface;
    public override Color ToolStripGradientMiddle => _p.AltSurface;
    public override Color ToolStripGradientEnd => _p.AltSurface;
    public override Color ToolStripDropDownBackground => _p.Surface;
    public override Color ImageMarginGradientBegin => _p.Surface;
    public override Color ImageMarginGradientMiddle => _p.Surface;
    public override Color ImageMarginGradientEnd => _p.Surface;
    public override Color MenuBorder => _p.Border;
    public override Color MenuItemBorder => _p.ControlBorder;
    public override Color MenuItemSelected => _p.ButtonHover;
    public override Color MenuItemSelectedGradientBegin => _p.ButtonHover;
    public override Color MenuItemSelectedGradientEnd => _p.ButtonHover;
    public override Color MenuItemPressedGradientBegin => _p.ButtonHover;
    public override Color MenuItemPressedGradientEnd => _p.ButtonHover;
    public override Color ToolStripBorder => _p.Border;
    public override Color SeparatorDark => _p.Border;
    public override Color SeparatorLight => _p.Surface;
    public override Color StatusStripGradientBegin => _p.AltSurface;
    public override Color StatusStripGradientEnd => _p.AltSurface;
    public override Color CheckBackground => _p.SelectionBack;
    public override Color CheckSelectedBackground => _p.SelectionBack;
    public override Color CheckPressedBackground => _p.SelectionBack;
    public override Color ButtonSelectedHighlight => _p.ButtonHover;
    public override Color ButtonSelectedBorder => _p.ControlBorder;
    public override Color ButtonPressedHighlight => _p.ButtonPressed;
    public override Color ButtonPressedBorder => _p.Accent;
}
