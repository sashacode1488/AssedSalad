using System.Diagnostics;
using System.Globalization;
using System.Text;
using AssetsTools.NET.Texture;
using AssetSalad.App.Dialogs;
using AssetSalad.App.Services;
using AssetSalad.Core.Models;
using AssetSalad.Core.Services;

namespace AssetSalad.App.Controls;

/// <summary>
/// Self-contained context-aware viewer and editor for a single open Unity .assets document.
/// </summary>
internal sealed class DocumentWorkspaceControl : UserControl
{
    private readonly AssetsFileService _service;
    private readonly SplitContainer _splitContainer;
    private readonly TextBox _searchBox;
    private readonly System.Windows.Forms.Timer _searchTimer;
    private readonly ComboBox _typeFilterBox;
    private readonly ThemedDataGridView _assetListView;
    private bool _suppressSelectionEvents;
    private int _sortColumnIndex = -1;
    private SortOrder _sortOrder = SortOrder.None;

    private readonly Label _assetHeaderLabel;
    private readonly Button _exportAssetButton;
    private readonly Button _revertAssetButton;
    private readonly CheckBox _advancedToggle;
    private readonly Panel _contentHost;

    // 1. Empty state
    private readonly Panel _emptySelectionPanel;

    // 2. Texture2D
    private readonly Panel _texturePanel;
    private readonly PictureBox _texturePictureBox;
    private readonly Label _textureInfoLabel;
    private readonly Button _replaceTextureButton;
    private readonly ComboBox _texFormatCombo;
    private readonly Button _exportPngButton;
    private byte[]? _currentTexturePng;
    private int _textureLoadVersion;
    private ComboBox _texBgCombo = null!;
    private ComboBox _spriteBgCombo = null!;
    private Bitmap? _checkerTile;
    private static int _sharedPreviewBgMode;

    // 3. Sprite
    private readonly Panel _spritePanel;
    private readonly PictureBox _spritePictureBox;
    private readonly Label _spriteInfoLabel;
    private readonly Button _exportSpritePngButton;
    private readonly Button _replaceSpriteButton;
    private readonly ComboBox _spriteFormatCombo;
    private readonly Button _openSpriteTextureButton;
    private SpriteInfo? _currentSpriteInfo;

    // 4. AudioClip
    private readonly Panel _audioPanel;
    private readonly AudioPlayerControl _audioPlayer;
    private readonly Button _replaceAudioButton;
    private readonly Button _exportWavButton;
    private readonly Button _exportFsbButton;
    private byte[]? _currentAudioWav;
    private byte[]? _currentAudioRaw;
    private string _currentAudioRawExt = ".fsb";
    private int _audioLoadVersion;

    // 5. Mesh
    private readonly Panel _meshPanel;
    private readonly MeshPreviewControl _meshPreviewControl;
    private readonly Label _meshInfoLabel;
    private readonly Button _exportObjButton;
    private readonly Button _importObjButton;

    // 6. TextAsset
    private readonly Panel _textPanel;
    private readonly TextBox _textEditorBox;
    private readonly Button _applyTextButton;
    private readonly Button _importTextButton;
    private readonly Button _exportTextButton;

    // 7. Material
    private readonly Panel _materialPanel;
    private readonly TextBox _matKeywordsBox;
    private readonly Button _matApplyButton;
    private readonly ThemedListView _matTexturesList;
    private readonly Button _matOpenTextureButton;
    private readonly Button _matSwapTextureButton;
    private Button _matReplaceImageButton = null!;
    private readonly FlowLayoutPanel _matColorsFlow;
    private readonly DataGridView _matFloatsGrid;
    private readonly Dictionary<string, (float R, float G, float B, float A)> _matColorEdits = new();

    // 8. AnimationClip
    private readonly Panel _animPanel;
    private readonly Label _animSummaryLabel;
    private readonly TextBox _animSampleRateBox;
    private readonly TextBox _animWrapModeBox;
    private readonly CheckBox _animLoopCheck;
    private readonly Button _animApplyButton;
    private readonly Button _animExportJsonButton;
    private string _currentAnimJson = string.Empty;

    // 9. GameObject
    private readonly Panel _gameObjectPanel;
    private readonly TextBox _goNameBox;
    private readonly CheckBox _goActiveCheck;
    private readonly TextBox _goLayerBox;
    private readonly TextBox _goTagBox;
    private readonly Button _goApplyButton;
    private readonly ThemedListView _goComponentsList;
    private readonly Button _goOpenComponentButton;
    private Button _goAddComponentButton = null!;
    private Button _goRemoveComponentButton = null!;
    private TableLayoutPanel _goLeftCol = null!;
    private TableLayoutPanel _goHierarchySection = null!;
    private Label _goHierarchyLabel = null!;
    private TreeView _goHierarchyTree = null!;
    private Button _goOpenChildButton = null!;
    private readonly MeshPreviewControl _goPreviewMesh;
    private readonly PictureBox _goPreviewPicture;
    private readonly ParticlePreviewControl _goPreviewParticle;
    private readonly Label _goPreviewInfoLabel;
    private readonly Label _goPreviewEmptyLabel;
    private readonly TextBox[] _goPosBoxes = new TextBox[3];
    private readonly TextBox[] _goRotEulerBoxes = new TextBox[3];
    private readonly TextBox[] _goScaleBoxes = new TextBox[3];
    private Control _goTransformRow = null!;
    private long _currentGoTransformPathId;
    private bool _goTransformDirty;
    private bool _suppressGoTransformEvents;
    private Button _goOpenIn3DBtn = null!;
    private Button _goEditMenuBtn = null!;
    private ToolStripMenuItem _goChangeMeshItem = null!;
    private ToolStripMenuItem _goChangeMatItem = null!;
    private ToolStripMenuItem _goReplaceTexItem = null!;
    private Button _goDuplicateBtn = null!;
    private Button _goViewScriptBtn = null!;
    private ThemedTabControl _goRightTabs = null!;
    private TabPage _goScriptsTab = null!;
    private ComboBox _goScriptSelector = null!;
    private CheckBox _goIncludeChildScriptsCheck = null!;
    private Button _goOpenScriptCompBtn = null!;
    private Button _goCopyScriptBtn = null!;
    private Label _goScriptInfoLabel = null!;
    private TextBox _goScriptCodeBox = null!;
    private List<GameObjectScriptAttachment> _goScripts = new();
    private int _goScriptLoadVersion;

    // 10. Transform / RectTransform
    private readonly Panel _transformPanel;
    private readonly TextBox[] _trPosBoxes = new TextBox[3];
    private readonly TextBox[] _trEulerBoxes = new TextBox[3];
    private readonly TextBox[] _trRotBoxes = new TextBox[4];
    private readonly TextBox[] _trScaleBoxes = new TextBox[3];
    private bool _suppressTrSync;
    private readonly Label _trInfoLabel;
    private readonly Button _trApplyButton;
    private readonly Button _trOpenGoButton;
    private long _currentTransformGoPathId;

    // 11. Shader
    private readonly Panel _shaderPanel;
    private readonly TextBox _shaderSummaryBox;
    private readonly Button _shaderExportBtn;

    // 12. Font
    private readonly Panel _fontPanel;
    private readonly Label _fontInfoLabel;
    private readonly Button _fontExportBtn;
    private readonly Button _fontReplaceBtn;
    private FontInfo? _currentFontInfo;
    private byte[]? _currentFontBytes;

    // 13. VideoClip
    private readonly Panel _videoPanel;
    private readonly Label _videoInfoLabel;
    private readonly Button _videoPlayBtn;
    private readonly Button _videoExportBtn;
    private readonly Button _videoReplaceBtn;
    private VideoClipInfo? _currentVideoInfo;
    private byte[]? _currentVideoBytes;

    // 14. ParticleSystem
    private readonly Panel _particlePanel;
    private readonly ParticlePreviewControl _particlePreviewControl;
    private readonly Label _particleInfoLabel;

    // 13. Advanced (Properties / Raw Hex)
    private readonly Panel _advancedPanel;
    private readonly ThemedTabControl _advancedTabs;
    private readonly TabPage _propsTab;
    private readonly TabPage _hexTab;
    private readonly TabPage _scriptTab;
    private readonly Label _scriptInfoLabel;
    private readonly TextBox _scriptCodeBox;
    private Button _copyScriptButton = null!;
    private bool _scriptLoadedForCurrent;
    private readonly ToolStripMenuItem _ctxExport;
    private readonly ToolStripMenuItem _ctxExportJson;
    private readonly ToolStripMenuItem _ctxImportJson;
    private readonly ToolStripMenuItem _ctxClone;
    private readonly ToolStripMenuItem _ctxRevert;
    private readonly ToolStripMenuItem _ctxExportRaw;
    private readonly ToolStripMenuItem _ctxImportRaw;
    private readonly ToolStripMenuItem _ctxRemove;
    private readonly Label _schemaNoticeLabel;
    private readonly TreeView _propertyTree;
    private readonly Label _selectedFieldLabel;
    private readonly TextBox _fieldValueBox;
    private readonly Button _applyFieldButton;
    private readonly Button _addArrayItemButton;
    private readonly Button _removeArrayItemButton;
    private readonly Button _jumpPptrButton;
    private readonly TextBox _hexBox;
    private readonly Button _exportRawButton;
    private readonly Button _importRawButton;
    private readonly Button _exportJsonButton;
    private readonly Button _importJsonButton;
    private readonly Button _removeAssetButton;

    private AssetEntry? _selectedEntry;
    private AssetPropertyNode? _selectedPropertyNode;
    private AssetPropertyNode? _selectedArrayNode;
    private int _selectedArrayElementIndex = -1;
    private int[]? _pendingPropertyPath;
    private (int FileId, long PathId)? _selectedPptrTarget;
    private const string GameObjectWithMeshFilter = "GameObject (With Mesh)";
    private const string PrefabsFilterLabel = "Prefabs (Roots)";
    private const string RootHierarchiesFilterLabel = "Roots (Hierarchy)";
    private readonly List<AssetEntry> _filteredEntries = new();
    private HashSet<long>? _gameObjectsWithMeshCache;
    private HashSet<long>? _rootGameObjectsCache;
    private bool _isPrefabContainerDoc;
    private bool _suppressFilterEvents;
    private Control? _activeDedicatedPanel;
    private bool _propsLoadedForCurrent;
    private bool _hexLoadedForCurrent;

    public OpenAssetsDocument Document { get; }
    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    public Func<IReadOnlyList<OpenAssetsDocument>>? GetOpenDocuments { get; set; }
    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    public Action<OpenAssetsDocument>? ExternalDocumentModified { get; set; }
    public AssetEntry? SelectedEntry => _selectedEntry;
    public IReadOnlyList<AssetEntry> FilteredEntries => _filteredEntries;
    public bool IsFiltered => _filteredEntries.Count < Document.Entries.Count;
    public string ActiveFilterLabel
    {
        get
        {
            string type = _typeFilterBox.SelectedItem?.ToString() ?? "All";
            string query = _searchBox.Text.Trim();
            if (string.IsNullOrEmpty(query))
                return type;
            return type == "All" ? $"\"{query}\"" : $"{type}: \"{query}\"";
        }
    }

    public event EventHandler? DocumentChanged;
    public event EventHandler? FilterChanged;
    public event EventHandler<(OpenAssetsDocument Doc, long PathId)>? NavigateToAssetRequested;
    public event Action<OpenAssetsDocument, long, string>? OpenPrefabInViewerRequested;

