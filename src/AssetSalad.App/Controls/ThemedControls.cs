using AssetSalad.App.Services;

namespace AssetSalad.App.Controls;

internal sealed class ThemedTabControl : TabControl
{
    private int _hoveredIndex = -1;

    public ThemedTabControl()
    {
        SetStyle(
            ControlStyles.UserPaint |
            ControlStyles.AllPaintingInWmPaint |
            ControlStyles.OptimizedDoubleBuffer |
            ControlStyles.ResizeRedraw,
            true);
        DrawMode = TabDrawMode.OwnerDrawFixed;
        Padding = new Point(12, 5);
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        int hit = -1;
        for (int i = 0; i < TabCount; i++)
        {
            if (GetTabRect(i).Contains(e.Location))
            {
                hit = i;
                break;
            }
        }
        if (hit != _hoveredIndex)
        {
            _hoveredIndex = hit;
            Invalidate();
        }
    }

    protected override void OnMouseLeave(EventArgs e)
    {
        base.OnMouseLeave(e);
        if (_hoveredIndex != -1)
        {
            _hoveredIndex = -1;
            Invalidate();
        }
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

    protected override void OnPaint(PaintEventArgs e)
    {
        var p = ThemeManager.Palette;
        var g = e.Graphics;

        using (var bg = new SolidBrush(p.Background))
            g.FillRectangle(bg, ClientRectangle);

        if (TabCount == 0)
            return;

        // Content area border
        var display = DisplayRectangle;
        var borderRect = new Rectangle(display.X - 1, display.Y - 1, display.Width + 2, display.Height + 2);
        using (var borderPen = new Pen(p.Border))
            g.DrawRectangle(borderPen, borderRect);

        // Draw tabs
        for (int i = 0; i < TabCount; i++)
        {
            var tabRect = GetTabRect(i);
            bool selected = i == SelectedIndex;
            bool hovered = i == _hoveredIndex;

            var fillRect = selected
                ? new Rectangle(tabRect.X, tabRect.Y - 1, tabRect.Width, tabRect.Height + 2)
                : new Rectangle(tabRect.X, tabRect.Y + 1, tabRect.Width, tabRect.Height - 1);

            Color tabBg = selected ? p.Surface : (hovered ? p.ButtonHover : p.AltSurface);
            Color tabFg = selected ? p.Text : p.MutedText;

            using (var tabBrush = new SolidBrush(tabBg))
                g.FillRectangle(tabBrush, fillRect);

            using (var borderPen = new Pen(p.Border))
            {
                g.DrawLine(borderPen, fillRect.Left, fillRect.Bottom - 1, fillRect.Left, fillRect.Top);
                g.DrawLine(borderPen, fillRect.Right - 1, fillRect.Bottom - 1, fillRect.Right - 1, fillRect.Top);
                if (!selected)
                    g.DrawLine(borderPen, fillRect.Left, fillRect.Top, fillRect.Right - 1, fillRect.Top);
            }

            bool isDirty = TabPages[i].Tag is DocumentWorkspaceControl { Document.IsDirty: true };
            if (isDirty)
            {
                using var dirtyBrush = new SolidBrush(p.NoticeText);
                e.Graphics.FillRectangle(dirtyBrush, fillRect.Left, fillRect.Top, fillRect.Width, selected ? 3 : 2);
                int dotSize = 6;
                int dotX = fillRect.Left + 6;
                int dotY = fillRect.Top + (fillRect.Height - dotSize) / 2;
                var prevSmooth = g.SmoothingMode;
                g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
                e.Graphics.FillEllipse(dirtyBrush, dotX, dotY, dotSize, dotSize);
                g.SmoothingMode = prevSmooth;
            }
            else if (selected)
            {
                using var accentBrush = new SolidBrush(p.Accent);
                e.Graphics.FillRectangle(accentBrush, fillRect.Left, fillRect.Top, fillRect.Width, 2);
            }

            var textBounds = isDirty
                ? new Rectangle(fillRect.Left + 10, fillRect.Top, Math.Max(0, fillRect.Width - 10), fillRect.Height)
                : fillRect;
            var textFlags = TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix;
            var font = selected ? new Font(Font, FontStyle.Bold) : Font;
            try
            {
                TextRenderer.DrawText(g, TabPages[i].Text, font, textBounds, tabFg, textFlags);
            }
            finally
            {
                if (selected)
                    font.Dispose();
            }

            if (selected && Focused)
            {
                var focusRect = Rectangle.Inflate(fillRect, -3, -3);
                using var focusPen = new Pen(p.Accent) { DashStyle = System.Drawing.Drawing2D.DashStyle.Dot };
                g.DrawRectangle(focusPen, focusRect);
            }
        }
    }
}

internal sealed class ThemedDataGridView : DataGridView
{
    public ThemedDataGridView()
    {
        DoubleBuffered = true;
        BorderStyle = BorderStyle.FixedSingle;
    }
}

internal sealed class ThemedListView : ListView
{
    private bool _resizingColumns;

    public ThemedListView()
    {
        DoubleBuffered = true;
        OwnerDraw = true;
        BorderStyle = BorderStyle.FixedSingle;
    }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        FitPrimaryColumnToWidth();
    }

