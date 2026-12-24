using AssetSalad.App.Controls;
using AssetSalad.App.Services;

namespace AssetSalad.App.Dialogs;

internal sealed class SceneAssetPickerDialog<T> : Form where T : class
{
    private readonly List<T> _allItems;
    private readonly Func<T, string> _getLabel;
    private readonly TextBox _searchBox;
    private readonly Label _countLabel;
    private readonly ListBox _listBox;
    private readonly Button _applyBtn;
    private readonly Button _cancelBtn;

    public T? SelectedItem { get; private set; }

    public SceneAssetPickerDialog(
        string title,
        string prompt,
        IReadOnlyList<T> items,
        Func<T, string> getLabel,
        string confirmText = "Apply",
        T? initialSelection = null)
    {
        _allItems = items.ToList();
        _getLabel = getLabel;
        SelectedItem = initialSelection;

        Text = title;
        FormBorderStyle = FormBorderStyle.FixedDialog;
        StartPosition = FormStartPosition.CenterParent;
        MinimizeBox = false;
        MaximizeBox = false;
        ShowInTaskbar = false;
        ClientSize = new Size(520, 440);
        Font = new Font("Segoe UI", 9.0F);
        KeyPreview = true;
        Icon = IconHelper.LoadAppIcon();

        var root = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 1,
            RowCount = 4,
            Padding = new Padding(12)
        };
        root.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
        root.RowStyles.Add(new RowStyle(SizeType.Absolute, 22F));
        root.RowStyles.Add(new RowStyle(SizeType.Absolute, 28F));
        root.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));
        root.RowStyles.Add(new RowStyle(SizeType.Absolute, 36F));

        var header = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 1, Margin = new Padding(0) };
        header.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
        header.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        header.Controls.Add(new Label
        {
            Text = prompt,
            Font = new Font("Segoe UI", 9.0F, FontStyle.Bold),
            Dock = DockStyle.Fill,
            TextAlign = ContentAlignment.MiddleLeft
        }, 0, 0);
        _countLabel = new Label
        {
            Tag = "MutedLabel",
            AutoSize = true,
            Anchor = AnchorStyles.Right,
            TextAlign = ContentAlignment.MiddleRight
        };
        header.Controls.Add(_countLabel, 1, 0);

        _searchBox = new TextBox
        {
            Dock = DockStyle.Fill,
            PlaceholderText = "Search...",
            Margin = new Padding(0, 2, 0, 4),
            TabIndex = 0
        };
        _searchBox.TextChanged += (_, _) => Populate(_searchBox.Text);

        _listBox = new ListBox
        {
            Dock = DockStyle.Fill,
            IntegralHeight = false,
            HorizontalScrollbar = true,
            Margin = new Padding(0, 0, 0, 6),
            TabIndex = 1
        };
        _listBox.SelectedIndexChanged += (_, _) =>
        {
            SelectedItem = (_listBox.SelectedItem as PickerItem)?.Value;
            _applyBtn!.Enabled = SelectedItem != null;
        };
        _listBox.DoubleClick += (_, _) =>
        {
            if (SelectedItem != null)
            {
                DialogResult = DialogResult.OK;
                Close();
            }
        };

        var btnBar = new FlowLayoutPanel
        {
            Dock = DockStyle.Fill,
            FlowDirection = FlowDirection.RightToLeft,
            WrapContents = false,
            Margin = new Padding(0, 4, 0, 0)
        };
        _cancelBtn = new Button
        {
            Text = "Cancel",
            Width = 92,
            Height = 29,
            DialogResult = DialogResult.Cancel,
            Margin = new Padding(8, 0, 0, 0),
            TabIndex = 3
        };
        _applyBtn = new Button
        {
            Text = confirmText,
            Width = 104,
            Height = 29,
            DialogResult = DialogResult.OK,
            Tag = "PrimaryAccent",
            Enabled = false,
            Margin = new Padding(0),
            TabIndex = 2
        };
        btnBar.Controls.Add(_cancelBtn);
        btnBar.Controls.Add(_applyBtn);

        root.Controls.Add(header, 0, 0);
        root.Controls.Add(_searchBox, 0, 1);
        root.Controls.Add(_listBox, 0, 2);
        root.Controls.Add(btnBar, 0, 3);
        Controls.Add(root);

        AcceptButton = _applyBtn;
        CancelButton = _cancelBtn;

        Shown += (_, _) => _searchBox.Focus();
        Populate(string.Empty);
        ThemeManager.ApplyTheme(this);
    }

    private void Populate(string query)
    {
        string q = query.Trim();
        var prev = SelectedItem;
        _listBox.BeginUpdate();
        try
        {
            _listBox.Items.Clear();
            int restoreIdx = -1;
            foreach (var item in _allItems)
            {
                string label = _getLabel(item);
                if (q.Length > 0 && !label.Contains(q, StringComparison.OrdinalIgnoreCase))
                    continue;
                int idx = _listBox.Items.Add(new PickerItem(item, label));
                if (prev != null && EqualityComparer<T>.Default.Equals(prev, item))
                    restoreIdx = idx;
            }

            if (restoreIdx >= 0)
                _listBox.SelectedIndex = restoreIdx;
            else if (_listBox.Items.Count > 0)
                _listBox.SelectedIndex = 0;
            else
                SelectedItem = null;

            _applyBtn.Enabled = SelectedItem != null;
            _countLabel.Text = $"{_listBox.Items.Count}";
        }
        finally
        {
            _listBox.EndUpdate();
        }
    }

    private sealed record PickerItem(T Value, string Label)
    {
        public override string ToString() => Label;
    }
}