    public DocumentWorkspaceControl(AssetsFileService service, OpenAssetsDocument document)
    {
        _service = service;
        Document = document;
        Dock = DockStyle.Fill;

        _splitContainer = new SplitContainer
        {
            Dock = DockStyle.Fill,
            Orientation = Orientation.Vertical
        };
        bool initialSplitApplied = false;
        _splitContainer.SizeChanged += (_, _) =>
        {
            if (initialSplitApplied || _splitContainer.Width < 700)
                return;
            initialSplitApplied = true;
            _splitContainer.Panel1MinSize = 240;
            _splitContainer.Panel2MinSize = 360;
            int desired = Math.Clamp(360, _splitContainer.Panel1MinSize, _splitContainer.Width - _splitContainer.Panel2MinSize);
            _splitContainer.SplitterDistance = desired;
        };

        // --- LEFT PANE ---
        var leftLayout = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 1,
            RowCount = 2
        };
        leftLayout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        leftLayout.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));

        var filterBar = new TableLayoutPanel
        {
            Dock = DockStyle.Top,
            ColumnCount = 2,
            RowCount = 1,
            AutoSize = true,
            Padding = new Padding(4)
        };
        filterBar.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 58F));
        filterBar.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 42F));

        _searchBox = new TextBox
        {
            Dock = DockStyle.Fill,
            PlaceholderText = "Search..."
        };
        _searchTimer = new System.Windows.Forms.Timer { Interval = 120 };
        _searchTimer.Tick += (_, _) =>
        {
            _searchTimer.Stop();
            PopulateAssetList();
        };
        _searchBox.TextChanged += (_, _) =>
        {
            _searchTimer.Stop();
            _searchTimer.Start();
        };

        _typeFilterBox = new ComboBox
        {
            Dock = DockStyle.Fill,
            DropDownStyle = ComboBoxStyle.DropDownList
        };
        _typeFilterBox.SelectedIndexChanged += (_, _) =>
        {
            if (!_suppressFilterEvents)
                PopulateAssetList();
        };

        filterBar.Controls.Add(_searchBox, 0, 0);
        filterBar.Controls.Add(_typeFilterBox, 1, 0);

        _assetListView = new ThemedDataGridView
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
        _assetListView.RowTemplate.Height = 22;
        _assetListView.Columns.Add(new DataGridViewTextBoxColumn
        {
            Name = "Name",
            HeaderText = "Name",
            AutoSizeMode = DataGridViewAutoSizeColumnMode.Fill,
            FillWeight = 100F,
            MinimumWidth = 120,
            SortMode = DataGridViewColumnSortMode.Programmatic
        });
        _assetListView.Columns.Add(new DataGridViewTextBoxColumn
        {
            Name = "Type",
            HeaderText = "Type",
            Width = 105,
            MinimumWidth = 70,
            SortMode = DataGridViewColumnSortMode.Programmatic
        });
        _assetListView.Columns.Add(new DataGridViewTextBoxColumn
        {
            Name = "Size",
            HeaderText = "Size",
            Width = 86,
            MinimumWidth = 68,
            SortMode = DataGridViewColumnSortMode.Programmatic,
            DefaultCellStyle = new DataGridViewCellStyle { Alignment = DataGridViewContentAlignment.MiddleRight }
        });
        _assetListView.ColumnHeaderMouseClick += (_, e) => OnAssetColumnHeaderClick(e.ColumnIndex);
        _assetListView.CellValueNeeded += (_, e) =>
        {
            if (e.RowIndex < 0 || e.RowIndex >= _filteredEntries.Count)
                return;
            var entry = _filteredEntries[e.RowIndex];
            e.Value = e.ColumnIndex switch
            {
                0 => FormatListDisplayName(entry),
                1 => entry.TypeName,
                2 => entry.IsStreamed ? $"{FormatByteSize(entry.EffectiveSize)}*" : FormatByteSize(entry.EffectiveSize),
                _ => string.Empty
            };
        };
        _assetListView.CellFormatting += (_, e) =>
        {
            if (e.RowIndex < 0 || e.RowIndex >= _filteredEntries.Count || e.CellStyle == null)
                return;
            var entry = _filteredEntries[e.RowIndex];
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
        _assetListView.CellMouseDown += (_, e) =>
        {
            if (e.Button == MouseButtons.Right && e.RowIndex >= 0 && e.RowIndex < _assetListView.RowCount)
            {
                if (!_assetListView.Rows[e.RowIndex].Selected)
                {
                    _assetListView.ClearSelection();
                    _assetListView.Rows[e.RowIndex].Selected = true;
                    _assetListView.CurrentCell = _assetListView.Rows[e.RowIndex].Cells[0];
                }
            }
        };
        _assetListView.SelectionChanged += (_, _) =>
        {
            if (!_suppressSelectionEvents)
                OnAssetSelected();
        };
        _assetListView.CellClick += (_, e) =>
        {
            if (e.RowIndex >= 0 && e.RowIndex < _filteredEntries.Count)
            {
                var clicked = _filteredEntries[e.RowIndex];
                if (_selectedEntry == null || _selectedEntry.PathId != clicked.PathId)
                    OnAssetSelected();
            }
        };
        var listContextMenu = new ContextMenuStrip();
        var ctxCopyName = new ToolStripMenuItem("Copy Name", null, (_, _) =>
        {
            var sel = GetSelectedEntries();
            if (sel.Count > 0)
                SafeClipboard.SetText(string.Join(Environment.NewLine, sel.Select(e => e.Name)), this);
        });
        var ctxCopyPathId = new ToolStripMenuItem("Copy PathID", null, (_, _) =>
        {
            var sel = GetSelectedEntries();
            if (sel.Count > 0)
                SafeClipboard.SetText(string.Join(Environment.NewLine, sel.Select(e => e.PathId.ToString(CultureInfo.InvariantCulture))), this);
        });
        var ctxCopyType = new ToolStripMenuItem("Copy Type", null, (_, _) =>
        {
            var sel = GetSelectedEntries();
            if (sel.Count > 0)
                SafeClipboard.SetText(string.Join(Environment.NewLine, sel.Select(e => e.TypeName)), this);
        });
        var ctxCopyText = new ToolStripMenuItem("Copy Text", null, (_, _) =>
        {
            if (_selectedEntry != null && _service.TryGetTextAssetContent(Document, _selectedEntry.PathId, out string text))
                SafeClipboard.SetText(text, this);
        });
        _ctxExport = new ToolStripMenuItem("Export...", null, (_, _) =>
        {
            var sel = GetSelectedEntries();
            if (sel.Count > 1) ExportSelectedBatch(sel);
            else ExportSelectedAssetSmart();
        });
        _ctxExportJson = new ToolStripMenuItem("Export JSON...", null, (_, _) => ExportSelectedJson());
        _ctxImportJson = new ToolStripMenuItem("Import JSON...", null, (_, _) => ImportSelectedJson());
        _ctxClone = new ToolStripMenuItem("Clone Asset", null, (_, _) => CloneSelectedAsset());
        _ctxRevert = new ToolStripMenuItem("Revert Asset", null, (_, _) =>
        {
            var sel = GetSelectedEntries();
            if (sel.Count > 1) RevertSelectedBatch(sel);
            else RevertSelectedAsset();
        });
        _ctxExportRaw = new ToolStripMenuItem("Export Raw (.bin)...", null, (_, _) => ExportSelectedRaw());
        _ctxImportRaw = new ToolStripMenuItem("Import Raw (.bin)...", null, (_, _) => ImportSelectedRaw());
        _ctxRemove = new ToolStripMenuItem("Mark Removed", null, (_, _) =>
        {
            var sel = GetSelectedEntries();
            if (sel.Count > 1) MarkSelectedRemovedBatch(sel);
            else MarkSelectedRemoved();
        });
        listContextMenu.Items.AddRange(new ToolStripItem[]
        {
            ctxCopyName,
            ctxCopyPathId,
            ctxCopyType,
            ctxCopyText,
            new ToolStripSeparator(),
            _ctxExport,
            new ToolStripSeparator(),
            _ctxExportJson,
            _ctxImportJson,
            new ToolStripSeparator(),
            _ctxClone,
            _ctxRevert,
            new ToolStripSeparator(),
            _ctxExportRaw,
            _ctxImportRaw,
            new ToolStripSeparator(),
            _ctxRemove
        });
        listContextMenu.Opening += (_, e) =>
        {
            var sel = GetSelectedEntries();
            bool has = sel.Count > 0;
            bool single = sel.Count == 1;
            bool editable = single && !sel[0].IsRemoved;
            bool anyModifiedOrRemoved = sel.Any(x => x.IsModified || x.IsRemoved);
            bool anyRemovable = sel.Any(x => !x.IsRemoved);

            ctxCopyType.Text = Localization.T("ctx_copy_type");
            ctxCopyText.Text = Localization.T("ctx_copy_text");
            ctxCopyName.Enabled = has;
            ctxCopyName.Text = sel.Count > 1 ? Localization.Format("ctx_copy_names", sel.Count) : Localization.T("ctx_copy_name");
            ctxCopyPathId.Enabled = has;
            ctxCopyPathId.Text = sel.Count > 1 ? Localization.Format("ctx_copy_pathids", sel.Count) : Localization.T("ctx_copy_pathid");
            ctxCopyType.Enabled = has;
            ctxCopyText.Visible = single && string.Equals(sel[0].TypeName, "TextAsset", StringComparison.OrdinalIgnoreCase);
            ctxCopyText.Enabled = ctxCopyText.Visible;

            _ctxExport.Enabled = has;
            _ctxExport.Text = sel.Count > 1 ? Localization.Format("ws_export_selected", sel.Count) : Localization.T("ws_export");
            _ctxExportJson.Enabled = single;
            _ctxImportJson.Enabled = editable;
            _ctxClone.Enabled = editable;
            _ctxRevert.Enabled = anyModifiedOrRemoved;
            _ctxRevert.Text = sel.Count > 1 ? Localization.Format("ctx_revert_selected", sel.Count(x => x.IsModified || x.IsRemoved)) : Localization.T("ctx_revert");
            _ctxExportRaw.Enabled = single;
            _ctxImportRaw.Enabled = editable;
            _ctxRemove.Enabled = anyRemovable;
            _ctxRemove.Text = sel.Count > 1 ? Localization.Format("ctx_remove_selected", sel.Count(x => !x.IsRemoved)) : Localization.T("ctx_remove");
            if (!has) e.Cancel = true;
        };
        _assetListView.ContextMenuStrip = listContextMenu;

        leftLayout.Controls.Add(filterBar, 0, 0);
        leftLayout.Controls.Add(_assetListView, 0, 1);
        _splitContainer.Panel1.Controls.Add(leftLayout);

        // --- RIGHT PANE ---
        var rightLayout = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 1,
            RowCount = 2
        };
        rightLayout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        rightLayout.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));

        var headerBar = new TableLayoutPanel
        {
            Dock = DockStyle.Top,
            ColumnCount = 4,
            RowCount = 1,
            Padding = new Padding(10, 6, 10, 6),
            AutoSize = true,
            Tag = "HeaderBar"
        };
        headerBar.Paint += (_, e) =>
        {
            using var pen = new Pen(ThemeManager.Palette.Border);
            int y = headerBar.Height - 1;
            e.Graphics.DrawLine(pen, 0, y, headerBar.Width, y);
        };
        headerBar.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
        headerBar.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        headerBar.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        headerBar.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));

        _assetHeaderLabel = new Label
        {
            Dock = DockStyle.Fill,
            Font = new Font("Segoe UI", 9.5F, FontStyle.Bold),
            Text = "Select an asset from the list",
            TextAlign = ContentAlignment.MiddleLeft,
            AutoSize = true
        };

        _exportAssetButton = new Button
        {
            Text = "Export...",
            AutoSize = true,
            Enabled = false,
            Padding = new Padding(6, 2, 6, 2),
            Margin = new Padding(0, 0, 6, 0),
            Anchor = AnchorStyles.Right
        };
        _exportAssetButton.Click += (_, _) => ExportSelectedAssetSmart();

        _revertAssetButton = new Button
        {
            Text = "Revert",
            AutoSize = true,
            Visible = false,
            Padding = new Padding(6, 2, 6, 2),
            Margin = new Padding(0, 0, 6, 0),
            Anchor = AnchorStyles.Right
        };
        _revertAssetButton.Click += (_, _) => RevertSelectedAsset();

        _advancedToggle = new CheckBox
        {
            Appearance = Appearance.Button,
            Text = "Inspector / Hex",
            TextAlign = ContentAlignment.MiddleCenter,
            AutoSize = false,
            Width = 132,
            Height = 26,
            Enabled = false,
            Anchor = AnchorStyles.Right,
            Tag = "ToggleButton"
        };
        _advancedToggle.CheckedChanged += (_, _) => OnAdvancedToggleChanged();

        headerBar.Controls.Add(_assetHeaderLabel, 0, 0);
        headerBar.Controls.Add(_exportAssetButton, 1, 0);
        headerBar.Controls.Add(_revertAssetButton, 2, 0);
        headerBar.Controls.Add(_advancedToggle, 3, 0);

        _contentHost = new Panel { Dock = DockStyle.Fill };

        _emptySelectionPanel = BuildEmptySelectionPanel();
        (_texturePanel, _texturePictureBox, _textureInfoLabel, _replaceTextureButton, _texFormatCombo, _exportPngButton) = BuildTexturePanel();
        (_spritePanel, _spritePictureBox, _spriteInfoLabel, _replaceSpriteButton, _spriteFormatCombo, _exportSpritePngButton, _openSpriteTextureButton) = BuildSpritePanel();
        (_audioPanel, _audioPlayer, _replaceAudioButton, _exportWavButton, _exportFsbButton) = BuildAudioPanel();
        (_meshPanel, _meshPreviewControl, _meshInfoLabel, _importObjButton, _exportObjButton) = BuildMeshPanel();
        (_textPanel, _textEditorBox, _applyTextButton, _importTextButton, _exportTextButton) = BuildTextPanel();
        (_materialPanel, _matKeywordsBox, _matApplyButton, _matTexturesList, _matOpenTextureButton, _matSwapTextureButton, _matColorsFlow, _matFloatsGrid) = BuildMaterialPanel();
        (_animPanel, _animSummaryLabel, _animSampleRateBox, _animWrapModeBox, _animLoopCheck, _animApplyButton, _animExportJsonButton) = BuildAnimationPanel();
        (_gameObjectPanel, _goNameBox, _goActiveCheck, _goLayerBox, _goTagBox, _goApplyButton, _goComponentsList, _goOpenComponentButton, _goPreviewMesh, _goPreviewPicture, _goPreviewParticle, _goPreviewInfoLabel, _goPreviewEmptyLabel) = BuildGameObjectPanel();
        _transformPanel = BuildTransformPanel(out _trInfoLabel, out _trApplyButton, out _trOpenGoButton);
        (_shaderPanel, _shaderSummaryBox, _shaderExportBtn) = BuildShaderPanel();
        (_fontPanel, _fontInfoLabel, _fontExportBtn, _fontReplaceBtn) = BuildFontPanel();
        (_videoPanel, _videoInfoLabel, _videoPlayBtn, _videoExportBtn, _videoReplaceBtn) = BuildVideoPanel();
        (_particlePanel, _particlePreviewControl, _particleInfoLabel) = BuildParticlePanel();
        (_advancedPanel, _advancedTabs, _propsTab, _hexTab, _schemaNoticeLabel, _propertyTree, _selectedFieldLabel, _fieldValueBox, _applyFieldButton, _addArrayItemButton, _removeArrayItemButton, _jumpPptrButton, _hexBox, _exportRawButton, _importRawButton, _exportJsonButton, _importJsonButton, _removeAssetButton) = BuildAdvancedPanel(out _scriptTab, out _scriptInfoLabel, out _scriptCodeBox);

        _contentHost.Controls.AddRange(new Control[]
        {
            _emptySelectionPanel,
            _texturePanel,
            _spritePanel,
            _audioPanel,
            _meshPanel,
            _textPanel,
            _materialPanel,
            _animPanel,
            _gameObjectPanel,
            _transformPanel,
            _shaderPanel,
            _fontPanel,
            _videoPanel,
            _particlePanel,
            _advancedPanel
        });

        rightLayout.Controls.Add(headerBar, 0, 0);
        rightLayout.Controls.Add(_contentHost, 0, 1);
        _splitContainer.Panel2.Controls.Add(rightLayout);

        Controls.Add(_splitContainer);

        ShowContentPanel(_emptySelectionPanel);
        RefreshTypeFilterOptions();
        PopulateAssetList();
        ApplyPreviewBackdrop();
        ThemeManager.ApplyTheme(this);
        ThemeManager.ThemeChanged += OnThemeChanged;
        Localization.LanguageChanged += OnLanguageChanged;
        ApplyLanguage();
    }

    private void OnThemeChanged(object? sender, EventArgs e)
    {
        if (IsDisposed)
            return;
        ThemeManager.ApplyTheme(this);
        ApplyPreviewBackdrop();
        _assetListView.Invalidate();
    }

    private void OnLanguageChanged(object? sender, EventArgs e)
    {
        if (!IsDisposed)
            ApplyLanguage();
    }

    private void ApplyLanguage()
    {
        _searchBox.PlaceholderText = Localization.T("ws_search");
        if (_assetListView.Columns.Count >= 3)
        {
            _assetListView.Columns[0].HeaderText = Localization.T("col_name");
            _assetListView.Columns[1].HeaderText = Localization.T("col_type");
            _assetListView.Columns[2].HeaderText = Localization.T("col_size");
        }
        _exportAssetButton.Text = Localization.T("ws_export");
        _revertAssetButton.Text = Localization.T("ws_revert");
        _advancedToggle.Text = Localization.T("ws_inspector");
        if (_selectedEntry == null)
            _assetHeaderLabel.Text = Localization.T("ws_select_asset");

        _ctxExportJson.Text = Localization.T("menu_export_json").Replace("&", string.Empty);
        _ctxImportJson.Text = Localization.T("menu_import_json").Replace("&", string.Empty);
        _ctxClone.Text = Localization.T("menu_clone_asset").Replace("&", string.Empty);
        _ctxRevert.Text = Localization.T("menu_revert_asset").Replace("&", string.Empty);
        _ctxExportRaw.Text = Localization.T("menu_export_raw").Replace("&", string.Empty);
        _ctxImportRaw.Text = Localization.T("menu_import_raw").Replace("&", string.Empty);
        _ctxRemove.Text = Localization.T("menu_mark_removed").Replace("&", string.Empty);

        _propsTab.Text = Localization.T("tab_props");
        _hexTab.Text = Localization.T("tab_hex");
        _scriptTab.Text = Localization.T("tab_script");
        _copyScriptButton.Text = Localization.T("btn_copy_cs");
        _applyFieldButton.Text = Localization.T("btn_apply");
        _addArrayItemButton.Text = Localization.T("btn_add_item");
        _removeArrayItemButton.Text = Localization.T("btn_remove");
        _jumpPptrButton.Text = Localization.T("btn_jump_pptr");
        _exportRawButton.Text = Localization.T("btn_export_bin");
        _importRawButton.Text = Localization.T("btn_import_bin");
        _exportJsonButton.Text = Localization.T("btn_export_json");
        _importJsonButton.Text = Localization.T("btn_import_json");
        _removeAssetButton.Text = Localization.T("btn_mark_removed");
        if (!_scriptLoadedForCurrent)
            _scriptInfoLabel.Text = Localization.T("script_hint");

        _assetListView.Invalidate();
    }

    private void ApplyPreviewBackdrop()
    {
        int mode = Math.Clamp(_sharedPreviewBgMode, 0, 2);
        if (_texBgCombo != null && _texBgCombo.SelectedIndex != mode)
            _texBgCombo.SelectedIndex = mode;
        if (_spriteBgCombo != null && _spriteBgCombo.SelectedIndex != mode)
            _spriteBgCombo.SelectedIndex = mode;

        if (mode == 0 && _checkerTile == null)
        {
            _checkerTile = new Bitmap(16, 16);
            using var g = Graphics.FromImage(_checkerTile);
            using var dark = new SolidBrush(Color.FromArgb(108, 108, 108));
            using var light = new SolidBrush(Color.FromArgb(142, 142, 142));
            g.FillRectangle(dark, 0, 0, 16, 16);
            g.FillRectangle(light, 0, 0, 8, 8);
            g.FillRectangle(light, 8, 8, 8, 8);
        }

        void Apply(PictureBox box)
        {
            if (box == null) return;
            switch (mode)
            {
                case 1: // White
                    box.BackgroundImage = null;
                    box.BackColor = Color.White;
                    break;
                case 2: // Gray
                    box.BackgroundImage = null;
                    box.BackColor = Color.FromArgb(128, 128, 128);
                    break;
                default: // Checker (universal)
                    box.BackgroundImage = _checkerTile;
                    box.BackgroundImageLayout = ImageLayout.Tile;
                    box.BackColor = Color.FromArgb(108, 108, 108);
                    break;
            }
            box.Invalidate();
        }

        Apply(_texturePictureBox);
        Apply(_spritePictureBox);
    }

    private static Panel BuildEmptySelectionPanel()
    {
        var panel = new Panel { Dock = DockStyle.Fill, Visible = false };
        panel.Controls.Add(new Label
        {
            Dock = DockStyle.Fill,
            Text = "Select an asset from the list on the left",
            Font = new Font("Segoe UI", 10.5F),
            TextAlign = ContentAlignment.MiddleCenter,
            Tag = "MutedLabel"
        });
        return panel;
    }

    private (Panel panel, PictureBox pictureBox, Label infoLabel, Button replaceBtn, ComboBox formatCombo, Button exportBtn) BuildTexturePanel()
    {
        var panel = new Panel { Dock = DockStyle.Fill, Visible = false };
        var layout = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 1,
            RowCount = 2,
            Margin = Padding.Empty,
            Padding = Padding.Empty
        };
        layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));

        var bottomBar = new FlowLayoutPanel { Dock = DockStyle.Fill, AutoSize = true, Padding = new Padding(8) };

        var replaceBtn = new Button { Text = "Replace (PNG/JPG)...", AutoSize = true, Padding = new Padding(8, 3, 8, 3), Enabled = false };
        replaceBtn.Click += (_, _) => ReplaceTextureFromFile();
        var formatCombo = new ComboBox
        {
            DropDownStyle = ComboBoxStyle.DropDownList,
            Width = 85,
            Margin = new Padding(4, 4, 6, 0),
            Enabled = false
        };
        formatCombo.Items.AddRange(new object[] { "RGBA32", "DXT5", "DXT1" });
        formatCombo.SelectedIndex = 0;
        var exportBtn = new Button { Text = "Export PNG...", AutoSize = true, Padding = new Padding(8, 3, 8, 3), Enabled = false };
        exportBtn.Click += (_, _) => ExportTexturePng();
        var bgLabel = new Label { Text = "BG:", AutoSize = true, Margin = new Padding(10, 7, 2, 0), Tag = "MutedLabel" };
        _texBgCombo = new ComboBox
        {
            DropDownStyle = ComboBoxStyle.DropDownList,
            Width = 78,
            Margin = new Padding(0, 4, 6, 0)
        };
        _texBgCombo.Items.AddRange(new object[] { "Checker", "White", "Gray" });
        _texBgCombo.SelectedIndex = Math.Clamp(_sharedPreviewBgMode, 0, 2);
        _texBgCombo.SelectedIndexChanged += (_, _) =>
        {
            if (_sharedPreviewBgMode != _texBgCombo.SelectedIndex)
            {
                _sharedPreviewBgMode = _texBgCombo.SelectedIndex;
                ApplyPreviewBackdrop();
            }
        };
        var infoLabel = new Label { AutoSize = true, Margin = new Padding(6, 7, 4, 0) };
        bottomBar.Controls.AddRange(new Control[] { replaceBtn, formatCombo, exportBtn, bgLabel, _texBgCombo, infoLabel });

        var pictureBox = new PictureBox
        {
            Dock = DockStyle.Fill,
            SizeMode = PictureBoxSizeMode.Zoom,
            Margin = Padding.Empty
        };

        layout.Controls.Add(pictureBox, 0, 0);
        layout.Controls.Add(bottomBar, 0, 1);
        panel.Controls.Add(layout);
        return (panel, pictureBox, infoLabel, replaceBtn, formatCombo, exportBtn);
    }

    private (Panel panel, PictureBox pictureBox, Label infoLabel, Button replaceBtn, ComboBox formatCombo, Button exportBtn, Button openTexBtn) BuildSpritePanel()
    {
        var panel = new Panel { Dock = DockStyle.Fill, Visible = false };
        var layout = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 1,
            RowCount = 2,
            Margin = Padding.Empty,
            Padding = Padding.Empty
        };
        layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));

        var bottomBar = new FlowLayoutPanel { Dock = DockStyle.Fill, AutoSize = true, Padding = new Padding(8) };

        var replaceBtn = new Button { Text = "Replace Sprite...", AutoSize = true, Padding = new Padding(8, 3, 8, 3), Enabled = false };
        replaceBtn.Click += (_, _) => ReplaceCurrentSpriteFromFile();
        var formatCombo = new ComboBox
        {
            DropDownStyle = ComboBoxStyle.DropDownList,
            Width = 85,
            Margin = new Padding(4, 4, 6, 0),
            Enabled = false
        };
        formatCombo.Items.AddRange(new object[] { "RGBA32", "DXT5", "DXT1" });
        formatCombo.SelectedIndex = 0;
        var exportBtn = new Button { Text = "Export Sprite PNG...", AutoSize = true, Padding = new Padding(8, 3, 8, 3), Enabled = false };
        exportBtn.Click += (_, _) => ExportSpritePng();
        var openTexBtn = new Button { Text = "Open Source Texture", AutoSize = true, Padding = new Padding(8, 3, 8, 3), Enabled = false };
        openTexBtn.Click += (_, _) =>
        {
            if (_currentSpriteInfo != null && _currentSpriteInfo.TextureFileId == 0 && _currentSpriteInfo.TexturePathId != 0)
                SelectAssetByPathId(_currentSpriteInfo.TexturePathId);
        };
        var bgLabel = new Label { Text = "BG:", AutoSize = true, Margin = new Padding(10, 7, 2, 0), Tag = "MutedLabel" };
        _spriteBgCombo = new ComboBox
        {
            DropDownStyle = ComboBoxStyle.DropDownList,
            Width = 78,
            Margin = new Padding(0, 4, 6, 0)
        };
        _spriteBgCombo.Items.AddRange(new object[] { "Checker", "White", "Gray" });
        _spriteBgCombo.SelectedIndex = Math.Clamp(_sharedPreviewBgMode, 0, 2);
        _spriteBgCombo.SelectedIndexChanged += (_, _) =>
        {
            if (_sharedPreviewBgMode != _spriteBgCombo.SelectedIndex)
            {
                _sharedPreviewBgMode = _spriteBgCombo.SelectedIndex;
                ApplyPreviewBackdrop();
            }
        };
        var infoLabel = new Label { AutoSize = true, Margin = new Padding(6, 7, 4, 0) };
        bottomBar.Controls.AddRange(new Control[] { replaceBtn, formatCombo, exportBtn, openTexBtn, bgLabel, _spriteBgCombo, infoLabel });

        var pictureBox = new PictureBox
        {
            Dock = DockStyle.Fill,
            SizeMode = PictureBoxSizeMode.Zoom,
            Margin = Padding.Empty
        };

        layout.Controls.Add(pictureBox, 0, 0);
        layout.Controls.Add(bottomBar, 0, 1);
        panel.Controls.Add(layout);
        return (panel, pictureBox, infoLabel, replaceBtn, formatCombo, exportBtn, openTexBtn);
    }

    private (Panel panel, AudioPlayerControl player, Button replaceBtn, Button exportWavBtn, Button exportFsbBtn) BuildAudioPanel()
    {
        var panel = new Panel { Dock = DockStyle.Fill, Visible = false };
        var layout = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 1,
            RowCount = 3,
            Padding = new Padding(24)
        };
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));

        var player = new AudioPlayerControl
        {
            Dock = DockStyle.Top,
            Height = 235,
            Margin = new Padding(0, 0, 0, 14)
        };

        var btnRow = new FlowLayoutPanel { Dock = DockStyle.Top, WrapContents = true, AutoSize = true };
        var replaceBtn = new Button { Text = "Replace Audio...", AutoSize = true, Padding = new Padding(10, 4, 10, 4), Enabled = false };
        replaceBtn.Click += (_, _) => ReplaceCurrentAudio();
        var exportWavBtn = new Button { Text = "Export WAV...", AutoSize = true, Padding = new Padding(10, 4, 10, 4), Enabled = false };
        exportWavBtn.Click += (_, _) => ExportCurrentWav();
        var exportFsbBtn = new Button { Text = "Export FSB...", AutoSize = true, Padding = new Padding(8, 4, 8, 4), Enabled = false };
        exportFsbBtn.Click += (_, _) => ExportCurrentFsb();

        btnRow.Controls.AddRange(new Control[] { replaceBtn, exportWavBtn, exportFsbBtn });
        layout.Controls.Add(player, 0, 0);
        layout.Controls.Add(btnRow, 0, 1);
        panel.Controls.Add(layout);

        return (panel, player, replaceBtn, exportWavBtn, exportFsbBtn);
    }

    private (Panel panel, MeshPreviewControl preview, Label infoLabel, Button importBtn, Button exportBtn) BuildMeshPanel()
    {
        var panel = new Panel { Dock = DockStyle.Fill, Visible = false };
        var preview = new MeshPreviewControl { Dock = DockStyle.Fill };

        var bottomBar = new FlowLayoutPanel { Dock = DockStyle.Bottom, AutoSize = true, Padding = new Padding(6) };
        var importBtn = new Button { Text = "Import .obj...", AutoSize = true, Padding = new Padding(8, 3, 8, 3), Enabled = false };
        importBtn.Click += (_, _) => ImportCurrentMeshObj();
        var exportBtn = new Button { Text = "Export .obj...", AutoSize = true, Padding = new Padding(8, 3, 8, 3), Enabled = false };
        exportBtn.Click += (_, _) => ExportCurrentMeshObj();
        var resetBtn = new Button { Text = "Reset View", AutoSize = true, Padding = new Padding(8, 3, 8, 3) };
        resetBtn.Click += (_, _) => preview.ResetView();
        var wireCheck = new CheckBox { Text = "Wireframe", Checked = true, AutoSize = true, Margin = new Padding(10, 6, 4, 0) };
        wireCheck.CheckedChanged += (_, _) => preview.ShowWireframe = wireCheck.Checked;
        var solidCheck = new CheckBox { Text = "Solid", Checked = true, AutoSize = true, Margin = new Padding(4, 6, 4, 0) };
        solidCheck.CheckedChanged += (_, _) => preview.ShowSolid = solidCheck.Checked;
        var lightCheck = new CheckBox { Text = "Lighting", Checked = true, AutoSize = true, Margin = new Padding(4, 6, 8, 0) };
        lightCheck.CheckedChanged += (_, _) => preview.EnableLighting = lightCheck.Checked;
        var infoLabel = new Label { AutoSize = true, Margin = new Padding(8, 7, 4, 0) };

        bottomBar.Controls.AddRange(new Control[] { importBtn, exportBtn, resetBtn, wireCheck, solidCheck, lightCheck, infoLabel });
        panel.Controls.Add(preview);
        panel.Controls.Add(bottomBar);
        return (panel, preview, infoLabel, importBtn, exportBtn);
    }

    private (Panel panel, TextBox editor, Button applyBtn, Button importBtn, Button exportBtn) BuildTextPanel()
    {
        var panel = new Panel { Dock = DockStyle.Fill, Visible = false };
        var bottomBar = new FlowLayoutPanel { Dock = DockStyle.Bottom, AutoSize = true, Padding = new Padding(6) };

        var applyBtn = new Button { Text = "Apply", AutoSize = true, Padding = new Padding(8, 3, 8, 3), Enabled = false };
        applyBtn.Click += (_, _) => ApplyTextEdit();
        var importBtn = new Button { Text = "Import .txt...", AutoSize = true, Padding = new Padding(8, 3, 8, 3), Enabled = false };
        importBtn.Click += (_, _) => ImportTextAsset();
        var exportBtn = new Button { Text = "Export .txt...", AutoSize = true, Padding = new Padding(8, 3, 8, 3), Enabled = false };
        exportBtn.Click += (_, _) => ExportTextAsset();
        bottomBar.Controls.AddRange(new Control[] { applyBtn, importBtn, exportBtn });

        var editor = new TextBox
        {
            Dock = DockStyle.Fill,
            Multiline = true,
            ScrollBars = ScrollBars.Both,
            WordWrap = false,
            AcceptsTab = true,
            Font = new Font("Consolas", 10F),
            Enabled = false
        };

        panel.Controls.Add(editor);
        panel.Controls.Add(bottomBar);
        return (panel, editor, applyBtn, importBtn, exportBtn);
    }

    private (
        Panel panel,
        TextBox keywordsBox,
        Button applyBtn,
        ThemedListView texList,
        Button openTexBtn,
        Button swapTexBtn,
        FlowLayoutPanel colorsFlow,
        DataGridView floatsGrid) BuildMaterialPanel()
    {
        var panel = new Panel { Dock = DockStyle.Fill, Visible = false, Padding = new Padding(10) };
        var layout = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 1,
            RowCount = 5
        };
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        layout.RowStyles.Add(new RowStyle(SizeType.Percent, 42F));
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        layout.RowStyles.Add(new RowStyle(SizeType.Percent, 58F));

        var topBar = new TableLayoutPanel { Dock = DockStyle.Top, ColumnCount = 3, RowCount = 1, AutoSize = true };
        topBar.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        topBar.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
        topBar.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        topBar.Controls.Add(new Label { Text = "Keywords:", AutoSize = true, Margin = new Padding(0, 6, 8, 0) }, 0, 0);
        var keywordsBox = new TextBox { Dock = DockStyle.Fill };
        var applyBtn = new Button { Text = "Apply", AutoSize = true, Padding = new Padding(10, 2, 10, 2) };
        applyBtn.Click += (_, _) => ApplyMaterialEdits();
        topBar.Controls.Add(keywordsBox, 1, 0);
        topBar.Controls.Add(applyBtn, 2, 0);

        var texGroup = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 2, Margin = new Padding(0, 8, 0, 4) };
        texGroup.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        texGroup.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));
        var texHdr = new FlowLayoutPanel { Dock = DockStyle.Top, AutoSize = true };
        texHdr.Controls.Add(new Label { Text = "Texture Slots:", AutoSize = true, Font = new Font("Segoe UI", 9F, FontStyle.Bold), Margin = new Padding(0, 4, 8, 0) });
        var openTexBtn = new Button { Text = "Open Texture", AutoSize = true, Enabled = false };
        var swapTexBtn = new Button { Text = "Swap Texture...", AutoSize = true, Enabled = false };
        var replaceImgBtn = new Button { Text = "Replace Image...", AutoSize = true, Enabled = false };
        _matReplaceImageButton = replaceImgBtn;
        swapTexBtn.Click += (_, _) => SwapSelectedMaterialTexture();
        replaceImgBtn.Click += (_, _) => ReplaceSelectedMaterialSlotImage();
        texHdr.Controls.AddRange(new Control[] { openTexBtn, swapTexBtn, replaceImgBtn });

        var texList = new ThemedListView
        {
            Dock = DockStyle.Fill,
            View = View.Details,
            FullRowSelect = true,
            HideSelection = false,
            MultiSelect = false
        };
        texList.Columns.Add("Slot", 150);
        texList.Columns.Add("Texture", 260);
        texList.SelectedIndexChanged += (_, _) =>
        {
            bool hasSlot = texList.SelectedItems.Count > 0 && texList.SelectedItems[0].Tag is MaterialTextureSlot;
            openTexBtn.Enabled = hasSlot &&
                texList.SelectedItems[0].Tag is MaterialTextureSlot slot &&
                slot.PathId != 0;
            swapTexBtn.Enabled = hasSlot && _selectedEntry?.IsRemoved == false;
            replaceImgBtn.Enabled = hasSlot && _selectedEntry?.IsRemoved == false;
        };
        void OpenSelectedMatTex()
        {
            if (texList.SelectedItems.Count > 0 && texList.SelectedItems[0].Tag is MaterialTextureSlot slot &&
                slot.PathId != 0)
            {
                JumpToPptrTarget(slot.FileId, slot.PathId);
            }
        }
        openTexBtn.Click += (_, _) => OpenSelectedMatTex();
        texList.DoubleClick += (_, _) => OpenSelectedMatTex();

        texGroup.Controls.Add(texHdr, 0, 0);
        texGroup.Controls.Add(texList, 0, 1);

        var colorsHeader = new Label { Text = "Colors (click to edit):", AutoSize = true, Font = new Font("Segoe UI", 9F, FontStyle.Bold), Margin = new Padding(0, 6, 0, 2) };
        var colorsFlow = new FlowLayoutPanel { Dock = DockStyle.Top, AutoSize = true, WrapContents = true, Margin = new Padding(0, 0, 0, 6) };

        var floatsGrid = new DataGridView
        {
            Dock = DockStyle.Fill,
            AllowUserToAddRows = false,
            AllowUserToDeleteRows = false,
            RowHeadersVisible = false,
            AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill
        };
        floatsGrid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "Float Property", ReadOnly = true });
        floatsGrid.Columns.Add(new DataGridViewTextBoxColumn { HeaderText = "Value", ReadOnly = false });

        layout.Controls.Add(topBar, 0, 0);
        layout.Controls.Add(texGroup, 0, 1);
        layout.Controls.Add(colorsHeader, 0, 2);
        layout.Controls.Add(colorsFlow, 0, 3);
        layout.Controls.Add(floatsGrid, 0, 4);
        panel.Controls.Add(layout);

        return (panel, keywordsBox, applyBtn, texList, openTexBtn, swapTexBtn, colorsFlow, floatsGrid);
    }

    private (Panel panel, Label summary, TextBox rateBox, TextBox wrapBox, CheckBox loopCheck, Button applyBtn, Button exportJsonBtn) BuildAnimationPanel()
    {
        var panel = new Panel { Dock = DockStyle.Fill, Visible = false, Padding = new Padding(16) };
        var layout = new TableLayoutPanel { Dock = DockStyle.Top, ColumnCount = 2, AutoSize = true };
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 180));

        var summary = new Label { AutoSize = true, Font = new Font("Segoe UI", 9.5F), Margin = new Padding(0, 0, 0, 14) };
        layout.SetColumnSpan(summary, 2);
        layout.Controls.Add(summary, 0, 0);

        var rateBox = new TextBox { Dock = DockStyle.Fill };
        var wrapBox = new TextBox { Dock = DockStyle.Fill };
        var loopCheck = new CheckBox { Text = "Loop Time", AutoSize = true, Margin = new Padding(0, 6, 0, 6) };

        layout.Controls.Add(new Label { Text = "Sample Rate:", AutoSize = true, Margin = new Padding(0, 6, 12, 6) }, 0, 1);
        layout.Controls.Add(rateBox, 1, 1);
        layout.Controls.Add(new Label { Text = "Wrap Mode:", AutoSize = true, Margin = new Padding(0, 6, 12, 6) }, 0, 2);
        layout.Controls.Add(wrapBox, 1, 2);
        layout.SetColumnSpan(loopCheck, 2);
        layout.Controls.Add(loopCheck, 0, 3);

        var btnRow = new FlowLayoutPanel { AutoSize = true, Margin = new Padding(0, 10, 0, 0) };
        var applyBtn = new Button { Text = "Apply", AutoSize = true, Padding = new Padding(10, 4, 10, 4) };
        applyBtn.Click += (_, _) => ApplyAnimationEdits();
        var exportJsonBtn = new Button { Text = "Export Animation (.anim.json)...", AutoSize = true, Padding = new Padding(10, 4, 10, 4) };
        exportJsonBtn.Click += (_, _) => ExportAnimationJson();
        var importJsonBtn = new Button { Text = "Import JSON...", AutoSize = true, Padding = new Padding(10, 4, 10, 4) };
        importJsonBtn.Click += (_, _) => ImportSelectedJson();
        btnRow.Controls.AddRange(new Control[] { applyBtn, exportJsonBtn, importJsonBtn });
        layout.SetColumnSpan(btnRow, 2);
        layout.Controls.Add(btnRow, 0, 4);

        panel.Controls.Add(layout);
        return (panel, summary, rateBox, wrapBox, loopCheck, applyBtn, exportJsonBtn);
    }

    private (Panel panel, TextBox nameBox, CheckBox activeCheck, TextBox layerBox, TextBox tagBox, Button applyBtn, ThemedListView compList, Button openCompBtn, MeshPreviewControl previewMesh, PictureBox previewPic, ParticlePreviewControl previewParticle, Label previewInfo, Label previewEmpty) BuildGameObjectPanel()
    {
        var panel = new Panel { Dock = DockStyle.Fill, Visible = false, Padding = new Padding(10) };
        var layout = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 3 };
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));

        var form = new TableLayoutPanel { Dock = DockStyle.Top, ColumnCount = 8, RowCount = 1, AutoSize = true, Margin = new Padding(0, 0, 0, 2) };
        form.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        form.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
        form.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        form.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        form.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 54F));
        form.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        form.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 54F));
        form.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));

        var nameBox = new TextBox { Dock = DockStyle.Fill, Width = 80, Margin = new Padding(0, 3, 8, 2) };
        var activeCheck = new CheckBox { Text = "Active", AutoSize = true, Margin = new Padding(2, 5, 8, 2) };
        var layerBox = new TextBox { Dock = DockStyle.Fill, Width = 44, Margin = new Padding(0, 3, 8, 2) };
        var tagBox = new TextBox { Dock = DockStyle.Fill, Width = 44, Margin = new Padding(0, 3, 6, 2) };
        var applyBtn = new Button { Text = "Apply", AutoSize = true, Padding = new Padding(10, 2, 10, 2), Margin = new Padding(0, 1, 0, 1) };
        applyBtn.Click += (_, _) => ApplyGameObjectEdits();

        form.Controls.Add(new Label { Text = "Name:", AutoSize = true, Margin = new Padding(0, 6, 6, 2) }, 0, 0);
        form.Controls.Add(nameBox, 1, 0);
        form.Controls.Add(activeCheck, 2, 0);
        form.Controls.Add(new Label { Text = "Layer:", AutoSize = true, Margin = new Padding(0, 6, 4, 2) }, 3, 0);
        form.Controls.Add(layerBox, 4, 0);
        form.Controls.Add(new Label { Text = "Tag:", AutoSize = true, Margin = new Padding(0, 6, 4, 2) }, 5, 0);
        form.Controls.Add(tagBox, 6, 0);
        form.Controls.Add(applyBtn, 7, 0);

        var trRow = new TableLayoutPanel { Dock = DockStyle.Top, ColumnCount = 12, RowCount = 1, AutoSize = true, Margin = new Padding(0, 2, 0, 4) };
        trRow.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        for (int i = 0; i < 3; i++) trRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 11.11F));
        trRow.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        for (int i = 0; i < 3; i++) trRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 11.11F));
        trRow.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        for (int i = 0; i < 3; i++) trRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 11.11F));

        void WireTrBox(TextBox box)
        {
            box.Width = 42;
            box.Margin = new Padding(0, 2, 3, 2);
            box.TextChanged += (_, _) =>
            {
                if (!_suppressGoTransformEvents)
                    _goTransformDirty = true;
            };
        }

        trRow.Controls.Add(new Label { Text = "Pos:", AutoSize = true, Margin = new Padding(0, 5, 4, 2) }, 0, 0);
        for (int i = 0; i < 3; i++) { _goPosBoxes[i] = new TextBox { Dock = DockStyle.Fill }; WireTrBox(_goPosBoxes[i]); trRow.Controls.Add(_goPosBoxes[i], 1 + i, 0); }
        trRow.Controls.Add(new Label { Text = "Rot deg:", AutoSize = true, Margin = new Padding(8, 5, 4, 2) }, 4, 0);
        for (int i = 0; i < 3; i++) { _goRotEulerBoxes[i] = new TextBox { Dock = DockStyle.Fill }; WireTrBox(_goRotEulerBoxes[i]); trRow.Controls.Add(_goRotEulerBoxes[i], 5 + i, 0); }
        trRow.Controls.Add(new Label { Text = "Scale:", AutoSize = true, Margin = new Padding(8, 5, 4, 2) }, 8, 0);
        for (int i = 0; i < 3; i++) { _goScaleBoxes[i] = new TextBox { Dock = DockStyle.Fill }; WireTrBox(_goScaleBoxes[i]); trRow.Controls.Add(_goScaleBoxes[i], 9 + i, 0); }
        _goTransformRow = trRow;

        var actionRow = new FlowLayoutPanel { Dock = DockStyle.Top, AutoSize = true, WrapContents = true, Margin = new Padding(0, 2, 0, 6) };
        _goOpenIn3DBtn = new Button { Text = "View in 3D Viewer", AutoSize = true, Padding = new Padding(8, 2, 8, 2), Margin = new Padding(0, 0, 4, 2) };
        _goOpenIn3DBtn.Click += (_, _) =>
        {
            if (_selectedEntry != null)
                OpenPrefabInViewerRequested?.Invoke(Document, _selectedEntry.PathId, _selectedEntry.Name);
        };
        _goChangeMeshItem = new ToolStripMenuItem("Change Mesh...", null, (_, _) => ChangeSelectedGameObjectMesh()) { Enabled = false };
        _goChangeMatItem = new ToolStripMenuItem("Change Material...", null, (_, _) => ChangeSelectedGameObjectMaterial()) { Enabled = false };
        _goReplaceTexItem = new ToolStripMenuItem("Replace Texture...", null, (_, _) => ReplaceSelectedGameObjectTexture()) { Enabled = false };
        var goEditMenu = new ContextMenuStrip { ShowImageMargin = false };
        goEditMenu.Items.AddRange(new ToolStripItem[] { _goChangeMeshItem, _goChangeMatItem, _goReplaceTexItem });
        _goEditMenuBtn = new Button { Text = "Edit \u25BE", AutoSize = true, Padding = new Padding(8, 2, 8, 2), Margin = new Padding(0, 0, 4, 2) };
        _goEditMenuBtn.Click += (_, _) =>
        {
            ThemeManager.ApplyTheme(goEditMenu);
            goEditMenu.Show(_goEditMenuBtn, new Point(0, _goEditMenuBtn.Height));
        };
        _goDuplicateBtn = new Button { Text = "Duplicate", AutoSize = true, Padding = new Padding(6, 2, 6, 2), Enabled = false, Margin = new Padding(0, 0, 4, 2) };
        _goDuplicateBtn.Click += (_, _) => DuplicateSelectedGameObjectHierarchy();
        var exportFbxBtn = new Button { Text = "Export FBX...", AutoSize = true, Padding = new Padding(6, 2, 6, 2), Margin = new Padding(0, 0, 0, 2) };
        exportFbxBtn.Click += (_, _) => ExportSelectedGameObjectFbx();
        actionRow.Controls.AddRange(new Control[] { _goOpenIn3DBtn, _goEditMenuBtn, _goDuplicateBtn, exportFbxBtn });

        var headerStack = new TableLayoutPanel { Dock = DockStyle.Top, ColumnCount = 1, RowCount = 2, AutoSize = true, Margin = new Padding(0) };
        headerStack.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
        headerStack.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        headerStack.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        headerStack.Controls.Add(form, 0, 0);
        headerStack.Controls.Add(trRow, 0, 1);

        var bodyGrid = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 1, Margin = new Padding(0, 2, 0, 0) };
        bodyGrid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 46F));
        bodyGrid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 54F));
        bodyGrid.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));

        var leftCol = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 3, Padding = new Padding(0, 0, 8, 0) };
        leftCol.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
        leftCol.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        leftCol.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));
        leftCol.RowStyles.Add(new RowStyle(SizeType.Percent, 0F));
        _goLeftCol = leftCol;

        var compHdr = new FlowLayoutPanel { Dock = DockStyle.Top, AutoSize = true, Margin = new Padding(0, 0, 0, 4) };
        compHdr.Controls.Add(new Label { Text = "Components:", AutoSize = true, Font = new Font("Segoe UI", 9F, FontStyle.Bold), Margin = new Padding(0, 5, 6, 0) });
        var openCompBtn = new Button { Text = "Open", AutoSize = true, Enabled = false };
        _goViewScriptBtn = new Button { Text = "View Script", AutoSize = true, Enabled = false };
        var addCompBtn = new Button { Text = "+ Add Component...", AutoSize = true, Enabled = false };
        var removeCompBtn = new Button { Text = "Remove", AutoSize = true, Enabled = false };
        _goAddComponentButton = addCompBtn;
        _goRemoveComponentButton = removeCompBtn;
        compHdr.Controls.AddRange(new Control[] { openCompBtn, _goViewScriptBtn, addCompBtn, removeCompBtn });

        var compList = new ThemedListView
        {
            Dock = DockStyle.Fill,
            View = View.Details,
            FullRowSelect = true,
            HideSelection = false,
            MultiSelect = false
        };
        compList.Columns.Add("Type", 125);
        compList.Columns.Add("Details / Script", 215);
        compList.Columns.Add("Target", 80);
        compList.SelectedIndexChanged += (_, _) =>
        {
            var cr = compList.SelectedItems.Count > 0 ? compList.SelectedItems[0].Tag as ComponentRef : null;
            openCompBtn.Enabled = cr != null && cr.PathId != 0;
            bool isScript = cr != null && string.Equals(cr.TypeName, "MonoBehaviour", StringComparison.OrdinalIgnoreCase);
            _goViewScriptBtn.Enabled = isScript;
            bool isTransform = cr != null && (string.Equals(cr.TypeName, "Transform", StringComparison.OrdinalIgnoreCase) || string.Equals(cr.TypeName, "RectTransform", StringComparison.OrdinalIgnoreCase));
            removeCompBtn.Enabled = cr != null && cr.FileId == 0 && cr.PathId != 0 && !isTransform && _selectedEntry is { IsRemoved: false };
        };
        void OpenSelectedComponent()
        {
            if (compList.SelectedItems.Count > 0 && compList.SelectedItems[0].Tag is ComponentRef cr && cr.PathId != 0)
                JumpToPptrTarget(cr.FileId, cr.PathId);
        }
        void FocusScriptForComponent(ComponentRef cr)
        {
            _goRightTabs.SelectedTab = _goScriptsTab;
            int idx = _goScripts.FindIndex(s => s.MonoBehaviourPathId == cr.PathId);
            if (idx < 0 && !_goIncludeChildScriptsCheck.Checked)
            {
                _goIncludeChildScriptsCheck.Checked = true;
                idx = _goScripts.FindIndex(s => s.MonoBehaviourPathId == cr.PathId);
            }
            if (idx >= 0 && idx < _goScriptSelector.Items.Count)
                _goScriptSelector.SelectedIndex = idx;
        }
        openCompBtn.Click += (_, _) => OpenSelectedComponent();
        _goViewScriptBtn.Click += (_, _) =>
        {
            if (compList.SelectedItems.Count > 0 && compList.SelectedItems[0].Tag is ComponentRef cr &&
                string.Equals(cr.TypeName, "MonoBehaviour", StringComparison.OrdinalIgnoreCase))
            {
                FocusScriptForComponent(cr);
            }
        };
        compList.DoubleClick += (_, _) =>
        {
            if (compList.SelectedItems.Count > 0 && compList.SelectedItems[0].Tag is ComponentRef cr)
            {
                if (string.Equals(cr.TypeName, "MonoBehaviour", StringComparison.OrdinalIgnoreCase))
                    FocusScriptForComponent(cr);
                else
                    OpenSelectedComponent();
            }
        };
        addCompBtn.Click += (_, _) =>
        {
            if (_selectedEntry == null || _selectedEntry.IsRemoved)
                return;
            using var dlg = new AddComponentDialog(_service, Document, _selectedEntry.PathId, _selectedEntry.Name);
            if (dlg.ShowDialog(FindForm()) != DialogResult.OK)
                return;
            if (!ComponentEditService.TryAddComponent(_service, Document, _selectedEntry.PathId, dlg.SelectedKind, dlg.ConfiguredOptions, out _, out string? err))
            {
                Localization.ShowMessageBox(FindForm(), $"Failed to add component:\n{err}", "Add Component", MessageBoxButtons.OK, MessageBoxIcon.Error);
                return;
            }
            long goId = _selectedEntry.PathId;
            RefreshWorkspaceAfterSaveOrReload();
            SelectAssetByPathId(goId);
            DocumentChanged?.Invoke(this, EventArgs.Empty);
        };
        removeCompBtn.Click += (_, _) =>
        {
            if (_selectedEntry == null || _selectedEntry.IsRemoved || compList.SelectedItems.Count == 0 || compList.SelectedItems[0].Tag is not ComponentRef cr)
                return;
            if (!ComponentEditService.TryRemoveComponent(_service, Document, _selectedEntry.PathId, cr.PathId, out string? err))
            {
                Localization.ShowMessageBox(FindForm(), $"Failed to remove component:\n{err}", "Remove Component", MessageBoxButtons.OK, MessageBoxIcon.Error);
                return;
            }
            long goId = _selectedEntry.PathId;
            RefreshWorkspaceAfterSaveOrReload();
            SelectAssetByPathId(goId);
            DocumentChanged?.Invoke(this, EventArgs.Empty);
        };

        var hierarchySection = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 1,
            RowCount = 2,
            Margin = new Padding(0, 8, 0, 0),
            Visible = false
        };
        hierarchySection.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        hierarchySection.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));
        _goHierarchySection = hierarchySection;

        var hierHdr = new FlowLayoutPanel { Dock = DockStyle.Top, AutoSize = true, Margin = new Padding(0, 0, 0, 4) };
        _goHierarchyLabel = new Label { Text = "Hierarchy:", AutoSize = true, Font = new Font("Segoe UI", 9F, FontStyle.Bold), Margin = new Padding(0, 5, 8, 0) };
        _goOpenChildButton = new Button { Text = "Open GameObject", AutoSize = true, Enabled = false };
        hierHdr.Controls.AddRange(new Control[] { _goHierarchyLabel, _goOpenChildButton });

        _goHierarchyTree = new TreeView
        {
            Dock = DockStyle.Fill,
            ShowLines = true,
            ShowPlusMinus = true,
            HideSelection = false,
            FullRowSelect = true
        };
        _goHierarchyTree.AfterSelect += (_, e) =>
        {
            _goOpenChildButton.Enabled = e.Node?.Tag is long id && id != 0 &&
                (_selectedEntry == null || id != _selectedEntry.PathId);
        };
        void OpenSelectedChildGo()
        {
            if (_goHierarchyTree.SelectedNode?.Tag is long id && id != 0)
                SelectAssetByPathId(id);
        }
        _goOpenChildButton.Click += (_, _) => OpenSelectedChildGo();
        _goHierarchyTree.NodeMouseDoubleClick += (_, e) =>
        {
            if (e.Node?.Tag is long id && id != 0)
                SelectAssetByPathId(id);
        };

        hierarchySection.Controls.Add(hierHdr, 0, 0);
        hierarchySection.Controls.Add(_goHierarchyTree, 0, 1);

        leftCol.Controls.Add(compHdr, 0, 0);
        leftCol.Controls.Add(compList, 0, 1);
        leftCol.Controls.Add(hierarchySection, 0, 2);

        _goRightTabs = new ThemedTabControl { Dock = DockStyle.Fill };
        var previewTab = new TabPage("3D / Visual Preview");
        var scriptsTab = new TabPage("Scripts (0)");
        _goScriptsTab = scriptsTab;

        var previewGroup = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 2, Padding = new Padding(4) };
        previewGroup.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
        previewGroup.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        previewGroup.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));

        var previewHdr = new TableLayoutPanel { Dock = DockStyle.Top, ColumnCount = 2, RowCount = 1, AutoSize = true, Margin = new Padding(0, 0, 0, 4) };
        previewHdr.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
        previewHdr.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        var previewInfo = new Label
        {
            Dock = DockStyle.Fill,
            Width = 100,
            AutoEllipsis = true,
            Font = new Font("Segoe UI", 8.75F, FontStyle.Bold),
            Text = "Preview:",
            TextAlign = ContentAlignment.MiddleLeft,
            Margin = new Padding(0, 0, 6, 0)
        };
        var previewMesh = new MeshPreviewControl { Dock = DockStyle.Fill, Visible = false, ShowWireframe = false, EnableLighting = true };
        var previewToggles = new FlowLayoutPanel { AutoSize = true, WrapContents = false, Margin = new Padding(0) };
        var goWireCheck = new CheckBox { Text = "Wireframe", Checked = false, AutoSize = true, Margin = new Padding(0, 3, 6, 0) };
        goWireCheck.CheckedChanged += (_, _) => previewMesh.ShowWireframe = goWireCheck.Checked;
        var goLightCheck = new CheckBox { Text = "Lighting", Checked = true, AutoSize = true, Margin = new Padding(0, 3, 0, 0) };
        goLightCheck.CheckedChanged += (_, _) => previewMesh.EnableLighting = goLightCheck.Checked;
        previewToggles.Controls.AddRange(new Control[] { goWireCheck, goLightCheck });
        previewHdr.Controls.Add(previewInfo, 0, 0);
        previewHdr.Controls.Add(previewToggles, 1, 0);

        var previewHost = new Panel { Dock = DockStyle.Fill, BackColor = ThemeManager.Palette.ViewportBack, Tag = "Viewport" };
        var previewPic = new PictureBox { Dock = DockStyle.Fill, SizeMode = PictureBoxSizeMode.Zoom, BackColor = ThemeManager.Palette.ViewportBack, Visible = false, Tag = "Viewport" };
        var previewParticle = new ParticlePreviewControl { Dock = DockStyle.Fill, Visible = false };
        var previewEmpty = new Label
        {
            Dock = DockStyle.Fill,
            Text = "No Mesh / Sprite / ParticleSystem attached to this GameObject",
            ForeColor = Color.FromArgb(159, 176, 192),
            TextAlign = ContentAlignment.MiddleCenter,
            Visible = true
        };
        previewHost.Controls.AddRange(new Control[] { previewMesh, previewPic, previewParticle, previewEmpty });

        previewGroup.Controls.Add(previewHdr, 0, 0);
        previewGroup.Controls.Add(previewHost, 0, 1);
        previewTab.Controls.Add(previewGroup);

        var scriptLayout = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 4, Padding = new Padding(6) };
        scriptLayout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
        scriptLayout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        scriptLayout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        scriptLayout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        scriptLayout.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));

        _goScriptSelector = new ComboBox { Dock = DockStyle.Top, DropDownStyle = ComboBoxStyle.DropDownList, Margin = new Padding(0, 0, 0, 4) };
        _goScriptSelector.SelectedIndexChanged += (_, _) => _ = LoadSelectedGameObjectScriptAsync();

        var scriptBtnBar = new FlowLayoutPanel { Dock = DockStyle.Top, AutoSize = true, WrapContents = true, Margin = new Padding(0, 0, 0, 4) };
        _goIncludeChildScriptsCheck = new CheckBox { Text = "Include children", Checked = true, AutoSize = true, Margin = new Padding(0, 4, 10, 2) };
        _goIncludeChildScriptsCheck.CheckedChanged += (_, _) =>
        {
            if (_selectedEntry != null && string.Equals(_selectedEntry.TypeName, "GameObject", StringComparison.OrdinalIgnoreCase))
                RefreshGameObjectScripts(_selectedEntry.PathId);
        };
        _goOpenScriptCompBtn = new Button { Text = "Open Component", AutoSize = true, Padding = new Padding(6, 1, 6, 1), Enabled = false, Margin = new Padding(0, 0, 6, 2) };
        _goOpenScriptCompBtn.Click += (_, _) =>
        {
            if (_goScriptSelector.SelectedIndex >= 0 && _goScriptSelector.SelectedIndex < _goScripts.Count)
            {
                var att = _goScripts[_goScriptSelector.SelectedIndex];
                if (ReferenceEquals(att.OwnerDoc, Document))
                    SelectAssetByPathId(att.MonoBehaviourPathId);
                else
                    NavigateToAssetRequested?.Invoke(this, (att.OwnerDoc, att.MonoBehaviourPathId));
            }
        };
        _goCopyScriptBtn = new Button { Text = "Copy C#", AutoSize = true, Padding = new Padding(6, 1, 6, 1), Enabled = false, Margin = new Padding(0, 0, 0, 2) };
        _goCopyScriptBtn.Click += (_, _) =>
        {
            if (!string.IsNullOrEmpty(_goScriptCodeBox.Text))
                SafeClipboard.SetText(_goScriptCodeBox.Text);
        };
        scriptBtnBar.Controls.AddRange(new Control[] { _goIncludeChildScriptsCheck, _goOpenScriptCompBtn, _goCopyScriptBtn });

        _goScriptInfoLabel = new Label { Dock = DockStyle.Top, AutoEllipsis = true, Height = 19, Text = "No scripts selected.", Margin = new Padding(2, 0, 0, 4) };
        _goScriptCodeBox = new TextBox
        {
            Dock = DockStyle.Fill,
            Multiline = true,
            ReadOnly = true,
            ScrollBars = ScrollBars.Both,
            WordWrap = false,
            Font = new Font("Consolas", 9.25F)
        };
        scriptLayout.Controls.Add(_goScriptSelector, 0, 0);
        scriptLayout.Controls.Add(scriptBtnBar, 0, 1);
        scriptLayout.Controls.Add(_goScriptInfoLabel, 0, 2);
        scriptLayout.Controls.Add(_goScriptCodeBox, 0, 3);
        scriptsTab.Controls.Add(scriptLayout);

        _goRightTabs.TabPages.AddRange(new[] { previewTab, scriptsTab });

        bodyGrid.Controls.Add(leftCol, 0, 0);
        bodyGrid.Controls.Add(_goRightTabs, 1, 0);

        layout.Controls.Add(headerStack, 0, 0);
        layout.Controls.Add(actionRow, 0, 1);
        layout.Controls.Add(bodyGrid, 0, 2);
        panel.Controls.Add(layout);

        return (panel, nameBox, activeCheck, layerBox, tagBox, applyBtn, compList, openCompBtn, previewMesh, previewPic, previewParticle, previewInfo, previewEmpty);
    }

    private Panel BuildTransformPanel(out Label infoLabel, out Button applyBtn, out Button openGoBtn)
    {
        var panel = new Panel { Dock = DockStyle.Fill, Visible = false, Padding = new Padding(16) };
        var layout = new TableLayoutPanel { Dock = DockStyle.Top, ColumnCount = 5, AutoSize = true };
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        for (int c = 0; c < 4; c++)
            layout.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 96));

        infoLabel = new Label { AutoSize = true, Font = new Font("Segoe UI", 9.5F), Margin = new Padding(0, 0, 0, 12) };
        layout.SetColumnSpan(infoLabel, 5);
        layout.Controls.Add(infoLabel, 0, 0);

        layout.Controls.Add(new Label { Text = "Position (X, Y, Z):", AutoSize = true, Margin = new Padding(0, 6, 10, 6) }, 0, 1);
        for (int i = 0; i < 3; i++)
        {
            _trPosBoxes[i] = new TextBox { Dock = DockStyle.Fill };
            layout.Controls.Add(_trPosBoxes[i], i + 1, 1);
        }

        layout.Controls.Add(new Label { Text = "Rotation (Euler deg):", AutoSize = true, Margin = new Padding(0, 6, 10, 6) }, 0, 2);
        for (int i = 0; i < 3; i++)
        {
            _trEulerBoxes[i] = new TextBox { Dock = DockStyle.Fill };
            _trEulerBoxes[i].TextChanged += (_, _) =>
            {
                if (_suppressTrSync) return;
                if (TryParseFloat(_trEulerBoxes[0], out float ex) &&
                    TryParseFloat(_trEulerBoxes[1], out float ey) &&
                    TryParseFloat(_trEulerBoxes[2], out float ez))
                {
                    var q = SceneViewerService.EulerDegreesToQuaternion(new System.Numerics.Vector3(ex, ey, ez));
                    _suppressTrSync = true;
                    _trRotBoxes[0].Text = q.X.ToString("G7", CultureInfo.InvariantCulture);
                    _trRotBoxes[1].Text = q.Y.ToString("G7", CultureInfo.InvariantCulture);
                    _trRotBoxes[2].Text = q.Z.ToString("G7", CultureInfo.InvariantCulture);
                    _trRotBoxes[3].Text = q.W.ToString("G7", CultureInfo.InvariantCulture);
                    _suppressTrSync = false;
                }
            };
            layout.Controls.Add(_trEulerBoxes[i], i + 1, 2);
        }

        layout.Controls.Add(new Label { Text = "Rotation (X, Y, Z, W):", AutoSize = true, Margin = new Padding(0, 6, 10, 6) }, 0, 3);
        for (int i = 0; i < 4; i++)
        {
            _trRotBoxes[i] = new TextBox { Dock = DockStyle.Fill };
            _trRotBoxes[i].TextChanged += (_, _) =>
            {
                if (_suppressTrSync) return;
                if (TryParseFloat(_trRotBoxes[0], out float qx) &&
                    TryParseFloat(_trRotBoxes[1], out float qy) &&
                    TryParseFloat(_trRotBoxes[2], out float qz) &&
                    TryParseFloat(_trRotBoxes[3], out float qw))
                {
                    var euler = SceneViewerService.QuaternionToEulerDegrees(new System.Numerics.Quaternion(qx, qy, qz, qw));
                    _suppressTrSync = true;
                    _trEulerBoxes[0].Text = euler.X.ToString("0.###", CultureInfo.InvariantCulture);
                    _trEulerBoxes[1].Text = euler.Y.ToString("0.###", CultureInfo.InvariantCulture);
                    _trEulerBoxes[2].Text = euler.Z.ToString("0.###", CultureInfo.InvariantCulture);
                    _suppressTrSync = false;
                }
            };
            layout.Controls.Add(_trRotBoxes[i], i + 1, 3);
        }

        layout.Controls.Add(new Label { Text = "Scale (X, Y, Z):", AutoSize = true, Margin = new Padding(0, 6, 10, 6) }, 0, 4);
        for (int i = 0; i < 3; i++)
        {
            _trScaleBoxes[i] = new TextBox { Dock = DockStyle.Fill };
            layout.Controls.Add(_trScaleBoxes[i], i + 1, 4);
        }

        var btnRow = new FlowLayoutPanel { AutoSize = true, Margin = new Padding(0, 12, 0, 0) };
        applyBtn = new Button { Text = "Apply", AutoSize = true, Padding = new Padding(10, 4, 10, 4) };
        applyBtn.Click += (_, _) => ApplyTransformEdits();
        openGoBtn = new Button { Text = "Open GameObject", AutoSize = true, Padding = new Padding(10, 4, 10, 4), Enabled = false };
        openGoBtn.Click += (_, _) =>
        {
            if (_currentTransformGoPathId != 0)
                SelectAssetByPathId(_currentTransformGoPathId);
        };
        btnRow.Controls.AddRange(new Control[] { applyBtn, openGoBtn });
        layout.SetColumnSpan(btnRow, 5);
        layout.Controls.Add(btnRow, 0, 5);

        panel.Controls.Add(layout);
        return panel;
    }

    private (Panel panel, TextBox summaryBox, Button exportBtn) BuildShaderPanel()
    {
        var panel = new Panel { Dock = DockStyle.Fill, Visible = false };
        var bottomBar = new FlowLayoutPanel { Dock = DockStyle.Bottom, AutoSize = true, Padding = new Padding(6) };
        var exportBtn = new Button { Text = "Export Info (.txt)...", AutoSize = true, Padding = new Padding(8, 3, 8, 3) };
        exportBtn.Click += (_, _) => ExportShaderInfo();
        bottomBar.Controls.Add(exportBtn);

        var summaryBox = new TextBox
        {
            Dock = DockStyle.Fill,
            Multiline = true,
            ReadOnly = true,
            ScrollBars = ScrollBars.Both,
            WordWrap = false,
            Font = new Font("Consolas", 9.5F)
        };

        panel.Controls.Add(summaryBox);
        panel.Controls.Add(bottomBar);
        return (panel, summaryBox, exportBtn);
    }

    private (Panel panel, Label infoLabel, Button playBtn, Button exportBtn, Button replaceBtn) BuildVideoPanel()
    {
        var panel = new Panel { Dock = DockStyle.Fill, Visible = false, Padding = new Padding(24) };
        var layout = new TableLayoutPanel { Dock = DockStyle.Top, ColumnCount = 1, RowCount = 2, AutoSize = true };
        var infoLabel = new Label { AutoSize = true, Font = new Font("Segoe UI", 10F), Margin = new Padding(0, 0, 0, 12) };
        var btnRow = new FlowLayoutPanel { AutoSize = true, WrapContents = true };
        var playBtn = new Button { Text = "▶ Open in Player", AutoSize = true, Padding = new Padding(10, 4, 10, 4), Enabled = false };
        playBtn.Click += (_, _) => OpenCurrentVideoInPlayer();
        var exportBtn = new Button { Text = "Export Video...", AutoSize = true, Padding = new Padding(10, 4, 10, 4), Enabled = false };
        exportBtn.Click += (_, _) => ExportCurrentVideo();
        var replaceBtn = new Button { Text = "Replace Video...", AutoSize = true, Padding = new Padding(10, 4, 10, 4), Enabled = false };
        replaceBtn.Click += (_, _) => ReplaceCurrentVideo();
        btnRow.Controls.AddRange(new Control[] { playBtn, exportBtn, replaceBtn });
        layout.Controls.Add(infoLabel, 0, 0);
        layout.Controls.Add(btnRow, 0, 1);
        panel.Controls.Add(layout);
        return (panel, infoLabel, playBtn, exportBtn, replaceBtn);
    }

    private (Panel panel, ParticlePreviewControl preview, Label infoLabel) BuildParticlePanel()
    {
        var panel = new Panel { Dock = DockStyle.Fill, Visible = false };
        var preview = new ParticlePreviewControl { Dock = DockStyle.Fill };

        var bottomBar = new FlowLayoutPanel { Dock = DockStyle.Bottom, AutoSize = true, Padding = new Padding(6) };
        var pauseBtn = new Button { Text = "Pause / Resume", AutoSize = true, Padding = new Padding(8, 3, 8, 3) };
        pauseBtn.Click += (_, _) => preview.TogglePause();
        var restartBtn = new Button { Text = "Restart", AutoSize = true, Padding = new Padding(8, 3, 8, 3) };
        restartBtn.Click += (_, _) => preview.Restart();
        var infoLabel = new Label { AutoSize = true, Margin = new Padding(10, 7, 4, 0) };

        bottomBar.Controls.AddRange(new Control[] { pauseBtn, restartBtn, infoLabel });
        panel.Controls.Add(preview);
        panel.Controls.Add(bottomBar);
        return (panel, preview, infoLabel);
    }

    private (Panel panel, Label infoLabel, Button exportBtn, Button replaceBtn) BuildFontPanel()
    {
        var panel = new Panel { Dock = DockStyle.Fill, Visible = false, Padding = new Padding(24) };
        var layout = new TableLayoutPanel { Dock = DockStyle.Top, ColumnCount = 1, RowCount = 2, AutoSize = true };
        var infoLabel = new Label { AutoSize = true, Font = new Font("Segoe UI", 10F), Margin = new Padding(0, 0, 0, 12) };
        var btnRow = new FlowLayoutPanel { AutoSize = true };
        var exportBtn = new Button { Text = "Export Font...", AutoSize = true, Padding = new Padding(10, 4, 10, 4), Enabled = false };
        exportBtn.Click += (_, _) => ExportCurrentFont();
        var replaceBtn = new Button { Text = "Replace Font...", AutoSize = true, Padding = new Padding(10, 4, 10, 4), Enabled = false };
        replaceBtn.Click += (_, _) => ReplaceCurrentFont();
        btnRow.Controls.AddRange(new Control[] { exportBtn, replaceBtn });
        layout.Controls.Add(infoLabel, 0, 0);
        layout.Controls.Add(btnRow, 0, 1);
        panel.Controls.Add(layout);
        return (panel, infoLabel, exportBtn, replaceBtn);
    }

    private (
        Panel panel,
        ThemedTabControl tabs,
        TabPage propsTab,
        TabPage hexTab,
        Label schemaNotice,
        TreeView propTree,
        Label fieldLabel,
        TextBox fieldValueBox,
        Button applyFieldBtn,
        Button addArrayItemBtn,
        Button removeArrayItemBtn,
        Button jumpPptrBtn,
        TextBox hexBox,
        Button exportRawBtn,
        Button importRawBtn,
        Button exportJsonBtn,
        Button importJsonBtn,
        Button removeAssetBtn) BuildAdvancedPanel(out TabPage scriptTab, out Label scriptInfoLabel, out TextBox scriptCodeBox)
    {
        var panel = new Panel { Dock = DockStyle.Fill, Visible = false };
        var tabs = new ThemedTabControl { Dock = DockStyle.Fill };

        var propsTab = new TabPage("Properties");
        var propsLayout = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 3 };
        propsLayout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        propsLayout.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));
        propsLayout.RowStyles.Add(new RowStyle(SizeType.AutoSize));

        var schemaNotice = new Label
        {
            Dock = DockStyle.Top,
            Padding = new Padding(6, 4, 6, 4),
            Visible = false,
            AutoSize = true,
            Tag = "NoticeBanner"
        };

        var propTree = new TreeView
        {
            Dock = DockStyle.Fill,
            ShowLines = true,
            ShowPlusMinus = true,
            HideSelection = false,
            FullRowSelect = true,
            Font = new Font("Consolas", 9.5F)
        };
        propTree.AfterSelect += (_, e) => OnPropertyNodeSelected(e.Node);
        propTree.NodeMouseDoubleClick += (_, e) =>
        {
            if (TryExtractPptrFromTreeNode(e.Node, out int fId, out long pId))
                JumpToPptrTarget(fId, pId);
        };

        var editorBar = new TableLayoutPanel { Dock = DockStyle.Bottom, ColumnCount = 6, RowCount = 1, AutoSize = true, Padding = new Padding(6) };
        editorBar.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        editorBar.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
        editorBar.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        editorBar.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        editorBar.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        editorBar.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));

        var fieldLabel = new Label { Text = "Field: (select a value)", AutoSize = true, Anchor = AnchorStyles.Left, Margin = new Padding(0, 6, 8, 0) };
        var fieldValueBox = new TextBox { Dock = DockStyle.Fill, Enabled = false, Font = new Font("Consolas", 9.5F) };
        fieldValueBox.KeyDown += (_, e) =>
        {
            if (e.KeyCode == Keys.Enter)
            {
                e.SuppressKeyPress = true;
                if (_applyFieldButton.Enabled)
                    ApplySelectedFieldEdit();
                else if (_addArrayItemButton.Enabled)
                    AddSelectedArrayItem();
            }
        };
        var applyFieldBtn = new Button { Text = "Apply", Enabled = false, AutoSize = true, Padding = new Padding(8, 2, 8, 2) };
        applyFieldBtn.Click += (_, _) => ApplySelectedFieldEdit();
        var addArrayItemBtn = new Button { Text = "+ Add Item", Enabled = false, AutoSize = true, Padding = new Padding(8, 2, 8, 2), Margin = new Padding(4, 3, 0, 3) };
        addArrayItemBtn.Click += (_, _) => AddSelectedArrayItem();
        var removeArrayItemBtn = new Button { Text = "- Remove", Enabled = false, AutoSize = true, Padding = new Padding(8, 2, 8, 2), Margin = new Padding(4, 3, 0, 3) };
        removeArrayItemBtn.Click += (_, _) => RemoveSelectedArrayItem();
        var jumpPptrBtn = new Button { Text = "Jump to PPtr", Enabled = false, AutoSize = true, Padding = new Padding(8, 2, 8, 2), Margin = new Padding(4, 3, 0, 3) };
        jumpPptrBtn.Click += (_, _) =>
        {
            if (_selectedPptrTarget.HasValue)
                JumpToPptrTarget(_selectedPptrTarget.Value.FileId, _selectedPptrTarget.Value.PathId);
        };

        editorBar.Controls.Add(fieldLabel, 0, 0);
        editorBar.Controls.Add(fieldValueBox, 1, 0);
        editorBar.Controls.Add(applyFieldBtn, 2, 0);
        editorBar.Controls.Add(addArrayItemBtn, 3, 0);
        editorBar.Controls.Add(removeArrayItemBtn, 4, 0);
        editorBar.Controls.Add(jumpPptrBtn, 5, 0);

        propsLayout.Controls.Add(schemaNotice, 0, 0);
        propsLayout.Controls.Add(propTree, 0, 1);
        propsLayout.Controls.Add(editorBar, 0, 2);
        propsTab.Controls.Add(propsLayout);

        var hexTab = new TabPage("Raw Hex");
        var hexLayout = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 2 };
        hexLayout.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));
        hexLayout.RowStyles.Add(new RowStyle(SizeType.AutoSize));

        var hexBox = new TextBox
        {
            Dock = DockStyle.Fill,
            Multiline = true,
            ReadOnly = true,
            ScrollBars = ScrollBars.Both,
            WordWrap = false,
            Font = new Font("Consolas", 9.5F)
        };

        var hexBottomBar = new FlowLayoutPanel { Dock = DockStyle.Bottom, AutoSize = true, Padding = new Padding(6) };
        var exportRawBtn = new Button { Text = "Export .bin...", AutoSize = true, Padding = new Padding(8, 3, 8, 3), Enabled = false };
        exportRawBtn.Click += (_, _) => ExportSelectedRaw();
        var importRawBtn = new Button { Text = "Import .bin...", AutoSize = true, Padding = new Padding(8, 3, 8, 3), Enabled = false };
        importRawBtn.Click += (_, _) => ImportSelectedRaw();
        var exportJsonBtn = new Button { Text = "Export JSON...", AutoSize = true, Padding = new Padding(8, 3, 8, 3), Enabled = false };
        exportJsonBtn.Click += (_, _) => ExportSelectedJson();
        var importJsonBtn = new Button { Text = "Import JSON...", AutoSize = true, Padding = new Padding(8, 3, 8, 3), Enabled = false };
        importJsonBtn.Click += (_, _) => ImportSelectedJson();
        var removeAssetBtn = new Button { Text = "Mark Removed", AutoSize = true, Padding = new Padding(8, 3, 8, 3), Enabled = false };
        removeAssetBtn.Click += (_, _) => MarkSelectedRemoved();
        hexBottomBar.Controls.AddRange(new Control[] { exportRawBtn, importRawBtn, exportJsonBtn, importJsonBtn, removeAssetBtn });

        hexLayout.Controls.Add(hexBox, 0, 0);
        hexLayout.Controls.Add(hexBottomBar, 0, 1);
        hexTab.Controls.Add(hexLayout);

        scriptTab = new TabPage("C# Source");
        var scriptLayout = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 2 };
        scriptLayout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        scriptLayout.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));

        var scriptTopBar = new Panel { Dock = DockStyle.Top, Height = 30, Padding = new Padding(6, 4, 6, 2) };
        scriptInfoLabel = new Label
        {
            Text = "Select a MonoBehaviour or MonoScript to decompile.",
            Dock = DockStyle.Fill,
            AutoEllipsis = true,
            TextAlign = ContentAlignment.MiddleLeft
        };
        var copyScriptBtn = new Button
        {
            Text = "Copy C#",
            AutoSize = true,
            Dock = DockStyle.Right,
            Padding = new Padding(6, 1, 6, 1)
        };
        _copyScriptButton = copyScriptBtn;
        scriptCodeBox = new TextBox
        {
            Dock = DockStyle.Fill,
            Multiline = true,
            ReadOnly = true,
            ScrollBars = ScrollBars.Both,
            WordWrap = false,
            Font = new Font("Consolas", 9.5F)
        };
        var capturedScriptBox = scriptCodeBox;
        copyScriptBtn.Click += (_, _) =>
        {
            if (!string.IsNullOrEmpty(capturedScriptBox.Text))
                SafeClipboard.SetText(capturedScriptBox.Text, this);
        };
        scriptTopBar.Controls.Add(scriptInfoLabel);
        scriptTopBar.Controls.Add(copyScriptBtn);
        scriptLayout.Controls.Add(scriptTopBar, 0, 0);
        scriptLayout.Controls.Add(scriptCodeBox, 0, 1);
        scriptTab.Controls.Add(scriptLayout);

        tabs.TabPages.AddRange(new[] { propsTab, hexTab });
        tabs.SelectedIndexChanged += (_, _) => EnsureCurrentAdvancedTabLoaded();

        panel.Controls.Add(tabs);
        return (panel, tabs, propsTab, hexTab, schemaNotice, propTree, fieldLabel, fieldValueBox, applyFieldBtn, addArrayItemBtn, removeArrayItemBtn, jumpPptrBtn, hexBox, exportRawBtn, importRawBtn, exportJsonBtn, importJsonBtn, removeAssetBtn);
    }

    public void RefreshWorkspaceAfterSaveOrReload()
    {
        _gameObjectsWithMeshCache = null;
        _rootGameObjectsCache = null;
        long? previousPathId = _selectedEntry?.PathId;
        RefreshTypeFilterOptions();
        PopulateAssetList();

        if (previousPathId.HasValue)
            SelectAssetByPathId(previousPathId.Value, resetFiltersIfHidden: false);
    }

    public void SelectAssetByPathId(long pathId, bool resetFiltersIfHidden = true)
    {
        int idx = _filteredEntries.FindIndex(e => e.PathId == pathId);
        if (idx < 0 && resetFiltersIfHidden)
        {
            _suppressFilterEvents = true;
            try
            {
                _searchTimer.Stop();
                _searchBox.Text = string.Empty;
                if (_typeFilterBox.Items.Count > 0)
                    _typeFilterBox.SelectedIndex = 0;
            }
            finally
            {
                _suppressFilterEvents = false;
            }
            PopulateAssetList();
            idx = _filteredEntries.FindIndex(e => e.PathId == pathId);
        }

        if (idx >= 0 && idx < _assetListView.RowCount)
        {
            _assetListView.ClearSelection();
            _assetListView.Rows[idx].Selected = true;
            _assetListView.CurrentCell = _assetListView.Rows[idx].Cells[0];
            EnsureAssetRowVisible(idx);
        }
    }

    private void SafeSetFirstDisplayedRow(int rowIndex)
    {
        if (rowIndex < 0 || rowIndex >= _assetListView.RowCount)
            return;
        if (!_assetListView.IsHandleCreated || _assetListView.ClientSize.Height <= _assetListView.ColumnHeadersHeight + 4)
            return;
        try
        {
            _assetListView.FirstDisplayedScrollingRowIndex = rowIndex;
        }
        catch (InvalidOperationException)
        {
            // Grid not yet tall enough to display a row (e.g. brand new tab before layout).
        }
    }

    private void EnsureAssetRowVisible(int rowIndex)
    {
        if (rowIndex < 0 || rowIndex >= _assetListView.RowCount)
            return;
        if (!_assetListView.IsHandleCreated || _assetListView.ClientSize.Height <= _assetListView.ColumnHeadersHeight + 4)
            return;
        int first = _assetListView.FirstDisplayedScrollingRowIndex;
        int visibleCount = Math.Max(1, _assetListView.DisplayedRowCount(includePartialRow: false));
        if (first < 0 || rowIndex < first || rowIndex >= first + visibleCount)
            SafeSetFirstDisplayedRow(rowIndex);
    }

    private void RefreshTypeFilterOptions()
    {
        _suppressFilterEvents = true;
        try
        {
            string? current = _typeFilterBox.SelectedItem as string;
            _typeFilterBox.Items.Clear();
            _typeFilterBox.Items.Add("All");

            var distinctTypes = Document.Entries
                .Select(e => e.TypeName)
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .OrderBy(t => t, StringComparer.OrdinalIgnoreCase);

            bool hasGameObjects = false;
            bool hasMeshComponents = false;
            foreach (string t in distinctTypes)
            {
                _typeFilterBox.Items.Add(t);
                if (string.Equals(t, "GameObject", StringComparison.OrdinalIgnoreCase))
                {
                    hasGameObjects = true;
                    _isPrefabContainerDoc = !SceneViewerService.IsSceneDocument(Document);
                    _typeFilterBox.Items.Add(_isPrefabContainerDoc ? PrefabsFilterLabel : RootHierarchiesFilterLabel);
                    _typeFilterBox.Items.Add(GameObjectWithMeshFilter);
                }
                else if (string.Equals(t, "MeshFilter", StringComparison.OrdinalIgnoreCase) ||
                         string.Equals(t, "SkinnedMeshRenderer", StringComparison.OrdinalIgnoreCase))
                {
                    hasMeshComponents = true;
                }
            }

            if (!hasGameObjects || !hasMeshComponents)
                _typeFilterBox.Items.Remove(GameObjectWithMeshFilter);

            int maxFilterWidth = Math.Max(_typeFilterBox.Width, 160);
            foreach (var item in _typeFilterBox.Items)
            {
                int w = TextRenderer.MeasureText(item?.ToString() ?? string.Empty, _typeFilterBox.Font).Width + 28;
                if (w > maxFilterWidth) maxFilterWidth = w;
            }
            _typeFilterBox.DropDownWidth = Math.Min(maxFilterWidth, 380);

            int idx = current != null ? _typeFilterBox.Items.IndexOf(current) : 0;
            _typeFilterBox.SelectedIndex = idx >= 0 ? idx : 0;
        }
        finally
        {
            _suppressFilterEvents = false;
        }
    }

    private void PopulateAssetList(bool scrollToTop = false)
    {
        string query = _searchBox.Text.Trim();
        bool queryCouldBeId = query.Length > 0 && (char.IsDigit(query[0]) || query[0] == '-');
        string? selectedType = _typeFilterBox.SelectedIndex > 0 ? _typeFilterBox.SelectedItem as string : null;
        bool filterGoWithMesh = string.Equals(selectedType, GameObjectWithMeshFilter, StringComparison.Ordinal);
        bool filterRootGos = string.Equals(selectedType, PrefabsFilterLabel, StringComparison.Ordinal)
            || string.Equals(selectedType, RootHierarchiesFilterLabel, StringComparison.Ordinal);
        HashSet<long>? goWithMesh = filterGoWithMesh
            ? (_gameObjectsWithMeshCache ??= BuildGameObjectsWithMeshSet())
            : null;
        HashSet<long>? rootGos = filterRootGos
            ? (_rootGameObjectsCache ??= SceneViewerService.FindRootGameObjectIds(_service, Document, out _isPrefabContainerDoc))
            : null;
        long? prevPathId = _selectedEntry?.PathId;

        _suppressSelectionEvents = true;
        _assetListView.SuspendLayout();
        try
        {
            _assetListView.ClearSelection();
            _assetListView.RowCount = 0;
            _filteredEntries.Clear();
            foreach (var entry in Document.Entries)
            {
                if (filterGoWithMesh)
                {
                    if (!string.Equals(entry.TypeName, "GameObject", StringComparison.OrdinalIgnoreCase) ||
                        !goWithMesh!.Contains(entry.PathId))
                        continue;
                }
                else if (filterRootGos)
                {
                    if (!string.Equals(entry.TypeName, "GameObject", StringComparison.OrdinalIgnoreCase) ||
                        !rootGos!.Contains(entry.PathId))
                        continue;
                }
                else if (selectedType != null && !string.Equals(entry.TypeName, selectedType, StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                if (!string.IsNullOrEmpty(query))
                {
                    bool matches =
                        entry.Name.Contains(query, StringComparison.OrdinalIgnoreCase) ||
                        entry.TypeName.Contains(query, StringComparison.OrdinalIgnoreCase) ||
                        (queryCouldBeId && entry.PathId.ToString(CultureInfo.InvariantCulture).Contains(query, StringComparison.OrdinalIgnoreCase));
                    if (!matches)
                        continue;
                }

                _filteredEntries.Add(entry);
            }
            ApplyAssetSort();
            _assetListView.RowCount = _filteredEntries.Count;
            if (_filteredEntries.Count > 0)
            {
                int restoreIdx = prevPathId.HasValue
                    ? _filteredEntries.FindIndex(e => e.PathId == prevPathId.Value)
                    : -1;
                if (restoreIdx >= 0)
                {
                    _assetListView.Rows[restoreIdx].Selected = true;
                    _assetListView.CurrentCell = _assetListView.Rows[restoreIdx].Cells[0];
                    if (scrollToTop)
                        SafeSetFirstDisplayedRow(0);
                    else
                        EnsureAssetRowVisible(restoreIdx);
                }
                else
                {
                    SafeSetFirstDisplayedRow(0);
                    _assetListView.ClearSelection();
                    _assetListView.CurrentCell = null;
                }
            }
            _assetListView.Invalidate();
        }
        finally
        {
            _assetListView.ResumeLayout();
            _suppressSelectionEvents = false;
        }

        if (_assetListView.SelectedRows.Count == 0 && _selectedEntry != null)
        {
            _selectedEntry = null;
            ClearInspector();
            DocumentChanged?.Invoke(this, EventArgs.Empty);
        }

        FilterChanged?.Invoke(this, EventArgs.Empty);
    }

    private void OnAssetColumnHeaderClick(int columnIndex)
    {
        if (columnIndex < 0 || columnIndex >= _assetListView.Columns.Count)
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

        for (int i = 0; i < _assetListView.Columns.Count; i++)
        {
            _assetListView.Columns[i].HeaderCell.SortGlyphDirection =
                i == _sortColumnIndex ? _sortOrder : SortOrder.None;
        }

        PopulateAssetList(scrollToTop: true);
    }

    private void ApplyAssetSort()
    {
        if (_sortOrder == SortOrder.None || _sortColumnIndex < 0 || _filteredEntries.Count <= 1)
            return;

        int dir = _sortOrder == SortOrder.Ascending ? 1 : -1;
        _filteredEntries.Sort((a, b) =>
        {
            int cmp = _sortColumnIndex switch
            {
                0 => string.Compare(a.Name, b.Name, StringComparison.OrdinalIgnoreCase),
                1 => string.Compare(a.TypeName, b.TypeName, StringComparison.OrdinalIgnoreCase),
                2 => a.EffectiveSize.CompareTo(b.EffectiveSize),
                _ => 0
            };
            if (cmp == 0 && _sortColumnIndex != 0)
                cmp = string.Compare(a.Name, b.Name, StringComparison.OrdinalIgnoreCase);
            return cmp * dir;
        });
    }

    private HashSet<long> BuildGameObjectsWithMeshSet()
    {
        var result = new HashSet<long>();
        var extCache = new Dictionary<int, OpenAssetsDocument?>();
        var meshValidCache = new Dictionary<(OpenAssetsDocument Doc, long PathId), bool>();

        foreach (var entry in Document.Entries)
        {
            if (entry.IsRemoved)
                continue;

            bool isMeshFilter = string.Equals(entry.TypeName, "MeshFilter", StringComparison.OrdinalIgnoreCase);
            bool isSkinned = !isMeshFilter && string.Equals(entry.TypeName, "SkinnedMeshRenderer", StringComparison.OrdinalIgnoreCase);
            if (!isMeshFilter && !isSkinned)
                continue;

            var field = _service.GetAssetBaseField(Document, entry.PathId);
            if (field == null)
                continue;

            var meshPtr = field["m_Mesh"];
            if (meshPtr.IsDummy)
                continue;

            int meshFileId = meshPtr["m_FileID"].AsInt;
            long meshPathId = meshPtr["m_PathID"].AsLong;
            if (meshPathId == 0)
                continue;

            OpenAssetsDocument? meshDoc;
            if (meshFileId == 0)
            {
                meshDoc = Document;
            }
            else if (!extCache.TryGetValue(meshFileId, out meshDoc))
            {
                _service.TryResolveExternalDocument(Document, meshFileId, out meshDoc);
                extCache[meshFileId] = meshDoc;
            }

            if (meshDoc == null)
                continue;

            var meshKey = (meshDoc, meshPathId);
            if (!meshValidCache.TryGetValue(meshKey, out bool isValidMesh))
            {
                var meshInfo = meshDoc.Instance.file.GetAssetInfo(meshPathId);
                isValidMesh = meshInfo != null;
                if (isValidMesh)
                {
                    var meshField = _service.GetAssetBaseField(meshDoc, meshPathId);
                    isValidMesh = meshField != null &&
                        string.Equals(meshField.TypeName, "Mesh", StringComparison.OrdinalIgnoreCase);
                }
                meshValidCache[meshKey] = isValidMesh;
            }

            if (!isValidMesh)
                continue;

            var goPtr = field["m_GameObject"];
            if (goPtr.IsDummy || goPtr["m_FileID"].AsInt != 0)
                continue;

            long goPathId = goPtr["m_PathID"].AsLong;
            if (goPathId != 0)
                result.Add(goPathId);
        }
        return result;
    }

    private static string FormatListDisplayName(AssetEntry entry)
    {
        if (entry.IsRemoved) return $"[×] {entry.Name}";
        if (entry.IsModified) return $"● {entry.Name}";
        return entry.Name;
    }

    private static string FormatByteSize(ulong bytes)
    {
        if (bytes < 1024) return $"{bytes} B";
        if (bytes < 1024 * 1024) return $"{bytes / 1024.0:F1} KB";
        return $"{bytes / (1024.0 * 1024.0):F2} MB";
    }

    private List<AssetEntry> GetSelectedEntries()
    {
        var indices = new List<int>();
        foreach (DataGridViewRow row in _assetListView.SelectedRows)
        {
            if (row.Index >= 0 && row.Index < _filteredEntries.Count)
                indices.Add(row.Index);
        }
        indices.Sort();
        var list = new List<AssetEntry>(indices.Count);
        foreach (int i in indices)
            list.Add(_filteredEntries[i]);
        return list;
    }

    private void ExportSelectedBatch(List<AssetEntry> entries)
    {
        using var fbd = new FolderBrowserDialog
        {
            Description = $"Choose output folder to export {entries.Count} selected asset(s) from {Document.FileName}"
        };
        if (fbd.ShowDialog(this) != DialogResult.OK) return;

        var res = _service.ExportAllMedia(Document, fbd.SelectedPath, entriesOverride: entries);
        Localization.ShowMessageBox(
            this,
            $"Exported {res.ExportedAssets} / {res.TotalAssets} selected assets.\n" +
            $"Textures: {res.TexturesExported}  •  Sounds: {res.SoundsExported}  •  Meshes: {res.MeshesExported}\n" +
            $"Errors: {res.Errors.Count}",
            "Export Selected",
            MessageBoxButtons.OK,
            MessageBoxIcon.Information);
    }

    private void MarkSelectedRemovedBatch(List<AssetEntry> entries)
    {
        var targets = entries.Where(e => !e.IsRemoved).ToList();
        if (targets.Count == 0) return;
        var confirm = Localization.ShowMessageBox(
            this,
            $"Mark {targets.Count} selected assets as removed when saving?",
            "Confirm Remove Assets",
            MessageBoxButtons.YesNo,
            MessageBoxIcon.Question);
        if (confirm != DialogResult.Yes) return;

        foreach (var entry in targets)
            _service.MarkAssetRemoved(Document, entry.PathId);
        _assetListView.Invalidate();
        if (_selectedEntry != null)
            LoadAssetIntoInspector(_selectedEntry);
        DocumentChanged?.Invoke(this, EventArgs.Empty);
    }

    private void RevertSelectedBatch(List<AssetEntry> entries)
    {
        var targets = entries.Where(e => e.IsModified || e.IsRemoved).ToList();
        if (targets.Count == 0) return;

        foreach (var entry in targets)
            _service.RevertAsset(Document, entry.PathId);
        _assetListView.Invalidate();
        if (_selectedEntry != null)
            LoadAssetIntoInspector(_selectedEntry);
        DocumentChanged?.Invoke(this, EventArgs.Empty);
    }

    private static string FormatEntryStatusSuffix(AssetEntry entry)
    {
        if (entry.IsRemoved) return "  [Removed]";
        if (entry.IsModified) return "  [Modified]";
        return string.Empty;
    }

    private void OnAssetSelected()
    {
        if (_assetListView.SelectedRows.Count == 0)
        {
            _selectedEntry = null;
            ClearInspector();
            DocumentChanged?.Invoke(this, EventArgs.Empty);
            return;
        }

        int selIdx = _assetListView.CurrentRow is { Selected: true } curRow
            ? curRow.Index
            : _assetListView.SelectedRows[0].Index;
        if (selIdx < 0 || selIdx >= _filteredEntries.Count)
        {
            _selectedEntry = null;
            ClearInspector();
            DocumentChanged?.Invoke(this, EventArgs.Empty);
            return;
        }

        var entry = _filteredEntries[selIdx];
        _selectedEntry = entry;
        LoadAssetIntoInspector(entry);
        DocumentChanged?.Invoke(this, EventArgs.Empty);
    }

    private void ClearInspector()
    {
        StopCurrentAudio();
        _assetHeaderLabel.Text = Localization.T("ws_select_asset");
        _exportAssetButton.Enabled = false;
        _revertAssetButton.Visible = false;
        _advancedToggle.Enabled = false;
        _activeDedicatedPanel = null;
        _propsLoadedForCurrent = false;
        _hexLoadedForCurrent = false;

        _propertyTree.Nodes.Clear();
        _selectedPropertyNode = null;
        _selectedArrayNode = null;
        _selectedArrayElementIndex = -1;
        _selectedPptrTarget = null;
        _selectedFieldLabel.Text = "Field: (select a value)";
        _fieldValueBox.Text = string.Empty;
        _fieldValueBox.Enabled = false;
        _applyFieldButton.Enabled = false;
        _addArrayItemButton.Enabled = false;
        _removeArrayItemButton.Enabled = false;
        _jumpPptrButton.Enabled = false;
        _schemaNoticeLabel.Visible = false;

        SetPictureBoxImage(_texturePictureBox, null);
        SetPictureBoxImage(_spritePictureBox, null);
        _textureLoadVersion++;
        _audioLoadVersion++;
        _currentTexturePng = null;
        _currentSpriteInfo = null;
        _currentAudioWav = null;
        _currentAudioRaw = null;
        _currentFontInfo = null;
        _currentFontBytes = null;
        _currentVideoInfo = null;
        _currentVideoBytes = null;
        _meshPreviewControl.SetMesh(null);
        _particlePreviewControl.SetParticleSystem(null);
        _goPreviewParticle.SetParticleSystem(null);
        _hexBox.Text = string.Empty;

        ShowContentPanel(_emptySelectionPanel);
    }

    private void LoadAssetIntoInspector(AssetEntry entry)
    {
        StopCurrentAudio();
        _propsLoadedForCurrent = false;
        _hexLoadedForCurrent = false;
        _scriptLoadedForCurrent = false;
        _selectedPropertyNode = null;
        _propertyTree.Nodes.Clear();
        _hexBox.Text = string.Empty;
        _scriptCodeBox.Text = string.Empty;
        _scriptInfoLabel.Text = Localization.T("script_hint");

        bool isScriptAsset = string.Equals(entry.TypeName, "MonoBehaviour", StringComparison.OrdinalIgnoreCase) ||
                             string.Equals(entry.TypeName, "MonoScript", StringComparison.OrdinalIgnoreCase);
        bool hasScriptTab = _advancedTabs.TabPages.Contains(_scriptTab);
        if (isScriptAsset && !hasScriptTab)
            _advancedTabs.TabPages.Add(_scriptTab);
        else if (!isScriptAsset && hasScriptTab)
            _advancedTabs.TabPages.Remove(_scriptTab);

        string sizeText = entry.IsStreamed
            ? $"{FormatByteSize(entry.EffectiveSize)} (streamed, header {FormatByteSize(entry.ByteSize)})"
            : FormatByteSize(entry.ByteSize);
        _assetHeaderLabel.Text = $"{entry.Name}   •   {entry.TypeName}   •   {sizeText}   •   #{entry.PathId}{FormatEntryStatusSuffix(entry)}";
        _exportAssetButton.Enabled = true;
        _revertAssetButton.Visible = entry.IsModified || entry.IsRemoved;
        _advancedToggle.Enabled = true;

        _exportRawButton.Enabled = true;
        _importRawButton.Enabled = !entry.IsRemoved;
        _exportJsonButton.Enabled = true;
        _importJsonButton.Enabled = !entry.IsRemoved;
        _removeAssetButton.Enabled = !entry.IsRemoved;

        Control? dedicated = null;
        try
        {
            dedicated = LoadDedicatedView(entry);
        }
        catch
        {
            dedicated = null;
        }
        _activeDedicatedPanel = dedicated;

        if (_advancedToggle.Checked || dedicated == null)
        {
            ShowContentPanel(_advancedPanel);
            EnsureCurrentAdvancedTabLoaded();
        }
        else
        {
            ShowContentPanel(dedicated);
        }
    }

    private Control? LoadDedicatedView(AssetEntry entry)
    {
        string type = entry.TypeName;

        if (string.Equals(type, "Texture2D", StringComparison.OrdinalIgnoreCase))
        {
            _replaceTextureButton.Enabled = !entry.IsRemoved;
            _texFormatCombo.Enabled = !entry.IsRemoved;
            _currentTexturePng = null;
            _exportPngButton.Enabled = false;
            SetPictureBoxImage(_texturePictureBox, null);
            _textureInfoLabel.Text = "Decoding texture...";

            int loadVersion = ++_textureLoadVersion;
            long targetPathId = entry.PathId;
            _ = LoadTexturePreviewAsync(targetPathId, loadVersion);
            return _texturePanel;
        }

        if (string.Equals(type, "Sprite", StringComparison.OrdinalIgnoreCase) &&
            AssetObjectService.TryReadSprite(_service, Document, entry.PathId, out var spriteInfo, out _) && spriteInfo != null)
        {
            _currentSpriteInfo = spriteInfo;
            _replaceSpriteButton.Enabled = !entry.IsRemoved && spriteInfo.TexturePathId != 0;
            _spriteFormatCombo.Enabled = !entry.IsRemoved && spriteInfo.TexturePathId != 0;
            _openSpriteTextureButton.Enabled = spriteInfo.TextureFileId == 0 && spriteInfo.TexturePathId != 0;
            if (spriteInfo.CroppedPngBytes != null)
            {
                SetPictureBoxImage(_spritePictureBox, CreatePreviewBitmapFromPng(spriteInfo.CroppedPngBytes));
                _exportSpritePngButton.Enabled = true;
            }
            else
            {
                SetPictureBoxImage(_spritePictureBox, null);
                _exportSpritePngButton.Enabled = false;
            }
            _spriteInfoLabel.Text = $"{spriteInfo.RectW:0.#} × {spriteInfo.RectH:0.#}  •  PPU: {spriteInfo.PixelsPerUnit:0.##}";
            return _spritePanel;
        }

        if (string.Equals(type, "AudioClip", StringComparison.OrdinalIgnoreCase))
        {
            _currentAudioWav = null;
            _currentAudioRaw = null;
            _replaceAudioButton.Enabled = !entry.IsRemoved;
            _exportFsbButton.Enabled = false;
            _exportWavButton.Enabled = false;
            _audioPlayer.SetLoading(entry.Name);

            int loadVersion = ++_audioLoadVersion;
            long targetPathId = entry.PathId;
            string clipName = entry.Name;
            _ = LoadAudioPreviewAsync(targetPathId, clipName, loadVersion);
            return _audioPanel;
        }

        if (string.Equals(type, "Mesh", StringComparison.OrdinalIgnoreCase))
        {
            var meshField = _service.GetAssetBaseField(Document, entry.PathId);
            string? meshErr = null;
            if (meshField != null && MeshExportService.TryExtractPreviewData(Document, meshField, out var previewData, out meshErr) && previewData != null)
            {
                _meshPreviewControl.SetMesh(previewData);
                _importObjButton.Enabled = !entry.IsRemoved;
                _exportObjButton.Enabled = !entry.IsRemoved;
                _meshInfoLabel.Text = $"Verts: {previewData.Vertices.Length:N0}  •  Tris: {previewData.TriangleIndices.Length / 3:N0}";
            }
            else
            {
                _meshPreviewControl.SetMesh(null);
                _importObjButton.Enabled = !entry.IsRemoved && meshField != null;
                _exportObjButton.Enabled = false;
                _meshInfoLabel.Text = $"Cannot preview mesh: {meshErr ?? "no schema"}";
            }
            return _meshPanel;
        }

        if (string.Equals(type, "Material", StringComparison.OrdinalIgnoreCase) &&
            AssetObjectService.TryReadMaterial(_service, Document, entry.PathId, out var matInfo) && matInfo != null)
        {
            PopulateMaterialPanel(matInfo, !entry.IsRemoved);
            return _materialPanel;
        }

        if (string.Equals(type, "AnimationClip", StringComparison.OrdinalIgnoreCase) &&
            AssetObjectService.TryReadAnimationClip(_service, Document, entry.PathId, out var animInfo) && animInfo != null)
        {
            PopulateAnimationPanel(animInfo, !entry.IsRemoved);
            return _animPanel;
        }

        if (string.Equals(type, "GameObject", StringComparison.OrdinalIgnoreCase) &&
            AssetObjectService.TryReadGameObject(_service, Document, entry.PathId, out var goInfo) && goInfo != null)
        {
            PopulateGameObjectPanel(entry.PathId, goInfo, !entry.IsRemoved);
            return _gameObjectPanel;
        }

        if ((string.Equals(type, "Prefab", StringComparison.OrdinalIgnoreCase) ||
             string.Equals(type, "PrefabInstance", StringComparison.OrdinalIgnoreCase) ||
             entry.TypeId == 1001))
        {
            var pf = _service.GetAssetBaseField(Document, entry.PathId);
            var rootPtr = pf?["m_RootGameObject"];
            if (rootPtr != null && !rootPtr.IsDummy &&
                (rootPtr["m_FileID"].IsDummy || rootPtr["m_FileID"].AsInt == 0))
            {
                long rootGoId = rootPtr["m_PathID"].AsLong;
                if (rootGoId != 0 &&
                    AssetObjectService.TryReadGameObject(_service, Document, rootGoId, out var rootGoInfo) &&
                    rootGoInfo != null)
                {
                    PopulateGameObjectPanel(rootGoId, rootGoInfo, !entry.IsRemoved);
                    return _gameObjectPanel;
                }
            }
        }

        if ((string.Equals(type, "Transform", StringComparison.OrdinalIgnoreCase) ||
             string.Equals(type, "RectTransform", StringComparison.OrdinalIgnoreCase)) &&
            AssetObjectService.TryReadTransform(_service, Document, entry.PathId, out var trInfo) && trInfo != null)
        {
            PopulateTransformPanel(trInfo, !entry.IsRemoved);
            return _transformPanel;
        }

        if (string.Equals(type, "Shader", StringComparison.OrdinalIgnoreCase) &&
            AssetObjectService.TryReadShader(_service, Document, entry.PathId, out var shaderInfo) && shaderInfo != null)
        {
            _shaderSummaryBox.Text = shaderInfo.SummaryText;
            return _shaderPanel;
        }

        if (string.Equals(type, "Font", StringComparison.OrdinalIgnoreCase) &&
            AssetObjectService.TryReadFont(_service, Document, entry.PathId, out var fontInfo, out byte[] fontBytes) && fontInfo != null)
        {
            _currentFontInfo = fontInfo;
            _currentFontBytes = fontBytes;
            _fontInfoLabel.Text = fontInfo.HasFontData
                ? $"{fontInfo.Name}  •  Size: {fontInfo.FontSize}  •  Embedded: {FormatByteSize((uint)fontInfo.FontDataLength)} ({fontInfo.Extension})"
                : $"{fontInfo.Name}  •  Size: {fontInfo.FontSize}  •  No embedded font bytes";
            _fontExportBtn.Enabled = fontInfo.HasFontData;
            _fontReplaceBtn.Enabled = !entry.IsRemoved;
            return _fontPanel;
        }

        if (string.Equals(type, "VideoClip", StringComparison.OrdinalIgnoreCase) &&
            AssetObjectService.TryReadVideoClip(_service, Document, entry.PathId, out var vidInfo, out byte[] vidBytes, out string? vidErr) && vidInfo != null)
        {
            _currentVideoInfo = vidInfo;
            _currentVideoBytes = vidBytes;
            bool hasVideo = vidBytes.Length > 0;
            _videoInfoLabel.Text = hasVideo
                ? $"{vidInfo.Name}  •  {vidInfo.Width} × {vidInfo.Height}  •  {vidInfo.FrameRate:0.##} fps  •  {FormatByteSize((uint)vidBytes.Length)} ({vidInfo.Extension})\nSource: {vidInfo.OriginalPath}"
                : $"{vidInfo.Name}  •  {vidInfo.Width} × {vidInfo.Height}  •  {vidErr ?? "No video data"}";
            _videoPlayBtn.Enabled = hasVideo;
            _videoExportBtn.Enabled = hasVideo;
            _videoReplaceBtn.Enabled = !entry.IsRemoved;
            return _videoPanel;
        }

        if (string.Equals(type, "ParticleSystem", StringComparison.OrdinalIgnoreCase) &&
            AssetObjectService.TryReadParticleSystem(_service, Document, entry.PathId, out var psInfo) && psInfo != null)
        {
            _particlePreviewControl.SetParticleSystem(psInfo);
            _particleInfoLabel.Text = $"Life: {psInfo.StartLifetime:0.##}s  •  Speed: {psInfo.StartSpeed:0.##}  •  Size: {psInfo.StartSize:0.##}  •  Rate: {psInfo.RateOverTime:0.#}/s";
            return _particlePanel;
        }

        if (_service.TryGetTextAssetContent(Document, entry.PathId, out string scriptText))
        {
            const int maxTextDisplayChars = 512_000;
            bool truncated = scriptText.Length > maxTextDisplayChars;
            _textEditorBox.Text = truncated
                ? $"[Preview truncated to {maxTextDisplayChars:N0} of {scriptText.Length:N0} chars - use Export/Import .txt... for full file]\r\n\r\n" + scriptText[..maxTextDisplayChars]
                : scriptText;
            _textEditorBox.Enabled = !entry.IsRemoved && !truncated;
            _applyTextButton.Enabled = !entry.IsRemoved && !truncated;
            _exportTextButton.Enabled = true;
            _importTextButton.Enabled = !entry.IsRemoved;
            return _textPanel;
        }

        return null;
    }

    private void PopulateMaterialPanel(MaterialInfo mat, bool editable)
    {
        _matKeywordsBox.Text = mat.ShaderKeywords;
        _matKeywordsBox.Enabled = editable;
        _matApplyButton.Enabled = editable;

        _matTexturesList.BeginUpdate();
        try
        {
            _matTexturesList.Items.Clear();
            foreach (var tex in mat.Textures)
            {
                var item = new ListViewItem(tex.SlotName);
                item.SubItems.Add(tex.ResolvedName);
                item.Tag = tex;
                _matTexturesList.Items.Add(item);
            }
        }
        finally
        {
            _matTexturesList.EndUpdate();
        }
        _matOpenTextureButton.Enabled = false;
        _matSwapTextureButton.Enabled = false;
        _matReplaceImageButton.Enabled = false;

        _matColorEdits.Clear();
        _matColorsFlow.Controls.Clear();
        foreach (var col in mat.Colors)
        {
            _matColorEdits[col.Name] = (col.R, col.G, col.B, col.A);
            var btn = new Button
            {
                Text = col.Name,
                AutoSize = true,
                Padding = new Padding(6, 3, 6, 3),
                BackColor = ColorFromFloats(col.R, col.G, col.B),
                ForeColor = (0.299f * col.R + 0.587f * col.G + 0.114f * col.B) > 0.55f ? Color.Black : Color.White,
                Enabled = editable,
                Tag = "ColorSwatch"
            };
            string colorName = col.Name;
            btn.Click += (_, _) =>
            {
                var cur = _matColorEdits[colorName];
                using var cd = new ColorDialog { Color = ColorFromFloats(cur.R, cur.G, cur.B), FullOpen = true };
                if (cd.ShowDialog(this) != DialogResult.OK) return;
                float r = cd.Color.R / 255f;
                float g = cd.Color.G / 255f;
                float b = cd.Color.B / 255f;
                _matColorEdits[colorName] = (r, g, b, cur.A);
                btn.BackColor = cd.Color;
                btn.ForeColor = (0.299f * r + 0.587f * g + 0.114f * b) > 0.55f ? Color.Black : Color.White;
            };
            _matColorsFlow.Controls.Add(btn);
        }

        _matFloatsGrid.Rows.Clear();
        _matFloatsGrid.ReadOnly = !editable;
        foreach (var fl in mat.Floats)
        {
            _matFloatsGrid.Rows.Add(fl.Name, fl.Value.ToString("G9", CultureInfo.InvariantCulture));
        }
    }

    private void PopulateAnimationPanel(AnimationClipInfo anim, bool editable)
    {
        _currentAnimJson = anim.SummaryJson;
        _animSummaryLabel.Text =
            $"Duration: {anim.Duration:F3} s   •   Legacy: {anim.Legacy}   •   Compressed: {anim.Compressed}\n" +
            $"Curves: Rot: {anim.RotationCurves}  |  Euler: {anim.EulerCurves}  |  Pos: {anim.PositionCurves}  |  Scale: {anim.ScaleCurves}  |  Float: {anim.FloatCurves}  |  PPtr: {anim.PPtrCurves}  |  Events: {anim.EventCount}";
        _animSampleRateBox.Text = anim.SampleRate.ToString("G9", CultureInfo.InvariantCulture);
        _animWrapModeBox.Text = anim.WrapMode.ToString(CultureInfo.InvariantCulture);
        _animLoopCheck.Checked = anim.LoopTime;

        _animSampleRateBox.Enabled = editable;
        _animWrapModeBox.Enabled = editable;
        _animLoopCheck.Enabled = editable;
        _animApplyButton.Enabled = editable;
    }

    private void PopulateGameObjectPanel(long goPathId, GameObjectInfo go, bool editable)
    {
        _goNameBox.Text = go.Name;
        _goActiveCheck.Checked = go.IsActive;
        _goLayerBox.Text = go.Layer.ToString(CultureInfo.InvariantCulture);
        _goTagBox.Text = go.Tag.ToString(CultureInfo.InvariantCulture);

        _goNameBox.Enabled = editable;
        _goActiveCheck.Enabled = editable;
        _goLayerBox.Enabled = editable;
        _goTagBox.Enabled = editable;
        _goApplyButton.Enabled = editable;

        _goComponentsList.BeginUpdate();
        try
        {
            _goComponentsList.Items.Clear();
            foreach (var c in go.Components)
            {
                var item = new ListViewItem(c.TypeName);
                item.SubItems.Add(c.DisplayName);
                item.SubItems.Add(c.FileId == 0 ? $"#{c.PathId}" : $"Ext({c.FileId}):#{c.PathId}");
                item.Tag = c;
                _goComponentsList.Items.Add(item);
            }
        }
        finally
        {
            _goComponentsList.EndUpdate();
        }
        _goOpenComponentButton.Enabled = false;
        _goViewScriptBtn.Enabled = false;
        _goAddComponentButton.Enabled = editable;
        _goRemoveComponentButton.Enabled = false;
        _goOpenIn3DBtn.Enabled = true;
        _goDuplicateBtn.Enabled = editable;

        // Populate inline local Transform fields if this GameObject has a local Transform/RectTransform.
        _currentGoTransformPathId = 0;
        _goTransformDirty = false;
        var localTrRef = go.Components.FirstOrDefault(c =>
            c.FileId == 0 &&
            (string.Equals(c.TypeName, "Transform", StringComparison.OrdinalIgnoreCase) ||
             string.Equals(c.TypeName, "RectTransform", StringComparison.OrdinalIgnoreCase)));
        _suppressGoTransformEvents = true;
        try
        {
            if (localTrRef != null &&
                AssetObjectService.TryReadTransform(_service, Document, localTrRef.PathId, out var tr) && tr != null)
            {
                _currentGoTransformPathId = localTrRef.PathId;
                var euler = SceneViewerService.QuaternionToEulerDegrees(new System.Numerics.Quaternion(tr.RotX, tr.RotY, tr.RotZ, tr.RotW));
                _goPosBoxes[0].Text = tr.PosX.ToString("0.###", CultureInfo.InvariantCulture);
                _goPosBoxes[1].Text = tr.PosY.ToString("0.###", CultureInfo.InvariantCulture);
                _goPosBoxes[2].Text = tr.PosZ.ToString("0.###", CultureInfo.InvariantCulture);
                _goRotEulerBoxes[0].Text = euler.X.ToString("0.##", CultureInfo.InvariantCulture);
                _goRotEulerBoxes[1].Text = euler.Y.ToString("0.##", CultureInfo.InvariantCulture);
                _goRotEulerBoxes[2].Text = euler.Z.ToString("0.##", CultureInfo.InvariantCulture);
                _goScaleBoxes[0].Text = tr.ScaleX.ToString("0.###", CultureInfo.InvariantCulture);
                _goScaleBoxes[1].Text = tr.ScaleY.ToString("0.###", CultureInfo.InvariantCulture);
                _goScaleBoxes[2].Text = tr.ScaleZ.ToString("0.###", CultureInfo.InvariantCulture);
                _goTransformRow.Visible = true;
                foreach (var b in _goPosBoxes) b.Enabled = editable;
                foreach (var b in _goRotEulerBoxes) b.Enabled = editable;
                foreach (var b in _goScaleBoxes) b.Enabled = editable;
            }
            else
            {
                _goTransformRow.Visible = false;
            }
        }
        finally
        {
            _suppressGoTransformEvents = false;
        }

        var renderTarget = SceneViewerService.ResolveGameObjectRenderTarget(_service, Document, goPathId);
        _goChangeMeshItem.Enabled = editable && renderTarget is { HasMeshFilter: true };
        _goChangeMatItem.Enabled = editable && renderTarget is { HasRenderer: true };
        _goReplaceTexItem.Enabled = editable && renderTarget is { HasRenderer: true } or { HasSpriteRenderer: true };
        _goEditMenuBtn.Enabled = _goChangeMeshItem.Enabled || _goChangeMatItem.Enabled || _goReplaceTexItem.Enabled;

        PopulateGameObjectHierarchy(goPathId, go);
        LoadGameObjectVisualPreview(goPathId);
        RefreshGameObjectScripts(goPathId);
    }

    private void RefreshGameObjectScripts(long goPathId)
    {
        _goScripts = MonoScriptDecompilerService.CollectGameObjectScripts(
            _service,
            Document,
            goPathId,
            includeChildren: _goIncludeChildScriptsCheck.Checked);

        _goScriptsTab.Text = $"Scripts ({_goScripts.Count})";
        _goScriptSelector.Items.Clear();

        if (_goScripts.Count == 0)
        {
            _goOpenScriptCompBtn.Enabled = false;
            _goCopyScriptBtn.Enabled = false;
            _goScriptInfoLabel.Text = _goIncludeChildScriptsCheck.Checked
                ? "No MonoBehaviour scripts found on this GameObject or its children."
                : "No MonoBehaviour scripts attached directly to this GameObject.";
            _goScriptCodeBox.Text = "// No scripts attached.";
            return;
        }

        foreach (var att in _goScripts)
        {
            string scope = att.IsOnChild ? att.HierarchyPath : "Self";
            string asm = string.IsNullOrWhiteSpace(att.Metadata.AssemblyName)
                ? string.Empty
                : $" ({Path.GetFileNameWithoutExtension(att.Metadata.AssemblyName)})";
            string off = att.Metadata.IsEnabled ? string.Empty : "[off] ";
            _goScriptSelector.Items.Add($"[{scope}] {off}{att.Metadata.FullTypeName}{asm}");
        }
        _goScriptSelector.SelectedIndex = 0;
    }

    private async Task LoadSelectedGameObjectScriptAsync()
    {
        int idx = _goScriptSelector.SelectedIndex;
        if (idx < 0 || idx >= _goScripts.Count)
            return;

        var att = _goScripts[idx];
        int reqId = ++_goScriptLoadVersion;
        _goOpenScriptCompBtn.Enabled = true;
        _goCopyScriptBtn.Enabled = false;

        string asmDisplay = string.IsNullOrWhiteSpace(att.Metadata.AssemblyName) ? "(unknown)" : att.Metadata.AssemblyName;
        _goScriptInfoLabel.Text = $"Type: {att.Metadata.FullTypeName}  |  Assembly: {asmDisplay}  |  Object: {att.HierarchyPath} (#{att.MonoBehaviourPathId})";
        _goScriptCodeBox.Text = "// Loading script metadata and decompiling C# source...";

        var (ok, decompiled, fieldsSummary, err) = await Task.Run(() =>
        {
            string fields = MonoScriptDecompilerService.FormatMonoBehaviourFieldsSummary(_service, att.OwnerDoc, att.MonoBehaviourPathId);
            bool success = MonoScriptDecompilerService.TryDecompileScriptMetadata(att.Metadata, att.OwnerDoc.FilePath, out var res, out var error);
            return (success, res, fields, error);
        });

        if (IsDisposed || reqId != _goScriptLoadVersion)
            return;

        var sb = new StringBuilder();
        if (!string.IsNullOrWhiteSpace(fieldsSummary))
        {
            sb.Append("// Serialized values on ").Append(att.GameObjectName).Append(" (#").Append(att.MonoBehaviourPathId).AppendLine("):");
            sb.Append(fieldsSummary);
            sb.AppendLine();
        }

        if (ok && decompiled != null)
        {
            sb.Append(decompiled.SourceCode);
        }
        else
        {
            sb.AppendLine("// Note: Full C# method bodies require Mono Managed/*.dll files.");
            if (!string.IsNullOrWhiteSpace(err))
                sb.Append("// ").AppendLine(err.Replace("\n", "\n// "));
            sb.AppendLine();
            if (!string.IsNullOrWhiteSpace(att.Metadata.Namespace))
            {
                sb.Append("namespace ").Append(att.Metadata.Namespace).AppendLine();
                sb.AppendLine("{");
                sb.Append("    public class ").Append(att.Metadata.ClassName).AppendLine(" : MonoBehaviour");
                sb.AppendLine("    {");
                sb.AppendLine("        // Metadata resolved from MonoScript (method bodies unavailable in IL2CPP/stripped build).");
                sb.AppendLine("    }");
                sb.AppendLine("}");
            }
            else
            {
                sb.Append("public class ").Append(att.Metadata.ClassName).AppendLine(" : MonoBehaviour");
                sb.AppendLine("{");
                sb.AppendLine("    // Metadata resolved from MonoScript (method bodies unavailable in IL2CPP/stripped build).");
                sb.AppendLine("}");
            }
        }

        _goScriptCodeBox.Text = sb.ToString().Replace("\r\n", "\n").Replace("\n", Environment.NewLine);
        _goCopyScriptBtn.Enabled = _goScriptCodeBox.TextLength > 0;
    }

    private void PopulateGameObjectHierarchy(long rootGoPathId, GameObjectInfo rootGo)
    {
        _goOpenChildButton.Enabled = false;
        _goHierarchyTree.BeginUpdate();
        try
        {
            _goHierarchyTree.Nodes.Clear();

            var visited = new HashSet<long> { rootGoPathId };
            int nodeCount = 0;
            const int maxNodes = 500;
            const int maxDepth = 16;

            var rootNode = new TreeNode(FormatGameObjectNodeLabel(rootGo.Name, rootGo.IsActive, rootGoPathId))
            {
                Tag = rootGoPathId
            };

            AddChildGameObjectNodes(rootNode, rootGoPathId, depth: 0, visited, ref nodeCount, maxNodes, maxDepth);

            if (nodeCount > 0)
            {
                _goHierarchyTree.Nodes.Add(rootNode);
                rootNode.Expand();
                _goHierarchyLabel.Text = nodeCount >= maxNodes
                    ? $"Hierarchy ({nodeCount}+):"
                    : $"Hierarchy ({nodeCount}):";
                _goHierarchySection.Visible = true;
                _goLeftCol.RowStyles[1].Height = 45F;
                _goLeftCol.RowStyles[2].Height = 55F;
            }
            else
            {
                _goHierarchySection.Visible = false;
                _goLeftCol.RowStyles[1].Height = 100F;
                _goLeftCol.RowStyles[2].Height = 0F;
            }
        }
        finally
        {
            _goHierarchyTree.EndUpdate();
        }
    }

    private void AddChildGameObjectNodes(
        TreeNode parentNode,
        long goPathId,
        int depth,
        HashSet<long> visited,
        ref int nodeCount,
        int maxNodes,
        int maxDepth)
    {
        if (depth >= maxDepth || nodeCount >= maxNodes)
            return;

        var goField = _service.GetAssetBaseField(Document, goPathId);
        if (goField == null)
            return;

        var compArray = goField["m_Component"]["Array"];
        if (compArray.IsDummy || compArray.Children == null)
            return;

        long transformId = 0;
        foreach (var item in compArray.Children)
        {
            var pptr = item["component"];
            if (pptr.IsDummy)
                pptr = item["second"];
            if (pptr.IsDummy || pptr["m_FileID"].Value == null || pptr["m_PathID"].Value == null)
                continue;
            if (pptr["m_FileID"].AsInt != 0)
                continue;
            long compId = pptr["m_PathID"].AsLong;
            if (compId == 0)
                continue;

            var compField = _service.GetAssetBaseField(Document, compId);
            if (compField != null && compField.TypeName is "Transform" or "RectTransform")
            {
                transformId = compId;
                break;
            }
        }

        if (transformId == 0)
            return;

        var trField = _service.GetAssetBaseField(Document, transformId);
        if (trField == null)
            return;

        var childrenArr = trField["m_Children"]["Array"];
        if (childrenArr.IsDummy || childrenArr.Children == null)
            return;

        foreach (var ch in childrenArr.Children)
        {
            if (nodeCount >= maxNodes)
                break;
            if (ch["m_FileID"].AsInt != 0)
                continue;
            long chTrId = ch["m_PathID"].AsLong;
            if (chTrId == 0)
                continue;

            var chTrField = _service.GetAssetBaseField(Document, chTrId);
            if (chTrField == null || chTrField["m_GameObject"]["m_FileID"].AsInt != 0)
                continue;

            long chGoId = chTrField["m_GameObject"]["m_PathID"].AsLong;
            if (chGoId == 0 || !visited.Add(chGoId))
                continue;

            var chGoField = _service.GetAssetBaseField(Document, chGoId);
            if (chGoField == null)
                continue;

            string chName = chGoField["m_Name"].IsDummy ? $"<GameObject #{chGoId}>" : chGoField["m_Name"].AsString;
            var chActiveField = chGoField["m_IsActive"];
            bool chActive = chActiveField.IsDummy || chActiveField.Value == null ||
                (chActiveField.Value.ValueType == AssetsTools.NET.AssetValueType.UInt8
                    ? chActiveField.AsByte != 0
                    : chActiveField.AsBool);

            var childNode = new TreeNode(FormatGameObjectNodeLabel(chName, chActive, chGoId))
            {
                Tag = chGoId
            };
            parentNode.Nodes.Add(childNode);
            nodeCount++;

            AddChildGameObjectNodes(childNode, chGoId, depth + 1, visited, ref nodeCount, maxNodes, maxDepth);
        }
    }

    private static string FormatGameObjectNodeLabel(string name, bool isActive, long pathId)
    {
        string display = string.IsNullOrWhiteSpace(name) ? $"<GameObject #{pathId}>" : name;
        return isActive ? $"{display}  (#{pathId})" : $"{display} [inactive]  (#{pathId})";
    }

    private void LoadGameObjectVisualPreview(long rootGoPathId)
    {
        _goPreviewMesh.SetMesh(null);
        _goPreviewMesh.Visible = false;
        SetPictureBoxImage(_goPreviewPicture, null);
        _goPreviewPicture.Visible = false;
        _goPreviewParticle.SetParticleSystem(null);
        _goPreviewParticle.Visible = false;
        _goPreviewEmptyLabel.Visible = true;
        _goPreviewInfoLabel.Text = "Preview:";

        var visited = new HashSet<long>();
        var queue = new Queue<(long GoId, System.Numerics.Matrix4x4 WorldMat)>();
        queue.Enqueue((rootGoPathId, System.Numerics.Matrix4x4.Identity));

        var meshCache = new Dictionary<(Core.Models.OpenAssetsDocument Doc, long PathId), MeshPreviewData?>();
        var texPngCache = new Dictionary<(Core.Models.OpenAssetsDocument Doc, long PathId), byte[]?>();
        var collectedParts = new List<(MeshPreviewData Mesh, bool IsStaticBatch, System.Numerics.Matrix4x4 WorldMat, List<byte[]?> Textures)>();
        (Core.Models.OpenAssetsDocument Doc, long PathId, string Source)? foundSprite = null;
        long foundParticleSystemId = 0;
        int totalTrisCollected = 0;
        int steps = 0;

        while (queue.Count > 0 && steps++ < 512 && collectedParts.Count < 160 && totalTrisCollected < 150_000)
        {
            var (goId, parentMat) = queue.Dequeue();
            if (!visited.Add(goId))
                continue;

            var goField = _service.GetAssetBaseField(Document, goId);
            if (goField == null)
                continue;

            var compArray = goField["m_Component"]["Array"];
            if (compArray.IsDummy || compArray.Children == null)
                continue;

            long transformId = 0;
            AssetsTools.NET.AssetTypeValueField? meshCompField = null;
            AssetsTools.NET.AssetTypeValueField? rendererCompField = null;
            foreach (var item in compArray.Children)
            {
                var pptr = item["component"];
                if (pptr.IsDummy)
                    pptr = item["second"];
                if (pptr.IsDummy || pptr["m_FileID"].Value == null || pptr["m_PathID"].Value == null)
                    continue;
                if (pptr["m_FileID"].AsInt != 0)
                    continue;
                long compId = pptr["m_PathID"].AsLong;
                if (compId == 0)
                    continue;

                var compField = _service.GetAssetBaseField(Document, compId);
                if (compField == null)
                    continue;

                string compType = compField.TypeName;
                if (compType is "Transform" or "RectTransform")
                {
                    transformId = compId;
                }
                else if (compType == "MeshFilter")
                {
                    meshCompField = compField;
                }
                else if (compType == "MeshRenderer")
                {
                    rendererCompField = compField;
                }
                else if (compType == "SkinnedMeshRenderer")
                {
                    meshCompField = compField;
                    rendererCompField = compField;
                }
                else if (foundParticleSystemId == 0 && compType == "ParticleSystem")
                {
                    foundParticleSystemId = compId;
                }
                else if (foundSprite == null && compType == "SpriteRenderer")
                {
                    int sFileId = compField["m_Sprite"]["m_FileID"].AsInt;
                    long sPathId = compField["m_Sprite"]["m_PathID"].AsLong;
                    if (sPathId != 0)
                    {
                        var sprDoc = Document;
                        if (sFileId == 0 || (_service.TryResolveExternalDocument(Document, sFileId, out sprDoc) && sprDoc != null))
                            foundSprite = (sprDoc!, sPathId, "SpriteRenderer");
                    }
                }
            }

            var localMat = System.Numerics.Matrix4x4.Identity;
            AssetsTools.NET.AssetTypeValueField? trField = null;
            if (transformId != 0)
            {
                trField = _service.GetAssetBaseField(Document, transformId);
                if (trField != null)
                {
                    localMat = goId == rootGoPathId
                        ? ReadTransformMatrix(trField, includeTranslation: false)
                        : ReadTransformMatrix(trField, includeTranslation: true);
                }
            }
            var curWorldMat = localMat * parentMat;

            if (meshCompField != null)
            {
                int mFileId = meshCompField["m_Mesh"]["m_FileID"].AsInt;
                long mPathId = meshCompField["m_Mesh"]["m_PathID"].AsLong;
                if (mPathId != 0)
                {
                    var meshDoc = Document;
                    if (mFileId == 0 || (_service.TryResolveExternalDocument(Document, mFileId, out meshDoc) && meshDoc != null))
                    {
                        var cacheKey = (meshDoc!, mPathId);
                        if (!meshCache.TryGetValue(cacheKey, out var baseMesh))
                        {
                            var meshField = _service.GetAssetBaseField(meshDoc!, mPathId);
                            if (meshField != null && MeshExportService.TryExtractPreviewData(meshDoc!, meshField, out var extracted, out _))
                                baseMesh = extracted;
                            meshCache[cacheKey] = baseMesh;
                        }

                        if (baseMesh != null)
                        {
                            bool isStaticBatch = IsStaticBatchRenderer(rendererCompField);
                            var sliced = SliceStaticBatchIfNeeded(baseMesh, rendererCompField);
                            var texList = TryExtractMaterialTexturesPng(rendererCompField, texPngCache);
                            totalTrisCollected += sliced.TriangleIndices.Length / 3;
                            collectedParts.Add((sliced, isStaticBatch, curWorldMat, texList));
                        }
                    }
                }
            }

            if (trField != null)
            {
                var childrenArr = trField["m_Children"]["Array"];
                if (!childrenArr.IsDummy && childrenArr.Children != null)
                {
                    foreach (var ch in childrenArr.Children)
                    {
                        if (ch["m_FileID"].AsInt != 0) continue;
                        long chTrId = ch["m_PathID"].AsLong;
                        if (chTrId == 0) continue;
                        var chTrField = _service.GetAssetBaseField(Document, chTrId);
                        if (chTrField != null && chTrField["m_GameObject"]["m_FileID"].AsInt == 0)
                        {
                            long chGoId = chTrField["m_GameObject"]["m_PathID"].AsLong;
                            if (chGoId != 0 && !visited.Contains(chGoId))
                                queue.Enqueue((chGoId, curWorldMat));
                        }
                    }
                }
            }
        }

        if (collectedParts.Count > 0)
        {
            var (mergedMesh, mergedTexs) = MergeCollectedMeshParts(collectedParts);
            _goPreviewEmptyLabel.Visible = false;
            _goPreviewMesh.SetMesh(mergedMesh, mergedTexs);
            _goPreviewMesh.Visible = true;
            string texSuffix = mergedTexs.Any(t => t != null) ? "  •  Textured" : string.Empty;
            string partSuffix = collectedParts.Count > 1 ? $" ({collectedParts.Count} parts)" : string.Empty;
            _goPreviewInfoLabel.Text = $"3D Mesh: {mergedMesh.Name}{partSuffix} ({mergedMesh.Vertices.Length:N0}v, {mergedMesh.TriangleIndices.Length / 3:N0}t{texSuffix})";
            return;
        }

        if (foundSprite.HasValue &&
            AssetObjectService.TryReadSprite(_service, foundSprite.Value.Doc, foundSprite.Value.PathId, out var spriteInfo, out _) &&
            spriteInfo?.CroppedPngBytes is { Length: > 0 } pngBytes)
        {
            SetPictureBoxImage(_goPreviewPicture, CreatePreviewBitmapFromPng(pngBytes));
            _goPreviewEmptyLabel.Visible = false;
            _goPreviewPicture.Visible = true;
            _goPreviewInfoLabel.Text = $"Sprite ({foundSprite.Value.Source}): {spriteInfo.Name}  •  {spriteInfo.RectW:0.#}×{spriteInfo.RectH:0.#}";
            return;
        }

        if (foundParticleSystemId != 0 &&
            AssetObjectService.TryReadParticleSystem(_service, Document, foundParticleSystemId, out var psInfo) && psInfo != null)
        {
            _goPreviewEmptyLabel.Visible = false;
            _goPreviewParticle.Visible = true;
            _goPreviewParticle.SetParticleSystem(psInfo);
            _goPreviewInfoLabel.Text = $"ParticleSystem: {psInfo.Name}  •  Rate: {psInfo.RateOverTime:0.#}/s, Life: {psInfo.StartLifetime:0.##}s";
        }
    }

    private static bool IsStaticBatchRenderer(AssetsTools.NET.AssetTypeValueField? rendererField)
    {
        if (rendererField == null)
            return false;
        var batchInfo = rendererField["m_StaticBatchInfo"];
        return !batchInfo.IsDummy && batchInfo["subMeshCount"].AsInt > 0;
    }

    private static System.Numerics.Matrix4x4 ReadTransformMatrix(AssetsTools.NET.AssetTypeValueField trField, bool includeTranslation = true)
    {
        var pos = trField["m_LocalPosition"];
        var rot = trField["m_LocalRotation"];
        var scl = trField["m_LocalScale"];

        var t = (!includeTranslation || pos.IsDummy)
            ? System.Numerics.Vector3.Zero
            : new System.Numerics.Vector3(pos["x"].AsFloat, pos["y"].AsFloat, pos["z"].AsFloat);
        var q = rot.IsDummy
            ? System.Numerics.Quaternion.Identity
            : new System.Numerics.Quaternion(rot["x"].AsFloat, rot["y"].AsFloat, rot["z"].AsFloat, rot["w"].AsFloat);
        if (float.IsNaN(q.X) || q.LengthSquared() < 1e-6f)
            q = System.Numerics.Quaternion.Identity;
        else
            q = System.Numerics.Quaternion.Normalize(q);
        var s = scl.IsDummy
            ? System.Numerics.Vector3.One
            : new System.Numerics.Vector3(scl["x"].AsFloat, scl["y"].AsFloat, scl["z"].AsFloat);

        var localUnity = System.Numerics.Matrix4x4.CreateScale(s)
                       * System.Numerics.Matrix4x4.CreateFromQuaternion(q)
                       * System.Numerics.Matrix4x4.CreateTranslation(t);
        var rh = System.Numerics.Matrix4x4.CreateScale(-1f, 1f, 1f);
        return rh * localUnity * rh;
    }

    private static (MeshPreviewData Mesh, List<byte[]?> Textures) MergeCollectedMeshParts(
        List<(MeshPreviewData Mesh, bool IsStaticBatch, System.Numerics.Matrix4x4 WorldMat, List<byte[]?> Textures)> parts)
    {
        if (parts.Count == 1 && (parts[0].IsStaticBatch || parts[0].WorldMat.IsIdentity))
            return (parts[0].Mesh, parts[0].Textures);

        var firstVerts = parts[0].Mesh.Vertices;
        bool allShareCombinedBuffer = parts.All(p => p.IsStaticBatch && ReferenceEquals(p.Mesh.Vertices, firstVerts));

        if (allShareCombinedBuffer)
        {
            var combinedTris = new List<int>();
            var combinedStarts = new List<int>();
            var combinedTexs = new List<byte[]?>();

            foreach (var part in parts)
            {
                var m = part.Mesh;
                var starts = m.SubMeshTriangleStarts.Length > 0 ? m.SubMeshTriangleStarts : new[] { 0 };
                for (int s = 0; s < starts.Length; s++)
                {
                    combinedStarts.Add(combinedTris.Count + starts[s]);
                    byte[]? tex = s < part.Textures.Count
                        ? part.Textures[s]
                        : (part.Textures.Count > 0 ? part.Textures[^1] : null);
                    combinedTexs.Add(tex);
                }
                combinedTris.AddRange(m.TriangleIndices);
            }

            return (new MeshPreviewData
            {
                Name = parts[0].Mesh.Name,
                Vertices = firstVerts,
                TriangleIndices = combinedTris.ToArray(),
                SubMeshTriangleStarts = combinedStarts.ToArray(),
                Uv0 = parts[0].Mesh.Uv0,
                SubMeshCount = combinedStarts.Count
            }, combinedTexs);
        }

        var mergedVerts = new List<System.Numerics.Vector3>();
        var mergedNormals = new List<System.Numerics.Vector3>();
        bool hasAnyNormals = parts.Any(p => p.Mesh.Normals != null && p.Mesh.Normals.Length == p.Mesh.Vertices.Length);
        var mergedUvs = new List<System.Numerics.Vector2>();
        var mergedTris = new List<int>();
        var mergedStarts = new List<int>();
        var mergedTexs = new List<byte[]?>();

        foreach (var part in parts)
        {
            var m = part.Mesh;
            int vertBase = mergedVerts.Count;
            if (part.IsStaticBatch || part.WorldMat.IsIdentity)
            {
                mergedVerts.AddRange(m.Vertices);
                if (hasAnyNormals)
                {
                    if (m.Normals != null && m.Normals.Length == m.Vertices.Length)
                        mergedNormals.AddRange(m.Normals);
                    else
                        mergedNormals.AddRange(Enumerable.Repeat(System.Numerics.Vector3.UnitY, m.Vertices.Length));
                }
            }
            else
            {
                foreach (var v in m.Vertices)
                    mergedVerts.Add(System.Numerics.Vector3.Transform(v, part.WorldMat));
                if (hasAnyNormals)
                {
                    if (m.Normals != null && m.Normals.Length == m.Vertices.Length)
                    {
                        foreach (var n in m.Normals)
                        {
                            var tn = System.Numerics.Vector3.TransformNormal(n, part.WorldMat);
                            mergedNormals.Add(tn.LengthSquared() > 1e-8f ? System.Numerics.Vector3.Normalize(tn) : System.Numerics.Vector3.UnitY);
                        }
                    }
                    else
                    {
                        mergedNormals.AddRange(Enumerable.Repeat(System.Numerics.Vector3.UnitY, m.Vertices.Length));
                    }
                }
            }

            if (m.Uv0 != null && m.Uv0.Length == m.Vertices.Length)
                mergedUvs.AddRange(m.Uv0);
            else
                mergedUvs.AddRange(Enumerable.Repeat(System.Numerics.Vector2.Zero, m.Vertices.Length));

            var starts = m.SubMeshTriangleStarts.Length > 0 ? m.SubMeshTriangleStarts : new[] { 0 };
            for (int s = 0; s < starts.Length; s++)
            {
                mergedStarts.Add(mergedTris.Count + starts[s]);
                byte[]? tex = s < part.Textures.Count
                    ? part.Textures[s]
                    : (part.Textures.Count > 0 ? part.Textures[^1] : null);
                mergedTexs.Add(tex);
            }

            foreach (int idx in m.TriangleIndices)
                mergedTris.Add(vertBase + idx);
        }

        return (new MeshPreviewData
        {
            Name = parts[0].Mesh.Name,
            Vertices = mergedVerts.ToArray(),
            Normals = hasAnyNormals ? mergedNormals.ToArray() : null,
            TriangleIndices = mergedTris.ToArray(),
            SubMeshTriangleStarts = mergedStarts.ToArray(),
            Uv0 = mergedUvs.ToArray(),
            SubMeshCount = mergedStarts.Count
        }, mergedTexs);
    }

    private static MeshPreviewData SliceStaticBatchIfNeeded(MeshPreviewData meshData, AssetsTools.NET.AssetTypeValueField? rendererField)
    {
        if (rendererField == null)
            return meshData;

        var batchInfo = rendererField["m_StaticBatchInfo"];
        if (batchInfo.IsDummy)
            return meshData;

        int firstSub = batchInfo["firstSubMesh"].AsInt;
        int subCount = batchInfo["subMeshCount"].AsInt;
        var starts = meshData.SubMeshTriangleStarts;
        if (subCount <= 0 || starts.Length == 0 || firstSub < 0 || firstSub >= starts.Length)
            return meshData;

        int startIdx = starts[firstSub];
        int endSub = firstSub + subCount;
        int endIdx = endSub < starts.Length ? starts[endSub] : meshData.TriangleIndices.Length;
        int len = Math.Max(0, endIdx - startIdx);
        if (len == 0 || (startIdx == 0 && len == meshData.TriangleIndices.Length))
            return meshData;

        var slicedTris = new int[len];
        Array.Copy(meshData.TriangleIndices, startIdx, slicedTris, 0, len);
        var slicedStarts = new int[Math.Min(subCount, starts.Length - firstSub)];
        for (int i = 0; i < slicedStarts.Length; i++)
            slicedStarts[i] = starts[firstSub + i] - startIdx;

        return new MeshPreviewData
        {
            Name = meshData.Name,
            Vertices = meshData.Vertices,
            Normals = meshData.Normals,
            TriangleIndices = slicedTris,
            SubMeshTriangleStarts = slicedStarts,
            Uv0 = meshData.Uv0,
            SubMeshCount = slicedStarts.Length
        };
    }

    private List<byte[]?> TryExtractMaterialTexturesPng(
        AssetsTools.NET.AssetTypeValueField? rendererField,
        Dictionary<(Core.Models.OpenAssetsDocument Doc, long PathId), byte[]?> texCache)
    {
        var result = new List<byte[]?>();
        if (rendererField == null)
            return result;

        var mats = rendererField["m_Materials"]["Array"];
        if (mats.IsDummy || mats.Children == null || mats.Children.Count == 0)
            return result;

        foreach (var matPtr in mats.Children)
        {
            byte[]? pngForSlot = null;
            int matFileId = matPtr["m_FileID"].AsInt;
            long matPathId = matPtr["m_PathID"].AsLong;
            if (matPathId != 0)
            {
                var matDoc = Document;
                if (matFileId == 0 || (_service.TryResolveExternalDocument(Document, matFileId, out matDoc) && matDoc != null))
                {
                    if (AssetObjectService.TryReadMaterial(_service, matDoc!, matPathId, out var matInfo) && matInfo != null)
                    {
                        var texSlot = matInfo.Textures.FirstOrDefault(t =>
                            t.PathId != 0 &&
                            t.SlotName is "_MainTex" or "_BaseMap" or "_Albedo" or "_BaseColorMap" or "_ColorMap" or "_Diffuse" or "_Texture")
                            ?? matInfo.Textures.FirstOrDefault(t => t.PathId != 0);

                        if (texSlot != null)
                        {
                            var texDoc = matDoc!;
                            if (texSlot.FileId == 0 || (_service.TryResolveExternalDocument(matDoc!, texSlot.FileId, out texDoc) && texDoc != null))
                            {
                                var texKey = (texDoc!, texSlot.PathId);
                                if (!texCache.TryGetValue(texKey, out pngForSlot))
                                {
                                    if (!_service.TryDecodeTexturePng(texDoc!, texSlot.PathId, out byte[] png, out _, out _, out _))
                                        png = null!;
                                    pngForSlot = png;
                                    texCache[texKey] = pngForSlot;
                                }
                            }
                        }
                    }
                }
            }
            result.Add(pngForSlot);
        }

        return result;
    }

    private void PopulateTransformPanel(TransformInfo tr, bool editable)
    {
        _currentTransformGoPathId = tr.GameObjectFileId == 0 ? tr.GameObjectPathId : 0;
        _trOpenGoButton.Enabled = _currentTransformGoPathId != 0;
        _trInfoLabel.Text = $"GameObject: {tr.GameObjectName}   •   Children: {tr.ChildCount}";

        _trPosBoxes[0].Text = tr.PosX.ToString("G9", CultureInfo.InvariantCulture);
        _trPosBoxes[1].Text = tr.PosY.ToString("G9", CultureInfo.InvariantCulture);
        _trPosBoxes[2].Text = tr.PosZ.ToString("G9", CultureInfo.InvariantCulture);

        _suppressTrSync = true;
        var euler = SceneViewerService.QuaternionToEulerDegrees(new System.Numerics.Quaternion(tr.RotX, tr.RotY, tr.RotZ, tr.RotW));
        _trEulerBoxes[0].Text = euler.X.ToString("0.###", CultureInfo.InvariantCulture);
        _trEulerBoxes[1].Text = euler.Y.ToString("0.###", CultureInfo.InvariantCulture);
        _trEulerBoxes[2].Text = euler.Z.ToString("0.###", CultureInfo.InvariantCulture);

        _trRotBoxes[0].Text = tr.RotX.ToString("G9", CultureInfo.InvariantCulture);
        _trRotBoxes[1].Text = tr.RotY.ToString("G9", CultureInfo.InvariantCulture);
        _trRotBoxes[2].Text = tr.RotZ.ToString("G9", CultureInfo.InvariantCulture);
        _trRotBoxes[3].Text = tr.RotW.ToString("G9", CultureInfo.InvariantCulture);
        _suppressTrSync = false;

        _trScaleBoxes[0].Text = tr.ScaleX.ToString("G9", CultureInfo.InvariantCulture);
        _trScaleBoxes[1].Text = tr.ScaleY.ToString("G9", CultureInfo.InvariantCulture);
        _trScaleBoxes[2].Text = tr.ScaleZ.ToString("G9", CultureInfo.InvariantCulture);

        foreach (var b in _trPosBoxes) b.Enabled = editable;
        foreach (var b in _trEulerBoxes) b.Enabled = editable;
        foreach (var b in _trRotBoxes) b.Enabled = editable;
        foreach (var b in _trScaleBoxes) b.Enabled = editable;
        _trApplyButton.Enabled = editable;
    }

    private void OnAdvancedToggleChanged()
    {
        ThemeManager.StyleToggleButton(_advancedToggle);

        if (_selectedEntry == null)
        {
            ShowContentPanel(_emptySelectionPanel);
            return;
        }

        if (_advancedToggle.Checked || _activeDedicatedPanel == null)
        {
            ShowContentPanel(_advancedPanel);
            EnsureCurrentAdvancedTabLoaded();
        }
        else
        {
            ShowContentPanel(_activeDedicatedPanel);
        }
    }

    private void ShowContentPanel(Control activePanel)
    {
        foreach (Control c in _contentHost.Controls)
            c.Visible = ReferenceEquals(c, activePanel);
    }

    private void EnsureCurrentAdvancedTabLoaded()
    {
        if (_selectedEntry == null || !_advancedPanel.Visible)
            return;

        if (_advancedTabs.SelectedTab == _propsTab && !_propsLoadedForCurrent)
        {
            LoadPropertyTree(_selectedEntry);
            _propsLoadedForCurrent = true;
        }
        else if (_advancedTabs.SelectedTab == _hexTab && !_hexLoadedForCurrent)
        {
            RefreshHexView(_selectedEntry);
            _hexLoadedForCurrent = true;
        }
        else if (_advancedTabs.SelectedTab == _scriptTab && !_scriptLoadedForCurrent)
        {
            _scriptLoadedForCurrent = true;
            _ = LoadDecompiledScriptAsync(_selectedEntry);
        }
    }

    private async Task LoadDecompiledScriptAsync(AssetEntry entry)
    {
        long targetPathId = entry.PathId;
        _scriptInfoLabel.Text = Localization.T("script_decompiling");
        _scriptCodeBox.Text = string.Empty;

        var outcome = await Task.Run(() =>
        {
            bool ok = MonoScriptDecompilerService.TryDecompileAssetScript(_service, Document, entry, out var res, out var err);
            return (ok, res, err);
        });

        if (IsDisposed || _selectedEntry == null || _selectedEntry.PathId != targetPathId)
            return;

        if (outcome.ok && outcome.res != null)
        {
            _scriptInfoLabel.Text = $"{outcome.res.AssemblyName}  •  {outcome.res.FullTypeName}";
            _scriptCodeBox.Text = outcome.res.SourceCode.Replace("\r\n", "\n").Replace("\n", Environment.NewLine);
        }
        else
        {
            _scriptInfoLabel.Text = Localization.T("script_unavailable");
            _scriptCodeBox.Text = outcome.err ?? "Could not decompile script.";
        }
    }

    private void LoadPropertyTree(AssetEntry entry)
    {
        _selectedPropertyNode = null;
        _selectedArrayNode = null;
        _selectedArrayElementIndex = -1;
        _selectedPptrTarget = null;
        _selectedFieldLabel.Text = "Field: (select a value)";
        _fieldValueBox.Text = string.Empty;
        _fieldValueBox.Enabled = false;
        _applyFieldButton.Enabled = false;
        _addArrayItemButton.Enabled = false;
        _removeArrayItemButton.Enabled = false;
        _jumpPptrButton.Enabled = false;

        _propertyTree.BeginUpdate();
        try
        {
            _propertyTree.Nodes.Clear();
            var baseField = _service.GetAssetBaseField(Document, entry.PathId);
            if (baseField != null)
            {
                _schemaNoticeLabel.Visible = false;
                var rootNode = _service.BuildPropertyTree(baseField);
                var tvRoot = BuildTreeNode(rootNode);
                _propertyTree.Nodes.Add(tvRoot);
                tvRoot.Expand();
                foreach (TreeNode child in tvRoot.Nodes)
                {
                    if (child.Nodes.Count <= 8)
                        child.Expand();
                }

                if (_pendingPropertyPath != null)
                {
                    int[] restorePath = _pendingPropertyPath;
                    _pendingPropertyPath = null;
                    TreeNode? targetNode = tvRoot;
                    foreach (int idx in restorePath)
                    {
                        if (targetNode == null || idx < 0 || idx >= targetNode.Nodes.Count)
                        {
                            targetNode = null;
                            break;
                        }
                        targetNode.Expand();
                        targetNode = targetNode.Nodes[idx];
                    }
                    if (targetNode != null)
                    {
                        targetNode.Expand();
                        _propertyTree.SelectedNode = targetNode;
                        targetNode.EnsureVisible();
                    }
                }
            }
            else
            {
                _schemaNoticeLabel.Text = Document.HasTypeTree
                    ? "Could not deserialize TypeTree. Use Raw Hex to inspect or replace bytes."
                    : "TypeTree is stripped and no matching ClassData (.tpk) schema was found. Use Raw Hex.";
                _schemaNoticeLabel.Visible = true;
            }
        }
        finally
        {
            _propertyTree.EndUpdate();
        }
    }

    private void RefreshHexView(AssetEntry entry)
    {
        try
        {
            byte[] raw = _service.GetAssetRawBytes(Document, entry.PathId);
            const int maxHexBytes = 65_536;
            if (raw.Length > maxHexBytes)
            {
                _hexBox.Text = $"// Showing first {maxHexBytes:N0} bytes of {FormatByteSize((uint)raw.Length)} ({raw.Length:N0} bytes). Use 'Export .bin...' for full data.\r\n\r\n"
                    + HexFormatter.Format(raw.AsSpan(0, maxHexBytes).ToArray());
            }
            else
            {
                _hexBox.Text = HexFormatter.Format(raw);
            }
        }
        catch (Exception ex)
        {
            _hexBox.Text = $"Failed to read raw bytes: {ex.Message}";
        }
    }

    private async Task LoadAudioPreviewAsync(long targetPathId, string clipName, int loadVersion)
    {
        var result = await Task.Run(() =>
        {
            bool hasRaw = _service.TryGetAudioRaw(Document, targetPathId, out byte[] rawAudio, out string rawExt, out string? rawErr);
            bool hasWav = _service.TryDecodeAudioWav(Document, targetPathId, out byte[] wavBytes, out string? wavErr);
            float[]? peaks = hasWav ? AudioPlayerControl.ComputePeaks(wavBytes, 512) : null;
            return (hasRaw, rawAudio, rawExt, rawErr, hasWav, wavBytes, wavErr, peaks);
        });

        if (IsDisposed || _audioLoadVersion != loadVersion || _selectedEntry?.PathId != targetPathId)
            return;

        if (result.hasRaw)
        {
            _currentAudioRaw = result.rawAudio;
            _currentAudioRawExt = result.rawExt;
        }
        _exportFsbButton.Enabled = result.hasRaw;

        if (result.hasWav)
        {
            _currentAudioWav = result.wavBytes;
            _exportWavButton.Enabled = true;
            _audioPlayer.SetAudio(result.wavBytes, clipName, precomputedPeaks: result.peaks);
        }
        else
        {
            _exportWavButton.Enabled = false;
            _audioPlayer.SetAudio(null, clipName, $"Could not decode audio: {result.wavErr ?? result.rawErr ?? "unknown error"}");
        }
    }

    private async Task LoadTexturePreviewAsync(long targetPathId, int loadVersion)
    {
        var result = await Task.Run(() =>
        {
            bool ok = _service.TryDecodeTexturePng(Document, targetPathId, out byte[] pngBytes, out int w, out int h, out string fmt);
            Bitmap? preview = ok ? CreatePreviewBitmapFromPng(pngBytes) : null;
            return (ok, pngBytes, w, h, fmt, preview);
        });

        if (IsDisposed || _textureLoadVersion != loadVersion || _selectedEntry?.PathId != targetPathId)
        {
            result.preview?.Dispose();
            return;
        }

        if (result.ok && result.preview != null)
        {
            _currentTexturePng = result.pngBytes;
            SetPictureBoxImage(_texturePictureBox, result.preview);
            bool downscaled = result.w > result.preview.Width || result.h > result.preview.Height;
            string scaleNote = downscaled ? $"  •  Preview scaled to {result.preview.Width}×{result.preview.Height}" : string.Empty;
            _textureInfoLabel.Text = $"{result.w} × {result.h}  •  {result.fmt}{scaleNote}";
            _exportPngButton.Enabled = true;
        }
        else
        {
            result.preview?.Dispose();
            _currentTexturePng = null;
            _exportPngButton.Enabled = false;
            SetPictureBoxImage(_texturePictureBox, null);
            _textureInfoLabel.Text = (result.w <= 0 || result.h <= 0) && !string.IsNullOrEmpty(result.fmt)
                ? $"{result.w} × {result.h}  •  {result.fmt} : Dynamic/empty texture (generated at runtime, e.g. Font Texture; no pixel data in file)"
                : !string.IsNullOrEmpty(result.fmt)
                    ? $"{result.w} × {result.h}  •  {result.fmt} : Unable to decode (missing .resS or unsupported format)"
                    : "Unable to decode Texture2D";
        }
    }

    private static Bitmap? CreatePreviewBitmapFromPng(byte[] pngBytes, int maxDimension = 1600)
    {
        if (pngBytes.Length == 0)
            return null;

        try
        {
            using var ms = new MemoryStream(pngBytes, writable: false);
            using var raw = Image.FromStream(ms, useEmbeddedColorManagement: false, validateImageData: false);

            int targetW = raw.Width;
            int targetH = raw.Height;
            if (targetW > maxDimension || targetH > maxDimension)
            {
                float ratio = Math.Min((float)maxDimension / targetW, (float)maxDimension / targetH);
                targetW = Math.Max(1, (int)Math.Round(targetW * ratio));
                targetH = Math.Max(1, (int)Math.Round(targetH * ratio));
            }

            // Copy into a standalone 32bpp bitmap detached from the MemoryStream to avoid GDI+ errors and lag.
            var detached = new Bitmap(targetW, targetH, System.Drawing.Imaging.PixelFormat.Format32bppPArgb);
            using var g = Graphics.FromImage(detached);
            g.InterpolationMode = System.Drawing.Drawing2D.InterpolationMode.HighQualityBilinear;
            g.PixelOffsetMode = System.Drawing.Drawing2D.PixelOffsetMode.HighQuality;
            g.CompositingMode = System.Drawing.Drawing2D.CompositingMode.SourceCopy;
            g.DrawImage(raw, 0, 0, targetW, targetH);
            return detached;
        }
        catch
        {
            return null;
        }
    }

    private static void SetPictureBoxImage(PictureBox box, Image? newImage)
    {
        var old = box.Image;
        box.Image = newImage;
        old?.Dispose();
    }

    private static Color ColorFromFloats(float r, float g, float b) =>
        Color.FromArgb(
            Math.Clamp((int)Math.Round(r * 255f), 0, 255),
            Math.Clamp((int)Math.Round(g * 255f), 0, 255),
            Math.Clamp((int)Math.Round(b * 255f), 0, 255));

    private static TreeNode BuildTreeNode(AssetPropertyNode model)
    {
        string text = model.IsPrimitiveEditable
            ? $"{model.FieldName} ({model.TypeName}) = {model.DisplayValue}"
            : $"{model.FieldName} : {model.TypeName} {model.DisplayValue}";

        var tn = new TreeNode(text) { Tag = model };
        foreach (var child in model.Children)
            tn.Nodes.Add(BuildTreeNode(child));

        return tn;
    }

    private void OnPropertyNodeSelected(TreeNode? treeNode)
    {
        if (TryExtractPptrFromTreeNode(treeNode, out int pptrFileId, out long pptrPathId))
        {
            _selectedPptrTarget = (pptrFileId, pptrPathId);
            _jumpPptrButton.Enabled = true;
        }
        else
        {
            _selectedPptrTarget = null;
            _jumpPptrButton.Enabled = false;
        }

        if (treeNode?.Tag is not AssetPropertyNode prop || _selectedEntry?.IsRemoved == true)
        {
            _selectedPropertyNode = null;
            _selectedArrayNode = null;
            _selectedArrayElementIndex = -1;
            _selectedFieldLabel.Text = "Field: (select a value)";
            _fieldValueBox.Text = string.Empty;
            _fieldValueBox.Enabled = false;
            _applyFieldButton.Enabled = false;
            _addArrayItemButton.Enabled = false;
            _removeArrayItemButton.Enabled = false;
            return;
        }

        if (prop.IsArray)
        {
            _selectedPropertyNode = null;
            _selectedArrayNode = prop;
            _selectedArrayElementIndex = -1;
            _selectedFieldLabel.Text = $"{prop.FieldName} (new item):";
            _fieldValueBox.Text = string.Empty;
            _fieldValueBox.Enabled = true;
            _applyFieldButton.Enabled = false;
            _addArrayItemButton.Enabled = true;
            _removeArrayItemButton.Enabled = false;
            return;
        }

        if (treeNode.Parent?.Tag is AssetPropertyNode parentProp && parentProp.IsArray)
        {
            _selectedArrayNode = parentProp;
            _selectedArrayElementIndex = treeNode.Index;
            _addArrayItemButton.Enabled = true;
            _removeArrayItemButton.Enabled = true;
        }
        else
        {
            _selectedArrayNode = null;
            _selectedArrayElementIndex = -1;
            _addArrayItemButton.Enabled = false;
            _removeArrayItemButton.Enabled = false;
        }

        if (!prop.IsPrimitiveEditable)
        {
            _selectedPropertyNode = null;
            _selectedFieldLabel.Text = "Field: (select a value)";
            _fieldValueBox.Text = string.Empty;
            _fieldValueBox.Enabled = false;
            _applyFieldButton.Enabled = false;
            return;
        }

        _selectedPropertyNode = prop;
        _selectedFieldLabel.Text = $"{prop.FieldName} ({prop.TypeName}):";
        _fieldValueBox.Text = prop.EditableValue ?? string.Empty;
        _fieldValueBox.Enabled = true;
        _applyFieldButton.Enabled = true;
    }

    private static bool TryExtractPptrFromTreeNode(TreeNode? treeNode, out int fileId, out long pathId)
    {
        fileId = 0;
        pathId = 0;
        if (treeNode?.Tag is not AssetPropertyNode prop)
            return false;

        AssetPropertyNode? pptrNode = null;
        if (prop.Children.Any(c => c.FieldName == "m_FileID") &&
            prop.Children.Any(c => c.FieldName == "m_PathID"))
        {
            pptrNode = prop;
        }
        else if ((prop.FieldName == "m_FileID" || prop.FieldName == "m_PathID") &&
                 treeNode.Parent?.Tag is AssetPropertyNode parent &&
                 parent.Children.Any(c => c.FieldName == "m_FileID") &&
                 parent.Children.Any(c => c.FieldName == "m_PathID"))
        {
            pptrNode = parent;
        }

        if (pptrNode == null)
            return false;

        var fNode = pptrNode.Children.First(c => c.FieldName == "m_FileID");
        var pNode = pptrNode.Children.First(c => c.FieldName == "m_PathID");
        int.TryParse(fNode.EditableValue, NumberStyles.Integer, CultureInfo.InvariantCulture, out fileId);
        long.TryParse(pNode.EditableValue, NumberStyles.Integer, CultureInfo.InvariantCulture, out pathId);
        return pathId != 0;
    }

    private void JumpToPptrTarget(int fileId, long pathId)
    {
        if (pathId == 0)
            return;

        if (fileId == 0)
        {
            SelectAssetByPathId(pathId);
            return;
        }

        if (_service.TryResolveExternalDocument(Document, fileId, out var extDoc) && extDoc != null)
        {
            NavigateToAssetRequested?.Invoke(this, (extDoc, pathId));
        }
        else
        {
            Localization.ShowMessageBox(
                this,
                $"External asset reference (m_FileID = {fileId}, m_PathID = {pathId}) could not be resolved in the same folder.",
                "External Reference Not Found",
                MessageBoxButtons.OK,
                MessageBoxIcon.Information);
        }
    }

    private void CommitAndRefreshSelected(bool success, string? error, string errorTitle)
    {
        if (!success)
        {
            Localization.ShowMessageBox(this, error ?? "Operation failed.", errorTitle, MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }

        if (_selectedEntry != null)
        {
            UpdateSelectedListRow(_selectedEntry);
            LoadAssetIntoInspector(_selectedEntry);
        }
        DocumentChanged?.Invoke(this, EventArgs.Empty);
    }

    public static bool SuppressWarnings { get; set; }

    private static readonly Dictionary<string, string> RiskyAssetTypes = new(StringComparer.OrdinalIgnoreCase)
    {
        ["TerrainData"] = "Contains large binary heightmaps, splat masks, and instanced tree/detail data.",
        ["Shader"] = "Contains compiled GPU bytecode and keyword variants; editing directly usually breaks rendering.",
        ["ComputeShader"] = "Contains compiled compute GPU bytecode that cannot be safely patched in-place.",
        ["ShaderVariantCollection"] = "Engine-generated shader variant index.",
        ["LightingDataAsset"] = "Baked scene lighting data (octrees and spherical harmonics).",
        ["LightProbes"] = "Baked light probe coefficients for scene lighting.",
        ["NavMeshData"] = "Baked binary navigation mesh generated by Unity.",
        ["AnimatorController"] = "Compiled into flat CRC32 state-machine hashes; one mismatch can lock characters in T-pose.",
        ["ResourceManager"] = "Core engine path-to-asset index; a bad reference can crash the game on startup.",
        ["PreloadData"] = "Internal preload dependency table used during scene/bundle loading.",
        ["BuildSettings"] = "Core player build configuration and scene list.",
        ["MonoManager"] = "Internal script execution order and runtime manager data.",
        ["MonoScript"] = "Only stores (Assembly, Namespace, ClassName); code lives in Managed/*.dll, not in .assets.",
        ["Texture3D"] = "Often stores volumetric fog or LUT lookup tables sensitive to raw changes.",
        ["Cubemap"] = "Baked reflection/skybox probe data.",
        ["RenderTexture"] = "Engine render target configuration."
    };

    private bool ConfirmRiskyAssetEdit(AssetEntry entry, string action)
    {
        if (SuppressWarnings || !RiskyAssetTypes.TryGetValue(entry.TypeName, out string? reason))
            return true;

        var res = Localization.ShowMessageBox(
            this,
            $"AssetSalad does not recommend modifying or replacing '{entry.TypeName}' assets ({entry.Name} #{entry.PathId}).\n\n{reason}\n\nAre you sure you want to continue with '{action}'?",
            $"Not Recommended - {entry.TypeName}",
            MessageBoxButtons.YesNo,
            MessageBoxIcon.Warning,
            MessageBoxDefaultButton.Button2);

        return res == DialogResult.Yes;
    }

    private void ApplySelectedFieldEdit()
    {
        if (_selectedEntry == null || _selectedPropertyNode == null) return;
        if (!ConfirmRiskyAssetEdit(_selectedEntry, "Edit Property")) return;
        _pendingPropertyPath = _selectedPropertyNode.PathIndices;
        bool ok = _service.UpdateFieldValue(Document, _selectedEntry.PathId, _selectedPropertyNode.PathIndices, _fieldValueBox.Text, out string? error);
        CommitAndRefreshSelected(ok, error, "Edit Error");
    }

    private void AddSelectedArrayItem()
    {
        if (_selectedEntry == null || _selectedArrayNode == null) return;
        if (!ConfirmRiskyAssetEdit(_selectedEntry, "Add Array Item")) return;
        string? initialStr = _selectedArrayElementIndex < 0 ? _fieldValueBox.Text : null;
        _pendingPropertyPath = _selectedArrayNode.PathIndices;
        bool ok = _service.AddArrayElement(Document, _selectedEntry.PathId, _selectedArrayNode.PathIndices, initialStr, out string? error);
        CommitAndRefreshSelected(ok, error, "Add Array Item Error");
    }

    private void RemoveSelectedArrayItem()
    {
        if (_selectedEntry == null || _selectedArrayNode == null || _selectedArrayElementIndex < 0) return;
        if (!ConfirmRiskyAssetEdit(_selectedEntry, "Remove Array Item")) return;
        _pendingPropertyPath = _selectedArrayNode.PathIndices;
        bool ok = _service.RemoveArrayElement(Document, _selectedEntry.PathId, _selectedArrayNode.PathIndices, _selectedArrayElementIndex, out string? error);
        CommitAndRefreshSelected(ok, error, "Remove Array Item Error");
    }

    private void ApplyTextEdit()
    {
        if (_selectedEntry == null) return;
        bool ok = _service.UpdateTextAssetContent(Document, _selectedEntry.PathId, _textEditorBox.Text, out string? error);
        CommitAndRefreshSelected(ok, error, "Edit Error");
    }

    private void ApplyMaterialEdits()
    {
        if (_selectedEntry == null) return;
        var floatEdits = new Dictionary<string, float>();
        foreach (DataGridViewRow row in _matFloatsGrid.Rows)
        {
            string? key = row.Cells[0].Value?.ToString();
            string? valStr = row.Cells[1].Value?.ToString();
            if (!string.IsNullOrEmpty(key) && float.TryParse(valStr, NumberStyles.Float, CultureInfo.InvariantCulture, out float v))
                floatEdits[key] = v;
        }
        bool ok = AssetObjectService.UpdateMaterial(_service, Document, _selectedEntry.PathId, _matKeywordsBox.Text, _matColorEdits, floatEdits, out string? error);
        CommitAndRefreshSelected(ok, error, "Material Edit Error");
    }

    private void ApplyAnimationEdits()
    {
        if (_selectedEntry == null) return;
        if (!float.TryParse(_animSampleRateBox.Text, NumberStyles.Float, CultureInfo.InvariantCulture, out float sampleRate) ||
            !int.TryParse(_animWrapModeBox.Text, NumberStyles.Integer, CultureInfo.InvariantCulture, out int wrapMode))
        {
            Localization.ShowMessageBox(this, "Enter valid numbers for Sample Rate and Wrap Mode.", "Invalid Input", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }
        bool ok = AssetObjectService.UpdateAnimationClip(_service, Document, _selectedEntry.PathId, sampleRate, wrapMode, _animLoopCheck.Checked, out string? error);
        CommitAndRefreshSelected(ok, error, "Animation Edit Error");
    }

    private void ApplyGameObjectEdits()
    {
        if (_selectedEntry == null) return;
        if (!uint.TryParse(_goLayerBox.Text, NumberStyles.Integer, CultureInfo.InvariantCulture, out uint layer) ||
            !ushort.TryParse(_goTagBox.Text, NumberStyles.Integer, CultureInfo.InvariantCulture, out ushort tag))
        {
            Localization.ShowMessageBox(this, "Enter valid integer values for Layer and Tag.", "Invalid Input", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }

        if (_goTransformDirty && _currentGoTransformPathId != 0)
        {
            if (!TryParseFloat(_goPosBoxes[0], out float px) || !TryParseFloat(_goPosBoxes[1], out float py) || !TryParseFloat(_goPosBoxes[2], out float pz) ||
                !TryParseFloat(_goRotEulerBoxes[0], out float ex) || !TryParseFloat(_goRotEulerBoxes[1], out float ey) || !TryParseFloat(_goRotEulerBoxes[2], out float ez) ||
                !TryParseFloat(_goScaleBoxes[0], out float sx) || !TryParseFloat(_goScaleBoxes[1], out float sy) || !TryParseFloat(_goScaleBoxes[2], out float sz))
            {
                Localization.ShowMessageBox(this, "Enter valid numeric values for Position, Rotation, and Scale.", "Invalid Input", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }
            var q = SceneViewerService.EulerDegreesToQuaternion(new System.Numerics.Vector3(ex, ey, ez));
            if (!AssetObjectService.UpdateTransform(_service, Document, _currentGoTransformPathId, px, py, pz, q.X, q.Y, q.Z, q.W, sx, sy, sz, out string? trErr))
            {
                Localization.ShowMessageBox(this, trErr ?? "Transform update failed.", "Transform Edit Error", MessageBoxButtons.OK, MessageBoxIcon.Error);
                return;
            }
            _goTransformDirty = false;
        }

        bool ok = AssetObjectService.UpdateGameObject(_service, Document, _selectedEntry.PathId, _goNameBox.Text, _goActiveCheck.Checked, layer, tag, out string? error);
        CommitAndRefreshSelected(ok, error, "GameObject Edit Error");
    }

    private IReadOnlyList<OpenAssetsDocument> GetPickerDocuments()
    {
        _service.PreloadReferencedExternals(Document);
        var result = new List<OpenAssetsDocument>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        void AddDoc(OpenAssetsDocument d)
        {
            if (seen.Add(SceneViewerService.GetDocKey(d)))
                result.Add(d);
        }

        AddDoc(Document);
        var open = GetOpenDocuments?.Invoke();
        if (open != null)
        {
            foreach (var d in open)
                AddDoc(d);
        }
        foreach (var d in _service.GetAllLoadedDocuments())
            AddDoc(d);
        return result;
    }

    public void CreateNew3DGameObjectDialog()
    {
        var docs = GetPickerDocuments();
        var meshes = SceneViewerService.CollectAvailableMeshes(_service, docs);
        var materials = SceneViewerService.CollectAvailableMaterials(_service, docs);

        if (materials.Count == 0)
        {
            Localization.ShowMessageBox(this, "No Material assets were found in open or referenced files. Open a scene or sharedassets file with at least one Material first.", "New 3D GameObject", MessageBoxButtons.OK, MessageBoxIcon.Information);
            return;
        }

        using var dlg = new AddSceneObjectDialog(
            new[] { Document },
            Document,
            meshes,
            materials,
            selectedObjectMaterial: null,
            hasClickedPoint: false,
            hasSelectedObject: false);
        if (dlg.ShowDialog(FindForm()) != DialogResult.OK)
            return;

        if (!SceneViewerService.TryCreateSceneObject(
                _service,
                new SaladSceneData(),
                dlg.TargetSceneDoc,
                dlg.ObjectName,
                dlg.SelectedMesh,
                dlg.SelectedMaterial,
                System.Numerics.Vector3.Zero,
                out var created,
                out string? error,
                dlg.SelectedColliderKind,
                dlg.MeshColliderConvex,
                dlg.AddRigidbody) || created == null)
        {
            Localization.ShowMessageBox(this, $"Could not create GameObject:\n{error}", "New 3D GameObject", MessageBoxButtons.OK, MessageBoxIcon.Error);
            return;
        }

        RefreshWorkspaceAfterSaveOrReload();
        SelectAssetByPathId(created.GameObjectPathId);
        DocumentChanged?.Invoke(this, EventArgs.Empty);
    }

    private void ChangeSelectedGameObjectMesh()
    {
        if (_selectedEntry == null || _selectedEntry.IsRemoved) return;
        var target = SceneViewerService.ResolveGameObjectRenderTarget(_service, Document, _selectedEntry.PathId);
        if (target == null || !target.HasMeshFilter) return;

        var meshes = SceneViewerService.CollectAvailableMeshes(_service, GetPickerDocuments());
        var initial = meshes.FirstOrDefault(m => m.IsBuiltInCube);
        using var dlg = new SceneAssetPickerDialog<SceneMeshChoice>(
            $"Change Mesh - {target.TargetGoName}",
            "Select a Mesh asset (or built-in unit Cube):",
            meshes,
            m => m.Label,
            "Assign Mesh",
            initial);

        if (dlg.ShowDialog(FindForm()) != DialogResult.OK || dlg.SelectedItem == null)
            return;

        if (!SceneViewerService.TryAssignMeshToGameObject(_service, Document, target.TargetGoPathId, dlg.SelectedItem, out string? error))
        {
            Localization.ShowMessageBox(this, error ?? "Failed to change mesh.", "Change Mesh", MessageBoxButtons.OK, MessageBoxIcon.Error);
            return;
        }

        CommitAndRefreshSelected(true, null, string.Empty);
    }

    private void ChangeSelectedGameObjectMaterial()
    {
        if (_selectedEntry == null || _selectedEntry.IsRemoved) return;
        var target = SceneViewerService.ResolveGameObjectRenderTarget(_service, Document, _selectedEntry.PathId);
        if (target == null || !target.HasRenderer) return;

        var materials = SceneViewerService.CollectAvailableMaterials(_service, GetPickerDocuments());
        if (materials.Count == 0)
        {
            Localization.ShowMessageBox(this, "No Material assets found in open or referenced files.", "Change Material", MessageBoxButtons.OK, MessageBoxIcon.Information);
            return;
        }

        using var dlg = new SceneAssetPickerDialog<SceneMaterialChoice>(
            $"Change Material - {target.TargetGoName}",
            "Select a Material asset:",
            materials,
            m => m.Label,
            "Assign Material");

        if (dlg.ShowDialog(FindForm()) != DialogResult.OK || dlg.SelectedItem == null)
            return;

        if (!SceneViewerService.TryAssignMaterialToGameObject(_service, Document, target.TargetGoPathId, 0, dlg.SelectedItem.Doc, dlg.SelectedItem.PathId, out string? error))
        {
            Localization.ShowMessageBox(this, error ?? "Failed to assign material.", "Change Material", MessageBoxButtons.OK, MessageBoxIcon.Error);
            return;
        }

        CommitAndRefreshSelected(true, null, string.Empty);
    }

    private void ReplaceSelectedGameObjectTexture()
    {
        if (_selectedEntry == null || _selectedEntry.IsRemoved) return;
        var target = SceneViewerService.ResolveGameObjectRenderTarget(_service, Document, _selectedEntry.PathId);
        if (target == null || (!target.HasRenderer && !target.HasSpriteRenderer)) return;

        using var ofd = new OpenFileDialog
        {
            Title = $"Replace Texture for '{target.TargetGoName}'",
            Filter = "Images (*.png;*.jpg;*.jpeg;*.bmp;*.tga)|*.png;*.jpg;*.jpeg;*.bmp;*.tga|All Files (*.*)|*.*"
        };
        if (ofd.ShowDialog(FindForm()) != DialogResult.OK)
            return;

        if (!SceneViewerService.TryReplaceGameObjectTextureFromImage(_service, Document, target.TargetGoPathId, 0, ofd.FileName, out var modifiedDocs, out string? error))
        {
            Localization.ShowMessageBox(this, error ?? "Failed to replace texture.", "Replace Texture", MessageBoxButtons.OK, MessageBoxIcon.Error);
            return;
        }

        foreach (var d in modifiedDocs)
        {
            if (!ReferenceEquals(d, Document))
                ExternalDocumentModified?.Invoke(d);
        }
        CommitAndRefreshSelected(true, null, string.Empty);
    }

    private void DuplicateSelectedGameObjectHierarchy()
    {
        if (_selectedEntry == null || _selectedEntry.IsRemoved) return;
        if (!SceneViewerService.TryDuplicateGameObjectHierarchy(_service, Document, _selectedEntry.PathId, out long newRootId, out string? error))
        {
            Localization.ShowMessageBox(this, error ?? "Failed to duplicate hierarchy.", "Duplicate Hierarchy", MessageBoxButtons.OK, MessageBoxIcon.Error);
            return;
        }

        RefreshWorkspaceAfterSaveOrReload();
        SelectAssetByPathId(newRootId);
        DocumentChanged?.Invoke(this, EventArgs.Empty);
    }

    private void ApplyTransformEdits()
    {
        if (_selectedEntry == null) return;
        if (!TryParseFloat(_trPosBoxes[0], out float px) || !TryParseFloat(_trPosBoxes[1], out float py) || !TryParseFloat(_trPosBoxes[2], out float pz) ||
            !TryParseFloat(_trRotBoxes[0], out float rx) || !TryParseFloat(_trRotBoxes[1], out float ry) || !TryParseFloat(_trRotBoxes[2], out float rz) || !TryParseFloat(_trRotBoxes[3], out float rw) ||
            !TryParseFloat(_trScaleBoxes[0], out float sx) || !TryParseFloat(_trScaleBoxes[1], out float sy) || !TryParseFloat(_trScaleBoxes[2], out float sz))
        {
            Localization.ShowMessageBox(this, "Enter valid numeric values for Position, Rotation, and Scale.", "Invalid Input", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }
        bool ok = AssetObjectService.UpdateTransform(_service, Document, _selectedEntry.PathId, px, py, pz, rx, ry, rz, rw, sx, sy, sz, out string? error);
        CommitAndRefreshSelected(ok, error, "Transform Edit Error");
    }

    private static bool TryParseFloat(TextBox box, out float value) =>
        float.TryParse(box.Text, NumberStyles.Float, CultureInfo.InvariantCulture, out value);

    private void UpdateSelectedListRow(AssetEntry entry)
    {
        int idx = _filteredEntries.FindIndex(e => e.PathId == entry.PathId);
        if (idx >= 0 && idx < _assetListView.RowCount)
            _assetListView.InvalidateRow(idx);
    }

    public void ExportSelectedRaw()
    {
        if (_selectedEntry == null) return;
        using var sfd = new SaveFileDialog
        {
            Title = "Export Raw Asset Bytes",
            Filter = "Binary Files (*.bin)|*.bin|All Files (*.*)|*.*",
            FileName = $"{SanitizeFileName(_selectedEntry.Name)}_{_selectedEntry.PathId}.bin"
        };
        if (sfd.ShowDialog(this) != DialogResult.OK) return;

        byte[] bytes = _service.GetAssetRawBytes(Document, _selectedEntry.PathId);
        File.WriteAllBytes(sfd.FileName, bytes);
    }

    public void ImportSelectedRaw()
    {
        if (_selectedEntry == null || _selectedEntry.IsRemoved) return;
        if (!ConfirmRiskyAssetEdit(_selectedEntry, "Import Raw (.bin)")) return;
        using var ofd = new OpenFileDialog
        {
            Title = "Import Raw Asset Bytes",
            Filter = "Binary Files (*.bin)|*.bin|All Files (*.*)|*.*"
        };
        if (ofd.ShowDialog(this) != DialogResult.OK) return;

        byte[] bytes = File.ReadAllBytes(ofd.FileName);
        _service.ImportRawBytes(Document, _selectedEntry.PathId, bytes);
        CommitAndRefreshSelected(true, null, string.Empty);
    }

    public void ExportSelectedJson()
    {
        if (_selectedEntry == null) return;
        var baseField = _service.GetAssetBaseField(Document, _selectedEntry.PathId);
        if (baseField == null)
        {
            Localization.ShowMessageBox(this, "Could not deserialize this asset into a JSON parameter tree (no TypeTree / schema available).", "Export JSON Error", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }

        using var sfd = new SaveFileDialog
        {
            Title = $"Export JSON from '{_selectedEntry.Name}' (#{_selectedEntry.PathId})",
            Filter = "JSON Files (*.json)|*.json|All Files (*.*)|*.*",
            FileName = $"{SanitizeFileName(_selectedEntry.Name)}_{_selectedEntry.PathId}.json"
        };
        if (sfd.ShowDialog(this) != DialogResult.OK) return;

        string json = AssetJsonExporter.SerializeToJson(baseField);
        File.WriteAllText(sfd.FileName, json);
    }

    public void ImportSelectedJson()
    {
        if (_selectedEntry == null || _selectedEntry.IsRemoved) return;
        if (!ConfirmRiskyAssetEdit(_selectedEntry, "Import JSON")) return;
        using var ofd = new OpenFileDialog
        {
            Title = $"Import JSON into '{_selectedEntry.Name}' (#{_selectedEntry.PathId})",
            Filter = "JSON Files (*.json)|*.json|All Files (*.*)|*.*"
        };
        if (ofd.ShowDialog(this) != DialogResult.OK) return;

        string json = File.ReadAllText(ofd.FileName);
        bool ok = _service.ImportAssetJson(Document, _selectedEntry.PathId, json, out string? error);
        CommitAndRefreshSelected(ok, error, "Import JSON Error");
    }

    public void CloneSelectedAsset()
    {
        if (_selectedEntry == null || _selectedEntry.IsRemoved) return;
        if (!_service.CloneAsset(Document, _selectedEntry.PathId, out long newPathId, out string? error))
        {
            Localization.ShowMessageBox(this, error ?? "Could not clone asset.", "Clone Error", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }

        RefreshTypeFilterOptions();
        PopulateAssetList();
        SelectAssetByPathId(newPathId);
        DocumentChanged?.Invoke(this, EventArgs.Empty);
    }

    public void MarkSelectedRemoved()
    {
        if (_selectedEntry == null || _selectedEntry.IsRemoved) return;
        if (!ConfirmRiskyAssetEdit(_selectedEntry, "Mark Removed")) return;
        var confirm = Localization.ShowMessageBox(
            this,
            $"Mark '{_selectedEntry.Name}' (#{_selectedEntry.PathId}) as removed when saving?",
            "Confirm Remove Asset",
            MessageBoxButtons.YesNo,
            MessageBoxIcon.Question);
        if (confirm != DialogResult.Yes) return;

        _service.MarkAssetRemoved(Document, _selectedEntry.PathId);
        CommitAndRefreshSelected(true, null, string.Empty);
    }

    public void RevertSelectedAsset()
    {
        if (_selectedEntry == null || (!_selectedEntry.IsModified && !_selectedEntry.IsRemoved))
            return;

        if (_service.RevertAsset(Document, _selectedEntry.PathId))
        {
            UpdateSelectedListRow(_selectedEntry);
            LoadAssetIntoInspector(_selectedEntry);
            DocumentChanged?.Invoke(this, EventArgs.Empty);
        }
    }

    public void RevertAllChanges()
    {
        if (!Document.IsDirty)
            return;

        _service.RevertAll(Document);
        RefreshWorkspaceAfterSaveOrReload();
        if (_selectedEntry != null)
            LoadAssetIntoInspector(_selectedEntry);
        DocumentChanged?.Invoke(this, EventArgs.Empty);
    }

    private void ExportTextAsset()
    {
        if (_selectedEntry == null) return;
        using var sfd = new SaveFileDialog
        {
            Title = "Export TextAsset",
            Filter = "Text Files (*.txt)|*.txt|All Files (*.*)|*.*",
            FileName = $"{SanitizeFileName(_selectedEntry.Name)}.txt"
        };
        if (sfd.ShowDialog(this) != DialogResult.OK) return;
        File.WriteAllText(sfd.FileName, _textEditorBox.Text, Encoding.UTF8);
    }

    private void ImportTextAsset()
    {
        if (_selectedEntry == null || _selectedEntry.IsRemoved) return;
        using var ofd = new OpenFileDialog
        {
            Title = "Import TextAsset",
            Filter = "Text Files (*.txt;*.json;*.xml;*.csv)|*.txt;*.json;*.xml;*.csv|All Files (*.*)|*.*"
        };
        if (ofd.ShowDialog(this) != DialogResult.OK) return;

        _textEditorBox.Text = File.ReadAllText(ofd.FileName, Encoding.UTF8);
        ApplyTextEdit();
    }

    private void ExportTexturePng()
    {
        if (_selectedEntry == null || _currentTexturePng == null) return;
        using var sfd = new SaveFileDialog
        {
            Title = "Export Texture2D as PNG",
            Filter = "PNG Image (*.png)|*.png",
            FileName = $"{SanitizeFileName(_selectedEntry.Name)}.png"
        };
        if (sfd.ShowDialog(this) != DialogResult.OK) return;
        File.WriteAllBytes(sfd.FileName, _currentTexturePng);
    }

    private void ExportSpritePng()
    {
        if (_selectedEntry == null || _currentSpriteInfo?.CroppedPngBytes == null) return;
        using var sfd = new SaveFileDialog
        {
            Title = "Export Sprite as PNG",
            Filter = "PNG Image (*.png)|*.png",
            FileName = $"{SanitizeFileName(_selectedEntry.Name)}.png"
        };
        if (sfd.ShowDialog(this) != DialogResult.OK) return;
        File.WriteAllBytes(sfd.FileName, _currentSpriteInfo.CroppedPngBytes);
    }

    private void ReplaceTextureFromFile()
    {
        if (_selectedEntry == null || _selectedEntry.IsRemoved) return;
        using var ofd = new OpenFileDialog
        {
            Title = $"Replace Texture2D '{_selectedEntry.Name}'",
            Filter = "Image Files (*.png;*.jpg;*.jpeg;*.bmp;*.tga)|*.png;*.jpg;*.jpeg;*.bmp;*.tga|All Files (*.*)|*.*"
        };
        if (ofd.ShowDialog(this) != DialogResult.OK) return;

        TextureFormat format = _texFormatCombo.SelectedItem?.ToString() switch
        {
            "DXT5" => TextureFormat.DXT5,
            "DXT1" => TextureFormat.DXT1,
            _ => TextureFormat.RGBA32
        };
        bool ok = _service.ReplaceTextureFromImage(Document, _selectedEntry.PathId, ofd.FileName, format, out string? error);
        CommitAndRefreshSelected(ok, error, "Replace Texture Error");
    }

    private void StopCurrentAudio()
    {
        _audioPlayer?.StopPlayback();
    }

    private void ExportCurrentWav()
    {
        if (_selectedEntry == null || _currentAudioWav == null) return;
        using var sfd = new SaveFileDialog
        {
            Title = "Export AudioClip as WAV",
            Filter = "WAV Audio (*.wav)|*.wav",
            FileName = $"{SanitizeFileName(_selectedEntry.Name)}.wav"
        };
        if (sfd.ShowDialog(this) != DialogResult.OK) return;
        File.WriteAllBytes(sfd.FileName, _currentAudioWav);
    }

    private void ExportCurrentFsb()
    {
        if (_selectedEntry == null || _currentAudioRaw == null) return;
        using var sfd = new SaveFileDialog
        {
            Title = "Export AudioClip Raw (FSB)",
            Filter = $"Audio File (*{_currentAudioRawExt})|*{_currentAudioRawExt}|All Files (*.*)|*.*",
            FileName = $"{SanitizeFileName(_selectedEntry.Name)}{_currentAudioRawExt}"
        };
        if (sfd.ShowDialog(this) != DialogResult.OK) return;
        File.WriteAllBytes(sfd.FileName, _currentAudioRaw);
    }

    private void ReplaceCurrentAudio()
    {
        if (_selectedEntry == null || _selectedEntry.IsRemoved) return;
        using var ofd = new OpenFileDialog
        {
            Title = $"Replace AudioClip '{_selectedEntry.Name}'",
            Filter = "Audio Files (*.wav;*.mp3;*.ogg)|*.wav;*.mp3;*.ogg|All Files (*.*)|*.*"
        };
        if (ofd.ShowDialog(this) != DialogResult.OK) return;

        bool ok = _service.ReplaceAudioFromFile(Document, _selectedEntry.PathId, ofd.FileName, out string? error);
        CommitAndRefreshSelected(ok, error, "Replace Audio Error");
    }

    private void ExportCurrentMeshObj()
    {
        if (_selectedEntry == null) return;
        var field = _service.GetAssetBaseField(Document, _selectedEntry.PathId);
        string? error = null;
        if (field == null || !MeshExportService.TryExportObj(Document, field, out string obj, out error))
        {
            Localization.ShowMessageBox(this, error ?? "Failed to export mesh.", "Export Mesh Error", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }

        using var sfd = new SaveFileDialog
        {
            Title = "Export Mesh as Wavefront OBJ",
            Filter = "Wavefront OBJ (*.obj)|*.obj",
            FileName = $"{SanitizeFileName(_selectedEntry.Name)}.obj"
        };
        if (sfd.ShowDialog(this) != DialogResult.OK) return;
        File.WriteAllText(sfd.FileName, obj, Encoding.UTF8);
    }

    private void ImportCurrentMeshObj()
    {
        if (_selectedEntry == null || _selectedEntry.IsRemoved) return;
        using var ofd = new OpenFileDialog
        {
            Title = $"Replace Mesh '{_selectedEntry.Name}' from OBJ",
            Filter = "Wavefront OBJ (*.obj)|*.obj|All Files (*.*)|*.*"
        };
        if (ofd.ShowDialog(this) != DialogResult.OK) return;

        bool ok = MeshImportService.TryReplaceMeshFromObj(_service, Document, _selectedEntry.PathId, ofd.FileName, out string? error);
        CommitAndRefreshSelected(ok, error, "Import Mesh Error");
    }

    private void ReplaceCurrentSpriteFromFile()
    {
        if (_selectedEntry == null || _selectedEntry.IsRemoved || _currentSpriteInfo == null) return;
        using var ofd = new OpenFileDialog
        {
            Title = $"Replace Sprite '{_selectedEntry.Name}'",
            Filter = "Image Files (*.png;*.jpg;*.jpeg;*.bmp;*.tga)|*.png;*.jpg;*.jpeg;*.bmp;*.tga|All Files (*.*)|*.*"
        };
        if (ofd.ShowDialog(this) != DialogResult.OK) return;

        TextureFormat format = _spriteFormatCombo.SelectedItem?.ToString() switch
        {
            "DXT5" => TextureFormat.DXT5,
            "DXT1" => TextureFormat.DXT1,
            _ => TextureFormat.RGBA32
        };

        bool ok = AssetObjectService.TryReplaceSpriteFromImage(
            _service,
            Document,
            _selectedEntry.PathId,
            ofd.FileName,
            format,
            out var modTexDoc,
            out long modTexPathId,
            out string? error);

        if (ok && modTexDoc == Document && modTexPathId != 0)
        {
            int idx = _filteredEntries.FindIndex(e => e.PathId == modTexPathId);
            if (idx >= 0 && idx < _assetListView.RowCount)
                _assetListView.InvalidateRow(idx);
        }
        CommitAndRefreshSelected(ok, error, "Replace Sprite Error");
    }

    private void SwapSelectedMaterialTexture()
    {
        if (_selectedEntry == null || _selectedEntry.IsRemoved) return;
        if (_matTexturesList.SelectedItems.Count == 0 ||
            _matTexturesList.SelectedItems[0].Tag is not MaterialTextureSlot slot)
            return;

        var textures = SceneViewerService.CollectAvailableTextures(_service, GetPickerDocuments());
        if (textures.Count == 0)
        {
            Localization.ShowMessageBox(this, "No Texture2D assets found in open or referenced files.", "Swap Texture", MessageBoxButtons.OK, MessageBoxIcon.Information);
            return;
        }

        using var dlg = new SceneAssetPickerDialog<SceneTextureChoice>(
            $"Select Texture2D - {slot.SlotName}",
            $"Choose a Texture2D for slot '{slot.SlotName}':",
            textures,
            t => t.Label,
            "Assign Texture");

        if (dlg.ShowDialog(FindForm()) != DialogResult.OK || dlg.SelectedItem == null)
            return;

        int newFileId = _service.EnsureExternalFileId(Document, dlg.SelectedItem.Doc);
        bool ok = AssetObjectService.UpdateMaterialTextureSlot(
            _service,
            Document,
            _selectedEntry.PathId,
            slot.SlotName,
            newFileId: newFileId,
            newPathId: dlg.SelectedItem.PathId,
            out string? error);
        CommitAndRefreshSelected(ok, error, "Swap Texture Error");
    }

    private void ReplaceSelectedMaterialSlotImage()
    {
        if (_selectedEntry == null || _selectedEntry.IsRemoved) return;
        if (_matTexturesList.SelectedItems.Count == 0 ||
            _matTexturesList.SelectedItems[0].Tag is not MaterialTextureSlot slot)
            return;

        using var ofd = new OpenFileDialog
        {
            Title = $"Replace Image for slot '{slot.SlotName}'",
            Filter = "Images (*.png;*.jpg;*.jpeg;*.bmp;*.tga)|*.png;*.jpg;*.jpeg;*.bmp;*.tga|All Files (*.*)|*.*"
        };
        if (ofd.ShowDialog(FindForm()) != DialogResult.OK)
            return;

        var modifiedDocs = new HashSet<OpenAssetsDocument>();
        bool ok = SceneViewerService.TryReplaceMaterialSlotTextureFromImage(
            _service,
            Document,
            _selectedEntry.PathId,
            slot.SlotName,
            ofd.FileName,
            modifiedDocs,
            out string? error);

        foreach (var d in modifiedDocs)
        {
            if (!ReferenceEquals(d, Document))
                ExternalDocumentModified?.Invoke(d);
        }
        CommitAndRefreshSelected(ok, error, "Replace Slot Image Error");
    }

    private void ExportAnimationJson()
    {
        if (_selectedEntry == null) return;
        var field = _service.GetAssetBaseField(Document, _selectedEntry.PathId);
        string content = field != null ? AssetJsonExporter.SerializeToJson(field) : _currentAnimJson;
        if (string.IsNullOrEmpty(content)) return;

        using var sfd = new SaveFileDialog
        {
            Title = "Export AnimationClip",
            Filter = "Animation JSON (*.anim.json)|*.anim.json|JSON Files (*.json)|*.json|All Files (*.*)|*.*",
            FileName = $"{SanitizeFileName(_selectedEntry.Name)}.anim.json"
        };
        if (sfd.ShowDialog(this) != DialogResult.OK) return;
        File.WriteAllText(sfd.FileName, content, Encoding.UTF8);
    }

    public void ExportSelectedAssetSmart()
    {
        if (_selectedEntry == null) return;
        _service.TryExportSingleAsset(Document, _selectedEntry, out byte[] data, out string ext, out _, out _);

        using var sfd = new SaveFileDialog
        {
            Title = $"Export {_selectedEntry.TypeName}",
            Filter = $"Asset Export (*{ext})|*{ext}|All Files (*.*)|*.*",
            FileName = $"{SanitizeFileName(_selectedEntry.Name)}_{_selectedEntry.PathId}{ext}"
        };
        if (sfd.ShowDialog(this) != DialogResult.OK) return;
        File.WriteAllBytes(sfd.FileName, data);
    }

    private void ExportSelectedGameObjectFbx()
    {
        if (_selectedEntry == null) return;
        string safeGoName = SanitizeFileName(_selectedEntry.Name);

        using var fbd = new FolderBrowserDialog
        {
            Description = $"Choose destination folder: '{safeGoName}' subfolder will be created with .fbx and Textures"
        };
        if (fbd.ShowDialog(this) != DialogResult.OK) return;

        string targetDir = Path.Combine(fbd.SelectedPath, safeGoName);
        Directory.CreateDirectory(targetDir);
        string fbxPath = Path.Combine(targetDir, $"{safeGoName}.fbx");

        if (!FbxExportService.ExportGameObjectToFbx(_service, Document, _selectedEntry.PathId, fbxPath, out var res, out string? error))
        {
            Localization.ShowMessageBox(this, error ?? "FBX export failed.", "Export FBX Error", MessageBoxButtons.OK, MessageBoxIcon.Error);
            return;
        }

        string warnPart = res.Warnings.Count > 0 ? $"\nWarnings:  {res.Warnings.Count}" : string.Empty;
        Localization.ShowMessageBox(
            this,
            $"Exported to:\n{fbxPath}\n\n" +
            $"Nodes:     {res.NodesExported}\n" +
            $"Meshes:    {res.MeshesExported}\n" +
            $"Materials: {res.MaterialsExported}\n" +
            $"Textures:  {res.TexturesExported}\n" +
            $"Bones:     {res.BonesExported}{warnPart}",
            "Export FBX",
            MessageBoxButtons.OK,
            MessageBoxIcon.Information);
    }

    private void OpenCurrentVideoInPlayer()
    {
        if (_selectedEntry == null || _currentVideoInfo == null || _currentVideoBytes == null || _currentVideoBytes.Length == 0)
            return;

        try
        {
            string tempDir = Path.Combine(Path.GetTempPath(), "AssetSalad_VideoPreview");
            Directory.CreateDirectory(tempDir);
            string tempFile = Path.Combine(tempDir, $"{SanitizeFileName(_selectedEntry.Name)}_{_selectedEntry.PathId}{_currentVideoInfo.Extension}");
            File.WriteAllBytes(tempFile, _currentVideoBytes);
            Process.Start(new ProcessStartInfo(tempFile) { UseShellExecute = true });
        }
        catch (Exception ex)
        {
            Localization.ShowMessageBox(this, $"Could not open video player:\n{ex.Message}", "Video Playback Error", MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }
    }

    private void ExportCurrentVideo()
    {
        if (_selectedEntry == null || _currentVideoInfo == null || _currentVideoBytes == null || _currentVideoBytes.Length == 0)
            return;

        string ext = _currentVideoInfo.Extension;
        using var sfd = new SaveFileDialog
        {
            Title = "Export VideoClip",
            Filter = $"Video File (*{ext})|*{ext}|All Files (*.*)|*.*",
            FileName = $"{SanitizeFileName(_selectedEntry.Name)}{ext}"
        };
        if (sfd.ShowDialog(this) != DialogResult.OK) return;
        File.WriteAllBytes(sfd.FileName, _currentVideoBytes);
    }

    private void ReplaceCurrentVideo()
    {
        if (_selectedEntry == null || _selectedEntry.IsRemoved) return;
        using var ofd = new OpenFileDialog
        {
            Title = $"Replace VideoClip '{_selectedEntry.Name}'",
            Filter = "Video Files (*.mp4;*.webm;*.ogv;*.mov;*.avi)|*.mp4;*.webm;*.ogv;*.mov;*.avi|All Files (*.*)|*.*"
        };
        if (ofd.ShowDialog(this) != DialogResult.OK) return;

        bool ok = AssetObjectService.ReplaceVideoFromFile(_service, Document, _selectedEntry.PathId, ofd.FileName, out string? error);
        CommitAndRefreshSelected(ok, error, "Replace Video Error");
    }

    private void ExportShaderInfo()
    {
        if (_selectedEntry == null) return;
        using var sfd = new SaveFileDialog
        {
            Title = "Export Shader Info",
            Filter = "Text Files (*.txt)|*.txt|All Files (*.*)|*.*",
            FileName = $"{SanitizeFileName(_selectedEntry.Name)}_shader.txt"
        };
        if (sfd.ShowDialog(this) != DialogResult.OK) return;
        File.WriteAllText(sfd.FileName, _shaderSummaryBox.Text, Encoding.UTF8);
    }

    private void ExportCurrentFont()
    {
        if (_selectedEntry == null || _currentFontInfo == null || _currentFontBytes == null || _currentFontBytes.Length == 0) return;
        string ext = _currentFontInfo.Extension;
        using var sfd = new SaveFileDialog
        {
            Title = "Export Font",
            Filter = $"Font Files (*{ext})|*{ext}|All Files (*.*)|*.*",
            FileName = $"{SanitizeFileName(_selectedEntry.Name)}{ext}"
        };
        if (sfd.ShowDialog(this) != DialogResult.OK) return;
        File.WriteAllBytes(sfd.FileName, _currentFontBytes);
    }

    private void ReplaceCurrentFont()
    {
        if (_selectedEntry == null || _selectedEntry.IsRemoved) return;
        using var ofd = new OpenFileDialog
        {
            Title = $"Replace Font '{_selectedEntry.Name}'",
            Filter = "Font Files (*.ttf;*.otf)|*.ttf;*.otf|All Files (*.*)|*.*"
        };
        if (ofd.ShowDialog(this) != DialogResult.OK) return;

        byte[] newBytes = File.ReadAllBytes(ofd.FileName);
        bool ok = AssetObjectService.ReplaceFontBytes(_service, Document, _selectedEntry.PathId, newBytes, out string? error);
        CommitAndRefreshSelected(ok, error, "Replace Font Error");
    }

    private static string SanitizeFileName(string name)
    {
        foreach (char c in Path.GetInvalidFileNameChars())
            name = name.Replace(c, '_');
        return string.IsNullOrWhiteSpace(name) ? "asset" : name;
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            ThemeManager.ThemeChanged -= OnThemeChanged;
            Localization.LanguageChanged -= OnLanguageChanged;
            StopCurrentAudio();
            _searchTimer.Dispose();
            _checkerTile?.Dispose();
            _checkerTile = null;
        }
        base.Dispose(disposing);
    }
}
