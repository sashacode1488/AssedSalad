using System.ComponentModel;
using System.Drawing.Imaging;
using System.Globalization;
using System.Numerics;
using System.Runtime.InteropServices;
using AssetSalad.App.Controls;
using AssetSalad.App.Dialogs;
using AssetSalad.App.Services;
using AssetSalad.Core.Models;
using AssetSalad.Core.Services;

namespace AssetSalad.App;

/// <summary>
/// Standalone experimental 3D scene viewer and transform editor (OpenGL) that renders hierarchies,
/// static-batched meshes, materials, textures, and sprites across the currently open Unity documents.
/// Supports interactive Move/Rotate/Scale gizmos, numeric Transform editing, and Undo/Redo.
/// </summary>
internal sealed class SaladViewerForm : Form
{
    internal sealed record TransformSnapshot(
        SceneRenderObject Obj,
        Vector3 OldPos, Quaternion OldRot, Vector3 OldScale,
        Vector3 NewPos, Quaternion NewRot, Vector3 NewScale);

    private readonly AssetsFileService _service;
    private readonly Func<IReadOnlyList<OpenAssetsDocument>> _getOpenDocuments;
    private readonly Action<OpenAssetsDocument, long>? _openInAssetSalad;
    private readonly Action<OpenAssetsDocument>? _onDocumentModified;
    private readonly Func<bool>? _saveAllDirtyDocuments;
    private OpenAssetsDocument? _preferredInitialDoc;
    private DateTime? _lastViewerSaveTime;

    private readonly ToolStripLabel _expBadge;
    private readonly ToolStripButton _saveButton;
    private readonly ToolStripLabel _saveStateBadge;
    private readonly ToolStripComboBox _sceneSelector;
    private readonly ToolStripButton _reloadButton;
    private readonly ToolStripButton _addObjectButton;
    private readonly ToolStripButton _focusButton;
    private readonly ToolStripButton _toolSelectBtn;
    private readonly ToolStripButton _toolMoveBtn;
    private readonly ToolStripButton _toolRotateBtn;
    private readonly ToolStripButton _toolScaleBtn;
    private readonly ToolStripButton _spaceToggleBtn;
    private readonly ToolStripButton _snapToggleBtn;
    private readonly ToolStripButton _undoBtn;
    private readonly ToolStripButton _redoBtn;
    private readonly ToolStripButton _materialsToggle;
    private readonly ToolStripButton _lightingToggle;
    private readonly ToolStripButton _wireframeToggle;
    private readonly ToolStripButton _collidersToggle;
    private readonly ToolStripButton _gridToggle;
    private readonly ToolStripButton _showInactiveToggle;
    private readonly ToolStripButton _screenshotButton;
    private readonly ToolStripButton _openAssetButton;
    private readonly ToolStripStatusLabel _statusLabel;
    private readonly ToolStripStatusLabel _statsLabel;

    private readonly SplitContainer _split;
    private readonly SplitContainer _viewSplit;
    private readonly Panel _inspectorColumn;
    private readonly SaladInspectorControl _dataInspector;
    private readonly TextBox _searchBox;
    private readonly CheckBox _onlyMeshesCheck;
    private readonly TreeView _hierarchyTree;
    private readonly Panel _inspectorPanel;
    private readonly Label _inspTitleLabel;
    private readonly Label _inspMetaLabel;
    private readonly Label _axisHeaderX;
    private readonly Label _axisHeaderY;
    private readonly Label _axisHeaderZ;
    private readonly TextBox[] _posBoxes = new TextBox[3];
    private readonly TextBox[] _rotBoxes = new TextBox[3];
    private readonly TextBox[] _scaleBoxes = new TextBox[3];
    private readonly Button _applyTransformBtn;
    private readonly Button _scaleHalfBtn;
    private readonly Button _scaleDoubleBtn;
    private readonly Button _resetPoseBtn;
    private readonly ListBox _inspMaterialsList;
    private readonly ToolTip _inspToolTip;
    private readonly Button _inspOpenGoBtn;
    private readonly Button _inspOpenMeshBtn;
    private readonly Button _inspOpenMatBtn;
    private readonly Button _inspAddCompBtn;
    private readonly Button _inspScriptsBtn;
    private readonly SceneViewportControl _viewport;
    private readonly ToolStripLabel _sceneLabel;
    private readonly ToolStripLabel _prefabModeLabel;
    private readonly ToolStripButton _exitPrefabBtn;

    private readonly List<OpenAssetsDocument?> _sceneChoices = new();
    private readonly Dictionary<string, TreeNode> _treeNodeByGoKey = new(StringComparer.OrdinalIgnoreCase);
    private readonly Stack<TransformSnapshot> _undoStack = new();
    private readonly Stack<TransformSnapshot> _redoStack = new();

    private bool _suppressSceneSelect;
    private bool _suppressTreeChecks;
    private bool _suppressTreeSelect;
    private bool _suppressInspectorEvents;
    private bool _showInactive;
    private TransformToolMode _toolMode = TransformToolMode.Move;
    private bool _localSpace;
    private bool _snapEnabled;
    private SaladSceneData? _scene;
    private string? _loadedSceneKey;
    private SceneRenderObject? _selectedObject;
    private CancellationTokenSource? _loadCts;
    private (OpenAssetsDocument Doc, long RootGoPathId, string Name)? _isolatedPrefab;

    internal SaladSceneData? CurrentScene => _scene;
    internal SceneRenderObject? SelectedObject => _selectedObject;
    internal SceneViewportControl Viewport => _viewport;

