using System.Globalization;
using AssetSalad.App.Services;
using AssetSalad.Core.Models;
using AssetSalad.Core.Services;

namespace AssetSalad.App.Controls;

/// <summary>
/// Single unified table displaying assets from multiple open Unity documents at once.
/// Supports instant search, type filter, sorting, multi-select batch export, and jumping to the owning tab.
/// </summary>
internal sealed class CombinedWorkspaceControl : UserControl
{
    private readonly AssetsFileService _service;
    private readonly TextBox _searchBox;
    private readonly System.Windows.Forms.Timer _searchTimer;
    private readonly ComboBox _fileFilterBox;
    private readonly ComboBox _typeFilterBox;
    private readonly Button _openInTabButton;
    private readonly Label _countLabel;
    private readonly ThemedDataGridView _grid;

    private readonly List<(OpenAssetsDocument Doc, AssetEntry Entry)> _allRows = new();
    private readonly List<(OpenAssetsDocument Doc, AssetEntry Entry)> _filteredRows = new();
    private readonly List<OpenAssetsDocument> _docs = new();
    private bool _suppressFilterEvents;
    private int _sortColumnIndex = -1;
    private SortOrder _sortOrder = SortOrder.None;

    public event EventHandler<(OpenAssetsDocument Doc, long PathId)>? NavigateRequested;