    protected override void OnResize(EventArgs e)
    {
        base.OnResize(e);
        FitPrimaryColumnToWidth();
    }

    private void FitPrimaryColumnToWidth()
    {
        if (_resizingColumns || View != View.Details || Columns.Count < 2 || ClientSize.Width <= 0)
            return;

        _resizingColumns = true;
        try
        {
            int otherWidth = 0;
            for (int i = 1; i < Columns.Count; i++)
                otherWidth += Columns[i].Width;

            int desired = Math.Max(140, ClientSize.Width - otherWidth - 2);
            if (Math.Abs(Columns[0].Width - desired) > 1)
                Columns[0].Width = desired;
        }
        finally
        {
            _resizingColumns = false;
        }
    }

    protected override void OnDrawColumnHeader(DrawListViewColumnHeaderEventArgs e)
    {
        var p = ThemeManager.Palette;
        using (var bg = new SolidBrush(p.AltSurface))
            e.Graphics.FillRectangle(bg, e.Bounds);

        using (var pen = new Pen(p.Border))
        {
            e.Graphics.DrawLine(pen, e.Bounds.Right - 1, e.Bounds.Top, e.Bounds.Right - 1, e.Bounds.Bottom - 1);
            e.Graphics.DrawLine(pen, e.Bounds.Left, e.Bounds.Bottom - 1, e.Bounds.Right - 1, e.Bounds.Bottom - 1);
        }

        if (e.ColumnIndex == Columns.Count - 1 && e.Bounds.Right < ClientSize.Width)
        {
            var trailing = new Rectangle(e.Bounds.Right, e.Bounds.Top, ClientSize.Width - e.Bounds.Right, e.Bounds.Height);
            using var bg = new SolidBrush(p.AltSurface);
            e.Graphics.FillRectangle(bg, trailing);
            using var pen = new Pen(p.Border);
            e.Graphics.DrawLine(pen, trailing.Left, trailing.Bottom - 1, trailing.Right, trailing.Bottom - 1);
        }

        var align = e.Header?.TextAlign ?? HorizontalAlignment.Left;
        var flags = TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix;
        flags |= align switch
        {
            HorizontalAlignment.Right => TextFormatFlags.Right,
            HorizontalAlignment.Center => TextFormatFlags.HorizontalCenter,
            _ => TextFormatFlags.Left
        };

        var textRect = Rectangle.Inflate(e.Bounds, -6, 0);
        TextRenderer.DrawText(e.Graphics, e.Header?.Text ?? string.Empty, Font, textRect, p.MutedText, flags);
    }

    protected override void OnDrawItem(DrawListViewItemEventArgs e)
    {
        if (View != View.Details)
        {
            e.DrawDefault = true;
            return;
        }

        if (e.Item == null)
            return;

        var p = ThemeManager.Palette;
        bool selected = e.Item.Selected;

        Color bg = selected
            ? p.SelectionBack
            : (e.Item.BackColor != Color.Empty ? e.Item.BackColor : p.Surface);
        Color fg = selected
            ? p.SelectionText
            : (e.Item.ForeColor != Color.Empty ? e.Item.ForeColor : p.Text);

        var rowRect = new Rectangle(
            Math.Min(0, e.Bounds.Left),
            e.Bounds.Top,
            Math.Max(e.Bounds.Width, ClientSize.Width),
            e.Bounds.Height);
        using (var brush = new SolidBrush(bg))
            e.Graphics.FillRectangle(brush, rowRect);

        // Draw every column explicitly using header order & widths so VirtualMode never drops subitems.
        int x = e.Bounds.Left;
        var cols = Columns.Cast<ColumnHeader>().OrderBy(c => c.DisplayIndex);
        foreach (var col in cols)
        {
            int colIdx = col.Index;
            string text = colIdx < e.Item.SubItems.Count ? e.Item.SubItems[colIdx].Text : string.Empty;
            var font = colIdx < e.Item.SubItems.Count ? (e.Item.SubItems[colIdx].Font ?? Font) : Font;

            var cellBounds = new Rectangle(x, e.Bounds.Top, col.Width, e.Bounds.Height);
            var textRect = Rectangle.Inflate(cellBounds, -6, 0);
            var flags = TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix;
            flags |= col.TextAlign switch
            {
                HorizontalAlignment.Right => TextFormatFlags.Right,
                HorizontalAlignment.Center => TextFormatFlags.HorizontalCenter,
                _ => TextFormatFlags.Left
            };

            if (textRect.Width > 0)
                TextRenderer.DrawText(e.Graphics, text, font, textRect, fg, flags);

            x += col.Width;
        }

        if (selected && Focused)
        {
            var focusRect = new Rectangle(0, e.Bounds.Top, Math.Max(1, ClientSize.Width - 1), Math.Max(1, e.Bounds.Height - 1));
            using var focusPen = new Pen(p.Accent) { DashStyle = System.Drawing.Drawing2D.DashStyle.Dot };
            e.Graphics.DrawRectangle(focusPen, focusRect);
        }
    }

    protected override void OnDrawSubItem(DrawListViewSubItemEventArgs e)
    {
        // All Details view columns are rendered together in OnDrawItem to prevent missing subitems in VirtualMode.
    }
}
