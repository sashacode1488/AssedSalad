using AssetSalad.App.Controls;
using AssetSalad.App.Services;
using AssetSalad.Core.Models;
using AssetSalad.Core.Services;

namespace AssetSalad.App.Dialogs;

/// <summary>
/// Dialog for choosing an object reference (PPtr) target for a MonoBehaviour script field.
/// Supports scene GameObjects and assets from open/loaded documents with text search and type filtering.
/// </summary>
internal sealed class ScriptReferencePickerDialog : Form
{
    private readonly AssetsFileService _service;
    private readonly IReadOnlyList<SceneRenderObject>? _sceneObjects;
    private readonly IReadOnlyList<OpenAssetsDocument> _openDocs;
    private readonly string _expectedType;

    private readonly ComboBox _sourceBox;
    private readonly CheckBox _onlyMatchingCheck;
    private readonly TextBox _searchBox;
    private readonly Label _hintLabel;
    private readonly Label _countLabel;
    private readonly Label _validationLabel;
    private readonly ListBox _listBox;
    private readonly Button _assignBtn;
    private readonly Button _cancelBtn;
    private readonly ToolTip _toolTip;

    private readonly Dictionary<(bool Assets, bool OnlyMatching), List<ScriptReferenceCandidate>> _candidateCache = new();
    private string _baseHintText = string.Empty;

    public OpenAssetsDocument? TargetDoc { get; private set; }
    public long TargetPathId { get; private set; }
    public ScriptReferenceCandidate? SelectedCandidate { get; private set; }