    public CombinedWorkspaceControl(AssetsFileService service)
    {
        _service = service;
        Dock = DockStyle.Fill;

        var layout = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 1,
            RowCount = 2
        };
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));

        var topBar = new TableLayoutPanel
        {
            Dock = DockStyle.Top,
            ColumnCount = 5,
            RowCount = 1,
            AutoSize = true,
            Padding = new Padding(6)
        };
        topBar.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 45F));
        topBar.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 22F));
        topBar.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 20F));
        topBar.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        topBar.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));

        _searchBox = new TextBox
        {
            Dock = DockStyle.Fill,
            PlaceholderText = "Search across all open files (name, type, file, PathID)..."
        };
        _searchTimer = new System.Windows.Forms.Timer { Interval = 120 };
        _searchTimer.Tick += (_, _) =>
        {
            _searchTimer.Stop();
            ApplyFilterAndSort(scrollToTop: true);
        };
        _searchBox.TextChanged += (_, _) =>
        {
            _searchTimer.Stop();
            _searchTimer.Start();
        };

        _fileFilterBox = new ComboBox
        {
            Dock = DockStyle.Fill,
            DropDownStyle = ComboBoxStyle.DropDownList
        };
        _fileFilterBox.SelectedIndexChanged += (_, _) =>
        {
            if (!_suppressFilterEvents)
                ApplyFilterAndSort(scrollToTop: true);
        };

        _typeFilterBox = new ComboBox
        {
            Dock = DockStyle.Fill,
            DropDownStyle = ComboBoxStyle.DropDownList
        };
        _typeFilterBox.SelectedIndexChanged += (_, _) =>
        {
            if (!_suppressFilterEvents)
                ApplyFilterAndSort(scrollToTop: true);
        };

        _openInTabButton = new Button
        {
            Text = "Open in Tab",
            AutoSize = true,
            Enabled = false,
            Margin = new Padding(6, 0, 4, 0),
            Padding = new Padding(8, 2, 8, 2),
            Tag = "PrimaryAccent"
        };
        _openInTabButton.Click += (_, _) => NavigateToSelectedRow();

        _countLabel = new Label
        {
            Text = "0 assets",
            AutoSize = true,
            Anchor = AnchorStyles.Right,
            Padding = new Padding(6, 4, 4, 0),
            Tag = "MutedLabel"
        };

        topBar.Controls.Add(_searchBox, 0, 0);
        topBar.Controls.Add(_fileFilterBox, 1, 0);
        topBar.Controls.Add(_typeFilterBox, 2, 0);
        topBar.Controls.Add(_openInTabButton, 3, 0);
        topBar.Controls.Add(_countLabel, 4, 0);

        _grid = new ThemedDataGridView
        {
            Dock = DockStyle.Fill,
            VirtualMode = true,
            ReadOnly = true,
            AllowUserToAddRows = false,
            AllowUserToDeleteRows = false,
            AllowUserToResizeRows = false,
            AllowUserToOrderColumns = false,
            RowHeadersVisible = false,
            MultiSelect = true,
            SelectionMode = DataGridViewSelectionMode.FullRowSelect,
            ColumnHeadersHeightSizeMode = DataGridViewColumnHeadersHeightSizeMode.DisableResizing,
            ColumnHeadersHeight = 26,
            AutoSizeRowsMode = DataGridViewAutoSizeRowsMode.None,
            StandardTab = true
        };
        _grid.RowTemplate.Height = 22;

        _grid.Columns.Add(new DataGridViewTextBoxColumn
        {
            Name = "File",
            HeaderText = "File",
            Width = 175,
            MinimumWidth = 100,
            SortMode = DataGridViewColumnSortMode.Programmatic
        });
        _grid.Columns.Add(new DataGridViewTextBoxColumn
        {
            Name = "Name",
            HeaderText = "Name",
            AutoSizeMode = DataGridViewAutoSizeColumnMode.Fill,
            FillWeight = 100F,
            MinimumWidth = 160,
            SortMode = DataGridViewColumnSortMode.Programmatic
        });
        _grid.Columns.Add(new DataGridViewTextBoxColumn
        {
            Name = "Type",
            HeaderText = "Type",
            Width = 120,
            MinimumWidth = 80,
            SortMode = DataGridViewColumnSortMode.Programmatic
        });
        _grid.Columns.Add(new DataGridViewTextBoxColumn
        {
            Name = "PathID",
            HeaderText = "PathID",
            Width = 90,
            MinimumWidth = 65,
            SortMode = DataGridViewColumnSortMode.Programmatic,
            DefaultCellStyle = new DataGridViewCellStyle { Alignment = DataGridViewContentAlignment.MiddleRight }
        });
        _grid.Columns.Add(new DataGridViewTextBoxColumn
        {
            Name = "Size",
            HeaderText = "Size",
            Width = 96,
            MinimumWidth = 70,
            SortMode = DataGridViewColumnSortMode.Programmatic,
            DefaultCellStyle = new DataGridViewCellStyle { Alignment = DataGridViewContentAlignment.MiddleRight }
        });

        _grid.ColumnHeaderMouseClick += (_, e) => OnColumnHeaderClick(e.ColumnIndex);
        _grid.SelectionChanged += (_, _) => _openInTabButton.Enabled = _grid.SelectedRows.Count == 1;
        _grid.KeyDown += (_, e) =>
        {
            if (e.KeyCode == Keys.Enter && _grid.SelectedRows.Count == 1)
            {
                e.Handled = true;
                e.SuppressKeyPress = true;
                NavigateToSelectedRow();
            }
            else if (e.Control && e.KeyCode == Keys.C)
            {
                var sel = GetSelectedRows();
                if (sel.Count > 0)
                {
                    e.Handled = true;
                    SafeClipboard.SetText(string.Join(Environment.NewLine, sel.Select(r => r.Entry.Name)), this);
                }
            }
        };
        _grid.CellValueNeeded += (_, e) =>
        {
            if (e.RowIndex < 0 || e.RowIndex >= _filteredRows.Count)
                return;
            var (doc, entry) = _filteredRows[e.RowIndex];
            e.Value = e.ColumnIndex switch
            {
                0 => doc.FileName,
                1 => entry.IsRemoved ? $"[×] {entry.Name}" : (entry.IsModified ? $"● {entry.Name}" : entry.Name),
                2 => entry.TypeName,
                3 => entry.PathId.ToString(CultureInfo.InvariantCulture),
                4 => entry.IsStreamed ? $"{FormatByteSize(entry.EffectiveSize)}*" : FormatByteSize(entry.EffectiveSize),
                _ => string.Empty
            };
        };
        _grid.CellFormatting += (_, e) =>
        {
            if (e.RowIndex < 0 || e.RowIndex >= _filteredRows.Count || e.CellStyle == null)
                return;
            var (_, entry) = _filteredRows[e.RowIndex];
            var p = ThemeManager.Palette;
            if (entry.IsRemoved)
            {
                e.CellStyle.ForeColor = p.RemovedText;
                e.CellStyle.BackColor = p.RemovedBack;
                e.CellStyle.SelectionForeColor = p.RemovedText;
                e.CellStyle.SelectionBackColor = p.SelectionBack;
            }
            else if (entry.IsModified)
            {
                e.CellStyle.ForeColor = p.ModifiedText;
                e.CellStyle.BackColor = p.ModifiedBack;
                e.CellStyle.SelectionForeColor = p.ModifiedText;
                e.CellStyle.SelectionBackColor = p.SelectionBack;
            }
            else
            {
                e.CellStyle.ForeColor = p.Text;
                e.CellStyle.BackColor = p.Surface;
                e.CellStyle.SelectionForeColor = p.SelectionText;
                e.CellStyle.SelectionBackColor = p.SelectionBack;
            }
        };
        _grid.CellDoubleClick += (_, e) =>
        {
            if (e.RowIndex >= 0 && e.RowIndex < _filteredRows.Count)
            {
                var (doc, entry) = _filteredRows[e.RowIndex];
                NavigateRequested?.Invoke(this, (doc, entry.PathId));
            }
        };
        _grid.CellMouseDown += (_, e) =>
        {
            if (e.Button == MouseButtons.Right && e.RowIndex >= 0 && e.RowIndex < _grid.RowCount)
            {
                if (!_grid.Rows[e.RowIndex].Selected)
                {
                    _grid.ClearSelection();
                    _grid.Rows[e.RowIndex].Selected = true;
                    _grid.CurrentCell = _grid.Rows[e.RowIndex].Cells[0];
                }
            }
        };

        var ctx = new ContextMenuStrip();
        var openItem = new ToolStripMenuItem("Open in Tab", null, (_, _) =>
        {
            var sel = GetSelectedRows();
            if (sel.Count > 0)
                NavigateRequested?.Invoke(this, (sel[0].Doc, sel[0].Entry.PathId));
        });
        var exportItem = new ToolStripMenuItem("Export Selected...", null, (_, _) => ExportSelected(GetSelectedRows()));
        var copyNames = new ToolStripMenuItem("Copy Name", null, (_, _) =>
        {
            var sel = GetSelectedRows();
            if (sel.Count > 0)
                SafeClipboard.SetText(string.Join(Environment.NewLine, sel.Select(r => r.Entry.Name)), this);
        });
        var copyIds = new ToolStripMenuItem("Copy PathID", null, (_, _) =>
        {
            var sel = GetSelectedRows();
            if (sel.Count > 0)
                SafeClipboard.SetText(string.Join(Environment.NewLine, sel.Select(r => r.Entry.PathId.ToString(CultureInfo.InvariantCulture))), this);
        });
        var copyFiles = new ToolStripMenuItem("Copy File", null, (_, _) =>
        {
            var sel = GetSelectedRows();
            if (sel.Count > 0)
                SafeClipboard.SetText(string.Join(Environment.NewLine, sel.Select(r => r.Doc.FileName).Distinct()), this);
        });
        ctx.Items.AddRange(new ToolStripItem[]
        {
            openItem,
            new ToolStripSeparator(),
            exportItem,
            new ToolStripSeparator(),
            copyNames,
            copyIds,
            copyFiles
        });
        ctx.Opening += (_, e) =>
        {
            var sel = GetSelectedRows();
            if (sel.Count == 0)
            {
                e.Cancel = true;
                return;
            }
            openItem.Enabled = sel.Count == 1;
            exportItem.Text = sel.Count > 1 ? $"Export Selected ({sel.Count})..." : "Export Selected...";
            copyNames.Text = sel.Count > 1 ? $"Copy Names ({sel.Count})" : "Copy Name";
            copyIds.Text = sel.Count > 1 ? $"Copy PathIDs ({sel.Count})" : "Copy PathID";
        };
        _grid.ContextMenuStrip = ctx;

        layout.Controls.Add(topBar, 0, 0);
        layout.Controls.Add(_grid, 0, 1);
        Controls.Add(layout);

        ThemeManager.ApplyTheme(this);
        ThemeManager.ThemeChanged += OnThemeChanged;
    }

    private void OnThemeChanged(object? sender, EventArgs e)
    {
        if (!IsDisposed)
            ThemeManager.ApplyTheme(this);
    }

    public void SetDocuments(IReadOnlyList<OpenAssetsDocument> docs)
    {
        _docs.Clear();
        _docs.AddRange(docs);
        _allRows.Clear();
        var types = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var doc in docs)
        {
            foreach (var entry in doc.Entries)
            {
                _allRows.Add((doc, entry));
                types.Add(entry.TypeName);
            }
        }

        _suppressFilterEvents = true;
        try
        {
            string? prevFile = _fileFilterBox.SelectedItem as string;
            _fileFilterBox.Items.Clear();
            _fileFilterBox.Items.Add("All Files");
            foreach (var d in docs.OrderBy(d => d.FileName, StringComparer.OrdinalIgnoreCase))
                _fileFilterBox.Items.Add(d.FileName);
            int fileIdx = prevFile != null ? _fileFilterBox.Items.IndexOf(prevFile) : 0;
            _fileFilterBox.SelectedIndex = fileIdx >= 0 ? fileIdx : 0;

            string? prevType = _typeFilterBox.SelectedItem as string;
            _typeFilterBox.Items.Clear();
            _typeFilterBox.Items.Add("All Types");
            foreach (string t in types.OrderBy(t => t, StringComparer.OrdinalIgnoreCase))
                _typeFilterBox.Items.Add(t);
            int idx = prevType != null ? _typeFilterBox.Items.IndexOf(prevType) : 0;
            _typeFilterBox.SelectedIndex = idx >= 0 ? idx : 0;
        }
        finally
        {
            _suppressFilterEvents = false;
        }

        ApplyFilterAndSort(scrollToTop: false);
    }

    private void NavigateToSelectedRow()
    {
        var sel = GetSelectedRows();
        if (sel.Count > 0)
            NavigateRequested?.Invoke(this, (sel[0].Doc, sel[0].Entry.PathId));
    }

    private void OnColumnHeaderClick(int columnIndex)
    {
        if (columnIndex < 0 || columnIndex >= _grid.Columns.Count)
            return;

        if (_sortColumnIndex == columnIndex)
        {
            _sortOrder = _sortOrder switch
            {
                SortOrder.None => SortOrder.Ascending,
                SortOrder.Ascending => SortOrder.Descending,
                _ => SortOrder.None
            };
            if (_sortOrder == SortOrder.None)
                _sortColumnIndex = -1;
        }
        else
        {
            _sortColumnIndex = columnIndex;
            _sortOrder = SortOrder.Ascending;
        }

        for (int i = 0; i < _grid.Columns.Count; i++)
            _grid.Columns[i].HeaderCell.SortGlyphDirection = i == _sortColumnIndex ? _sortOrder : SortOrder.None;

        ApplyFilterAndSort(scrollToTop: true);
    }

    private void ApplyFilterAndSort(bool scrollToTop)
    {
        string query = _searchBox.Text.Trim();
        bool queryCouldBeId = query.Length > 0 && (char.IsDigit(query[0]) || query[0] == '-');
        string? selectedFile = _fileFilterBox.SelectedIndex > 0 ? _fileFilterBox.SelectedItem as string : null;
        string? selectedType = _typeFilterBox.SelectedIndex > 0 ? _typeFilterBox.SelectedItem as string : null;

        _grid.SuspendLayout();
        try
        {
            _grid.ClearSelection();
            _grid.RowCount = 0;
            _filteredRows.Clear();

            foreach (var row in _allRows)
            {
                if (selectedFile != null && !string.Equals(row.Doc.FileName, selectedFile, StringComparison.OrdinalIgnoreCase))
                    continue;

                if (selectedType != null && !string.Equals(row.Entry.TypeName, selectedType, StringComparison.OrdinalIgnoreCase))
                    continue;

                if (!string.IsNullOrEmpty(query))
                {
                    bool matches =
                        row.Entry.Name.Contains(query, StringComparison.OrdinalIgnoreCase) ||
                        row.Entry.TypeName.Contains(query, StringComparison.OrdinalIgnoreCase) ||
                        row.Doc.FileName.Contains(query, StringComparison.OrdinalIgnoreCase) ||
                        (queryCouldBeId && row.Entry.PathId.ToString(CultureInfo.InvariantCulture).Contains(query, StringComparison.OrdinalIgnoreCase));
                    if (!matches)
                        continue;
                }

                _filteredRows.Add(row);
            }

            if (_sortOrder != SortOrder.None && _sortColumnIndex >= 0 && _filteredRows.Count > 1)
            {
                int dir = _sortOrder == SortOrder.Ascending ? 1 : -1;
                _filteredRows.Sort((a, b) =>
                {
                    int cmp = _sortColumnIndex switch
                    {
                        0 => string.Compare(a.Doc.FileName, b.Doc.FileName, StringComparison.OrdinalIgnoreCase),
                        1 => string.Compare(a.Entry.Name, b.Entry.Name, StringComparison.OrdinalIgnoreCase),
                        2 => string.Compare(a.Entry.TypeName, b.Entry.TypeName, StringComparison.OrdinalIgnoreCase),
                        3 => a.Entry.PathId.CompareTo(b.Entry.PathId),
                        4 => a.Entry.EffectiveSize.CompareTo(b.Entry.EffectiveSize),
                        _ => 0
                    };
                    if (cmp == 0 && _sortColumnIndex != 1)
                        cmp = string.Compare(a.Entry.Name, b.Entry.Name, StringComparison.OrdinalIgnoreCase);
                    return cmp * dir;
                });
            }

            _grid.RowCount = _filteredRows.Count;
            if (_filteredRows.Count > 0)
            {
                if (scrollToTop && _grid.IsHandleCreated && _grid.ClientSize.Height > _grid.ColumnHeadersHeight + 4)
                {
                    try { _grid.FirstDisplayedScrollingRowIndex = 0; }
                    catch (InvalidOperationException) { /* grid not laid out yet */ }
                }
                _grid.ClearSelection();
                _grid.CurrentCell = null;
            }
            _openInTabButton.Enabled = false;
            _grid.Invalidate();
        }
        finally
        {
            _grid.ResumeLayout();
        }

        _countLabel.Text = _filteredRows.Count == _allRows.Count
            ? $"{_allRows.Count:N0} assets"
            : $"{_filteredRows.Count:N0} / {_allRows.Count:N0}";
    }

    private List<(OpenAssetsDocument Doc, AssetEntry Entry)> GetSelectedRows()
    {
        var indices = new List<int>();
        foreach (DataGridViewRow row in _grid.SelectedRows)
        {
            if (row.Index >= 0 && row.Index < _filteredRows.Count)
                indices.Add(row.Index);
        }
        indices.Sort();
        var list = new List<(OpenAssetsDocument, AssetEntry)>(indices.Count);
        foreach (int i in indices)
            list.Add(_filteredRows[i]);
        return list;
    }

    private void ExportSelected(List<(OpenAssetsDocument Doc, AssetEntry Entry)> selected)
    {
        if (selected.Count == 0)
            return;

        using var fbd = new FolderBrowserDialog
        {
            Description = $"Choose output folder to export {selected.Count} selected asset(s)"
        };
        if (fbd.ShowDialog(this) != DialogResult.OK)
            return;

        int exported = 0, errors = 0;
        foreach (var group in selected.GroupBy(r => r.Doc))
        {
            string subDir = Path.Combine(fbd.SelectedPath, Path.GetFileNameWithoutExtension(group.Key.FileName));
            var entries = group.Select(g => g.Entry).ToList();
            var res = _service.ExportAllMedia(group.Key, subDir, entriesOverride: entries);
            exported += res.ExportedAssets;
            errors += res.Errors.Count;
        }

        Localization.ShowMessageBox(
            this,
            $"Exported {exported} / {selected.Count} selected assets.\nErrors: {errors}",
            "Export Selected",
            MessageBoxButtons.OK,
            MessageBoxIcon.Information);
    }

    private static string FormatByteSize(ulong bytes)
    {
        if (bytes < 1024) return $"{bytes} B";
        if (bytes < 1024 * 1024) return $"{bytes / 1024.0:F1} KB";
        return $"{bytes / (1024.0 * 1024.0):F2} MB";
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            ThemeManager.ThemeChanged -= OnThemeChanged;
            _searchTimer.Dispose();
        }
        base.Dispose(disposing);
    }
}