    public SaladViewerForm(
        AssetsFileService service,
        Func<IReadOnlyList<OpenAssetsDocument>> getOpenDocuments,
        Action<OpenAssetsDocument, long>? openInAssetSalad = null,
        OpenAssetsDocument? preferredInitialDoc = null,
        Action<OpenAssetsDocument>? onDocumentModified = null,
        Func<bool>? saveAllDirtyDocuments = null)
    {
        _service = service;
        _getOpenDocuments = getOpenDocuments;
        _openInAssetSalad = openInAssetSalad;
        _preferredInitialDoc = preferredInitialDoc;
        _onDocumentModified = onDocumentModified;
        _saveAllDirtyDocuments = saveAllDirtyDocuments;

        Text = "SaladViewer (Experimental) - 3D Scene Viewer";
        Width = 1400;
        Height = 840;
        MinimumSize = new Size(1080, 640);
        StartPosition = FormStartPosition.CenterScreen;
        Icon = IconHelper.LoadAppIcon();
        KeyPreview = true;

        _viewport = new SceneViewportControl(_service) { Dock = DockStyle.Fill };
        _viewport.ObjectPicked += OnViewportObjectPicked;
        _viewport.ObjectDoubleClicked += OnViewportObjectDoubleClicked;
        _viewport.TransformPreviewChanged += OnViewportTransformPreviewChanged;
        _viewport.TransformCommitted += OnViewportTransformCommitted;
        _viewport.ContextMenuRequested += OnViewportContextMenuRequested;
        _viewport.FlySpeedChanged += speed =>
        {
            if (!IsDisposed)
                _statusLabel!.Text = $"Fly speed: {speed:0.##}x (RMB + Wheel to adjust)";
        };

        var ts = new ToolStrip { GripStyle = ToolStripGripStyle.Hidden, RenderMode = ToolStripRenderMode.Professional };
        _expBadge = new ToolStripLabel("(Experimental)")
        {
            Font = new Font("Segoe UI", 8.25F, FontStyle.Regular),
            Padding = new Padding(4, 2, 4, 2),
            Margin = new Padding(2, 2, 3, 2),
            ToolTipText = "Experimental 3D scene viewer & transform editor."
        };
        _saveButton = new ToolStripButton("Save", null, (_, _) => SaveFromViewer())
        {
            Enabled = false,
            ToolTipText = "Save all modified Unity files to disk (Ctrl+S)"
        };
        _saveStateBadge = new ToolStripLabel("Saved")
        {
            Tag = "CustomColor",
            Font = new Font("Segoe UI", 8.25F, FontStyle.Regular),
            Padding = new Padding(5, 2, 5, 2),
            Margin = new Padding(2, 2, 4, 2),
            ToolTipText = "All open files match disk. No unsaved changes."
        };

        var sceneLabel = new ToolStripLabel("Scene:") { Margin = new Padding(1, 2, 1, 2) };
        _sceneLabel = sceneLabel;
        _prefabModeLabel = new ToolStripLabel
        {
            Visible = false,
            Font = new Font("Segoe UI", 8.5F, FontStyle.Bold),
            Margin = new Padding(2, 2, 4, 2)
        };
        _exitPrefabBtn = new ToolStripButton("Exit Prefab View", null, (_, _) => ExitIsolatedPrefabMode())
        {
            Visible = false,
            ToolTipText = "Return to full scene view"
        };
        _sceneSelector = new ToolStripComboBox
        {
            DropDownStyle = ComboBoxStyle.DropDownList,
            AutoSize = false,
            Width = 148,
            Margin = new Padding(1, 2, 3, 2),
            ToolTipText = "Select which open Unity scene or asset file to display"
        };
        _sceneSelector.SelectedIndexChanged += (_, _) =>
        {
            if (!_suppressSceneSelect)
                _ = LoadSceneAsync(refreshSceneList: false);
        };

        _reloadButton = new ToolStripButton("Reload", null, (_, _) => _ = LoadSceneAsync())
        {
            ToolTipText = "Reload current scene from open documents (F5)"
        };
        _addObjectButton = new ToolStripButton("+ Object", null, (_, _) => OpenAddObjectDialog())
        {
            ToolTipText = "Add a new 3D object to the scene (Ctrl+N)"
        };
        _focusButton = new ToolStripButton("Focus", null, (_, _) => FocusSelected())
        {
            Enabled = false,
            ToolTipText = "Frame camera on selected object (F)"
        };
        var resetCamButton = new ToolStripButton("Reset", null, (_, _) => _viewport.ResetCamera())
        {
            ToolTipText = "Reset camera to frame the main scene bounds (R)"
        };

        _toolSelectBtn = new ToolStripButton("Select", null, (_, _) => SetToolMode(TransformToolMode.Select))
        {
            ToolTipText = "Select / orbit only (0)"
        };
        _toolMoveBtn = new ToolStripButton("Move", null, (_, _) => SetToolMode(TransformToolMode.Move))
        {
            Checked = true,
            ToolTipText = "Move tool gizmo (1)"
        };
        _toolRotateBtn = new ToolStripButton("Rotate", null, (_, _) => SetToolMode(TransformToolMode.Rotate))
        {
            ToolTipText = "Rotate tool gizmo (2)"
        };
        _toolScaleBtn = new ToolStripButton("Scale", null, (_, _) => SetToolMode(TransformToolMode.Scale))
        {
            ToolTipText = "Scale tool gizmo (3)"
        };
        _spaceToggleBtn = new ToolStripButton("World", null, (_, _) => SetLocalSpace(!_localSpace))
        {
            ToolTipText = "Toggle gizmo space between World and Local (X)"
        };
        _snapToggleBtn = new ToolStripButton("Snap", null, (_, _) => SetSnapEnabled(!_snapEnabled))
        {
            ToolTipText = "Snap transforms to 0.25 / 15 deg / 0.1x (or hold Ctrl while dragging)"
        };
        _undoBtn = new ToolStripButton("Undo", null, (_, _) => UndoTransform())
        {
            Enabled = false,
            ToolTipText = "Undo last transform change (Ctrl+Z)"
        };
        _redoBtn = new ToolStripButton("Redo", null, (_, _) => RedoTransform())
        {
            Enabled = false,
            ToolTipText = "Redo transform change (Ctrl+Y)"
        };

        _materialsToggle = new ToolStripButton("Mat")
        {
            Checked = true,
            CheckOnClick = true,
            ToolTipText = "Toggle material diffuse colors and textures"
        };
        _materialsToggle.CheckedChanged += (_, _) => _viewport.UseMaterials = _materialsToggle.Checked;

        _lightingToggle = new ToolStripButton("Light")
        {
            Checked = true,
            CheckOnClick = true,
            ToolTipText = "Toggle directional shading"
        };
        _lightingToggle.CheckedChanged += (_, _) => _viewport.EnableLighting = _lightingToggle.Checked;

        _wireframeToggle = new ToolStripButton("Wire")
        {
            Checked = false,
            CheckOnClick = true,
            ToolTipText = "Overlay triangle wireframe edges"
        };
        _wireframeToggle.CheckedChanged += (_, _) => _viewport.ShowWireframe = _wireframeToggle.Checked;

        _collidersToggle = new ToolStripButton("Colliders")
        {
            Checked = false,
            CheckOnClick = true,
            ToolTipText = "Overlay all scene 3D colliders (selected object's collider is always shown)"
        };
        _collidersToggle.CheckedChanged += (_, _) => _viewport.ShowAllColliders = _collidersToggle.Checked;

        _gridToggle = new ToolStripButton("Grid")
        {
            Checked = true,
            CheckOnClick = true,
            ToolTipText = "Toggle ground reference grid"
        };
        _gridToggle.CheckedChanged += (_, _) => _viewport.ShowGrid = _gridToggle.Checked;

        _showInactiveToggle = new ToolStripButton("Inactive")
        {
            Checked = false,
            CheckOnClick = true,
            ToolTipText = "Show inactive GameObjects and disabled renderers"
        };
        _showInactiveToggle.CheckedChanged += (_, _) => SetShowInactive(_showInactiveToggle.Checked);

        _screenshotButton = new ToolStripButton("PNG", null, (_, _) => SaveScreenshotDialog())
        {
            ToolTipText = "Save 3D viewport capture as PNG (Ctrl+P)"
        };

        _openAssetButton = new ToolStripButton("Open GO", null, (_, _) => JumpToSelectedGameObject())
        {
            Alignment = ToolStripItemAlignment.Right,
            Enabled = false,
            ToolTipText = "Open selected GameObject in the main AssetSalad window"
        };

        ts.Items.AddRange(new ToolStripItem[]
        {
            _expBadge,
            _saveButton,
            _saveStateBadge,
            new ToolStripSeparator(),
            sceneLabel,
            _sceneSelector,
            _prefabModeLabel,
            _exitPrefabBtn,
            _reloadButton,
            _addObjectButton,
            new ToolStripSeparator(),
            _toolSelectBtn,
            _toolMoveBtn,
            _toolRotateBtn,
            _toolScaleBtn,
            new ToolStripSeparator(),
            _spaceToggleBtn,
            _snapToggleBtn,
            _undoBtn,
            _redoBtn,
            new ToolStripSeparator(),
            _focusButton,
            resetCamButton,
            new ToolStripSeparator(),
            _materialsToggle,
            _lightingToggle,
            _wireframeToggle,
            _collidersToggle,
            _gridToggle,
            _showInactiveToggle,
            _screenshotButton,
            _openAssetButton
        });

        _split = new SplitContainer
        {
            Dock = DockStyle.Fill,
            FixedPanel = FixedPanel.Panel1,
            Panel1MinSize = 260
        };

        var leftLayout = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 1,
            RowCount = 2,
            Padding = new Padding(6, 6, 4, 6)
        };
        leftLayout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
        leftLayout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        leftLayout.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));

        var filterBar = new TableLayoutPanel
        {
            Dock = DockStyle.Top,
            ColumnCount = 2,
            RowCount = 1,
            AutoSize = true,
            Margin = new Padding(0, 0, 0, 4)
        };
        filterBar.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
        filterBar.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));

        _searchBox = new TextBox
        {
            Dock = DockStyle.Fill,
            PlaceholderText = "Filter objects..."
        };
        var searchTimer = new System.Windows.Forms.Timer { Interval = 140 };
        searchTimer.Tick += (_, _) =>
        {
            searchTimer.Stop();
            PopulateHierarchyTree();
        };
        _searchBox.TextChanged += (_, _) =>
        {
            searchTimer.Stop();
            searchTimer.Start();
        };

        _onlyMeshesCheck = new CheckBox
        {
            Text = "Meshes",
            Checked = false,
            AutoSize = true,
            Anchor = AnchorStyles.Right,
            Margin = new Padding(6, 3, 0, 0)
        };
        _onlyMeshesCheck.CheckedChanged += (_, _) => PopulateHierarchyTree();

        filterBar.Controls.Add(_searchBox, 0, 0);
        filterBar.Controls.Add(_onlyMeshesCheck, 1, 0);

        _hierarchyTree = new TreeView
        {
            Dock = DockStyle.Fill,
            CheckBoxes = true,
            HideSelection = false,
            BorderStyle = BorderStyle.FixedSingle,
            ShowLines = true,
            ShowPlusMinus = true,
            ShowRootLines = true,
            AllowDrop = true
        };
        _hierarchyTree.ItemDrag += (_, e) =>
        {
            if (e.Item is TreeNode node && node.Tag is SceneRenderObject)
                _hierarchyTree.DoDragDrop(node, DragDropEffects.Move);
        };
        _hierarchyTree.DragEnter += (_, e) =>
        {
            if (e.Data != null && e.Data.GetDataPresent(typeof(TreeNode)))
                e.Effect = DragDropEffects.Move;
            else
                e.Effect = DragDropEffects.None;
        };
        _hierarchyTree.DragOver += (_, e) =>
        {
            if (e.Data == null || !e.Data.GetDataPresent(typeof(TreeNode)))
            {
                e.Effect = DragDropEffects.None;
                return;
            }
            var pt = _hierarchyTree.PointToClient(new Point(e.X, e.Y));
            var target = _hierarchyTree.GetNodeAt(pt);
            if (target != null && target != _hierarchyTree.SelectedNode)
                _hierarchyTree.SelectedNode = target;
            e.Effect = DragDropEffects.Move;
        };
        _hierarchyTree.DragDrop += (_, e) =>
        {
            if (_scene == null || e.Data == null || e.Data.GetData(typeof(TreeNode)) is not TreeNode draggedNode)
                return;
            if (draggedNode.Tag is not SceneRenderObject childObj)
                return;

            var pt = _hierarchyTree.PointToClient(new Point(e.X, e.Y));
            var targetNode = _hierarchyTree.GetNodeAt(pt);
            var newParentObj = targetNode?.Tag as SceneRenderObject; // null = move to scene root

            if (!SceneViewerService.TryReparentObject(_service, _scene, childObj, newParentObj, out string? err))
            {
                Localization.ShowMessageBox(this, err ?? "Could not reparent GameObject.", "Reparent Error", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }

            _onDocumentModified?.Invoke(childObj.SourceDoc);
            PopulateHierarchyTree();
            SelectObject(childObj, syncTree: true);
            RefreshSaveStateUI();
            _viewport.Invalidate();
            if (_statusLabel != null)
            {
                _statusLabel.Text = newParentObj != null
                    ? $"Moved '{childObj.Name}' under '{newParentObj.Name}'. Press Ctrl+S to save."
                    : $"Moved '{childObj.Name}' to scene root. Press Ctrl+S to save.";
            }
        };
        _hierarchyTree.AfterSelect += (_, e) =>
        {
            if (_suppressTreeSelect) return;
            SelectObject(e.Node?.Tag as SceneRenderObject, syncTree: false);
        };
        _hierarchyTree.AfterCheck += (_, e) =>
        {
            if (_suppressTreeChecks || e.Node == null) return;
            SetNodeVisibilityRecursive(e.Node, e.Node.Checked);
            _viewport.Invalidate();
        };
        _hierarchyTree.NodeMouseDoubleClick += (_, e) =>
        {
            if (e.Node?.Tag is SceneRenderObject obj)
            {
                SelectObject(obj, syncTree: false);
                _viewport.FocusObject(obj);
            }
        };
        _hierarchyTree.NodeMouseClick += (_, e) =>
        {
            if (e.Button == MouseButtons.Right && e.Node?.Tag is SceneRenderObject obj)
            {
                SelectObject(obj, syncTree: true);
                ShowObjectContextMenu(_hierarchyTree, e.Location, obj, GetSelectedMaterialSlotIndex(), null);
            }
        };

        // Compact Inspector panel with live Transform editing + materials + jump buttons
        _inspectorPanel = new Panel
        {
            Dock = DockStyle.Fill,
            BorderStyle = BorderStyle.FixedSingle,
            Margin = new Padding(0, 6, 0, 0),
            Padding = new Padding(6)
        };

        var inspLayout = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 1,
            RowCount = 6,
            Margin = new Padding(0)
        };
        inspLayout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
        inspLayout.RowStyles.Add(new RowStyle(SizeType.Absolute, 20F)); // Title
        inspLayout.RowStyles.Add(new RowStyle(SizeType.Absolute, 32F)); // Meta
        inspLayout.RowStyles.Add(new RowStyle(SizeType.Absolute, 88F)); // Transform grid
        inspLayout.RowStyles.Add(new RowStyle(SizeType.Absolute, 30F)); // Transform actions
        inspLayout.RowStyles.Add(new RowStyle(SizeType.Percent, 100F)); // Materials list
        inspLayout.RowStyles.Add(new RowStyle(SizeType.Absolute, 28F)); // Open GO / Mesh / Mat

        _inspTitleLabel = new Label
        {
            Text = "No selection",
            Font = new Font("Segoe UI", 9.0F, FontStyle.Bold),
            AutoEllipsis = true,
            Dock = DockStyle.Top,
            Height = 19
        };
        _inspMetaLabel = new Label
        {
            Text = "Click a 3D object or pick one from the hierarchy.",
            Tag = "MutedLabel",
            Dock = DockStyle.Top,
            Height = 30,
            AutoEllipsis = true
        };

        var transformGrid = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 4,
            RowCount = 4,
            Margin = new Padding(0, 2, 0, 2)
        };
        transformGrid.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 50F));
        transformGrid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 33.33F));
        transformGrid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 33.33F));
        transformGrid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 33.34F));
        transformGrid.RowStyles.Add(new RowStyle(SizeType.Absolute, 16F));
        transformGrid.RowStyles.Add(new RowStyle(SizeType.Absolute, 23F));
        transformGrid.RowStyles.Add(new RowStyle(SizeType.Absolute, 23F));
        transformGrid.RowStyles.Add(new RowStyle(SizeType.Absolute, 23F));

        transformGrid.Controls.Add(new Label { Text = "", Height = 14, Margin = new Padding(0) }, 0, 0);
        _axisHeaderX = MakeAxisHeader("X");
        _axisHeaderY = MakeAxisHeader("Y");
        _axisHeaderZ = MakeAxisHeader("Z");
        transformGrid.Controls.Add(_axisHeaderX, 1, 0);
        transformGrid.Controls.Add(_axisHeaderY, 2, 0);
        transformGrid.Controls.Add(_axisHeaderZ, 3, 0);

        AddTransformRow(transformGrid, 1, "Pos", _posBoxes);
        AddTransformRow(transformGrid, 2, "Rot", _rotBoxes);
        AddTransformRow(transformGrid, 3, "Scale", _scaleBoxes);

        var trBtnBar = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 4,
            RowCount = 1,
            Margin = new Padding(0, 2, 0, 2)
        };
        trBtnBar.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 30F));
        trBtnBar.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 22F));
        trBtnBar.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 22F));
        trBtnBar.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 26F));
        trBtnBar.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));

        _applyTransformBtn = new Button
        {
            Text = "Apply",
            Dock = DockStyle.Fill,
            Height = 24,
            Enabled = false,
            Margin = new Padding(0, 0, 2, 0),
            Tag = "PrimaryAccent"
        };
        _applyTransformBtn.Click += (_, _) => ApplyNumericTransformFromInputs();

        _scaleHalfBtn = new Button
        {
            Text = "x0.5",
            Dock = DockStyle.Fill,
            Height = 24,
            Enabled = false,
            Margin = new Padding(2, 0, 2, 0)
        };
        _scaleHalfBtn.Click += (_, _) => MultiplySelectedScale(0.5f);

        _scaleDoubleBtn = new Button
        {
            Text = "x2",
            Dock = DockStyle.Fill,
            Height = 24,
            Enabled = false,
            Margin = new Padding(2, 0, 2, 0)
        };
        _scaleDoubleBtn.Click += (_, _) => MultiplySelectedScale(2.0f);

        _resetPoseBtn = new Button
        {
            Text = "Reset",
            Dock = DockStyle.Fill,
            Height = 24,
            Enabled = false,
            Margin = new Padding(2, 0, 0, 0)
        };
        _resetPoseBtn.Click += (_, _) => ResetSelectedPose();

        trBtnBar.Controls.Add(_applyTransformBtn, 0, 0);
        trBtnBar.Controls.Add(_scaleHalfBtn, 1, 0);
        trBtnBar.Controls.Add(_scaleDoubleBtn, 2, 0);
        trBtnBar.Controls.Add(_resetPoseBtn, 3, 0);

        _inspToolTip = new ToolTip { AutoPopDelay = 12000, InitialDelay = 250 };
        _inspToolTip.SetLocalizedToolTip(_scaleHalfBtn, "Halve local scale uniformly (X, Y, Z)");
        _inspToolTip.SetLocalizedToolTip(_scaleDoubleBtn, "Double local scale uniformly (X, Y, Z)");
        _inspToolTip.SetLocalizedToolTip(_resetPoseBtn, "Restore initial Position, Rotation, and Scale");

        _inspMaterialsList = new ListBox
        {
            Dock = DockStyle.Fill,
            IntegralHeight = false,
            HorizontalScrollbar = true,
            BorderStyle = BorderStyle.FixedSingle,
            Margin = new Padding(0, 2, 0, 4)
        };
        _inspMaterialsList.SelectedIndexChanged += (_, _) =>
        {
            UpdateInspectorButtons();
            if (_inspMaterialsList.SelectedItem is MaterialListItem item)
                _inspToolTip.SetLocalizedToolTip(_inspMaterialsList, item.Text);
        };
        _inspMaterialsList.DoubleClick += (_, _) => JumpToSelectedInspectorItem();
        _inspMaterialsList.MouseUp += (_, e) =>
        {
            if (e.Button == MouseButtons.Right && _selectedObject != null)
            {
                int idx = _inspMaterialsList.IndexFromPoint(e.Location);
                if (idx >= 0 && idx < _inspMaterialsList.Items.Count)
                    _inspMaterialsList.SelectedIndex = idx;
                ShowObjectContextMenu(_inspMaterialsList, e.Location, _selectedObject, GetSelectedMaterialSlotIndex(), null);
            }
        };

        var inspBtnBar = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 5,
            RowCount = 1,
            Margin = new Padding(0)
        };
        inspBtnBar.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 17F));
        inspBtnBar.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 19F));
        inspBtnBar.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 17F));
        inspBtnBar.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 23F));
        inspBtnBar.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 24F));
        inspBtnBar.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));

        _inspOpenGoBtn = new Button
        {
            Text = "GO",
            Dock = DockStyle.Fill,
            Height = 25,
            Enabled = false,
            Margin = new Padding(0, 0, 2, 0)
        };
        _inspOpenGoBtn.Click += (_, _) => JumpToSelectedGameObject();

        _inspOpenMeshBtn = new Button
        {
            Text = "Mesh",
            Dock = DockStyle.Fill,
            Height = 25,
            Enabled = false,
            Margin = new Padding(2, 0, 2, 0)
        };
        _inspOpenMeshBtn.Click += (_, _) =>
        {
            if (_selectedObject?.MeshDoc != null && _selectedObject.MeshPathId != 0)
                _openInAssetSalad?.Invoke(_selectedObject.MeshDoc, _selectedObject.MeshPathId);
        };

        _inspOpenMatBtn = new Button
        {
            Text = "Mat",
            Dock = DockStyle.Fill,
            Height = 25,
            Enabled = false,
            Margin = new Padding(2, 0, 2, 0)
        };
        _inspOpenMatBtn.Click += (_, _) => JumpToSelectedInspectorItem();

        _inspAddCompBtn = new Button
        {
            Text = "+ Comp",
            Dock = DockStyle.Fill,
            Height = 25,
            Enabled = false,
            Margin = new Padding(2, 0, 0, 0)
        };
        _inspAddCompBtn.Click += (_, _) =>
        {
            if (_selectedObject != null)
                OpenAddComponentDialog(_selectedObject);
        };

        _inspScriptsBtn = new Button
        {
            Text = "Scripts",
            Dock = DockStyle.Fill,
            Height = 25,
            Enabled = false,
            Margin = new Padding(2, 0, 0, 0)
        };
        _inspScriptsBtn.Click += (_, _) =>
        {
            if (_selectedObject != null)
                OpenScriptsDialog(_selectedObject);
        };

        _inspToolTip.SetLocalizedToolTip(_inspOpenGoBtn, "Open selected GameObject in AssetSalad");
        _inspToolTip.SetLocalizedToolTip(_inspOpenMeshBtn, "Open attached Mesh in AssetSalad");
        _inspToolTip.SetLocalizedToolTip(_inspOpenMatBtn, "Open selected Material or Component in AssetSalad");
        _inspToolTip.SetLocalizedToolTip(_inspAddCompBtn, "Add Collider or Rigidbody component to selected object");
        _inspToolTip.SetLocalizedToolTip(_inspScriptsBtn, "View attached MonoBehaviour scripts and C# source");

        inspBtnBar.Controls.Add(_inspOpenGoBtn, 0, 0);
        inspBtnBar.Controls.Add(_inspOpenMeshBtn, 1, 0);
        inspBtnBar.Controls.Add(_inspOpenMatBtn, 2, 0);
        inspBtnBar.Controls.Add(_inspAddCompBtn, 3, 0);
        inspBtnBar.Controls.Add(_inspScriptsBtn, 4, 0);

        inspLayout.Controls.Add(_inspTitleLabel, 0, 0);
        inspLayout.Controls.Add(_inspMetaLabel, 0, 1);
        inspLayout.Controls.Add(transformGrid, 0, 2);
        inspLayout.Controls.Add(trBtnBar, 0, 3);
        inspLayout.Controls.Add(_inspMaterialsList, 0, 4);
        inspLayout.Controls.Add(inspBtnBar, 0, 5);
        _inspectorPanel.Controls.Add(inspLayout);

        leftLayout.Controls.Add(filterBar, 0, 0);
        leftLayout.Controls.Add(_hierarchyTree, 0, 1);
        _split.Panel1.Controls.Add(leftLayout);

        // Inspector lives in a resizable right-hand column: quick Transform/material card on top,
        // and the component/script data inspector filling the remaining height below it.
        _inspectorColumn = new Panel
        {
            Dock = DockStyle.Fill,
            Padding = new Padding(2, 0, 2, 4)
        };
        var rightColumnLayout = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 1,
            RowCount = 2,
            Margin = new Padding(0)
        };
        rightColumnLayout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
        rightColumnLayout.RowStyles.Add(new RowStyle(SizeType.Absolute, 308F));
        rightColumnLayout.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));

        _inspectorPanel.Margin = new Padding(0, 0, 0, 4);
        rightColumnLayout.Controls.Add(_inspectorPanel, 0, 0);

        _dataInspector = new SaladInspectorControl(
            _service,
            () => _scene,
            () => _getOpenDocuments(),
            doc => NotifyDocModified(doc),
            _openInAssetSalad,
            selectInScene: go =>
            {
                SelectObject(go, syncTree: true);
            },
            onStatusMessage: msg =>
            {
                if (!IsDisposed && _statusLabel != null)
                    _statusLabel.Text = msg;
            })
        {
            Dock = DockStyle.Fill,
            Margin = new Padding(0, 4, 0, 0)
        };
        rightColumnLayout.Controls.Add(_dataInspector, 0, 1);
        _inspectorColumn.Controls.Add(rightColumnLayout);

        _viewSplit = new SplitContainer
        {
            Dock = DockStyle.Fill,
            Orientation = Orientation.Vertical,
            FixedPanel = FixedPanel.Panel2,
            SplitterWidth = 6
        };
        _viewSplit.Panel1.Controls.Add(_viewport);
        _viewSplit.Panel2.Controls.Add(_inspectorColumn);
        _split.Panel2.Controls.Add(_viewSplit);

        var statusStrip = new StatusStrip();
        _statusLabel = new ToolStripStatusLabel("1: Move | 2: Rotate | 3: Scale | X: World/Local | Ctrl: Snap | RMB+WASD: Fly | Ctrl+Z: Undo")
        {
            Spring = true,
            TextAlign = ContentAlignment.MiddleLeft
        };
        _statsLabel = new ToolStripStatusLabel(string.Empty)
        {
            TextAlign = ContentAlignment.MiddleRight
        };
        statusStrip.Items.AddRange(new ToolStripItem[] { _statusLabel, _statsLabel });

        Controls.Add(_split);
        Controls.Add(ts);
        Controls.Add(statusStrip);

        Shown += (_, _) =>
        {
            EnsureSplitterWidth();
            _ = LoadSceneAsync();
        };
        Deactivate += (_, _) => _viewport.ClearPressedKeys();
        FormClosing += (_, _) =>
        {
            _loadCts?.Cancel();
            _loadCts?.Dispose();
            _loadCts = null;
            _inspToolTip.Dispose();
            ThemeManager.ThemeChanged -= OnThemeChanged;
        };
        KeyDown += OnViewerKeyDown;

        SetToolMode(TransformToolMode.Move);
        ApplyViewerTheme();
        ThemeManager.ThemeChanged += OnThemeChanged;
    }

    private static Label MakeAxisHeader(string axis)
        => new()
        {
            Text = axis,
            TextAlign = ContentAlignment.MiddleCenter,
            Dock = DockStyle.Fill,
            Height = 14,
            Font = new Font("Segoe UI", 7.5F, FontStyle.Bold),
            Margin = new Padding(0)
        };

    private void AddTransformRow(TableLayoutPanel grid, int row, string labelText, TextBox[] boxes)
    {
        grid.Controls.Add(new Label
        {
            Text = labelText,
            Dock = DockStyle.Fill,
            TextAlign = ContentAlignment.MiddleLeft,
            Tag = "MutedLabel",
            Margin = new Padding(0, 1, 2, 1)
        }, 0, row);

        for (int i = 0; i < 3; i++)
        {
            var tb = new TextBox
            {
                Dock = DockStyle.Fill,
                Margin = new Padding(1, 1, 1, 1),
                Enabled = false,
                Font = new Font("Consolas", 8.25F)
            };
            tb.KeyDown += (_, e) =>
            {
                if (e.KeyCode == Keys.Enter)
                {
                    e.Handled = true;
                    e.SuppressKeyPress = true;
                    ApplyNumericTransformFromInputs();
                }
            };
            boxes[i] = tb;
            grid.Controls.Add(tb, i + 1, row);
        }
    }

    internal void EnsureSplitterWidth()
    {
        if (_split.Width > 380)
            _split.SplitterDistance = 320;

        if (_viewSplit.Width > 660)
        {
            try
            {
                _viewSplit.Panel1MinSize = 280;
                _viewSplit.Panel2MinSize = 330;
                _viewSplit.SplitterDistance = Math.Max(_viewSplit.Panel1MinSize, _viewSplit.Width - 396);
            }
            catch
            {
                // Ignore splitter bounds during early layout
            }
        }
    }

    internal void SetPreferredScene(OpenAssetsDocument? doc) => _preferredInitialDoc = doc;

    internal void SetToolMode(TransformToolMode mode)
    {
        _toolMode = mode;
        _toolSelectBtn.Checked = mode == TransformToolMode.Select;
        _toolMoveBtn.Checked = mode == TransformToolMode.Move;
        _toolRotateBtn.Checked = mode == TransformToolMode.Rotate;
        _toolScaleBtn.Checked = mode == TransformToolMode.Scale;
        _viewport.ToolMode = mode;
        _viewport.Invalidate();
    }

    internal void SetLocalSpace(bool local)
    {
        _localSpace = local;
        _spaceToggleBtn.Text = local ? "Local" : "World";
        _spaceToggleBtn.Checked = local;
        _viewport.LocalSpace = local;
        _viewport.Invalidate();
    }

    internal void SetSnapEnabled(bool snap)
    {
        _snapEnabled = snap;
        _snapToggleBtn.Checked = snap;
        _viewport.SnapEnabled = snap;
    }

    internal void SetShowInactive(bool show)
    {
        _showInactive = show;
        if (_showInactiveToggle.Checked != show)
            _showInactiveToggle.Checked = show;

        if (_scene != null)
        {
            int visibleCount = 0;
            int visibleTris = 0;
            foreach (var obj in _scene.Objects)
            {
                obj.IsVisible = show || (obj.IsActiveInHierarchy && obj.IsRendererEnabled);
                if (obj.HasMesh && obj.IsVisible)
                {
                    visibleCount++;
                    visibleTris += obj.ActiveTriangleCount;
                }
            }
            _scene.VisibleRenderableCount = visibleCount;
            _viewport.SetOverlayState(false, visibleCount == 0 && _scene.RenderableCount > 0
                ? $"All {_scene.RenderableCount} mesh objects are inactive or disabled. Toggle 'Inactive' to inspect them."
                : null);

            string scopeName = _sceneSelector.SelectedIndex >= 0 && _sceneSelector.SelectedIndex < _sceneChoices.Count && _sceneChoices[_sceneSelector.SelectedIndex] is { } selDoc
                ? GetSceneDisplayName(selDoc)
                : "scene";
            int hiddenCount = Math.Max(0, _scene.RenderableCount - visibleCount);
            string failNote = _scene.FailedTextureCount > 0
                ? Localization.Format("sv_failed_suffix", _scene.FailedTextureCount)
                : string.Empty;
            string hiddenNote = hiddenCount > 0
                ? Localization.Format("sv_hidden_suffix", hiddenCount)
                : string.Empty;
            _statsLabel.Text = Localization.Format("sv_stats", scopeName, visibleCount, hiddenNote, visibleTris, _scene.DecodedTextureCount, failNote);
        }
        PopulateHierarchyTree();
        _viewport.Invalidate();
    }

    internal void SetMaterials(bool enabled)
    {
        _materialsToggle.Checked = enabled;
        _viewport.UseMaterials = enabled;
    }

    internal void SetLighting(bool enabled)
    {
        _lightingToggle.Checked = enabled;
        _viewport.EnableLighting = enabled;
    }

    internal void SetWireframe(bool enabled)
    {
        _wireframeToggle.Checked = enabled;
        _viewport.ShowWireframe = enabled;
    }

    internal void SetGrid(bool enabled)
    {
        _gridToggle.Checked = enabled;
        _viewport.ShowGrid = enabled;
    }

    private void OnThemeChanged(object? sender, EventArgs e)
    {
        if (!IsDisposed)
            ApplyViewerTheme();
    }

    internal void SetShowAllColliders(bool enabled)
    {
        _collidersToggle.Checked = enabled;
        _viewport.ShowAllColliders = enabled;
    }

    internal void RefreshSaveStateUI()
    {
        if (IsDisposed)
            return;

        var dirty = _service.GetDirtyDocuments();
        var p = ThemeManager.Palette;
        _saveButton.Enabled = dirty.Count > 0;
        _saveButton.Text = dirty.Count > 1 ? $"Save All ({dirty.Count}) *" : (dirty.Count == 1 ? "Save *" : "Save");
        _saveButton.Tag = dirty.Count > 0 ? "SavePending" : null;

        if (dirty.Count > 0)
        {
            string names = string.Join(", ", dirty.Select(d => d.FileName));
            _saveStateBadge.BackColor = p.NoticeBack;
            _saveStateBadge.ForeColor = p.NoticeText;
            _saveStateBadge.Text = $"Unsaved ({dirty.Count})";
            _saveStateBadge.ToolTipText = $"Unsaved changes in: {names}. Press Ctrl+S or click Save.";
            Text = _isolatedPrefab != null
                ? $"SaladViewer (Experimental) - Prefab: {_isolatedPrefab.Value.Name} - Unsaved ({dirty.Count})"
                : $"SaladViewer (Experimental) - Unsaved ({dirty.Count})";
        }
        else
        {
            _saveStateBadge.BackColor = p.ModifiedBack;
            _saveStateBadge.ForeColor = p.ModifiedText;
            _saveStateBadge.Text = _lastViewerSaveTime.HasValue ? $"Saved {_lastViewerSaveTime:HH:mm:ss}" : "Saved";
            _saveStateBadge.ToolTipText = "All open files match disk. No unsaved changes.";
            Text = _isolatedPrefab != null
                ? $"SaladViewer (Experimental) - Prefab: {_isolatedPrefab.Value.Name} [{_isolatedPrefab.Value.Doc.FileName}]"
                : "SaladViewer (Experimental) - 3D Scene Viewer";
        }
        _saveButton.GetCurrentParent()?.Invalidate();
    }

    internal bool SaveFromViewer()
    {
        var dirty = _service.GetDirtyDocuments();
        if (dirty.Count == 0)
        {
            RefreshSaveStateUI();
            _statusLabel.Text = "Nothing to save - all files already match disk.";
            return true;
        }

        if (_saveAllDirtyDocuments != null)
        {
            bool ok = _saveAllDirtyDocuments();
            if (ok)
                _lastViewerSaveTime = DateTime.Now;
            RefreshSaveStateUI();
            if (ok)
                _statusLabel.Text = $"All changes saved at {_lastViewerSaveTime:HH:mm:ss}.";
            return ok;
        }

        try
        {
            foreach (var doc in dirty)
                _service.SaveDocument(doc);
            _lastViewerSaveTime = DateTime.Now;
            RefreshSaveStateUI();
            _statusLabel.Text = $"Saved {dirty.Count} file(s) at {_lastViewerSaveTime:HH:mm:ss}.";
            return true;
        }
        catch (Exception ex)
        {
            Localization.ShowMessageBox(this, $"Failed to save changes:\n{ex.Message}", "Save Error", MessageBoxButtons.OK, MessageBoxIcon.Error);
            return false;
        }
    }

    private void NotifyDocModified(OpenAssetsDocument doc)
    {
        _onDocumentModified?.Invoke(doc);
        RefreshSaveStateUI();
    }

    private void ApplyViewerTheme()
    {
        ThemeManager.ApplyTheme(this);
        var p = ThemeManager.Palette;
        _expBadge.BackColor = p.NoticeBack;
        _expBadge.ForeColor = p.NoticeText;
        _inspectorPanel.BackColor = p.Surface;
        _inspectorColumn.BackColor = p.Background;
        _dataInspector.ApplyInspectorTheme();
        _viewport.BackColor = p.ViewportBack;
        if (ThemeManager.IsDark)
        {
            _axisHeaderX.ForeColor = Color.FromArgb(242, 107, 107);
            _axisHeaderY.ForeColor = Color.FromArgb(108, 217, 126);
            _axisHeaderZ.ForeColor = Color.FromArgb(106, 168, 248);
        }
        else
        {
            _axisHeaderX.ForeColor = Color.FromArgb(180, 35, 35);
            _axisHeaderY.ForeColor = Color.FromArgb(29, 122, 54);
            _axisHeaderZ.ForeColor = Color.FromArgb(29, 86, 168);
        }
        RefreshSaveStateUI();
        _viewport.Invalidate();
    }

    private bool IsAnyTextBoxFocused()
    {
        if (_searchBox.Focused) return true;
        foreach (var tb in _posBoxes) if (tb.Focused) return true;
        foreach (var tb in _rotBoxes) if (tb.Focused) return true;
        foreach (var tb in _scaleBoxes) if (tb.Focused) return true;
        return false;
    }

    private bool IsSidePanelNavigationFocused()
    {
        var focused = FindFocusedControl(this);
        if (focused == null) return false;
        if (ReferenceEquals(focused, _hierarchyTree)) return true;

        for (Control? c = focused; c != null; c = c.Parent)
        {
            if (ReferenceEquals(c, _inspectorColumn)) return true;
        }
        return false;
    }

    private static Control? FindFocusedControl(Control root)
    {
        if (root.Focused) return root;
        foreach (Control child in root.Controls)
        {
            var found = FindFocusedControl(child);
            if (found != null) return found;
        }
        return null;
    }

    private void OnViewerKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.KeyCode == Keys.Escape)
        {
            if (_viewport.CancelActiveDrag())
            {
                PopulateTransformInputs(_selectedObject);
                _statusLabel.Text = "Cancelled transform drag.";
                e.Handled = true;
                return;
            }
            if (_searchBox.Focused && _searchBox.Text.Length > 0)
            {
                _searchBox.Clear();
                e.Handled = true;
                return;
            }
            Close();
            e.Handled = true;
            return;
        }

        if (e.KeyCode == Keys.F5)
        {
            _ = LoadSceneAsync();
            e.Handled = true;
            return;
        }

        if (e.Control && e.KeyCode == Keys.S)
        {
            if (IsAnyTextBoxFocused() && _selectedObject != null && !_searchBox.Focused)
                ApplyNumericTransformFromInputs();
            SaveFromViewer();
            e.Handled = true;
            return;
        }

        if (e.Control && e.KeyCode == Keys.P)
        {
            SaveScreenshotDialog();
            e.Handled = true;
            return;
        }

        if (IsAnyTextBoxFocused())
            return;

        if (IsSidePanelNavigationFocused())
        {
            if (e.Control && e.KeyCode == Keys.Z)
            {
                UndoTransform();
                e.Handled = true;
            }
            else if (e.Control && e.KeyCode == Keys.Y)
            {
                RedoTransform();
                e.Handled = true;
            }
            return;
        }

        if (e.Control && e.KeyCode == Keys.Z)
        {
            UndoTransform();
            e.Handled = true;
            return;
        }
        if (e.Control && e.KeyCode == Keys.Y)
        {
            RedoTransform();
            e.Handled = true;
            return;
        }
        if (e.Control && e.KeyCode == Keys.N)
        {
            OpenAddObjectDialog();
            e.Handled = true;
            return;
        }
        if (e.Control && e.KeyCode == Keys.D)
        {
            if (_selectedObject != null)
                DuplicateObject(_selectedObject);
            e.Handled = true;
            return;
        }
        if (e.KeyCode == Keys.Delete)
        {
            if (_selectedObject != null)
                DeleteObjectWithConfirm(_selectedObject);
            e.Handled = true;
            return;
        }

        switch (e.KeyCode)
        {
            case Keys.D0: SetToolMode(TransformToolMode.Select); e.Handled = true; break;
            case Keys.D1: SetToolMode(TransformToolMode.Move); e.Handled = true; break;
            case Keys.D2: SetToolMode(TransformToolMode.Rotate); e.Handled = true; break;
            case Keys.D3: SetToolMode(TransformToolMode.Scale); e.Handled = true; break;
            case Keys.X: SetLocalSpace(!_localSpace); e.Handled = true; break;
            case Keys.F: FocusSelected(); e.Handled = true; break;
            case Keys.R: _viewport.ResetCamera(); e.Handled = true; break;
            default: _viewport.HandleKeyDown(e.KeyCode); break;
        }
    }

    protected override void OnKeyUp(KeyEventArgs e)
    {
        _viewport.HandleKeyUp(e.KeyCode);
        base.OnKeyUp(e);
    }

    protected override void OnMouseWheel(MouseEventArgs e)
    {
        var screenPt = PointToScreen(e.Location);
        if (_viewport.RectangleToScreen(_viewport.ClientRectangle).Contains(screenPt) && !_viewport.Focused)
        {
            _viewport.ZoomByWheel(e.Delta);
            return;
        }
        base.OnMouseWheel(e);
    }

    private void OnViewportObjectPicked(object? sender, SceneRenderObject? obj) => SelectObject(obj, syncTree: true);

    private void OnViewportObjectDoubleClicked(object? sender, SceneRenderObject? obj)
    {
        if (obj != null)
        {
            SelectObject(obj, syncTree: true);
            _viewport.FocusObject(obj);
        }
    }

    private void OnViewportContextMenuRequested(Point clientPoint, SceneRenderObject? picked, Vector3 worldGlPoint)
    {
        if (picked != null)
        {
            SelectObject(picked, syncTree: true);
            ShowObjectContextMenu(_viewport, clientPoint, picked, GetSelectedMaterialSlotIndex(), worldGlPoint);
        }
        else
        {
            ShowEmptySceneContextMenu(_viewport, clientPoint, worldGlPoint);
        }
    }

    private int GetSelectedMaterialSlotIndex()
    {
        if (_inspMaterialsList.SelectedItem is MaterialListItem { MaterialSlotIndex: >= 0 } item)
            return item.MaterialSlotIndex;
        return 0;
    }

    private ContextMenuStrip CreateThemedContextMenu()
    {
        var p = ThemeManager.Palette;
        var menu = new ContextMenuStrip
        {
            BackColor = p.Surface,
            ForeColor = p.Text,
            ShowImageMargin = false
        };
        ThemeManager.ApplyTheme(menu);
        return menu;
    }

    private void ShowEmptySceneContextMenu(Control anchor, Point location, Vector3 worldGlPoint)
    {
        var menu = CreateThemedContextMenu();
        menu.Items.Add(new ToolStripMenuItem("Add New Object Here...", null, (_, _) => OpenAddObjectDialog(worldGlPoint))
        {
            Enabled = _scene != null,
            ShortcutKeyDisplayString = "Ctrl+N"
        });
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add(new ToolStripMenuItem("Reset Camera", null, (_, _) => _viewport.ResetCamera())
        {
            ShortcutKeyDisplayString = "R"
        });
        menu.Items.Add(new ToolStripMenuItem(_gridToggle.Checked ? "Hide Grid" : "Show Grid", null, (_, _) => SetGrid(!_gridToggle.Checked)));
        menu.Closed += (_, _) =>
        {
            if (!IsDisposed && IsHandleCreated)
                BeginInvoke(() => { if (!menu.IsDisposed) menu.Dispose(); });
        };
        menu.Show(anchor, location);
    }

    private void ShowObjectContextMenu(Control anchor, Point location, SceneRenderObject obj, int slotIndex, Vector3? clickedWorldGlPoint)
    {
        var menu = CreateThemedContextMenu();
        string meshLabel = obj.HasMesh ? obj.MeshName : "empty";
        menu.Items.Add(new ToolStripMenuItem($"{obj.Name} ({meshLabel})")
        {
            Enabled = false,
            Font = new Font("Segoe UI", 9.0F, FontStyle.Bold)
        });
        menu.Items.Add(new ToolStripSeparator());

        var replaceTexItem = new ToolStripMenuItem("Replace Texture from Image (PNG/JPG)...", null, (_, _) => ReplaceObjectTextureFromFile(obj, slotIndex))
        {
            Enabled = obj.HasMesh && obj.SubMeshMaterialKeys.Count > 0
        };
        var pickTexItem = new ToolStripMenuItem("Choose Existing Texture...", null, (_, _) => PickExistingTextureForObject(obj, slotIndex))
        {
            Enabled = obj.HasMesh && !obj.IsSprite && obj.SubMeshMaterialKeys.Count > 0
        };
        var changeMatItem = new ToolStripMenuItem("Change Material...", null, (_, _) => PickMaterialForObject(obj, slotIndex))
        {
            Enabled = obj.HasMesh && !obj.IsSprite
        };
        var changeMeshItem = new ToolStripMenuItem("Change Mesh...", null, (_, _) => PickMeshForObject(obj))
        {
            Enabled = obj.HasMesh && !obj.IsSprite
        };

        menu.Items.Add(replaceTexItem);
        menu.Items.Add(pickTexItem);
        menu.Items.Add(changeMatItem);
        menu.Items.Add(changeMeshItem);
        menu.Items.Add(new ToolStripSeparator());

        menu.Items.Add(new ToolStripMenuItem("Add Component (Collider / Physics)...", null, (_, _) => OpenAddComponentDialog(obj)));
        var removeCompMenu = new ToolStripMenuItem("Remove Component")
        {
            Enabled = obj.AttachedComponents.Any(c => c.IsRemovable)
        };
        foreach (var comp in obj.AttachedComponents.Where(c => c.IsRemovable))
        {
            var captured = comp;
            removeCompMenu.DropDownItems.Add(new ToolStripMenuItem(
                $"Remove {captured.TypeName} (#{captured.PathId})",
                null,
                (_, _) => RemoveComponentFromObject(obj, captured)));
        }
        menu.Items.Add(removeCompMenu);
        menu.Items.Add(new ToolStripSeparator());

        menu.Items.Add(new ToolStripMenuItem("Add New Object...", null, (_, _) => OpenAddObjectDialog(clickedWorldGlPoint))
        {
            ShortcutKeyDisplayString = "Ctrl+N"
        });
        menu.Items.Add(new ToolStripMenuItem("Duplicate Object", null, (_, _) => DuplicateObject(obj))
        {
            ShortcutKeyDisplayString = "Ctrl+D"
        });
        menu.Items.Add(new ToolStripMenuItem(obj.IsActiveSelf ? "Set Inactive [On]" : "Set Active [Off]", null, (_, _) => ToggleObjectActive(obj)));
        menu.Items.Add(new ToolStripMenuItem("Delete Object", null, (_, _) => DeleteObjectWithConfirm(obj))
        {
            ShortcutKeyDisplayString = "Del"
        });
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add(new ToolStripMenuItem("Focus Camera", null, (_, _) => _viewport.FocusObject(obj))
        {
            ShortcutKeyDisplayString = "F"
        });
        menu.Items.Add(new ToolStripMenuItem("Isolate Object / Prefab", null, (_, _) => EnterIsolatedPrefabMode(obj.SourceDoc, obj.GameObjectPathId, obj.Name)));
        if (_isolatedPrefab != null)
            menu.Items.Add(new ToolStripMenuItem("Exit Prefab View", null, (_, _) => ExitIsolatedPrefabMode()));

        var attachedScripts = MonoScriptDecompilerService.CollectGameObjectScripts(_service, obj.SourceDoc, obj.GameObjectPathId, includeChildren: true);
        menu.Items.Add(new ToolStripMenuItem(
            attachedScripts.Count > 0 ? $"View Scripts ({attachedScripts.Count})..." : "No Scripts Attached",
            null,
            (_, _) => OpenScriptsDialog(obj))
        {
            Enabled = attachedScripts.Count > 0
        });

        var openSub = new ToolStripMenuItem("Open in AssetSalad")
        {
            Enabled = _openInAssetSalad != null
        };
        if (_openInAssetSalad != null)
        {
            openSub.DropDownItems.Add(new ToolStripMenuItem("GameObject", null, (_, _) => _openInAssetSalad.Invoke(obj.SourceDoc, obj.GameObjectPathId)));
            openSub.DropDownItems.Add(new ToolStripMenuItem("Mesh", null, (_, _) =>
            {
                if (obj.MeshDoc != null && obj.MeshPathId != 0)
                    _openInAssetSalad.Invoke(obj.MeshDoc, obj.MeshPathId);
            }) { Enabled = obj.MeshDoc != null && obj.MeshPathId != 0 });

            SceneMaterialInfo? matInfo = null;
            if (_scene != null && slotIndex >= 0 && slotIndex < obj.SubMeshMaterialKeys.Count &&
                obj.SubMeshMaterialKeys[slotIndex] is { } mk &&
                _scene.Materials.TryGetValue(mk, out var foundMat))
            {
                matInfo = foundMat;
            }
            openSub.DropDownItems.Add(new ToolStripMenuItem("Material", null, (_, _) =>
            {
                if (matInfo?.SourceDoc != null && matInfo.MaterialPathId != 0)
                    _openInAssetSalad.Invoke(matInfo.SourceDoc, matInfo.MaterialPathId);
            }) { Enabled = matInfo?.SourceDoc != null && matInfo.MaterialPathId != 0 });
            openSub.DropDownItems.Add(new ToolStripMenuItem("Texture", null, (_, _) =>
            {
                if (matInfo?.TextureDoc != null && matInfo.TexturePathId != 0)
                    _openInAssetSalad.Invoke(matInfo.TextureDoc, matInfo.TexturePathId);
            }) { Enabled = matInfo?.TextureDoc != null && matInfo.TexturePathId != 0 });
        }
        menu.Items.Add(openSub);

        menu.Closed += (_, _) =>
        {
            if (!IsDisposed && IsHandleCreated)
                BeginInvoke(() => { if (!menu.IsDisposed) menu.Dispose(); });
        };
        menu.Show(anchor, location);
    }

    private void ReplaceObjectTextureFromFile(SceneRenderObject obj, int slotIndex)
    {
        if (_scene == null)
            return;

        using var ofd = new OpenFileDialog
        {
            Title = $"Replace Texture for '{obj.Name}'",
            Filter = "Images (*.png;*.jpg;*.jpeg;*.bmp;*.tga)|*.png;*.jpg;*.jpeg;*.bmp;*.tga|All files (*.*)|*.*"
        };
        if (ofd.ShowDialog(this) != DialogResult.OK)
            return;

        if (!SceneViewerService.TryReplaceObjectTextureFromImage(
                _service, _scene, obj, slotIndex, ofd.FileName,
                out string? updatedTexKey, out var modifiedDocs, out string? error))
        {
            Localization.ShowMessageBox(this, $"Failed to replace texture:\n{error}", "Replace Texture", MessageBoxButtons.OK, MessageBoxIcon.Error);
            return;
        }

        if (!string.IsNullOrEmpty(updatedTexKey))
            _viewport.RefreshTexture(updatedTexKey);
        foreach (var d in modifiedDocs)
            NotifyDocModified(d);

        UpdateInspectorPanel();
        UpdateStatsLabel();
        _statusLabel.Text = $"Replaced texture on '{obj.Name}' from '{Path.GetFileName(ofd.FileName)}'. Press Ctrl+S to save.";
    }

    private void PickExistingTextureForObject(SceneRenderObject obj, int slotIndex)
    {
        if (_scene == null)
            return;

        var textures = SceneViewerService.CollectAvailableTextures(_service, _getOpenDocuments());
        if (textures.Count == 0)
        {
            Localization.ShowMessageBox(this, "No Texture2D assets found in open files.", "Choose Texture", MessageBoxButtons.OK, MessageBoxIcon.Information);
            return;
        }

        using var dlg = new SceneAssetPickerDialog<SceneTextureChoice>(
            $"Choose Texture for '{obj.Name}'",
            "Texture2D Assets",
            textures,
            t => t.Label,
            "Apply Texture");
        if (dlg.ShowDialog(this) != DialogResult.OK || dlg.SelectedItem == null)
            return;

        var chosen = dlg.SelectedItem;
        if (!SceneViewerService.TryAssignExistingTextureToObject(
                _service, _scene, obj, slotIndex, chosen.Doc, chosen.PathId,
                out string? updatedTexKey, out var modifiedMatDoc, out string? error))
        {
            Localization.ShowMessageBox(this, $"Failed to assign texture:\n{error}", "Choose Texture", MessageBoxButtons.OK, MessageBoxIcon.Error);
            return;
        }

        if (!string.IsNullOrEmpty(updatedTexKey))
            _viewport.RefreshTexture(updatedTexKey);
        if (modifiedMatDoc != null)
            NotifyDocModified(modifiedMatDoc);

        UpdateInspectorPanel();
        UpdateStatsLabel();
        _statusLabel.Text = $"Assigned texture '{chosen.TextureName}' to '{obj.Name}'. Press Ctrl+S to save.";
    }

    private void PickMaterialForObject(SceneRenderObject obj, int slotIndex)
    {
        if (_scene == null)
            return;

        var materials = SceneViewerService.CollectAvailableMaterials(_service, _getOpenDocuments(), _scene);
        if (materials.Count == 0)
        {
            Localization.ShowMessageBox(this, "No Material assets found. Open sharedassets or resources first.", "Change Material", MessageBoxButtons.OK, MessageBoxIcon.Information);
            return;
        }

        SceneMaterialChoice? currentMat = null;
        if (slotIndex >= 0 && slotIndex < obj.SubMeshMaterialKeys.Count &&
            obj.SubMeshMaterialKeys[slotIndex] is { } mk &&
            _scene.Materials.TryGetValue(mk, out var mi))
        {
            currentMat = materials.FirstOrDefault(c => c.PathId == mi.MaterialPathId && ReferenceEquals(c.Doc, mi.SourceDoc));
        }

        using var dlg = new SceneAssetPickerDialog<SceneMaterialChoice>(
            $"Change Material for '{obj.Name}'",
            "Material Assets",
            materials,
            m => m.Label,
            "Apply Material",
            currentMat);
        if (dlg.ShowDialog(this) != DialogResult.OK || dlg.SelectedItem == null)
            return;

        var chosen = dlg.SelectedItem;
        if (!SceneViewerService.TryAssignMaterialToObject(
                _service, _scene, obj, slotIndex, chosen.Doc, chosen.PathId,
                out string? newTexKey, out string? error))
        {
            Localization.ShowMessageBox(this, $"Failed to assign material:\n{error}", "Change Material", MessageBoxButtons.OK, MessageBoxIcon.Error);
            return;
        }

        if (!string.IsNullOrEmpty(newTexKey))
            _viewport.RefreshTexture(newTexKey);
        NotifyDocModified(obj.SourceDoc);
        UpdateInspectorPanel();
        UpdateStatsLabel();
        _statusLabel.Text = $"Assigned material '{chosen.MaterialName}' to '{obj.Name}'. Press Ctrl+S to save.";
    }

    private void PickMeshForObject(SceneRenderObject obj)
    {
        if (_scene == null)
            return;

        var meshes = SceneViewerService.CollectAvailableMeshes(_service, _getOpenDocuments(), _scene);
        var currentMesh = meshes.FirstOrDefault(c => !c.IsBuiltInCube && c.PathId == obj.MeshPathId && ReferenceEquals(c.Doc, obj.MeshDoc));

        using var dlg = new SceneAssetPickerDialog<SceneMeshChoice>(
            $"Change Mesh for '{obj.Name}'",
            "Mesh Assets (Built-in Cube included)",
            meshes,
            m => m.Label,
            "Apply Mesh",
            currentMesh ?? meshes.FirstOrDefault());
        if (dlg.ShowDialog(this) != DialogResult.OK || dlg.SelectedItem == null)
            return;

        var chosen = dlg.SelectedItem;
        if (!SceneViewerService.TryAssignMeshToObject(
                _service, _scene, obj, chosen,
                out string? newMeshKey, out string? error))
        {
            Localization.ShowMessageBox(this, $"Failed to assign mesh:\n{error}", "Change Mesh", MessageBoxButtons.OK, MessageBoxIcon.Error);
            return;
        }

        if (!string.IsNullOrEmpty(newMeshKey))
            _viewport.RefreshMesh(newMeshKey);
        NotifyDocModified(obj.SourceDoc);
        PopulateHierarchyTree();
        SelectObject(obj, syncTree: true);
        UpdateStatsLabel();
        _statusLabel.Text = $"Changed mesh on '{obj.Name}' to '{obj.MeshName}'. Press Ctrl+S to save.";
    }

    private void OpenAddObjectDialog(Vector3? clickedWorldGlPoint = null)
    {
        if (_scene == null)
        {
            Localization.ShowMessageBox(this, "Load a scene first before adding objects.", "Add Object", MessageBoxButtons.OK, MessageBoxIcon.Information);
            return;
        }

        var openDocs = _getOpenDocuments();
        if (openDocs.Count == 0)
            return;

        var defaultSceneDoc = _sceneSelector.SelectedIndex >= 0 && _sceneSelector.SelectedIndex < _sceneChoices.Count
            ? (_sceneChoices[_sceneSelector.SelectedIndex] ?? openDocs[0])
            : openDocs[0];

        var meshes = SceneViewerService.CollectAvailableMeshes(_service, openDocs, _scene);
        var materials = SceneViewerService.CollectAvailableMaterials(_service, openDocs, _scene);

        SceneMaterialChoice? selObjMat = null;
        if (_selectedObject != null && _selectedObject.SubMeshMaterialKeys.Count > 0)
        {
            int slot = Math.Clamp(GetSelectedMaterialSlotIndex(), 0, _selectedObject.SubMeshMaterialKeys.Count - 1);
            if (_selectedObject.SubMeshMaterialKeys[slot] is { } mk && _scene.Materials.TryGetValue(mk, out var mi))
                selObjMat = materials.FirstOrDefault(m => m.PathId == mi.MaterialPathId && ReferenceEquals(m.Doc, mi.SourceDoc));
        }

        using var dlg = new AddSceneObjectDialog(
            openDocs,
            defaultSceneDoc,
            meshes,
            materials,
            selObjMat,
            clickedWorldGlPoint.HasValue,
            _selectedObject != null);
        if (dlg.ShowDialog(this) != DialogResult.OK || dlg.SelectedMesh == null || dlg.SelectedMaterial == null)
            return;

        Vector3 spawnPos = dlg.PlacementMode switch
        {
            SpawnPlacementMode.ClickedPoint when clickedWorldGlPoint.HasValue => clickedWorldGlPoint.Value,
            SpawnPlacementMode.WorldOrigin => Vector3.Zero,
            SpawnPlacementMode.AtSelectedObject when _selectedObject != null => _selectedObject.TransformPosition + new Vector3(1.5f, 0f, 0f),
            _ => _viewport.GetSpawnPointInFrontOfCamera(3.5f)
        };

        if (!SceneViewerService.TryCreateSceneObject(
                _service, _scene, dlg.TargetSceneDoc, dlg.ObjectName,
                dlg.SelectedMesh, dlg.SelectedMaterial, spawnPos,
                out var createdObj, out string? error,
                dlg.SelectedColliderKind, dlg.MeshColliderConvex, dlg.AddRigidbody) || createdObj == null)
        {
            Localization.ShowMessageBox(this, $"Failed to create object:\n{error}", "Add Object", MessageBoxButtons.OK, MessageBoxIcon.Error);
            return;
        }

        if (createdObj.MeshKey != null)
            _viewport.RefreshMesh(createdObj.MeshKey);
        foreach (var mk in createdObj.SubMeshMaterialKeys)
        {
            if (mk != null && _scene.Materials.TryGetValue(mk, out var mi) && mi.TextureKey != null)
                _viewport.RefreshTexture(mi.TextureKey);
        }

        NotifyDocModified(createdObj.SourceDoc);
        PopulateHierarchyTree();
        SetToolMode(TransformToolMode.Move);
        SelectObject(createdObj, syncTree: true);
        UpdateStatsLabel();
        string colNote = dlg.SelectedColliderKind.HasValue ? $" + {dlg.SelectedColliderKind.Value}" : string.Empty;
        string rbNote = dlg.AddRigidbody ? " + Rigidbody" : string.Empty;
        _statusLabel.Text = $"Added '{createdObj.Name}' ({createdObj.MeshName}{colNote}{rbNote}). Press Ctrl+S to save.";
    }

    internal void OpenAddComponentDialog(SceneRenderObject obj)
    {
        using var dlg = new AddComponentDialog(_service, obj.SourceDoc, obj.GameObjectPathId, obj.Name, obj, _scene);
        if (dlg.ShowDialog(this) != DialogResult.OK)
            return;

        if (!ComponentEditService.TryAddComponent(
                _service, obj.SourceDoc, obj.GameObjectPathId, dlg.SelectedKind, dlg.ConfiguredOptions,
                out _, out string? error, obj, _scene))
        {
            Localization.ShowMessageBox(this, $"Failed to add component:\n{error}", "Add Component", MessageBoxButtons.OK, MessageBoxIcon.Error);
            return;
        }

        NotifyDocModified(obj.SourceDoc);
        UpdateInspectorPanel();
        _viewport.Invalidate();
        _statusLabel.Text = $"Added {ComponentEditService.GetDisplayName(dlg.SelectedKind)} to '{obj.Name}'. Press Ctrl+S to save.";
    }

    private void RemoveComponentFromObject(SceneRenderObject obj, AttachedComponentInfo comp)
    {
        if (!ComponentEditService.TryRemoveComponent(_service, obj.SourceDoc, obj.GameObjectPathId, comp.PathId, out string? error, obj))
        {
            Localization.ShowMessageBox(this, $"Failed to remove component:\n{error}", "Remove Component", MessageBoxButtons.OK, MessageBoxIcon.Error);
            return;
        }

        NotifyDocModified(obj.SourceDoc);
        UpdateInspectorPanel();
        _viewport.Invalidate();
        _statusLabel.Text = $"Removed {comp.TypeName} from '{obj.Name}'. Press Ctrl+S to save.";
    }

    private void DuplicateObject(SceneRenderObject obj)
    {
        if (_scene == null)
            return;

        var offset = new Vector3(1.0f, 0f, 0f);
        if (!SceneViewerService.TryDuplicateSceneObject(_service, _scene, obj, offset, out var clone, out string? error) || clone == null)
        {
            Localization.ShowMessageBox(this, $"Failed to duplicate object:\n{error}", "Duplicate Object", MessageBoxButtons.OK, MessageBoxIcon.Error);
            return;
        }

        NotifyDocModified(clone.SourceDoc);
        PopulateHierarchyTree();
        SelectObject(clone, syncTree: true);
        UpdateStatsLabel();
        _statusLabel.Text = $"Duplicated '{obj.Name}' as '{clone.Name}'. Press Ctrl+S to save.";
    }

    private void ToggleObjectActive(SceneRenderObject obj)
    {
        if (_scene == null)
            return;

        bool nextActive = !obj.IsActiveSelf;
        if (!SceneViewerService.TrySetObjectActive(_service, _scene, obj, nextActive, out string? error))
        {
            Localization.ShowMessageBox(this, $"Failed to update active state:\n{error}", "Toggle Active", MessageBoxButtons.OK, MessageBoxIcon.Error);
            return;
        }

        NotifyDocModified(obj.SourceDoc);
        PopulateHierarchyTree();
        SelectObject(obj, syncTree: true);
        UpdateStatsLabel();
        _statusLabel.Text = $"Set '{obj.Name}' {(nextActive ? "active" : "inactive")}. Press Ctrl+S to save.";
    }

    private void DeleteObjectWithConfirm(SceneRenderObject obj)
    {
        if (_scene == null)
            return;

        string childNote = obj.Children.Count > 0 ? $"\nThis will also remove {obj.Children.Count} direct child object(s)." : string.Empty;
        var res = Localization.ShowMessageBox(
            this,
            $"Delete '{obj.Name}' from '{obj.SourceDoc.FileName}'?{childNote}",
            "Delete Object",
            MessageBoxButtons.YesNo,
            MessageBoxIcon.Warning);
        if (res != DialogResult.Yes)
            return;

        var sourceDoc = obj.SourceDoc;
        if (!SceneViewerService.TryRemoveSceneObject(_service, _scene, obj, out string? error))
        {
            Localization.ShowMessageBox(this, $"Failed to delete object:\n{error}", "Delete Object", MessageBoxButtons.OK, MessageBoxIcon.Error);
            return;
        }

        _undoStack.Clear();
        _redoStack.Clear();
        UpdateUndoRedoButtons();
        NotifyDocModified(sourceDoc);
        SelectObject(null, syncTree: false);
        PopulateHierarchyTree();
        UpdateStatsLabel();
        _viewport.Invalidate();
        _statusLabel.Text = $"Deleted '{obj.Name}'. Press Ctrl+S to save.";
    }

    private void UpdateStatsLabel()
    {
        if (_scene == null)
            return;

        string scopeName = _sceneSelector.SelectedIndex >= 0 && _sceneSelector.SelectedIndex < _sceneChoices.Count && _sceneChoices[_sceneSelector.SelectedIndex] is { } selDoc
            ? GetSceneDisplayName(selDoc)
            : "scene";
        int visibleCount = _scene.Objects.Count(o => o.HasMesh && o.IsVisible);
        int visibleTris = _scene.Objects.Where(o => o.HasMesh && o.IsVisible).Sum(o => o.ActiveTriangleCount);
        _scene.VisibleRenderableCount = visibleCount;
        _scene.TotalTriangles = visibleTris;
        int hiddenCount = Math.Max(0, _scene.RenderableCount - visibleCount);
        string failNote = _scene.FailedTextureCount > 0
            ? Localization.Format("sv_failed_suffix", _scene.FailedTextureCount)
            : string.Empty;
        string hiddenNote = hiddenCount > 0
            ? Localization.Format("sv_hidden_suffix", hiddenCount)
            : string.Empty;
        _statsLabel.Text = Localization.Format("sv_stats", scopeName, visibleCount, hiddenNote, visibleTris, _scene.DecodedTextureCount, failNote);
        Localization.ApplyToControlTree(this);
    }

    private void OnViewportTransformPreviewChanged(object? sender, SceneRenderObject obj)
    {
        if (ReferenceEquals(obj, _selectedObject))
            PopulateTransformInputs(obj);
    }

    private void OnViewportTransformCommitted(object? sender, TransformSnapshot snap)
    {
        _undoStack.Push(snap);
        _redoStack.Clear();
        UpdateUndoRedoButtons();
        PopulateTransformInputs(snap.Obj);
        NotifyDocModified(snap.Obj.SourceDoc);
        _statusLabel.Text = snap.Obj.IsStaticBatched
            ? $"Updated Transform for '{snap.Obj.Name}' (static batch). Press Ctrl+S to save."
            : $"Updated Transform for '{snap.Obj.Name}'. Press Ctrl+S to save (Ctrl+Z to undo).";
    }

    internal void SelectObject(SceneRenderObject? obj, bool syncTree)
    {
        _selectedObject = obj;
        _viewport.SelectedObject = obj;
        _viewport.Invalidate();

        _focusButton.Enabled = obj != null;
        _openAssetButton.Enabled = obj != null && _openInAssetSalad != null;
        UpdateInspectorPanel();

        if (syncTree && obj != null)
        {
            string goKey = GetGoKey(obj);
            if (_treeNodeByGoKey.TryGetValue(goKey, out var node))
            {
                _suppressTreeSelect = true;
                try
                {
                    _hierarchyTree.SelectedNode = node;
                    node.EnsureVisible();
                }
                finally
                {
                    _suppressTreeSelect = false;
                }
            }
        }
    }

    private void PopulateTransformInputs(SceneRenderObject? obj)
    {
        _suppressInspectorEvents = true;
        try
        {
            bool has = obj != null;
            for (int i = 0; i < 3; i++)
            {
                _posBoxes[i].Enabled = has;
                _rotBoxes[i].Enabled = has;
                _scaleBoxes[i].Enabled = has;
            }
            _applyTransformBtn.Enabled = has;
            _scaleHalfBtn.Enabled = has;
            _scaleDoubleBtn.Enabled = has;
            _resetPoseBtn.Enabled = has;

            if (obj == null)
            {
                for (int i = 0; i < 3; i++)
                {
                    _posBoxes[i].Text = "";
                    _rotBoxes[i].Text = "";
                    _scaleBoxes[i].Text = "";
                }
                return;
            }

            Vector3 euler = SceneViewerService.QuaternionToEulerDegrees(obj.LocalRotation);
            _posBoxes[0].Text = Fmt(obj.LocalPosition.X);
            _posBoxes[1].Text = Fmt(obj.LocalPosition.Y);
            _posBoxes[2].Text = Fmt(obj.LocalPosition.Z);

            _rotBoxes[0].Text = FmtDeg(euler.X);
            _rotBoxes[1].Text = FmtDeg(euler.Y);
            _rotBoxes[2].Text = FmtDeg(euler.Z);

            _scaleBoxes[0].Text = Fmt(obj.LocalScale.X);
            _scaleBoxes[1].Text = Fmt(obj.LocalScale.Y);
            _scaleBoxes[2].Text = Fmt(obj.LocalScale.Z);
        }
        finally
        {
            _suppressInspectorEvents = false;
        }
    }

    private static string Fmt(float v) => (MathF.Abs(v) < 0.0005f ? 0f : v).ToString("0.###", CultureInfo.InvariantCulture);
    private static string FmtDeg(float v) => (MathF.Abs(v) < 0.05f ? 0f : v).ToString("0.#", CultureInfo.InvariantCulture);

    private static bool TryParseFloat(TextBox tb, out float val)
        => float.TryParse(tb.Text.Trim().Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out val) && float.IsFinite(val);

    private void ApplyNumericTransformFromInputs()
    {
        if (_suppressInspectorEvents || _scene == null || _selectedObject == null)
            return;

        if (!TryParseFloat(_posBoxes[0], out float px) || !TryParseFloat(_posBoxes[1], out float py) || !TryParseFloat(_posBoxes[2], out float pz) ||
            !TryParseFloat(_rotBoxes[0], out float rx) || !TryParseFloat(_rotBoxes[1], out float ry) || !TryParseFloat(_rotBoxes[2], out float rz) ||
            !TryParseFloat(_scaleBoxes[0], out float sx) || !TryParseFloat(_scaleBoxes[1], out float sy) || !TryParseFloat(_scaleBoxes[2], out float sz))
        {
            _statusLabel.Text = "Invalid number in Transform fields.";
            return;
        }

        CommitTransformChange(
            _selectedObject,
            new Vector3(px, py, pz),
            SceneViewerService.EulerDegreesToQuaternion(new Vector3(rx, ry, rz)),
            new Vector3(sx, sy, sz));
    }

    private void MultiplySelectedScale(float factor)
    {
        if (_scene == null || _selectedObject == null)
            return;
        CommitTransformChange(
            _selectedObject,
            _selectedObject.LocalPosition,
            _selectedObject.LocalRotation,
            _selectedObject.LocalScale * factor);
    }

    private void ResetSelectedPose()
    {
        if (_scene == null || _selectedObject == null)
            return;
        CommitTransformChange(
            _selectedObject,
            _selectedObject.InitialLocalPosition,
            _selectedObject.InitialLocalRotation,
            _selectedObject.InitialLocalScale);
    }

    internal bool CommitTransformChange(SceneRenderObject obj, Vector3 newPos, Quaternion newRot, Vector3 newScale)
    {
        if (_scene == null)
            return false;

        var oldPos = obj.LocalPosition;
        var oldRot = obj.LocalRotation;
        var oldScale = obj.LocalScale;

        if (!SceneViewerService.ApplyLocalTransformUpdate(_service, _scene, obj, newPos, newRot, newScale, commitToDocument: true, out string? error))
        {
            _statusLabel.Text = $"Failed to update Transform: {error}";
            return false;
        }

        var snap = new TransformSnapshot(obj, oldPos, oldRot, oldScale, obj.LocalPosition, obj.LocalRotation, obj.LocalScale);
        _viewport.Invalidate();
        OnViewportTransformCommitted(this, snap);
        return true;
    }

    private void UndoTransform()
    {
        if (_scene == null || _undoStack.Count == 0)
            return;
        var snap = _undoStack.Pop();
        if (SceneViewerService.ApplyLocalTransformUpdate(_service, _scene, snap.Obj, snap.OldPos, snap.OldRot, snap.OldScale, commitToDocument: true, out _))
        {
            _redoStack.Push(snap);
            UpdateUndoRedoButtons();
            SelectObject(snap.Obj, syncTree: true);
            NotifyDocModified(snap.Obj.SourceDoc);
            _statusLabel.Text = $"Undid transform on '{snap.Obj.Name}'.";
        }
    }

    private void RedoTransform()
    {
        if (_scene == null || _redoStack.Count == 0)
            return;
        var snap = _redoStack.Pop();
        if (SceneViewerService.ApplyLocalTransformUpdate(_service, _scene, snap.Obj, snap.NewPos, snap.NewRot, snap.NewScale, commitToDocument: true, out _))
        {
            _undoStack.Push(snap);
            UpdateUndoRedoButtons();
            SelectObject(snap.Obj, syncTree: true);
            NotifyDocModified(snap.Obj.SourceDoc);
            _statusLabel.Text = $"Redid transform on '{snap.Obj.Name}'.";
        }
    }

    private void UpdateUndoRedoButtons()
    {
        _undoBtn.Enabled = _undoStack.Count > 0;
        _undoBtn.ToolTipText = _undoStack.Count > 0
            ? $"Undo transform on '{_undoStack.Peek().Obj.Name}' (Ctrl+Z)"
            : "Undo last transform change (Ctrl+Z)";

        _redoBtn.Enabled = _redoStack.Count > 0;
        _redoBtn.ToolTipText = _redoStack.Count > 0
            ? $"Redo transform on '{_redoStack.Peek().Obj.Name}' (Ctrl+Y)"
            : "Redo transform change (Ctrl+Y)";
    }

    private void UpdateInspectorPanel()
    {
        _inspMaterialsList.Items.Clear();
        PopulateTransformInputs(_selectedObject);

        if (_selectedObject == null)
        {
            _inspTitleLabel.Text = "No selection";
            _inspMetaLabel.Text = "Click a 3D object or pick one from the hierarchy.";
            _statusLabel.Text = "1: Move | 2: Rotate | 3: Scale | X: World/Local | Ctrl: Snap | RMB+WASD: Fly | Ctrl+Z: Undo";
            UpdateInspectorButtons();
            _dataInspector.SetObject(null);
            Localization.ApplyToControlTree(this);
            return;
        }

        var obj = _selectedObject;
        var flags = new List<string>();
        if (!obj.IsActiveInHierarchy) flags.Add("Inactive");
        if (!obj.IsRendererEnabled) flags.Add("Off");
        if (obj.IsStaticBatched) flags.Add("Static");
        if (obj.IsSprite) flags.Add("Sprite");
        string flagText = flags.Count > 0 ? $" [{string.Join(", ", flags)}]" : string.Empty;

        _inspTitleLabel.Text = $"{obj.Name}{flagText}";

        string meshDesc = obj.HasMesh
            ? $"{obj.MeshName} ({obj.ActiveTriangleCount:N0} tris)"
            : "no mesh";
        _inspMetaLabel.Text = $"{obj.SourceDoc.FileName} #{obj.GameObjectPathId} | TR #{obj.TransformPathId}\nMesh: {meshDesc}";

        if (_scene != null && obj.SubMeshMaterialKeys.Count > 0)
        {
            for (int i = 0; i < obj.SubMeshMaterialKeys.Count; i++)
            {
                string? mk = obj.SubMeshMaterialKeys[i];
                if (mk != null && _scene.Materials.TryGetValue(mk, out var m))
                    _inspMaterialsList.Items.Add(new MaterialListItem($"[M{i}] {m.Name} -> {m.TextureLabel}", m, i, null));
                else
                    _inspMaterialsList.Items.Add(new MaterialListItem($"[M{i}] (null material)", null, i, null));
            }
            if (_inspMaterialsList.Items.Count > 0)
                _inspMaterialsList.SelectedIndex = 0;

            var firstMat = obj.SubMeshMaterialKeys
                .Select(k => k != null && _scene.Materials.TryGetValue(k, out var m) ? m : null)
                .FirstOrDefault(m => m != null);
            if (firstMat != null)
                _statusLabel.Text = $"{obj.Name} ({obj.SourceDoc.FileName} #{obj.GameObjectPathId}) | {firstMat.Name} -> {firstMat.TextureLabel} (S:{firstMat.UvScale.X:0.##},{firstMat.UvScale.Y:0.##} O:{firstMat.UvOffset.X:0.##},{firstMat.UvOffset.Y:0.##})";
            else
                _statusLabel.Text = $"{obj.Name} ({obj.SourceDoc.FileName} #{obj.GameObjectPathId}) | {meshDesc}";
        }
        else
        {
            _inspMaterialsList.Items.Add(new MaterialListItem("(no materials)", null, -1, null));
            _statusLabel.Text = $"{obj.Name} ({obj.SourceDoc.FileName} #{obj.GameObjectPathId}) | {meshDesc}";
        }

        foreach (var comp in obj.AttachedComponents)
        {
            string prefix = comp.TypeName.Contains("Rigidbody", StringComparison.OrdinalIgnoreCase) ? "[Physics]" : "[Collider]";
            _inspMaterialsList.Items.Add(new MaterialListItem($"{prefix} {comp.Summary}", null, -1, comp));
        }

        _dataInspector.SetObject(obj);
        UpdateInspectorButtons();
        Localization.ApplyToControlTree(this);
    }

    private void UpdateInspectorButtons()
    {
        bool canJump = _openInAssetSalad != null;
        _inspOpenGoBtn.Enabled = canJump && _selectedObject != null;
        _inspOpenMeshBtn.Enabled = canJump && _selectedObject?.MeshDoc != null && _selectedObject.MeshPathId != 0;
        _inspAddCompBtn.Enabled = _selectedObject != null;
        _inspScriptsBtn.Enabled = _selectedObject != null;

        var selItem = _inspMaterialsList.SelectedItem as MaterialListItem;
        bool hasMat = selItem?.Material?.SourceDoc != null && selItem.Material.MaterialPathId != 0;
        bool hasComp = selItem?.Component != null && _selectedObject != null;
        _inspOpenMatBtn.Text = hasComp ? "Comp" : "Mat";
        _inspOpenMatBtn.Enabled = canJump && (hasMat || hasComp);
    }

    private void JumpToSelectedGameObject()
    {
        if (_selectedObject != null)
            _openInAssetSalad?.Invoke(_selectedObject.SourceDoc, _selectedObject.GameObjectPathId);
    }

    private void JumpToSelectedInspectorItem()
    {
        if (_inspMaterialsList.SelectedItem is MaterialListItem item)
        {
            if (item.Component != null && _selectedObject != null)
            {
                _openInAssetSalad?.Invoke(_selectedObject.SourceDoc, item.Component.PathId);
                return;
            }
            if (item.Material?.SourceDoc != null && item.Material.MaterialPathId != 0)
            {
                _openInAssetSalad?.Invoke(item.Material.SourceDoc, item.Material.MaterialPathId);
            }
        }
    }

    private void FocusSelected()
    {
        if (_selectedObject != null)
            _viewport.FocusObject(_selectedObject);
    }

    private void SaveScreenshotDialog()
    {
        using var bmp = _viewport.CaptureViewportBitmap();
        if (bmp == null)
        {
            Localization.ShowMessageBox(this, "Could not capture the OpenGL viewport.", "Screenshot Error", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }

        using var sfd = new SaveFileDialog
        {
            Title = "Save SaladViewer Screenshot",
            Filter = "PNG Image (*.png)|*.png",
            FileName = "SaladViewer_capture.png"
        };
        if (sfd.ShowDialog(this) != DialogResult.OK)
            return;

        try
        {
            bmp.Save(sfd.FileName, ImageFormat.Png);
            _statusLabel.Text = $"Saved screenshot to {sfd.FileName}";
        }
        catch (Exception ex)
        {
            Localization.ShowMessageBox(this, $"Failed to save screenshot:\n{ex.Message}", "Screenshot Error", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }

    internal Bitmap CaptureCompositeBitmap()
    {
        var formBmp = new Bitmap(Width, Height, PixelFormat.Format32bppArgb);
        DrawToBitmap(formBmp, new Rectangle(0, 0, Width, Height));

        using var glBmp = _viewport.CaptureViewportBitmap();
        if (glBmp != null)
        {
            Point vpTopLeft = _viewport.PointToScreen(Point.Empty);
            int frameX = Math.Max(0, (Width - ClientSize.Width) / 2);
            int frameY = Math.Max(0, Height - ClientSize.Height - frameX);
            Point vpClient = PointToClient(vpTopLeft);
            using var g = Graphics.FromImage(formBmp);
            g.DrawImage(glBmp, frameX + vpClient.X, frameY + vpClient.Y, _viewport.Width, _viewport.Height);
        }
        return formBmp;
    }

    private void SetNodeVisibilityRecursive(TreeNode node, bool visible)
    {
        _suppressTreeChecks = true;
        try
        {
            node.Checked = visible;
            if (node.Tag is SceneRenderObject obj)
                obj.IsVisible = visible;
            foreach (TreeNode child in node.Nodes)
                SetNodeVisibilityRecursive(child, visible);
        }
        finally
        {
            _suppressTreeChecks = false;
        }
    }

    private static string GetGoKey(SceneRenderObject obj)
        => $"{SceneViewerService.GetDocKey(obj.SourceDoc)}#{obj.GameObjectPathId}";

    private readonly Dictionary<string, string> _sceneDisplayNameByKey = new(StringComparer.OrdinalIgnoreCase);

    private string GetSceneDisplayName(OpenAssetsDocument doc)
    {
        string key = SceneViewerService.GetDocKey(doc);
        if (_sceneDisplayNameByKey.TryGetValue(key, out string? mapped) && !string.IsNullOrWhiteSpace(mapped))
            return mapped;
        if (!string.IsNullOrEmpty(doc.BundleEntryName))
            return Path.GetFileName(doc.BundleEntryName);
        return doc.FileName;
    }

    private static int TryParseLevelIndex(string fileName)
    {
        if (fileName.StartsWith("level", StringComparison.OrdinalIgnoreCase) &&
            int.TryParse(fileName.AsSpan(5), out int idx) &&
            idx >= 0)
        {
            return idx;
        }
        return -1;
    }

    private void RefreshSceneSelector(IReadOnlyList<OpenAssetsDocument> docs, out OpenAssetsDocument? selectedScene)
    {
        string? prevKey = null;
        if (_preferredInitialDoc != null)
        {
            prevKey = SceneViewerService.GetDocKey(_preferredInitialDoc);
            _preferredInitialDoc = null;
        }
        else if (_sceneSelector.SelectedIndex >= 0 && _sceneSelector.SelectedIndex < _sceneChoices.Count)
        {
            var prevDoc = _sceneChoices[_sceneSelector.SelectedIndex];
            prevKey = prevDoc != null ? SceneViewerService.GetDocKey(prevDoc) : "__ALL__";
        }

        var buildSceneNames = SceneViewerService.ResolveBuildSceneNames(_service, docs);
        _sceneDisplayNameByKey.Clear();

        var allCandidates = docs
            .Select(d =>
            {
                string rawName = !string.IsNullOrEmpty(d.BundleEntryName) ? Path.GetFileName(d.BundleEntryName) : d.FileName;
                int levelIdx = TryParseLevelIndex(rawName);
                bool isScene = SceneViewerService.IsSceneDocument(d);
                string? realName = levelIdx >= 0 && buildSceneNames.TryGetValue(levelIdx, out var bn) ? bn : null;
                string label = !string.IsNullOrWhiteSpace(realName)
                    ? $"{realName} ({rawName})"
                    : rawName;
                _sceneDisplayNameByKey[SceneViewerService.GetDocKey(d)] = label;
                return new
                {
                    Doc = d,
                    RawName = rawName,
                    Label = label,
                    LevelIdx = levelIdx,
                    IsScene = isScene,
                    GoCount = d.Entries.Count(e => !e.IsRemoved && string.Equals(e.TypeName, "GameObject", StringComparison.OrdinalIgnoreCase))
                };
            })
            .Where(x => x.GoCount > 0)
            .ToList();

        // Show only real scenes when level*/mainData files are present; otherwise fall back to containers with GameObjects.
        bool hasScenes = allCandidates.Any(x => x.IsScene);
        var sceneEntries = (hasScenes ? allCandidates.Where(x => x.IsScene) : allCandidates)
            .OrderBy(x => x.LevelIdx >= 0 ? 0 : 1)
            .ThenBy(x => x.LevelIdx >= 0 ? x.LevelIdx : int.MaxValue)
            .ThenBy(x => x.RawName, StringComparer.OrdinalIgnoreCase)
            .ToList();

        _suppressSceneSelect = true;
        try
        {
            _sceneSelector.Items.Clear();
            _sceneChoices.Clear();

            int maxDropWidth = _sceneSelector.Width;
            using var measureG = _sceneSelector.Control.CreateGraphics();
            foreach (var c in sceneEntries)
            {
                _sceneSelector.Items.Add(c.Label);
                _sceneChoices.Add(c.Doc);
                int w = (int)Math.Ceiling(measureG.MeasureString(c.Label, _sceneSelector.Font).Width) + 28;
                if (w > maxDropWidth) maxDropWidth = w;
            }
            _sceneSelector.DropDownWidth = Math.Min(Math.Max(maxDropWidth, 180), 480);

            int targetIdx = -1;
            if (prevKey != null)
            {
                for (int i = 0; i < _sceneChoices.Count; i++)
                {
                    string key = _sceneChoices[i] != null ? SceneViewerService.GetDocKey(_sceneChoices[i]!) : "__ALL__";
                    if (string.Equals(key, prevKey, StringComparison.OrdinalIgnoreCase))
                    {
                        targetIdx = i;
                        break;
                    }
                }
            }

            if (targetIdx < 0 && sceneEntries.Count > 0)
            {
                int bestGo = -1;
                int bestIdx = 0;
                for (int i = 0; i < sceneEntries.Count; i++)
                {
                    if (sceneEntries[i].GoCount > bestGo)
                    {
                        bestGo = sceneEntries[i].GoCount;
                        bestIdx = i;
                    }
                }
                targetIdx = bestIdx;
            }

            if (targetIdx >= 0 && targetIdx < _sceneSelector.Items.Count)
                _sceneSelector.SelectedIndex = targetIdx;

            selectedScene = _sceneSelector.SelectedIndex >= 0 && _sceneSelector.SelectedIndex < _sceneChoices.Count
                ? _sceneChoices[_sceneSelector.SelectedIndex]
                : null;
        }
        finally
        {
            _suppressSceneSelect = false;
        }
    }

    public void EnterIsolatedPrefabMode(OpenAssetsDocument doc, long rootGoPathId, string prefabName)
    {
        _isolatedPrefab = (doc, rootGoPathId, string.IsNullOrWhiteSpace(prefabName) ? $"Prefab #{rootGoPathId}" : prefabName);
        UpdatePrefabModeToolbar();
        _ = LoadSceneAsync(refreshSceneList: false);
    }

    public void ExitIsolatedPrefabMode()
    {
        if (_isolatedPrefab == null)
            return;
        _isolatedPrefab = null;
        UpdatePrefabModeToolbar();
        _ = LoadSceneAsync(refreshSceneList: true);
    }

    private void UpdatePrefabModeToolbar()
    {
        bool isolated = _isolatedPrefab != null;
        _sceneLabel.Visible = !isolated;
        _sceneSelector.Visible = !isolated;
        _addObjectButton.Visible = !isolated;
        _prefabModeLabel.Visible = isolated;
        _exitPrefabBtn.Visible = isolated;

        if (isolated)
        {
            var p = _isolatedPrefab!.Value;
            _prefabModeLabel.Text = $"Prefab: {p.Name}";
            Text = $"SaladViewer (Experimental) - Prefab: {p.Name} [{p.Doc.FileName}]";
        }
        else
        {
            Text = "SaladViewer (Experimental) - 3D Scene Viewer";
        }
    }

    private void OpenScriptsDialog(SceneRenderObject obj)
    {
        using var dlg = new GameObjectScriptsDialog(_service, obj.SourceDoc, obj.GameObjectPathId, obj.Name, _openInAssetSalad);
        dlg.ShowDialog(this);
    }

    public async Task LoadSceneAsync(bool refreshSceneList = true)
    {
        _loadCts?.Cancel();
        _loadCts?.Dispose();
        _loadCts = new CancellationTokenSource();
        var ct = _loadCts.Token;

        var docs = _getOpenDocuments();
        if (docs.Count == 0 && _isolatedPrefab == null)
        {
            _viewport.SetOverlayState(isLoading: false, "No open Unity files. Open a scene or .assets file in AssetSalad first.");
            _statusLabel.Text = "No open Unity files.";
            return;
        }

        OpenAssetsDocument? targetScene = null;
        var isolated = _isolatedPrefab;
        string scopeName;
        string nextSceneKey;

        if (isolated != null)
        {
            scopeName = $"Prefab: {isolated.Value.Name}";
            nextSceneKey = $"__PREFAB__::{SceneViewerService.GetDocKey(isolated.Value.Doc)}#{isolated.Value.RootGoPathId}";
        }
        else
        {
            if (refreshSceneList || _sceneChoices.Count == 0)
                RefreshSceneSelector(docs, out targetScene);
            else
                targetScene = _sceneSelector.SelectedIndex >= 0 && _sceneSelector.SelectedIndex < _sceneChoices.Count
                    ? _sceneChoices[_sceneSelector.SelectedIndex]
                    : null;

            scopeName = targetScene != null ? GetSceneDisplayName(targetScene) : $"{docs.Count} open file(s)";
            nextSceneKey = targetScene != null ? SceneViewerService.GetDocKey(targetScene) : "__ALL__";
        }

        bool preserveCamera = _scene != null && string.Equals(_loadedSceneKey, nextSceneKey, StringComparison.OrdinalIgnoreCase);
        string? prevSelectedGoKey = preserveCamera && _selectedObject != null ? GetGoKey(_selectedObject) : null;

        _reloadButton.Enabled = false;
        _sceneSelector.Enabled = false;
        _undoStack.Clear();
        _redoStack.Clear();
        UpdateUndoRedoButtons();
        _statusLabel.Text = $"Building '{scopeName}'...";
        _statsLabel.Text = Localization.T("sv_loading");
        _viewport.SetOverlayState(isLoading: true, $"Loading '{scopeName}'...");

        long lastProgressTick = 0;
        var progress = new Progress<(int Current, int Total, string Status)>(p =>
        {
            if (IsDisposed || ct.IsCancellationRequested)
                return;
            long now = Environment.TickCount64;
            if (p.Current > 1 && p.Current < p.Total && now - Interlocked.Read(ref lastProgressTick) < 120)
                return;
            Interlocked.Exchange(ref lastProgressTick, now);
            if (InvokeRequired)
            {
                try
                {
                    if (IsHandleCreated)
                        BeginInvoke(() =>
                        {
                            if (!IsDisposed && !ct.IsCancellationRequested)
                            {
                                _statusLabel.Text = p.Status;
                                _viewport.SetOverlayState(isLoading: true, p.Status);
                            }
                        });
                }
                catch { /* form closing */ }
                return;
            }
            _statusLabel.Text = p.Status;
            _viewport.SetOverlayState(isLoading: true, p.Status);
        });

        try
        {
            var sw = System.Diagnostics.Stopwatch.StartNew();
            var scene = await Task.Run(() =>
            {
                if (isolated != null)
                    return SceneViewerService.BuildPrefabScene(_service, isolated.Value.Doc, isolated.Value.RootGoPathId, docs, 1024, progress, ct);

                if (targetScene != null)
                    _service.PreloadReferencedExternals(targetScene);

                var allDocs = new List<OpenAssetsDocument>(docs);
                var seenKeys = new HashSet<string>(docs.Select(SceneViewerService.GetDocKey), StringComparer.OrdinalIgnoreCase);
                foreach (var loaded in _service.GetAllLoadedDocuments())
                {
                    if (seenKeys.Add(SceneViewerService.GetDocKey(loaded)))
                        allDocs.Add(loaded);
                }
                return SceneViewerService.BuildScene(_service, allDocs, progress, ct, targetScene);
            }, ct);
            sw.Stop();
            if (IsDisposed || ct.IsCancellationRequested)
                return;

            if (_showInactive)
            {
                foreach (var obj in scene.Objects)
                    obj.IsVisible = true;
            }

            _scene = scene;
            _loadedSceneKey = nextSceneKey;
            SceneRenderObject? reselected = null;
            if (prevSelectedGoKey != null)
                reselected = scene.Objects.FirstOrDefault(o => string.Equals(GetGoKey(o), prevSelectedGoKey, StringComparison.OrdinalIgnoreCase));
            else if (isolated != null)
                reselected = scene.Objects.FirstOrDefault(o => o.GameObjectPathId == isolated.Value.RootGoPathId);

            _selectedObject = reselected;
            _viewport.SelectedObject = reselected;
            int rawGoCount = targetScene != null
                ? targetScene.Entries.Count(e => !e.IsRemoved && string.Equals(e.TypeName, "GameObject", StringComparison.OrdinalIgnoreCase))
                : docs.Sum(d => d.Entries.Count(e => !e.IsRemoved && string.Equals(e.TypeName, "GameObject", StringComparison.OrdinalIgnoreCase)));
            string emptyMsg = scene.RenderableCount == 0
                ? (rawGoCount > 0 && scene.Objects.Count == 0
                    ? Localization.Format("sv_unreadable_scene", rawGoCount, scopeName)
                    : Localization.Format("sv_no_renderable_objects", scopeName, scene.Objects.Count))
                : Localization.Format("sv_all_inactive", scene.RenderableCount);

            _viewport.SetOverlayState(isLoading: false, scene.VisibleRenderableCount == 0 && !_showInactive && scene.RenderableCount > 0
                ? emptyMsg
                : (scene.RenderableCount == 0 ? emptyMsg : null));
            _viewport.SetScene(scene, preserveCamera);
            PopulateHierarchyTree();
            if (isolated != null && _hierarchyTree.Nodes.Count > 0)
            {
                _hierarchyTree.Nodes[0].ExpandAll();
            }
            if (reselected != null)
                SelectObject(reselected, syncTree: true);
            else
                UpdateInspectorPanel();
            RefreshSaveStateUI();

            string failNote = scene.FailedTextureCount > 0
                ? Localization.Format("sv_failed_suffix", scene.FailedTextureCount)
                : string.Empty;
            string inactiveNote = scene.InactiveOrDisabledCount > 0
                ? Localization.Format("sv_hidden_suffix", scene.InactiveOrDisabledCount)
                : string.Empty;
            _statsLabel.Text = Localization.Format("sv_stats_ms", scopeName, scene.VisibleRenderableCount, inactiveNote, scene.TotalTriangles, scene.DecodedTextureCount, failNote, sw.ElapsedMilliseconds);
            _statusLabel.Text = scene.RenderableCount > 0
                ? Localization.Format("sv_loaded_scene", scopeName)
                : Localization.Format("sv_no_renderable", scopeName);
            Localization.ApplyToControlTree(this);
        }
        catch (OperationCanceledException)
        {
            // Superseded by newer reload
        }
        catch (Exception ex)
        {
            if (!IsDisposed)
            {
                _viewport.SetOverlayState(isLoading: false, $"Failed to build scene: {ex.Message}");
                _statusLabel.Text = $"Error: {ex.Message}";
            }
        }
        finally
        {
            if (!IsDisposed)
            {
                _reloadButton.Enabled = true;
                _sceneSelector.Enabled = true;
            }
        }
    }

    private void PopulateHierarchyTree()
    {
        _hierarchyTree.BeginUpdate();
        _suppressTreeChecks = true;
        _treeNodeByGoKey.Clear();
        try
        {
            _hierarchyTree.Nodes.Clear();
            if (_scene == null || _scene.Objects.Count == 0)
                return;

            bool onlyMeshes = _onlyMeshesCheck.Checked;
            string query = _searchBox.Text.Trim();
            bool hasQuery = query.Length > 0;
            Color mutedColor = ThemeManager.Palette.MutedText;

            TreeNode MakeNode(SceneRenderObject obj)
            {
                string tag = obj.IsSprite ? "[S] " : (obj.HasMesh ? "[M] " : "");
                string off = (!obj.IsActiveInHierarchy || !obj.IsRendererEnabled) ? " [off]" : "";
                var node = new TreeNode($"{tag}{obj.Name}{off}")
                {
                    Tag = obj,
                    Checked = obj.IsVisible
                };
                if (!obj.IsActiveInHierarchy || !obj.IsRendererEnabled)
                    node.ForeColor = mutedColor;
                _treeNodeByGoKey[GetGoKey(obj)] = node;
                return node;
            }

            if (onlyMeshes || hasQuery)
            {
                foreach (var obj in _scene.Objects)
                {
                    if (!_showInactive && obj.HasMesh && (!obj.IsActiveInHierarchy || !obj.IsRendererEnabled))
                        continue;
                    if (onlyMeshes && !obj.HasMesh)
                        continue;
                    if (hasQuery && !obj.Name.Contains(query, StringComparison.OrdinalIgnoreCase))
                        continue;

                    _hierarchyTree.Nodes.Add(MakeNode(obj));
                }
            }
            else
            {
                var nodesByTransform = new Dictionary<string, TreeNode>(StringComparer.OrdinalIgnoreCase);
                foreach (var obj in _scene.Objects)
                {
                    if (!_showInactive && !obj.IsActiveInHierarchy)
                        continue;
                    string key = $"{SceneViewerService.GetDocKey(obj.SourceDoc)}#{obj.TransformPathId}";
                    nodesByTransform[key] = MakeNode(obj);
                }

                foreach (var obj in _scene.Objects)
                {
                    string key = $"{SceneViewerService.GetDocKey(obj.SourceDoc)}#{obj.TransformPathId}";
                    if (!nodesByTransform.TryGetValue(key, out var node))
                        continue;

                    if (obj.ParentTransformPathId != 0 && !string.IsNullOrEmpty(obj.ParentTransformDocKey))
                    {
                        string parentKey = $"{obj.ParentTransformDocKey}#{obj.ParentTransformPathId}";
                        if (nodesByTransform.TryGetValue(parentKey, out var parentNode) && parentNode != node)
                        {
                            parentNode.Nodes.Add(node);
                            continue;
                        }
                    }
                    _hierarchyTree.Nodes.Add(node);
                }
            }
        }
        finally
        {
            _suppressTreeChecks = false;
            _hierarchyTree.EndUpdate();
        }
    }

    private sealed class MaterialListItem
    {
        public string Text { get; }
        public SceneMaterialInfo? Material { get; }
        public int MaterialSlotIndex { get; }
        public AttachedComponentInfo? Component { get; }

        public MaterialListItem(string text, SceneMaterialInfo? material, int materialSlotIndex = -1, AttachedComponentInfo? component = null)
        {
            Text = text;
            Material = material;
            MaterialSlotIndex = materialSlotIndex;
            Component = component;
        }

        public override string ToString() => Text;
    }

    internal sealed class SceneViewportControl : Control
    {
        private readonly AssetsFileService _service;
        private readonly SceneTransformGizmo _gizmo = new();
        private SaladSceneData? _scene;
        private readonly Dictionary<string, List<uint>> _meshSubLists = new(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, uint> _glTextures = new(StringComparer.OrdinalIgnoreCase);
        private bool _glUploadDirty;

        private IntPtr _hdc;
        private IntPtr _hglrc;
        private bool _glReady;

        private Vector3 _eye = new(0f, 5f, 15f);
        private float _yaw;
        private float _pitch = 0.25f;
        private float _orbitDistance = 15f;
        private float _flySpeedScale = 1.0f;

        // Smoothed camera targets; rendered state eases toward these every frame.
        private Vector3 _targetEye = new(0f, 5f, 15f);
        private float _targetYaw;
        private float _targetPitch = 0.25f;
        private float _targetOrbitDistance = 15f;

        private Matrix4x4 _lastView = Matrix4x4.Identity;
        private Matrix4x4 _lastProj = Matrix4x4.Identity;

        private bool _useMaterials = true;
        private bool _enableLighting = true;
        private bool _wireframe;
        private bool _showAllColliders;
        private bool _showGrid = true;
        private bool _isLoading;
        private string? _overlayMessage;

        private Point _downMouse;
        private Point _lastMouse;
        private bool _leftDown;
        private bool _orbiting;
        private bool _rightDown;
        private bool _rightMoved;
        private bool _flyingLook;
        private bool _panning;

        private bool _freeDragging;
        private Vector3 _freeDragStartLocalPos;
        private Quaternion _freeDragStartLocalRot;
        private Vector3 _freeDragStartLocalScale;
        private Vector3 _freeDragStartWorldGl;
        private Vector3 _freeDragPlaneNormal;
        private Vector3 _freeDragGrabOffset;

        private readonly HashSet<Keys> _pressedKeys = new();
        private readonly System.Windows.Forms.Timer _cameraTimer;
        private readonly System.Diagnostics.Stopwatch _cameraStopwatch = new();
        private long _lastCameraTicks;
        private Vector3 _flyVelocity;

        public event EventHandler<SceneRenderObject?>? ObjectPicked;
        public event EventHandler<SceneRenderObject?>? ObjectDoubleClicked;
        public event EventHandler<SceneRenderObject>? TransformPreviewChanged;
        public event EventHandler<TransformSnapshot>? TransformCommitted;
        public event Action<Point, SceneRenderObject?, Vector3>? ContextMenuRequested;
        public event Action<float>? FlySpeedChanged;

        [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
        public SceneRenderObject? SelectedObject { get; set; }

        [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
        public TransformToolMode ToolMode { get; set; } = TransformToolMode.Move;

        [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
        public bool LocalSpace { get; set; }

        [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
        public bool SnapEnabled { get; set; }

        [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
        public bool UseMaterials { get => _useMaterials; set { _useMaterials = value; Invalidate(); } }

        [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
        public bool EnableLighting { get => _enableLighting; set { _enableLighting = value; Invalidate(); } }

        [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
        public bool ShowWireframe { get => _wireframe; set { _wireframe = value; Invalidate(); } }

        [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
        public bool ShowAllColliders { get => _showAllColliders; set { _showAllColliders = value; Invalidate(); } }

        [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
        public bool ShowGrid { get => _showGrid; set { _showGrid = value; Invalidate(); } }

        public SceneViewportControl(AssetsFileService service)
        {
            _service = service;
            SetStyle(
                ControlStyles.Opaque |
                ControlStyles.UserPaint |
                ControlStyles.AllPaintingInWmPaint |
                ControlStyles.ResizeRedraw |
                ControlStyles.Selectable,
                true);
            BackColor = ThemeManager.Palette.ViewportBack;

            _cameraTimer = new System.Windows.Forms.Timer { Interval = 8 };
            _cameraTimer.Tick += (_, _) => OnCameraFrameTick();
        }

        public void SetOverlayState(bool isLoading, string? message)
        {
            _isLoading = isLoading;
            _overlayMessage = message;
            Invalidate();
        }

        public void SetCameraView(Vector3 eye, Vector3 lookTarget)
        {
            Vector3 diff = lookTarget - eye;
            float len = diff.Length();
            if (len < 1e-4f)
                return;
            Vector3 fwd = diff / len;
            _eye = eye;
            _orbitDistance = len;
            _pitch = Math.Clamp(-MathF.Asin(Math.Clamp(fwd.Y, -0.999f, 0.999f)), -1.52f, 1.52f);
            _yaw = MathF.Atan2(-fwd.X, -fwd.Z);
            _targetEye = _eye;
            _targetOrbitDistance = _orbitDistance;
            _targetPitch = _pitch;
            _targetYaw = _yaw;
            Invalidate();
        }

        public bool CancelActiveDrag()
        {
            if (_freeDragging && _scene != null && SelectedObject != null)
            {
                SceneViewerService.ApplyLocalTransformUpdate(
                    _service, _scene, SelectedObject,
                    _freeDragStartLocalPos, _freeDragStartLocalRot, _freeDragStartLocalScale,
                    commitToDocument: false, out _);
                _freeDragging = false;
                Cursor = Cursors.Default;
                Invalidate();
                return true;
            }

            if (!_gizmo.IsDragging || _scene == null || SelectedObject == null)
                return false;

            SceneViewerService.ApplyLocalTransformUpdate(
                _service, _scene, SelectedObject,
                _gizmo.StartLocalPosition, _gizmo.StartLocalRotation, _gizmo.StartLocalScale,
                commitToDocument: false, out _);
            _gizmo.EndDrag();
            Cursor = Cursors.Default;
            Invalidate();
            return true;
        }

        public void ClearPressedKeys()
        {
            _pressedKeys.Clear();
            _flyVelocity = Vector3.Zero;
        }

        public void HandleKeyDown(Keys key)
        {
            if (key is Keys.W or Keys.A or Keys.S or Keys.D or Keys.Q or Keys.E
                or Keys.Up or Keys.Down or Keys.Left or Keys.Right
                or Keys.ShiftKey or Keys.ControlKey)
            {
                if (_pressedKeys.Add(key))
                    EnsureCameraAnimation();
            }
        }

        public void HandleKeyUp(Keys key)
        {
            _pressedKeys.Remove(key);
        }

        private void EnsureCameraAnimation()
        {
            if (_cameraTimer.Enabled)
                return;
            _cameraStopwatch.Restart();
            _lastCameraTicks = 0;
            _cameraTimer.Start();
        }

        private void OnCameraFrameTick()
        {
            AdvanceCamera();
            if (_glReady)
                Invalidate();
        }

        private void AdvanceCamera()
        {
            long nowTicks = _cameraStopwatch.ElapsedTicks;
            float dt = _lastCameraTicks == 0
                ? 1f / 60f
                : (float)((double)(nowTicks - _lastCameraTicks) / System.Diagnostics.Stopwatch.Frequency);
            _lastCameraTicks = nowTicks;
            if (dt <= 0f)
                return;
            dt = Math.Clamp(dt, 0.0005f, 0.05f);

            float maxSpeed = _scene != null ? Math.Clamp(_scene.FocusRadius * 0.55f, 4.0f, 36.0f) : 10.0f;
            float speed = maxSpeed * _flySpeedScale;
            if (_pressedKeys.Contains(Keys.ShiftKey)) speed *= 2.6f;
            if (_pressedKeys.Contains(Keys.ControlKey)) speed *= 0.25f;

            Vector3 forward = ForwardFrom(_targetYaw, _targetPitch);
            Vector3 right = Vector3.Cross(forward, Vector3.UnitY);
            right = right.LengthSquared() > 1e-8f ? Vector3.Normalize(right) : Vector3.UnitX;
            Vector3 inputDir = Vector3.Zero;

            if (_pressedKeys.Contains(Keys.W) || _pressedKeys.Contains(Keys.Up)) inputDir += forward;
            if (_pressedKeys.Contains(Keys.S) || _pressedKeys.Contains(Keys.Down)) inputDir -= forward;
            if (_pressedKeys.Contains(Keys.D) || _pressedKeys.Contains(Keys.Right)) inputDir += right;
            if (_pressedKeys.Contains(Keys.A) || _pressedKeys.Contains(Keys.Left)) inputDir -= right;
            if (_pressedKeys.Contains(Keys.E)) inputDir += Vector3.UnitY;
            if (_pressedKeys.Contains(Keys.Q)) inputDir -= Vector3.UnitY;

            bool hasMoveInput = inputDir.LengthSquared() > 1e-6f;
            Vector3 targetVel = hasMoveInput ? Vector3.Normalize(inputDir) * speed : Vector3.Zero;
            if (hasMoveInput && _rightDown)
                _rightMoved = true;

            // Softer acceleration when starting or stopping avoids abrupt velocity jumps.
            float flyDamping = targetVel.LengthSquared() > 1e-6f ? 10f : 9f;
            _flyVelocity = Vector3.Lerp(_flyVelocity, targetVel, 1f - MathF.Exp(-flyDamping * dt));
            if (_flyVelocity.LengthSquared() > 1e-6f)
            {
                Vector3 step = _flyVelocity * dt;
                _targetEye += step;
                _eye += step;
            }
            else
            {
                _flyVelocity = Vector3.Zero;
            }

            float rotAlpha = 1f - MathF.Exp(-28f * dt);
            _yaw += (_targetYaw - _yaw) * rotAlpha;
            _pitch += (_targetPitch - _pitch) * rotAlpha;

            float posAlpha = 1f - MathF.Exp(-26f * dt);
            _eye += (_targetEye - _eye) * posAlpha;

            float distAlpha = 1f - MathF.Exp(-20f * dt);
            _orbitDistance += (_targetOrbitDistance - _orbitDistance) * distAlpha;

            bool settled =
                !hasMoveInput &&
                _flyVelocity.LengthSquared() < 1e-5f &&
                (_targetEye - _eye).LengthSquared() < 1e-6f &&
                MathF.Abs(_targetYaw - _yaw) < 2e-4f &&
                MathF.Abs(_targetPitch - _pitch) < 2e-4f &&
                MathF.Abs(_targetOrbitDistance - _orbitDistance) < 5e-4f;

            if (settled)
            {
                _eye = _targetEye;
                _yaw = _targetYaw;
                _pitch = _targetPitch;
                _orbitDistance = _targetOrbitDistance;
                _flyVelocity = Vector3.Zero;
                if (_cameraTimer.Enabled)
                {
                    _cameraTimer.Stop();
                    _cameraStopwatch.Stop();
                }
            }
        }

        private static Vector3 ForwardFrom(float yaw, float pitch)
        {
            float cosP = MathF.Cos(pitch);
            return Vector3.Normalize(new Vector3(
                -MathF.Sin(yaw) * cosP,
                -MathF.Sin(pitch),
                -MathF.Cos(yaw) * cosP));
        }

        private Vector3 GetForwardVector() => ForwardFrom(_yaw, _pitch);

        protected override void OnLostFocus(EventArgs e)
        {
            ClearPressedKeys();
            base.OnLostFocus(e);
        }

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            InitOpenGl();
        }

        protected override void OnHandleDestroyed(EventArgs e)
        {
            _cameraTimer.Stop();
            DestroyOpenGl();
            base.OnHandleDestroyed(e);
        }

        private void InitOpenGl()
        {
            DestroyOpenGl();
            try
            {
                _hdc = GlNative.GetDC(Handle);
                if (_hdc == IntPtr.Zero) return;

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
                int fmt = GlNative.ChoosePixelFormat(_hdc, ref pfd);
                if (fmt == 0 || !GlNative.SetPixelFormat(_hdc, fmt, ref pfd))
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
                GlNative.glPixelStorei(GlNative.GL_UNPACK_ALIGNMENT, 1);
                GlNative.glLightfv(GlNative.GL_LIGHT0, GlNative.GL_AMBIENT, new[] { 0.42f, 0.44f, 0.47f, 1.0f });
                GlNative.glLightfv(GlNative.GL_LIGHT0, GlNative.GL_DIFFUSE, new[] { 0.85f, 0.84f, 0.80f, 1.0f });
                GlNative.glLightfv(GlNative.GL_LIGHT0, GlNative.GL_POSITION, new[] { 0.4f, 0.8f, 0.6f, 0.0f });
                GlNative.glLightfv(GlNative.GL_LIGHT1, GlNative.GL_AMBIENT, new[] { 0.0f, 0.0f, 0.0f, 1.0f });
                GlNative.glLightfv(GlNative.GL_LIGHT1, GlNative.GL_DIFFUSE, new[] { 0.38f, 0.40f, 0.46f, 1.0f });
                GlNative.glLightfv(GlNative.GL_LIGHT1, GlNative.GL_POSITION, new[] { -0.6f, -0.25f, -0.7f, 0.0f });

                _glReady = true;
                _glUploadDirty = true;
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
                catch { /* ignore */ }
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
            foreach (var lists in _meshSubLists.Values)
            {
                foreach (uint list in lists)
                    if (list != 0) GlNative.glDeleteLists(list, 1);
            }
            _meshSubLists.Clear();

            if (_glTextures.Count > 0)
            {
                var ids = _glTextures.Values.Where(id => id != 0).Distinct().ToArray();
                if (ids.Length > 0)
                    GlNative.glDeleteTextures(ids.Length, ids);
                _glTextures.Clear();
            }
        }

        public void SetScene(SaladSceneData? scene, bool preserveCamera = false)
        {
            _gizmo.EndDrag();
            _scene = scene;
            _glUploadDirty = true;
            if (preserveCamera)
                Invalidate();
            else
                ResetCameraImmediate();
        }

        public Vector3 GetSpawnPointInFrontOfCamera(float distance = 3.5f)
            => _eye + GetForwardVector() * distance;

        public bool TryPickPointOrPlane(Point clientPt, out SceneRenderObject? hitObj, out Vector3 worldGlPoint)
        {
            hitObj = null;
            worldGlPoint = GetSpawnPointInFrontOfCamera(3.5f);
            if (!TryBuildScreenRay(clientPt, out var rOrig, out var rDir))
                return false;

            if (_scene != null)
            {
                hitObj = SceneViewerService.TryPickObject(_scene, rOrig, rDir);
                if (hitObj != null)
                {
                    worldGlPoint = (hitObj.BoundsMin + hitObj.BoundsMax) * 0.5f;
                    return true;
                }
            }

            // Fall back to Y=0 ground plane intersection if reasonably close in front of camera
            if (MathF.Abs(rDir.Y) > 1e-4f)
            {
                float t = -rOrig.Y / rDir.Y;
                if (t > 0.25f && t < 50f)
                {
                    worldGlPoint = rOrig + rDir * t;
                    return true;
                }
            }

            worldGlPoint = rOrig + rDir * 4.0f;
            return true;
        }

        public void RefreshTexture(string textureKey)
        {
            if (string.IsNullOrEmpty(textureKey) || _scene == null)
                return;

            if (!_glReady || _hdc == IntPtr.Zero || _hglrc == IntPtr.Zero || !GlNative.wglMakeCurrent(_hdc, _hglrc))
            {
                _glUploadDirty = true;
                Invalidate();
                return;
            }

            if (_glTextures.TryGetValue(textureKey, out uint oldId) && oldId != 0)
            {
                GlNative.glDeleteTextures(1, new[] { oldId });
                _glTextures.Remove(textureKey);
            }

            if (_scene.Textures.TryGetValue(textureKey, out var tex) &&
                tex.BgraBytes.Length > 0 && tex.Width > 0 && tex.Height > 0)
            {
                GlNative.glPixelStorei(GlNative.GL_UNPACK_ALIGNMENT, 1);
                uint newId = UploadBgraTexture(tex);
                if (newId != 0)
                    _glTextures[textureKey] = newId;
            }
            Invalidate();
        }

        public void RefreshMesh(string meshKey)
        {
            if (string.IsNullOrEmpty(meshKey) || _scene == null)
                return;

            if (!_glReady || _hdc == IntPtr.Zero || _hglrc == IntPtr.Zero || !GlNative.wglMakeCurrent(_hdc, _hglrc))
            {
                _glUploadDirty = true;
                Invalidate();
                return;
            }

            if (_meshSubLists.TryGetValue(meshKey, out var oldLists))
            {
                foreach (uint listId in oldLists)
                    if (listId != 0) GlNative.glDeleteLists(listId, 1);
                _meshSubLists.Remove(meshKey);
            }

            if (_scene.Meshes.TryGetValue(meshKey, out var mesh))
                _meshSubLists[meshKey] = CompileMeshDisplayLists(mesh);

            Invalidate();
        }

        private void ComputeResetCamera(out Vector3 eye, out float yaw, out float pitch, out float orbitDistance)
        {
            yaw = 0.7f;
            pitch = 0.35f;
            Vector3 forward = ForwardFrom(yaw, pitch);
            if (_scene == null)
            {
                orbitDistance = 12f;
                eye = -forward * orbitDistance;
            }
            else
            {
                Vector3 center = _scene.FocusCenter;
                orbitDistance = Math.Clamp(_scene.FocusRadius * 1.85f, 2f, 5000f);
                eye = center - forward * orbitDistance;
            }
        }

        public void ResetCamera()
        {
            ComputeResetCamera(out var eye, out var yaw, out var pitch, out var orbitDistance);
            _targetEye = eye;
            _targetYaw = yaw;
            _targetPitch = pitch;
            _targetOrbitDistance = orbitDistance;
            EnsureCameraAnimation();
            Invalidate();
        }

        private void ResetCameraImmediate()
        {
            ComputeResetCamera(out var eye, out var yaw, out var pitch, out var orbitDistance);
            _targetEye = eye;
            _targetYaw = yaw;
            _targetPitch = pitch;
            _targetOrbitDistance = orbitDistance;
            _eye = eye;
            _yaw = yaw;
            _pitch = pitch;
            _orbitDistance = orbitDistance;
            _flyVelocity = Vector3.Zero;
            _cameraTimer.Stop();
            _cameraStopwatch.Stop();
            Invalidate();
        }

        public void FocusObject(SceneRenderObject obj)
        {
            Vector3 center = (obj.BoundsMin + obj.BoundsMax) * 0.5f;
            float r = Math.Max(0.4f, (obj.BoundsMax - obj.BoundsMin).Length() * 0.5f);
            float orbitDistance = Math.Clamp(r * 2.4f, 1.0f, 1500f);
            _targetOrbitDistance = orbitDistance;
            _targetEye = center - ForwardFrom(_targetYaw, _targetPitch) * orbitDistance;
            EnsureCameraAnimation();
            Invalidate();
        }

        private bool TryBuildScreenRay(Point screenPoint, out Vector3 origin, out Vector3 dir)
        {
            origin = Vector3.Zero;
            dir = Vector3.UnitZ;
            if (Width <= 0 || Height <= 0)
                return false;

            var vp = _lastView * _lastProj;
            if (!Matrix4x4.Invert(vp, out var invVp))
                return false;

            float ndcX = (2.0f * screenPoint.X / Width) - 1.0f;
            float ndcY = 1.0f - (2.0f * screenPoint.Y / Height);

            Vector4 nearH = Vector4.Transform(new Vector4(ndcX, ndcY, 0f, 1f), invVp);
            Vector4 farH = Vector4.Transform(new Vector4(ndcX, ndcY, 1f, 1f), invVp);
            if (MathF.Abs(nearH.W) < 1e-6f || MathF.Abs(farH.W) < 1e-6f)
                return false;

            Vector3 nearP = new(nearH.X / nearH.W, nearH.Y / nearH.W, nearH.Z / nearH.W);
            Vector3 farP = new(farH.X / farH.W, farH.Y / farH.W, farH.Z / farH.W);
            Vector3 d = farP - nearP;
            if (d.LengthSquared() < 1e-8f)
                return false;

            origin = nearP;
            dir = Vector3.Normalize(d);
            return true;
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            Focus();
            _downMouse = e.Location;
            _lastMouse = e.Location;

            if (e.Button == MouseButtons.Left)
            {
                if (SelectedObject != null && ToolMode != TransformToolMode.Select && _scene != null)
                {
                    var vp = _lastView * _lastProj;
                    var hitPart = _gizmo.HitTest(SelectedObject, ToolMode, LocalSpace, _eye, e.Location, Width, Height, vp);
                    if (hitPart != GizmoPart.None && TryBuildScreenRay(e.Location, out var rOrig, out var rDir))
                    {
                        if (_gizmo.BeginDrag(SelectedObject, ToolMode, LocalSpace, hitPart, _eye, GetForwardVector(), rOrig, rDir, e.Location, Width, Height, vp))
                        {
                            Cursor = Cursors.SizeAll;
                            Invalidate();
                            return;
                        }
                    }

                    // Direct LMB free-drag when grabbing the selected object body in Move mode.
                    if (ToolMode == TransformToolMode.Move && TryBuildScreenRay(e.Location, out var pickOrig, out var pickDir))
                    {
                        var picked = SceneViewerService.TryPickObject(_scene, pickOrig, pickDir);
                        if (ReferenceEquals(picked, SelectedObject))
                        {
                            Vector3 objWorldGl = SelectedObject.TransformPosition;
                            Vector3 fwd = GetForwardVector();
                            bool useCameraPlane = (ModifierKeys & Keys.Shift) != 0 || MathF.Abs(Vector3.Dot(fwd, Vector3.UnitY)) < 0.22f;
                            Vector3 planeNormal = useCameraPlane ? -fwd : Vector3.UnitY;
                            float denom = Vector3.Dot(planeNormal, pickDir);
                            if (MathF.Abs(denom) > 1e-5f)
                            {
                                float t = Vector3.Dot(objWorldGl - pickOrig, planeNormal) / denom;
                                if (t > 0f)
                                {
                                    Vector3 hitPt = pickOrig + pickDir * t;
                                    _freeDragging = true;
                                    _freeDragStartLocalPos = SelectedObject.LocalPosition;
                                    _freeDragStartLocalRot = SelectedObject.LocalRotation;
                                    _freeDragStartLocalScale = SelectedObject.LocalScale;
                                    _freeDragStartWorldGl = objWorldGl;
                                    _freeDragPlaneNormal = planeNormal;
                                    _freeDragGrabOffset = objWorldGl - hitPt;
                                    Cursor = Cursors.SizeAll;
                                    return;
                                }
                            }
                        }
                    }
                }

                _leftDown = true;
                _orbiting = false;
            }
            else if (e.Button == MouseButtons.Right)
            {
                _rightDown = true;
                _rightMoved = false;
                _flyingLook = true;
            }
            else if (e.Button == MouseButtons.Middle)
            {
                _panning = true;
            }
        }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            base.OnMouseUp(e);
            if (e.Button == MouseButtons.Left)
            {
                if (_freeDragging)
                {
                    var obj = SelectedObject;
                    var oldPos = _freeDragStartLocalPos;
                    var oldRot = _freeDragStartLocalRot;
                    var oldScale = _freeDragStartLocalScale;
                    _freeDragging = false;
                    Cursor = Cursors.Default;

                    if (obj != null && _scene != null && (obj.LocalPosition - oldPos).LengthSquared() > 1e-8f)
                    {
                        if (SceneViewerService.ApplyLocalTransformUpdate(
                                _service, _scene, obj,
                                obj.LocalPosition, obj.LocalRotation, obj.LocalScale,
                                commitToDocument: true, out _))
                        {
                            TransformCommitted?.Invoke(this, new TransformSnapshot(
                                obj, oldPos, oldRot, oldScale,
                                obj.LocalPosition, obj.LocalRotation, obj.LocalScale));
                        }
                    }
                    Invalidate();
                    return;
                }

                if (_gizmo.IsDragging)
                {
                    var obj = SelectedObject;
                    var oldPos = _gizmo.StartLocalPosition;
                    var oldRot = _gizmo.StartLocalRotation;
                    var oldScale = _gizmo.StartLocalScale;
                    _gizmo.EndDrag();
                    Cursor = Cursors.Default;

                    if (obj != null && _scene != null)
                    {
                        bool changed =
                            (obj.LocalPosition - oldPos).LengthSquared() > 1e-8f ||
                            MathF.Abs(Quaternion.Dot(obj.LocalRotation, oldRot)) < 0.999999f ||
                            (obj.LocalScale - oldScale).LengthSquared() > 1e-8f;
                        if (changed && SceneViewerService.ApplyLocalTransformUpdate(
                                _service, _scene, obj,
                                obj.LocalPosition, obj.LocalRotation, obj.LocalScale,
                                commitToDocument: true, out _))
                        {
                            TransformCommitted?.Invoke(this, new TransformSnapshot(
                                obj, oldPos, oldRot, oldScale,
                                obj.LocalPosition, obj.LocalRotation, obj.LocalScale));
                        }
                    }
                    Invalidate();
                    return;
                }

                bool wasClick = _leftDown && !_orbiting;
                _leftDown = false;
                _orbiting = false;
                if (wasClick && _scene != null && TryBuildScreenRay(e.Location, out var rOrig, out var rDir))
                {
                    var picked = SceneViewerService.TryPickObject(_scene, rOrig, rDir);
                    ObjectPicked?.Invoke(this, picked);
                }
            }
            if (e.Button == MouseButtons.Right)
            {
                bool wasClick = _rightDown && !_rightMoved;
                _rightDown = false;
                _flyingLook = false;
                _rightMoved = false;
                if (wasClick)
                {
                    TryPickPointOrPlane(e.Location, out var picked, out var hitPoint);
                    ContextMenuRequested?.Invoke(e.Location, picked, hitPoint);
                }
            }
            if (e.Button == MouseButtons.Middle) _panning = false;
        }

        protected override void OnMouseDoubleClick(MouseEventArgs e)
        {
            base.OnMouseDoubleClick(e);
            if (e.Button == MouseButtons.Left && !_gizmo.IsDragging && _scene != null && TryBuildScreenRay(e.Location, out var rOrig, out var rDir))
            {
                var picked = SceneViewerService.TryPickObject(_scene, rOrig, rDir);
                if (picked != null)
                    ObjectDoubleClicked?.Invoke(this, picked);
            }
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            int dx = e.X - _lastMouse.X;
            int dy = e.Y - _lastMouse.Y;
            _lastMouse = e.Location;

            if (_freeDragging && SelectedObject != null && _scene != null)
            {
                if (TryBuildScreenRay(e.Location, out var rOrig, out var rDir))
                {
                    float denom = Vector3.Dot(_freeDragPlaneNormal, rDir);
                    if (MathF.Abs(denom) > 1e-5f)
                    {
                        float t = Vector3.Dot(_freeDragStartWorldGl - rOrig, _freeDragPlaneNormal) / denom;
                        if (t > 0f)
                        {
                            Vector3 newWorldGl = rOrig + rDir * t + _freeDragGrabOffset;
                            Vector3 deltaGl = newWorldGl - _freeDragStartWorldGl;
                            // Convert world GL delta (-X, Y, Z) into parent's local Unity space.
                            Vector3 deltaUnity = new(-deltaGl.X, deltaGl.Y, deltaGl.Z);
                            Vector3 localDelta = deltaUnity;
                            if (Matrix4x4.Invert(SelectedObject.ParentWorldUnity, out var invParent))
                                localDelta = Vector3.TransformNormal(deltaUnity, invParent);

                            Vector3 newLocalPos = _freeDragStartLocalPos + localDelta;
                            if (SnapEnabled || (ModifierKeys & Keys.Control) != 0)
                            {
                                newLocalPos = new Vector3(
                                    MathF.Round(newLocalPos.X * 4f) * 0.25f,
                                    MathF.Round(newLocalPos.Y * 4f) * 0.25f,
                                    MathF.Round(newLocalPos.Z * 4f) * 0.25f);
                            }

                            SceneViewerService.ApplyLocalTransformUpdate(
                                _service, _scene, SelectedObject,
                                newLocalPos, _freeDragStartLocalRot, _freeDragStartLocalScale,
                                commitToDocument: false, out _);
                            TransformPreviewChanged?.Invoke(this, SelectedObject);
                            Invalidate();
                        }
                    }
                }
                return;
            }

            if (_gizmo.IsDragging && SelectedObject != null && _scene != null)
            {
                if (TryBuildScreenRay(e.Location, out var rOrig, out var rDir))
                {
                    bool snap = SnapEnabled || (ModifierKeys & Keys.Control) != 0;
                    if (_gizmo.UpdateDrag(SelectedObject, rOrig, rDir, e.Location, snap, out var newPos, out var newRot, out var newScale))
                    {
                        SceneViewerService.ApplyLocalTransformUpdate(
                            _service, _scene, SelectedObject, newPos, newRot, newScale,
                            commitToDocument: false, out _);
                        TransformPreviewChanged?.Invoke(this, SelectedObject);
                        Invalidate();
                    }
                }
                return;
            }

            if (_leftDown && !_orbiting)
            {
                if (Math.Abs(e.X - _downMouse.X) >= 4 || Math.Abs(e.Y - _downMouse.Y) >= 4)
                    _orbiting = true;
            }

            if (_flyingLook)
            {
                if (!_rightMoved)
                {
                    if (Math.Abs(e.X - _downMouse.X) >= 4 || Math.Abs(e.Y - _downMouse.Y) >= 4)
                        _rightMoved = true;
                    else
                        return;
                }
                _targetYaw -= dx * 0.007f;
                _targetPitch = Math.Clamp(_targetPitch + dy * 0.007f, -1.52f, 1.52f);
                EnsureCameraAnimation();
                Invalidate();
            }
            else if (_orbiting)
            {
                Vector3 pivot = _targetEye + ForwardFrom(_targetYaw, _targetPitch) * _targetOrbitDistance;
                _targetYaw -= dx * 0.008f;
                _targetPitch = Math.Clamp(_targetPitch + dy * 0.008f, -1.52f, 1.52f);
                _targetEye = pivot - ForwardFrom(_targetYaw, _targetPitch) * _targetOrbitDistance;
                EnsureCameraAnimation();
                Invalidate();
            }
            else if (_panning)
            {
                float panScale = Math.Max(0.006f, _targetOrbitDistance * 0.0018f);
                Vector3 forward = ForwardFrom(_targetYaw, _targetPitch);
                Vector3 right = Vector3.Cross(forward, Vector3.UnitY);
                right = right.LengthSquared() > 1e-8f ? Vector3.Normalize(right) : Vector3.UnitX;
                Vector3 up = Vector3.Normalize(Vector3.Cross(right, forward));
                _targetEye -= right * (dx * panScale);
                _targetEye += up * (dy * panScale);
                EnsureCameraAnimation();
                Invalidate();
            }
            else if (SelectedObject != null && ToolMode != TransformToolMode.Select)
            {
                var hit = _gizmo.HitTest(SelectedObject, ToolMode, LocalSpace, _eye, e.Location, Width, Height, _lastView * _lastProj);
                if (hit != _gizmo.HoveredPart)
                {
                    _gizmo.HoveredPart = hit;
                    Cursor = hit != GizmoPart.None ? Cursors.Hand : Cursors.Default;
                    Invalidate();
                }
            }
            else if (_gizmo.HoveredPart != GizmoPart.None)
            {
                _gizmo.HoveredPart = GizmoPart.None;
                Cursor = Cursors.Default;
                Invalidate();
            }
        }

        protected override void OnMouseWheel(MouseEventArgs e)
        {
            base.OnMouseWheel(e);
            ZoomByWheel(e.Delta);
        }

        public void ZoomByWheel(int delta)
        {
            if (_flyingLook)
            {
                _rightMoved = true;
                _flySpeedScale = Math.Clamp(_flySpeedScale * (delta > 0 ? 1.25f : 0.8f), 0.1f, 20f);
                FlySpeedChanged?.Invoke(_flySpeedScale);
                return;
            }

            float steps = delta / 120f;
            Vector3 forward = ForwardFrom(_targetYaw, _targetPitch);

            if (steps > 0 && _targetOrbitDistance <= 0.8f)
            {
                _targetEye += forward * (steps * 0.65f * _flySpeedScale);
            }
            else
            {
                Vector3 pivot = _targetEye + forward * _targetOrbitDistance;
                float maxDist = _scene != null ? Math.Max(10000f, _scene.FocusRadius * 100f) : 10000f;
                float factor = MathF.Pow(0.80f, steps);
                _targetOrbitDistance = Math.Clamp(_targetOrbitDistance * factor, 0.25f, maxDist);
                _targetEye = pivot - forward * _targetOrbitDistance;
            }
            EnsureCameraAnimation();
            Invalidate();
        }

        private void EnsureGlUploaded()
        {
            if (!_glUploadDirty) return;
            _glUploadDirty = false;
            ClearGlResources();
            if (_scene == null) return;

            GlNative.glPixelStorei(GlNative.GL_UNPACK_ALIGNMENT, 1);

            foreach (var (key, tex) in _scene.Textures)
            {
                if (tex.BgraBytes.Length == 0 || tex.Width <= 0 || tex.Height <= 0)
                    continue;
                uint texId = UploadBgraTexture(tex);
                if (texId != 0)
                    _glTextures[key] = texId;
            }

            foreach (var (meshKey, mesh) in _scene.Meshes)
                _meshSubLists[meshKey] = CompileMeshDisplayLists(mesh);
        }

        private static List<uint> CompileMeshDisplayLists(MeshPreviewData mesh)
        {
            int subCount = Math.Max(1, mesh.SubMeshTriangleStarts.Length);
            var lists = new List<uint>(subCount);
            var tris = mesh.TriangleIndices;
            var verts = mesh.Vertices;
            var normals = mesh.Normals;
            bool hasNormals = normals != null && normals.Length == verts.Length;
            var uvs = mesh.Uv0;

            for (int s = 0; s < subCount; s++)
            {
                int start = s < mesh.SubMeshTriangleStarts.Length ? mesh.SubMeshTriangleStarts[s] : 0;
                int end = (s + 1 < mesh.SubMeshTriangleStarts.Length) ? mesh.SubMeshTriangleStarts[s + 1] : tris.Length;
                uint listId = GlNative.glGenLists(1);
                if (listId != 0)
                {
                    GlNative.glNewList(listId, GlNative.GL_COMPILE);
                    GlNative.glBegin(GlNative.GL_TRIANGLES);
                    for (int t = start; t + 2 < end && t + 2 < tris.Length; t += 3)
                    {
                        int i0 = tris[t], i1 = tris[t + 1], i2 = tris[t + 2];
                        if ((uint)i0 >= (uint)verts.Length || (uint)i1 >= (uint)verts.Length || (uint)i2 >= (uint)verts.Length)
                            continue;
                        Vector3 v0 = verts[i0], v1 = verts[i1], v2 = verts[i2];
                        Vector3 faceN = Vector3.Cross(v1 - v0, v2 - v0);
                        faceN = faceN.LengthSquared() > 1e-12f ? Vector3.Normalize(faceN) : Vector3.UnitY;

                        Vector3 n0 = hasNormals && normals![i0].LengthSquared() > 1e-8f ? normals[i0] : faceN;
                        Vector3 n1 = hasNormals && normals![i1].LengthSquared() > 1e-8f ? normals[i1] : faceN;
                        Vector3 n2 = hasNormals && normals![i2].LengthSquared() > 1e-8f ? normals[i2] : faceN;

                        GlNative.glNormal3f(n0.X, n0.Y, n0.Z);
                        if (uvs != null && (uint)i0 < (uint)uvs.Length)
                            GlNative.glTexCoord2f(uvs[i0].X, uvs[i0].Y);
                        GlNative.glVertex3f(v0.X, v0.Y, v0.Z);

                        GlNative.glNormal3f(n1.X, n1.Y, n1.Z);
                        if (uvs != null && (uint)i1 < (uint)uvs.Length)
                            GlNative.glTexCoord2f(uvs[i1].X, uvs[i1].Y);
                        GlNative.glVertex3f(v1.X, v1.Y, v1.Z);

                        GlNative.glNormal3f(n2.X, n2.Y, n2.Z);
                        if (uvs != null && (uint)i2 < (uint)uvs.Length)
                            GlNative.glTexCoord2f(uvs[i2].X, uvs[i2].Y);
                        GlNative.glVertex3f(v2.X, v2.Y, v2.Z);
                    }
                    GlNative.glEnd();
                    GlNative.glEndList();
                }
                lists.Add(listId);
            }
            return lists;
        }

        private static uint UploadBgraTexture(SceneTextureData tex)
        {
            GCHandle handle = default;
            try
            {
                handle = GCHandle.Alloc(tex.BgraBytes, GCHandleType.Pinned);
                uint[] ids = new uint[1];
                GlNative.glGenTextures(1, ids);
                uint id = ids[0];
                if (id == 0) return 0;

                GlNative.glBindTexture(GlNative.GL_TEXTURE_2D, id);
                GlNative.glTexParameteri(GlNative.GL_TEXTURE_2D, GlNative.GL_TEXTURE_MIN_FILTER, GlNative.GL_LINEAR);
                GlNative.glTexParameteri(GlNative.GL_TEXTURE_2D, GlNative.GL_TEXTURE_MAG_FILTER, GlNative.GL_LINEAR);
                GlNative.glTexParameteri(GlNative.GL_TEXTURE_2D, GlNative.GL_TEXTURE_WRAP_S, GlNative.GL_REPEAT);
                GlNative.glTexParameteri(GlNative.GL_TEXTURE_2D, GlNative.GL_TEXTURE_WRAP_T, GlNative.GL_REPEAT);
                GlNative.glTexImage2D(
                    GlNative.GL_TEXTURE_2D,
                    0,
                    (int)GlNative.GL_RGBA,
                    tex.Width,
                    tex.Height,
                    0,
                    GlNative.GL_BGRA_EXT,
                    GlNative.GL_UNSIGNED_BYTE,
                    handle.AddrOfPinnedObject());
                return id;
            }
            catch
            {
                return 0;
            }
            finally
            {
                if (handle.IsAllocated)
                    handle.Free();
            }
        }

        public Bitmap? CaptureViewportBitmap()
        {
            if (!_glReady || Width <= 0 || Height <= 0)
                return null;

            if (_isLoading || (_overlayMessage != null && (_scene == null || _scene.VisibleRenderableCount == 0)))
            {
                var overlayBmp = new Bitmap(Width, Height, PixelFormat.Format32bppArgb);
                using var og = Graphics.FromImage(overlayBmp);
                DrawFallbackOverlay(og, _overlayMessage ?? "Loading scene...");
                return overlayBmp;
            }

            if (!GlNative.wglMakeCurrent(_hdc, _hglrc))
                return null;

            RenderSceneFrame();

            int w = Width;
            int h = Height;
            int stride = w * 4;
            var rawBottomUp = new byte[h * stride];
            var handle = GCHandle.Alloc(rawBottomUp, GCHandleType.Pinned);
            try
            {
                GlNative.glPixelStorei(GlNative.GL_PACK_ALIGNMENT, 1);
                GlNative.glReadPixels(0, 0, w, h, GlNative.GL_BGRA_EXT, GlNative.GL_UNSIGNED_BYTE, handle.AddrOfPinnedObject());
            }
            finally
            {
                handle.Free();
            }

            var bmp = new Bitmap(w, h, PixelFormat.Format32bppArgb);
            var bd = bmp.LockBits(new Rectangle(0, 0, w, h), ImageLockMode.WriteOnly, PixelFormat.Format32bppArgb);
            try
            {
                for (int y = 0; y < h; y++)
                {
                    int srcRow = (h - 1 - y) * stride;
                    Marshal.Copy(rawBottomUp, srcRow, bd.Scan0 + y * bd.Stride, stride);
                }
            }
            finally
            {
                bmp.UnlockBits(bd);
            }
            return bmp;
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            if (_cameraTimer.Enabled)
                AdvanceCamera();
            if (!_glReady || Width <= 0 || Height <= 0)
            {
                DrawFallbackOverlay(e.Graphics, _overlayMessage ?? "OpenGL viewport unavailable.");
                return;
            }

            if (_isLoading || (_overlayMessage != null && (_scene == null || _scene.VisibleRenderableCount == 0)))
            {
                DrawFallbackOverlay(e.Graphics, _overlayMessage ?? "Loading scene...");
                return;
            }

            if (!GlNative.wglMakeCurrent(_hdc, _hglrc))
                return;

            RenderSceneFrame();
            GlNative.SwapBuffers(_hdc);
        }

        private void DrawFallbackOverlay(Graphics g, string message)
        {
            var p = ThemeManager.Palette;
            using var bg = new SolidBrush(p.ViewportBack);
            g.FillRectangle(bg, ClientRectangle);
            using var brush = new SolidBrush(p.Text);
            using var sf = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center };
            using var font = new Font("Segoe UI", 10F);
            var rect = new RectangleF(24, 24, Math.Max(10, Width - 48), Math.Max(10, Height - 48));
            g.DrawString(message, font, brush, rect, sf);
        }

        private void RenderSceneFrame()
        {
            EnsureGlUploaded();

            var bg = ThemeManager.Palette.ViewportBack;
            GlNative.glViewport(0, 0, Width, Height);
            GlNative.glClearColor(bg.R / 255f, bg.G / 255f, bg.B / 255f, 1f);
            GlNative.glClear(GlNative.GL_COLOR_BUFFER_BIT | GlNative.GL_DEPTH_BUFFER_BIT);

            float aspect = Width / (float)Math.Max(1, Height);
            float sceneExtent = _scene != null ? Math.Max(_scene.FocusRadius * 12f, _scene.Radius * 2.5f) : 1000f;
            float farPlane = Math.Max(500f, Math.Max(sceneExtent, _orbitDistance * 10f));
            float nearPlane = Math.Max(0.05f, Math.Min(_orbitDistance * 0.015f, farPlane / 4000f));

            var proj = Matrix4x4.CreatePerspectiveFieldOfView(MathF.PI / 3.5f, aspect, nearPlane, farPlane);
            GlNative.glMatrixMode(GlNative.GL_PROJECTION);
            GlNative.glLoadMatrixf(ToFloatArray(proj));

            Vector3 forward = GetForwardVector();
            var view = Matrix4x4.CreateLookAt(_eye, _eye + forward, Vector3.UnitY);

            _lastView = view;
            _lastProj = proj;

            GlNative.glMatrixMode(GlNative.GL_MODELVIEW);
            GlNative.glLoadMatrixf(ToFloatArray(view));

            if (_showGrid)
                DrawGrid();

            if (_scene != null)
            {
                if (_enableLighting)
                {
                    GlNative.glEnable(GlNative.GL_LIGHTING);
                    GlNative.glEnable(GlNative.GL_LIGHT0);
                    GlNative.glEnable(GlNative.GL_LIGHT1);
                }
                else
                {
                    GlNative.glDisable(GlNative.GL_LIGHTING);
                    GlNative.glDisable(GlNative.GL_LIGHT0);
                    GlNative.glDisable(GlNative.GL_LIGHT1);
                }
                GlNative.glPolygonMode(GlNative.GL_FRONT_AND_BACK, GlNative.GL_FILL);

                foreach (var obj in _scene.Objects)
                {
                    if (!obj.IsVisible || obj.MeshKey == null)
                        continue;
                    if (!_meshSubLists.TryGetValue(obj.MeshKey, out var lists) || lists.Count == 0)
                        continue;

                    var mv = obj.WorldMatrix * view;
                    GlNative.glLoadMatrixf(ToFloatArray(mv));

                    var activeSubIndices = SceneViewerService.GetActiveSubMeshIndices(obj, lists.Count);
                    for (int m = 0; m < activeSubIndices.Length; m++)
                    {
                        int subIdx = activeSubIndices[m];
                        uint listId = lists[subIdx];
                        if (listId == 0) continue;

                        uint texId = 0;
                        Vector4 col = new(0.75f, 0.80f, 0.78f, 1f);
                        Vector2 uvScale = Vector2.One;
                        Vector2 uvOffset = Vector2.Zero;

                        if (_useMaterials)
                        {
                            string? matKey = m < obj.SubMeshMaterialKeys.Count
                                ? obj.SubMeshMaterialKeys[m]
                                : null;
                            if (matKey != null && _scene.Materials.TryGetValue(matKey, out var mat))
                            {
                                col = mat.Color;
                                uvScale = mat.UvScale;
                                uvOffset = mat.UvOffset;
                                if (mat.TextureKey != null)
                                    _glTextures.TryGetValue(mat.TextureKey, out texId);
                            }
                        }

                        if (texId != 0)
                        {
                            GlNative.glEnable(GlNative.GL_TEXTURE_2D);
                            GlNative.glEnable(GlNative.GL_ALPHA_TEST);
                            GlNative.glBindTexture(GlNative.GL_TEXTURE_2D, texId);
                            GlNative.glMatrixMode(GlNative.GL_TEXTURE);
                            GlNative.glLoadIdentity();
                            GlNative.glTranslatef(uvOffset.X, uvOffset.Y, 0f);
                            GlNative.glScalef(uvScale.X, uvScale.Y, 1f);
                            GlNative.glMatrixMode(GlNative.GL_MODELVIEW);
                        }
                        else
                        {
                            GlNative.glDisable(GlNative.GL_TEXTURE_2D);
                            GlNative.glDisable(GlNative.GL_ALPHA_TEST);
                        }

                        if (col.W <= 0.01f && !obj.IsSprite)
                            col = new Vector4(col.X, col.Y, col.Z, 1f);
                        GlNative.glColor4f(col.X, col.Y, col.Z, col.W);
                        GlNative.glCallList(listId);

                        if (texId != 0)
                        {
                            GlNative.glMatrixMode(GlNative.GL_TEXTURE);
                            GlNative.glLoadIdentity();
                            GlNative.glMatrixMode(GlNative.GL_MODELVIEW);
                        }

                        if (_wireframe)
                        {
                            GlNative.glDisable(GlNative.GL_TEXTURE_2D);
                            GlNative.glDisable(GlNative.GL_LIGHTING);
                            GlNative.glEnable(GlNative.GL_POLYGON_OFFSET_LINE);
                            GlNative.glPolygonOffset(-1f, -1f);
                            GlNative.glPolygonMode(GlNative.GL_FRONT_AND_BACK, GlNative.GL_LINE);
                            GlNative.glColor4f(0.15f, 0.90f, 0.45f, 0.55f);
                            GlNative.glCallList(listId);
                            GlNative.glPolygonMode(GlNative.GL_FRONT_AND_BACK, GlNative.GL_FILL);
                            GlNative.glDisable(GlNative.GL_POLYGON_OFFSET_LINE);
                            if (_enableLighting)
                                GlNative.glEnable(GlNative.GL_LIGHTING);
                        }
                    }
                }

                GlNative.glDisable(GlNative.GL_TEXTURE_2D);
                GlNative.glDisable(GlNative.GL_LIGHTING);
            }

            if (_showAllColliders && _scene != null)
            {
                foreach (var obj in _scene.Objects)
                {
                    if (!obj.IsVisible || ReferenceEquals(obj, SelectedObject))
                        continue;
                    if (obj.AttachedComponents.Count > 0)
                        DrawObjectColliders(obj, view, isSelected: false);
                }
            }

            if (SelectedObject != null)
            {
                GlNative.glLoadMatrixf(ToFloatArray(view));
                if (SelectedObject.HasMesh)
                    DrawBoundingBox(SelectedObject.BoundsMin, SelectedObject.BoundsMax, 0.95f, 0.80f, 0.36f, 0.88f, 1.5f);
                if (SelectedObject.AttachedComponents.Count > 0)
                    DrawObjectColliders(SelectedObject, view, isSelected: true);
                GlNative.glLoadMatrixf(ToFloatArray(view));
                _gizmo.DrawGizmo(SelectedObject, ToolMode, LocalSpace, _eye);
            }
        }

        private static void DrawObjectColliders(SceneRenderObject obj, Matrix4x4 view, bool isSelected)
        {
            var unityToRh = Matrix4x4.CreateScale(-1f, 1f, 1f);
            var trWorldGl = unityToRh * obj.WorldUnity * unityToRh;
            GlNative.glLoadMatrixf(ToFloatArray(trWorldGl * view));
            GlNative.glDisable(GlNative.GL_LIGHTING);
            GlNative.glDisable(GlNative.GL_TEXTURE_2D);
            GlNative.glLineWidth(isSelected ? 2.0f : 1.25f);

            foreach (var comp in obj.AttachedComponents)
            {
                var wf = comp.Wireframe;
                if (wf == null) continue;

                if (wf.IsTrigger)
                    GlNative.glColor4f(0.32f, 0.96f, 0.80f, isSelected ? 0.95f : 0.65f);
                else
                    GlNative.glColor4f(0.24f, 0.92f, 0.36f, isSelected ? 0.98f : 0.70f);

                // Convert Unity local center into OpenGL right-handed local space (negate X).
                Vector3 c = new(-wf.UnityCenter.X, wf.UnityCenter.Y, wf.UnityCenter.Z);
                switch (wf.Shape)
                {
                    case ColliderShapeKind.Box:
                    {
                        Vector3 half = wf.UnitySize * 0.502f;
                        float colR = wf.IsTrigger ? 0.32f : 0.24f;
                        float colG = wf.IsTrigger ? 0.96f : 0.92f;
                        float colB = wf.IsTrigger ? 0.80f : 0.36f;
                        float colA = isSelected ? 0.98f : 0.70f;
                        DrawBoundingBox(c - half, c + half, colR, colG, colB, colA, isSelected ? 2.0f : 1.25f);
                        break;
                    }
                    case ColliderShapeKind.Sphere:
                    {
                        float r = Math.Max(0.01f, wf.Radius * 1.003f);
                        DrawWireCircle(c, Vector3.UnitX, Vector3.UnitY, r);
                        DrawWireCircle(c, Vector3.UnitX, Vector3.UnitZ, r);
                        DrawWireCircle(c, Vector3.UnitY, Vector3.UnitZ, r);
                        break;
                    }
                    case ColliderShapeKind.Capsule:
                    {
                        float r = Math.Max(0.01f, wf.Radius * 1.003f);
                        float halfCyl = Math.Max(0f, (wf.Height * 0.5f) - wf.Radius);
                        Vector3 axis = wf.Direction == 0 ? Vector3.UnitX : (wf.Direction == 2 ? Vector3.UnitZ : Vector3.UnitY);
                        Vector3 u = wf.Direction == 0 ? Vector3.UnitY : Vector3.UnitX;
                        Vector3 v = Vector3.Normalize(Vector3.Cross(axis, u));
                        Vector3 top = c + axis * halfCyl;
                        Vector3 bot = c - axis * halfCyl;
                        DrawWireCircle(top, u, v, r);
                        DrawWireCircle(bot, u, v, r);
                        GlNative.glBegin(GlNative.GL_LINES);
                        Line(top + u * r, bot + u * r);
                        Line(top - u * r, bot - u * r);
                        Line(top + v * r, bot + v * r);
                        Line(top - v * r, bot - v * r);
                        GlNative.glEnd();
                        DrawWireSemiCircle(top, u, axis, r);
                        DrawWireSemiCircle(top, v, axis, r);
                        DrawWireSemiCircle(bot, u, -axis, r);
                        DrawWireSemiCircle(bot, v, -axis, r);
                        break;
                    }
                }
            }
            GlNative.glLineWidth(1f);

            static void Line(Vector3 a, Vector3 b)
            {
                GlNative.glVertex3f(a.X, a.Y, a.Z);
                GlNative.glVertex3f(b.X, b.Y, b.Z);
            }

            static void DrawWireCircle(Vector3 center, Vector3 u, Vector3 v, float radius)
            {
                const int segs = 28;
                GlNative.glBegin(GlNative.GL_LINE_LOOP);
                for (int i = 0; i < segs; i++)
                {
                    float a = i * (2f * MathF.PI / segs);
                    Vector3 p = center + (u * MathF.Cos(a) + v * MathF.Sin(a)) * radius;
                    GlNative.glVertex3f(p.X, p.Y, p.Z);
                }
                GlNative.glEnd();
            }

            static void DrawWireSemiCircle(Vector3 center, Vector3 side, Vector3 capAxis, float radius)
            {
                const int segs = 14;
                GlNative.glBegin(GlNative.GL_LINE_STRIP);
                for (int i = 0; i <= segs; i++)
                {
                    float a = i * (MathF.PI / segs);
                    Vector3 p = center + (side * MathF.Cos(a) + capAxis * MathF.Sin(a)) * radius;
                    GlNative.glVertex3f(p.X, p.Y, p.Z);
                }
                GlNative.glEnd();
            }
        }

        private void DrawGrid()
        {
            float size = _scene != null ? Math.Clamp(MathF.Ceiling(_scene.FocusRadius / 10f) * 10f, 20f, 200f) : 40f;
            float step = size / 20f;
            GlNative.glDisable(GlNative.GL_LIGHTING);
            GlNative.glDisable(GlNative.GL_TEXTURE_2D);
            GlNative.glBegin(GlNative.GL_LINES);
            GlNative.glColor4f(0.28f, 0.34f, 0.38f, 0.45f);
            for (float i = -size; i <= size; i += step)
            {
                GlNative.glVertex3f(i, 0f, -size);
                GlNative.glVertex3f(i, 0f, size);
                GlNative.glVertex3f(-size, 0f, i);
                GlNative.glVertex3f(size, 0f, i);
            }
            GlNative.glColor4f(0.85f, 0.30f, 0.30f, 0.8f);
            GlNative.glVertex3f(-size, 0.01f, 0f);
            GlNative.glVertex3f(size, 0.01f, 0f);
            GlNative.glColor4f(0.30f, 0.55f, 0.90f, 0.8f);
            GlNative.glVertex3f(0f, 0.01f, -size);
            GlNative.glVertex3f(0f, 0.01f, size);
            GlNative.glEnd();
        }

        private static void DrawBoundingBox(Vector3 min, Vector3 max, float r, float g, float b, float a, float lineWidth = 2f)
        {
            GlNative.glColor4f(r, g, b, a);
            GlNative.glLineWidth(lineWidth);
            GlNative.glBegin(GlNative.GL_LINES);
            Edge(min.X, min.Y, min.Z, max.X, min.Y, min.Z);
            Edge(max.X, min.Y, min.Z, max.X, min.Y, max.Z);
            Edge(max.X, min.Y, max.Z, min.X, min.Y, max.Z);
            Edge(min.X, min.Y, max.Z, min.X, min.Y, min.Z);
            Edge(min.X, max.Y, min.Z, max.X, max.Y, min.Z);
            Edge(max.X, max.Y, min.Z, max.X, max.Y, max.Z);
            Edge(max.X, max.Y, max.Z, min.X, max.Y, max.Z);
            Edge(min.X, max.Y, max.Z, min.X, max.Y, min.Z);
            Edge(min.X, min.Y, min.Z, min.X, max.Y, min.Z);
            Edge(max.X, min.Y, min.Z, max.X, max.Y, min.Z);
            Edge(max.X, min.Y, max.Z, max.X, max.Y, max.Z);
            Edge(min.X, min.Y, max.Z, min.X, max.Y, max.Z);
            GlNative.glEnd();
            GlNative.glLineWidth(1f);

            static void Edge(float x1, float y1, float z1, float x2, float y2, float z2)
            {
                GlNative.glVertex3f(x1, y1, z1);
                GlNative.glVertex3f(x2, y2, z2);
            }
        }

        private static float[] ToFloatArray(Matrix4x4 m) => new[]
        {
            m.M11, m.M12, m.M13, m.M14,
            m.M21, m.M22, m.M23, m.M24,
            m.M31, m.M32, m.M33, m.M34,
            m.M41, m.M42, m.M43, m.M44
        };
    }
}