    public ScriptReferencePickerDialog(
        AssetsFileService service,
        IReadOnlyList<SceneRenderObject>? sceneObjects,
        IEnumerable<OpenAssetsDocument> openDocuments,
        string fieldName,
        string expectedType)
    {
        _service = service;
        _sceneObjects = sceneObjects;
        _openDocs = openDocuments.ToList();
        _expectedType = string.IsNullOrWhiteSpace(expectedType) ? "Object" : expectedType;

        Text = $"Assign Reference - {fieldName}";
        FormBorderStyle = FormBorderStyle.Sizable;
        StartPosition = FormStartPosition.CenterParent;
        MinimizeBox = false;
        ShowInTaskbar = false;
        ClientSize = new Size(720, 540);
        MinimumSize = new Size(560, 420);
        Font = new Font("Segoe UI", 9.0F);
        KeyPreview = true;
        Icon = IconHelper.LoadAppIcon();
        AccessibleName = $"Assign object reference for {fieldName}";

        _toolTip = new ToolTip { AutoPopDelay = 12000, InitialDelay = 300 };

        var root = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 1,
            RowCount = 6,
            Padding = new Padding(12)
        };
        root.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
        root.RowStyles.Add(new RowStyle(SizeType.AutoSize));     // header
        root.RowStyles.Add(new RowStyle(SizeType.AutoSize));     // filters
        root.RowStyles.Add(new RowStyle(SizeType.AutoSize));     // hint / empty state
        root.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));// list
        root.RowStyles.Add(new RowStyle(SizeType.AutoSize));     // validation
        root.RowStyles.Add(new RowStyle(SizeType.AutoSize));     // footer

        var header = new Label
        {
            Text = $"Assign object reference: {fieldName}  ({_expectedType})",
            UseMnemonic = false,
            Font = new Font("Segoe UI", 9.5F, FontStyle.Bold),
            AutoSize = true,
            MaximumSize = new Size(670, 0),
            Margin = new Padding(0, 0, 0, 8)
        };

        var filterBar = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            AutoSize = true,
            ColumnCount = 4,
            RowCount = 1,
            Margin = new Padding(0, 0, 0, 4)
        };
        filterBar.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 185F));
        filterBar.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        filterBar.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        filterBar.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
        filterBar.RowStyles.Add(new RowStyle(SizeType.AutoSize));

        var searchLabel = new Label
        {
            Text = "Search:",
            UseMnemonic = false,
            AutoSize = true,
            Anchor = AnchorStyles.Left,
            Margin = new Padding(4, 6, 6, 6)
        };

        _sourceBox = new ComboBox
        {
            DropDownStyle = ComboBoxStyle.DropDownList,
            Dock = DockStyle.Fill,
            AccessibleName = "Candidate source",
            Margin = new Padding(0, 3, 8, 3)
        };
        _sourceBox.Items.Add("Scene GameObjects");
        _sourceBox.Items.Add("Assets (open files)");
        bool preferAssets = ScriptFieldService.PrefersAssetCandidates(_expectedType);
        _sourceBox.SelectedIndex = preferAssets ? 1 : 0;
        _toolTip.SetLocalizedToolTip(_sourceBox, "Choose whether to pick a GameObject from the current scene or an asset from open files.");

        _onlyMatchingCheck = new CheckBox
        {
            Text = $"Only '{_expectedType}'",
            UseMnemonic = false,
            AutoSize = true,
            Checked = true,
            Anchor = AnchorStyles.Left,
            AccessibleName = $"Filter candidates to type {_expectedType}",
            Margin = new Padding(0, 6, 10, 6)
        };
        _onlyMatchingCheck.CheckedChanged += (_, _) => ReloadCandidates();
        _toolTip.SetLocalizedToolTip(_onlyMatchingCheck, "Filter the list to compatible object types. Uncheck to show all types.");
        _onlyMatchingCheck.Enabled = !IsSceneSourceSelected();

        _searchBox = new TextBox
        {
            Dock = DockStyle.Fill,
            PlaceholderText = "Search by name, type, or file...",
            AccessibleName = "Search candidates",
            Margin = new Padding(0, 2, 0, 4)
        };
        _searchBox.TextChanged += (_, _) => RenderList();

        filterBar.Controls.Add(_sourceBox, 0, 0);
        filterBar.Controls.Add(_onlyMatchingCheck, 1, 0);
        filterBar.Controls.Add(searchLabel, 2, 0);
        filterBar.Controls.Add(_searchBox, 3, 0);

        _hintLabel = new Label
        {
            Tag = "MutedLabel",
            UseMnemonic = false,
            Dock = DockStyle.Fill,
            AutoEllipsis = true,
            Height = 34,
            TextAlign = ContentAlignment.MiddleLeft,
            Margin = new Padding(0, 0, 0, 2)
        };

        _listBox = new ListBox
        {
            Dock = DockStyle.Fill,
            IntegralHeight = false,
            HorizontalScrollbar = true,
            AccessibleName = "Available object references",
            Margin = new Padding(0, 0, 0, 6)
        };
        _validationLabel = new Label
        {
            Tag = "NoticeBanner",
            UseMnemonic = false,
            Dock = DockStyle.Fill,
            AutoSize = true,
            MaximumSize = new Size(670, 0),
            Padding = new Padding(6, 4, 6, 4),
            Margin = new Padding(0, 0, 0, 6),
            Visible = false
        };

        var footer = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            AutoSize = true,
            ColumnCount = 2,
            RowCount = 1,
            Margin = new Padding(0)
        };
        footer.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
        footer.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        footer.RowStyles.Add(new RowStyle(SizeType.AutoSize));

        _countLabel = new Label
        {
            Tag = "MutedLabel",
            AutoSize = true,
            Anchor = AnchorStyles.Left,
            Margin = new Padding(2, 10, 0, 0)
        };
        footer.Controls.Add(_countLabel, 0, 0);

        var btnBar = new FlowLayoutPanel
        {
            FlowDirection = FlowDirection.RightToLeft,
            WrapContents = false,
            AutoSize = true,
            Anchor = AnchorStyles.Right,
            Margin = new Padding(0)
        };
        _cancelBtn = new Button
        {
            Text = "Cancel",
            Width = 92,
            Height = 30,
            DialogResult = DialogResult.Cancel,
            AccessibleName = "Cancel",
            Margin = new Padding(8, 0, 0, 0)
        };
        _assignBtn = new Button
        {
            Text = "Assign",
            Width = 108,
            Height = 30,
            Tag = "PrimaryAccent",
            Enabled = false,
            AccessibleName = $"Assign selected object to {_expectedType} field",
            Margin = new Padding(0)
        };
        _assignBtn.Click += (_, _) => AcceptSelection();
        btnBar.Controls.Add(_cancelBtn);
        btnBar.Controls.Add(_assignBtn);
        footer.Controls.Add(btnBar, 1, 0);

        root.Controls.Add(header, 0, 0);
        root.Controls.Add(filterBar, 0, 1);
        root.Controls.Add(_hintLabel, 0, 2);
        root.Controls.Add(_listBox, 0, 3);
        root.Controls.Add(_validationLabel, 0, 4);
        root.Controls.Add(footer, 0, 5);
        Controls.Add(root);

        _sourceBox.SelectedIndexChanged += (_, _) =>
        {
            _onlyMatchingCheck.Enabled = !IsSceneSourceSelected();
            ReloadCandidates();
        };
        _listBox.SelectedIndexChanged += (_, _) =>
        {
            _validationLabel.Visible = false;
            UpdateFooterState();
        };
        _listBox.DoubleClick += (_, _) =>
        {
            if (_assignBtn.Enabled)
                AcceptSelection();
        };

        AcceptButton = _assignBtn;
        CancelButton = _cancelBtn;

        _baseHintText = ScriptFieldService.PrefersAssetCandidates(_expectedType)
            ? $"Choose a matching {_expectedType} asset from open or loaded files."
            : (_expectedType is "GameObject" or "Object"
                ? "Pick a GameObject from the scene or switch to Assets to choose from all open files."
                : $"Pick a GameObject that has a '{_expectedType}' component (that component is assigned automatically), or switch to Assets to pick an exact asset.");
        _toolTip.SetLocalizedToolTip(_onlyMatchingCheck, $"Filter Assets list to '{_expectedType}'. For Scene GameObjects all GameObjects are shown and matched on Assign.");

        ReloadCandidates();
        ThemeManager.ApplyTheme(this);
        Shown += (_, _) =>
        {
            _searchBox.Focus();
        };
    }

    private bool IsSceneSourceSelected() => _sourceBox.SelectedIndex <= 0;

    private void ReloadCandidates()
    {
        bool assets = !IsSceneSourceSelected();
        bool onlyMatching = _onlyMatchingCheck.Checked;
        var key = (assets, onlyMatching);

        if (!_candidateCache.TryGetValue(key, out var list))
        {
            Cursor = Cursors.WaitCursor;
            try
            {
                list = ScriptFieldService.BuildReferenceCandidates(
                    _service,
                    _sceneObjects,
                    _openDocs,
                    _expectedType,
                    assets ? ScriptCandidateSource.Assets : ScriptCandidateSource.SceneGameObjects,
                    onlyMatching);
                _candidateCache[key] = list;
            }
            finally
            {
                Cursor = Cursors.Default;
            }
        }

        RenderList();
    }

    private void RenderList()
    {
        bool assets = !IsSceneSourceSelected();
        var key = (assets, _onlyMatchingCheck.Checked);
        var sourceList = _candidateCache.TryGetValue(key, out var cached)
            ? cached
            : new List<ScriptReferenceCandidate>();

        string query = _searchBox.Text.Trim();
        var prevSelected = (_listBox.SelectedItem as CandidateRow)?.Candidate;

        _listBox.BeginUpdate();
        try
        {
            _listBox.Items.Clear();
            int restoreIndex = -1;
            foreach (var c in sourceList)
            {
                if (query.Length > 0 && !c.Label.Contains(query, StringComparison.OrdinalIgnoreCase))
                    continue;
                int idx = _listBox.Items.Add(new CandidateRow(c));
                if (prevSelected != null && ReferenceEquals(prevSelected, c))
                    restoreIndex = idx;
            }

            if (restoreIndex >= 0)
                _listBox.SelectedIndex = restoreIndex;
            else if (_listBox.Items.Count > 0)
                _listBox.SelectedIndex = 0;

            _hintLabel.Text = _listBox.Items.Count == 0
                ? (query.Length > 0
                    ? $"No matches for '{query}' with the current filter. Clear search or uncheck 'Only {_expectedType}'."
                    : $"No candidates of type '{_expectedType}' found. Switch source or uncheck 'Only {_expectedType}'.")
                : _baseHintText;
            _toolTip.SetLocalizedToolTip(_hintLabel, _listBox.Items.Count == 0 ? _hintLabel.Text : string.Empty);
        }
        finally
        {
            _listBox.EndUpdate();
        }

        UpdateFooterState();
    }

    private void UpdateFooterState()
    {
        bool hasSelection = _listBox.SelectedItem is CandidateRow;
        _assignBtn.Enabled = hasSelection;
        int total = 0;
        bool assets = !IsSceneSourceSelected();
        if (_candidateCache.TryGetValue((assets, _onlyMatchingCheck.Checked), out var list))
            total = list.Count;
        _countLabel.Text = total > 0 ? $"{_listBox.Items.Count} shown / {total} total" : "0 items";
    }

    private void AcceptSelection()
    {
        if (_listBox.SelectedItem is not CandidateRow row)
            return;

        var c = row.Candidate;
        if (c.Kind == "GameObject")
        {
            if (!ScriptFieldService.ResolveGameObjectForExpectedType(
                    _service, c.Doc, c.PathId, _expectedType,
                    out var resolvedDoc, out long resolvedPathId, out string? error))
            {
                DialogResult = DialogResult.None;
                ShowValidation(error ?? "This GameObject cannot be assigned to the field.");
                return;
            }

            TargetDoc = resolvedDoc;
            TargetPathId = resolvedPathId;
        }
        else
        {
            TargetDoc = c.Doc;
            TargetPathId = c.PathId;
        }

        SelectedCandidate = c;
        DialogResult = DialogResult.OK;
        Close();
    }

    private void ShowValidation(string message)
    {
        _validationLabel.Text = message;
        _validationLabel.Visible = true;
        ThemeManager.ApplyTheme(_validationLabel);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
            _toolTip.Dispose();
        base.Dispose(disposing);
    }

    private sealed record CandidateRow(ScriptReferenceCandidate Candidate)
    {
        public override string ToString() => Candidate.Label;
    }
}
