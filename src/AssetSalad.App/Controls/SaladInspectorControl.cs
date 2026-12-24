using AssetSalad.App.Dialogs;
using AssetSalad.App.Services;
using AssetSalad.Core.Models;
using AssetSalad.Core.Services;
using AssetsTools.NET;

namespace AssetSalad.App.Controls;

/// <summary>
/// Simplified Inspector pane for SaladViewer: shows GameObject component data and script fields read-only,
/// and lets the user assign, change, or clear object references (PPtr) on MonoBehaviour scripts on Mono projects.
/// </summary>
internal sealed class SaladInspectorControl : UserControl
{
    private readonly AssetsFileService _service;
    private readonly Func<SaladSceneData?> _getScene;
    private readonly Func<IEnumerable<OpenAssetsDocument>> _getOpenDocuments;
    private readonly Action<OpenAssetsDocument> _onDocumentModified;
    private readonly Action<OpenAssetsDocument, long>? _openInAssetSalad;
    private readonly Action<SceneRenderObject>? _selectInScene;
    private readonly Action<string>? _onStatusMessage;

    private readonly Panel _headerPanel;
    private readonly Label _sectionLabel;
    private readonly Button _refreshBtn;
    private readonly TreeView _dataTree;
    private readonly Panel _separatorPanel;
    private readonly Panel _bottomPanel;
    private readonly Label _detailLabel;
    private readonly Label _noticeLabel;
    private readonly Button _assignBtn;
    private readonly Button _noneBtn;
    private readonly Button _openBtn;
    private readonly Button _selectBtn;

    private readonly ToolTip _toolTip;
    private readonly Dictionary<string, TreeNode> _nodesByKey = new(StringComparer.Ordinal);
    private readonly ContextMenuStrip _contextMenu;
    private readonly ToolStripMenuItem _miAssign;
    private readonly ToolStripMenuItem _miNone;
    private readonly ToolStripMenuItem _miOpen;
    private readonly ToolStripMenuItem _miSelect;
    private readonly ToolStripMenuItem _miCopy;

    private SceneRenderObject? _obj;
    private string? _loadedObjectKey;
    private string? _transientNotice;

    public SaladInspectorControl(
        AssetsFileService service,
        Func<SaladSceneData?> getScene,
        Func<IEnumerable<OpenAssetsDocument>> getOpenDocuments,
        Action<OpenAssetsDocument> onDocumentModified,
        Action<OpenAssetsDocument, long>? openInAssetSalad = null,
        Action<SceneRenderObject>? selectInScene = null,
        Action<string>? onStatusMessage = null)
    {
        _service = service;
        _getScene = getScene;
        _getOpenDocuments = getOpenDocuments;
        _onDocumentModified = onDocumentModified;
        _openInAssetSalad = openInAssetSalad;
        _selectInScene = selectInScene;
        _onStatusMessage = onStatusMessage;

        BackColor = ThemeManager.Palette.Surface;
        Dock = DockStyle.Fill;
        Padding = new Padding(0);

        _toolTip = new ToolTip { AutoPopDelay = 14000, InitialDelay = 250 };

        _headerPanel = new Panel
        {
            Dock = DockStyle.Fill,
            Margin = new Padding(0),
            Padding = new Padding(6, 3, 4, 3)
        };
        _sectionLabel = new Label
        {
            Text = "Components & Scripts",
            UseMnemonic = false,
            Font = new Font("Segoe UI", 9F, FontStyle.Bold),
            Dock = DockStyle.Fill,
            TextAlign = ContentAlignment.MiddleLeft
        };
        _refreshBtn = new Button
        {
            Text = "Refresh",
            Dock = DockStyle.Right,
            Width = 68,
            Height = 22,
            TabIndex = 0,
            FlatStyle = FlatStyle.Flat,
            Font = new Font("Segoe UI", 8F),
            AccessibleName = "Refresh Inspector data"
        };
        _refreshBtn.Click += (_, _) =>
        {
            _transientNotice = null;
            RebuildTree(preserveState: true);
            _onStatusMessage?.Invoke("Refreshed component and script field data.");
        };
        _toolTip.SetLocalizedToolTip(_refreshBtn, "Reload component and script field values from the open files");
        _headerPanel.Controls.Add(_sectionLabel);
        _headerPanel.Controls.Add(_refreshBtn);

        _dataTree = new TreeView
        {
            Dock = DockStyle.Fill,
            HideSelection = false,
            ShowLines = true,
            ShowPlusMinus = true,
            ShowRootLines = true,
            ShowNodeToolTips = true,
            BorderStyle = BorderStyle.FixedSingle,
            AllowDrop = true,
            Font = new Font("Segoe UI", 8.75F),
            AccessibleName = "Object components and script fields",
            AccessibleDescription = "Tree of GameObject data, components, and script fields. Press Enter to edit an object reference or open an item. Use Assign, None, Open, and Select buttons below."
        };
        _dataTree.AfterSelect += (_, _) => UpdateActionStates();
        _dataTree.BeforeExpand += OnTreeBeforeExpand;
        _dataTree.NodeMouseDoubleClick += (_, e) =>
        {
            if (e.Node != null)
            {
                _dataTree.SelectedNode = e.Node;
                ActivateSelectedNode();
            }
        };
        _dataTree.KeyDown += (_, e) =>
        {
            if (e.KeyCode == Keys.Enter)
            {
                if (ActivateSelectedNode())
                {
                    e.Handled = true;
                    e.SuppressKeyPress = true;
                }
            }
        };
        _dataTree.NodeMouseClick += (_, e) =>
        {
            if (e.Button == MouseButtons.Right && e.Node != null)
                _dataTree.SelectedNode = e.Node;
        };
        _dataTree.DragEnter += OnTreeDragEnterOrOver;
        _dataTree.DragOver += OnTreeDragEnterOrOver;
        _dataTree.DragLeave += (_, _) => _dataTree.Invalidate();
        _dataTree.DragDrop += OnTreeDragDrop;

        _contextMenu = new ContextMenuStrip { ShowImageMargin = false };
        _miAssign = new ToolStripMenuItem("Assign Object Reference...", null, (_, _) => BeginAssignDialog());
        _miNone = new ToolStripMenuItem("Set Reference to None", null, (_, _) => ClearSelectedReference());
        _miSelect = new ToolStripMenuItem("Select Referenced GameObject in Scene", null, (_, _) => SelectReferencedGameObject());
        _miOpen = new ToolStripMenuItem("Open in AssetSalad", null, (_, _) => OpenSelectedItem());
        _miCopy = new ToolStripMenuItem("Copy Value Text", null, (_, _) =>
        {
            string text = GetSelectedCopyText();
            if (text.Length > 0) SafeClipboard.SetText(text);
        });
        _contextMenu.Items.AddRange(new ToolStripItem[]
        {
            _miAssign, _miNone, new ToolStripSeparator(),
            _miSelect, _miOpen, new ToolStripSeparator(), _miCopy
        });
        _dataTree.ContextMenuStrip = _contextMenu;

        _separatorPanel = new Panel
        {
            Dock = DockStyle.Fill,
            Margin = new Padding(0)
        };

        _bottomPanel = new Panel
        {
            Dock = DockStyle.Fill,
            Margin = new Padding(0),
            Padding = new Padding(6, 6, 6, 4)
        };
        var bottomLayout = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 1,
            RowCount = 3,
            Margin = new Padding(0)
        };
        bottomLayout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
        bottomLayout.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));
        bottomLayout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        bottomLayout.RowStyles.Add(new RowStyle(SizeType.Absolute, 32F));

        _detailLabel = new Label
        {
            Tag = "MutedLabel",
            Dock = DockStyle.Fill,
            UseMnemonic = false,
            AutoEllipsis = true,
            Font = new Font("Segoe UI", 8.25F),
            Text = "Select an object in the scene or hierarchy to inspect its data.",
            Margin = new Padding(0, 0, 0, 4)
        };

        _noticeLabel = new Label
        {
            Tag = "NoticeBanner",
            Dock = DockStyle.Fill,
            UseMnemonic = false,
            AutoSize = true,
            AutoEllipsis = false,
            TextAlign = ContentAlignment.MiddleLeft,
            Padding = new Padding(4, 3, 4, 3),
            Margin = new Padding(0, 0, 0, 4),
            Visible = false
        };

        var btnRow = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 4,
            RowCount = 1,
            Margin = new Padding(0)
        };
        btnRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 32F));
        btnRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 20F));
        btnRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 25F));
        btnRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 23F));
        btnRow.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));

        _assignBtn = new Button
        {
            Text = "Assign...",
            Dock = DockStyle.Fill,
            Tag = "PrimaryAccent",
            Enabled = false,
            AccessibleName = "Assign object reference",
            Margin = new Padding(0, 0, 2, 0)
        };
        _assignBtn.Click += (_, _) => BeginAssignDialog();

        _noneBtn = new Button
        {
            Text = "None",
            Dock = DockStyle.Fill,
            Enabled = false,
            AccessibleName = "Clear object reference to None",
            Margin = new Padding(2, 0, 2, 0)
        };
        _noneBtn.Click += (_, _) => ClearSelectedReference();

        _openBtn = new Button
        {
            Text = "Open",
            Dock = DockStyle.Fill,
            Enabled = false,
            AccessibleName = "Open selected asset or component in AssetSalad",
            Margin = new Padding(2, 0, 2, 0)
        };
        _openBtn.Click += (_, _) => OpenSelectedItem();

        _selectBtn = new Button
        {
            Text = "Select",
            Dock = DockStyle.Fill,
            Enabled = false,
            AccessibleName = "Select referenced GameObject in scene",
            Margin = new Padding(2, 0, 0, 0)
        };
        _selectBtn.Click += (_, _) => SelectReferencedGameObject();

        _toolTip.SetLocalizedToolTip(_assignBtn, "Choose an object to assign to the selected script reference field (Mono projects). Double-click the field does the same.");
        _toolTip.SetLocalizedToolTip(_noneBtn, "Clear the selected script reference to None (0)");
        _toolTip.SetLocalizedToolTip(_openBtn, "Open the referenced asset or selected component in AssetSalad");
        _toolTip.SetLocalizedToolTip(_selectBtn, "Select the referenced GameObject in SaladViewer's hierarchy");

        btnRow.Controls.Add(_assignBtn, 0, 0);
        btnRow.Controls.Add(_noneBtn, 1, 0);
        btnRow.Controls.Add(_openBtn, 2, 0);
        btnRow.Controls.Add(_selectBtn, 3, 0);

        _contextMenu.Opening += (_, _) =>
        {
            UpdateActionStates();
            _miAssign.Enabled = _assignBtn.Enabled;
            _miNone.Enabled = _noneBtn.Enabled;
            _miOpen.Enabled = _openBtn.Enabled;
            _miSelect.Enabled = _selectBtn.Enabled;
            _miCopy.Enabled = GetSelectedCopyText().Length > 0;
        };

        bottomLayout.Controls.Add(_detailLabel, 0, 0);
        bottomLayout.Controls.Add(_noticeLabel, 0, 1);
        bottomLayout.Controls.Add(btnRow, 0, 2);
        _bottomPanel.Controls.Add(bottomLayout);

        var rootLayout = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 1,
            RowCount = 4,
            Margin = new Padding(0)
        };
        rootLayout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
        rootLayout.RowStyles.Add(new RowStyle(SizeType.Absolute, 28F));
        rootLayout.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));
        rootLayout.RowStyles.Add(new RowStyle(SizeType.Absolute, 1F));
        rootLayout.RowStyles.Add(new RowStyle(SizeType.Absolute, 162F));

        rootLayout.Controls.Add(_headerPanel, 0, 0);
        rootLayout.Controls.Add(_dataTree, 0, 1);
        rootLayout.Controls.Add(_separatorPanel, 0, 2);
        rootLayout.Controls.Add(_bottomPanel, 0, 3);
        Controls.Add(rootLayout);

        ThemeManager.ThemeChanged += OnThemeChanged;
        Disposed += (_, _) =>
        {
            ThemeManager.ThemeChanged -= OnThemeChanged;
            _toolTip.Dispose();
            _contextMenu.Dispose();
        };

        ApplyInspectorTheme();
        ShowEmptyState();
    }

    private void OnThemeChanged(object? sender, EventArgs e)
    {
        if (!IsDisposed) ApplyInspectorTheme();
    }

    internal void ApplyInspectorTheme()
    {
        ThemeManager.ApplyTheme(this);
        var p = ThemeManager.Palette;
        BackColor = p.Surface;
        _bottomPanel.BackColor = p.Surface;
        _headerPanel.BackColor = p.AltSurface;
        _separatorPanel.BackColor = p.Border;
        _sectionLabel.BackColor = Color.Transparent;
        _sectionLabel.ForeColor = p.Text;
        ApplyNodeColors(_dataTree.Nodes, p.Text, p.MutedText);
        UpdateNoticeVisuals();
        UpdateActionStates();
    }

    private void ApplyNodeColors(TreeNodeCollection nodes, Color textColor, Color mutedColor)
    {
        foreach (TreeNode node in nodes)
        {
            if (node.Tag is InspectorTag t)
            {
                node.ForeColor = t.IsMuted ? mutedColor : textColor;
            }
            ApplyNodeColors(node.Nodes, textColor, mutedColor);
        }
    }

    private void UpdateNoticeVisuals()
    {
        var p = ThemeManager.Palette;
        _noticeLabel.BackColor = p.NoticeBack;
        _noticeLabel.ForeColor = p.NoticeText;
        _toolTip.SetLocalizedToolTip(_noticeLabel, _noticeLabel.Visible ? _noticeLabel.Text : string.Empty);
    }

    public void SetObject(SceneRenderObject? obj)
    {
        _obj = obj;
        _transientNotice = null;
        _loadedObjectKey = obj != null ? MakeObjectKey(obj) : null;
        RebuildTree(preserveState: false);
    }

    private static string MakeObjectKey(SceneRenderObject obj)
        => $"{SceneViewerService.GetDocKey(obj.SourceDoc)}#{obj.GameObjectPathId}";

    private void ShowEmptyState()
    {
        _dataTree.Nodes.Clear();
        _nodesByKey.Clear();
        _detailLabel.Text = "Select an object in the scene or hierarchy to inspect its data.";
        UpdateActionStates();
    }

    private void RebuildTree(bool preserveState)
    {
        var expandedKeys = new HashSet<string>(StringComparer.Ordinal);
        string? selectedKey = null;

        if (preserveState)
        {
            CollectExpandedKeys(_dataTree.Nodes, expandedKeys);
            if (_dataTree.SelectedNode?.Tag is InspectorTag selTag)
                selectedKey = selTag.Key;
        }

        _dataTree.BeginUpdate();
        try
        {
            _dataTree.Nodes.Clear();
            _nodesByKey.Clear();

            if (_obj == null)
            {
                _dataTree.EndUpdate();
                ShowEmptyState();
                return;
            }

            var obj = _obj;
            var rootTag = new InspectorTag
            {
                Key = "root",
                DetailText = $"{obj.Name}\n{obj.SourceDoc.FileName} #{obj.GameObjectPathId}",
                OpenDoc = obj.SourceDoc,
                OpenPathId = obj.GameObjectPathId
            };
            var rootNode = new TreeNode($"{obj.Name}  (GameObject)") { Tag = rootTag };
            RegisterNode(rootNode, rootTag.Key);

            // GameObject data section
            var infoTag = new InspectorTag
            {
                Key = "go-info",
                DetailText = "Basic GameObject data. Expand to view transform and file identifiers.",
                OpenDoc = obj.SourceDoc,
                OpenPathId = obj.GameObjectPathId
            };
            var infoNode = new TreeNode("GameObject Data") { Tag = infoTag, ForeColor = ThemeManager.Palette.MutedText };
            RegisterNode(infoNode, infoTag.Key);
            infoNode.Nodes.Add(MakeInfoLeaf("Name", obj.Name, infoTag.OpenDoc, infoTag.OpenPathId));
            infoNode.Nodes.Add(MakeInfoLeaf("Active Self", obj.IsActiveSelf ? "true" : "false", infoTag.OpenDoc, infoTag.OpenPathId));
            infoNode.Nodes.Add(MakeInfoLeaf("Active in Hierarchy", obj.IsActiveInHierarchy ? "true" : "false", infoTag.OpenDoc, infoTag.OpenPathId));
            infoNode.Nodes.Add(MakeInfoLeaf("Visible in Viewer", obj.IsVisible ? "true" : "false", infoTag.OpenDoc, infoTag.OpenPathId));
            infoNode.Nodes.Add(MakeInfoLeaf("Static Batched", obj.IsStaticBatched ? "true" : "false", infoTag.OpenDoc, infoTag.OpenPathId));
            string meshText = obj.HasMesh ? $"{obj.MeshName} ({obj.ActiveTriangleCount:N0} tris)" : "None";
            infoNode.Nodes.Add(MakeInfoLeaf("Mesh", meshText,
                obj.MeshDoc != null && obj.MeshPathId != 0 ? obj.MeshDoc : null, obj.MeshPathId));
            infoNode.Nodes.Add(MakeInfoLeaf("GameObject PathID", obj.GameObjectPathId.ToString(), infoTag.OpenDoc, infoTag.OpenPathId));
            infoNode.Nodes.Add(MakeInfoLeaf("Transform PathID", obj.TransformPathId.ToString(), infoTag.OpenDoc, infoTag.OpenPathId));
            infoNode.Nodes.Add(MakeInfoLeaf("Source Document", obj.SourceDoc.FileName, infoTag.OpenDoc, infoTag.OpenPathId));
            rootNode.Nodes.Add(infoNode);

            // Materials summary (read-only reference rows)
            if (obj.SubMeshMaterialKeys.Count > 0)
            {
                var scene = _getScene();
                var matNodeTag = new InspectorTag
                {
                    Key = "materials",
                    DetailText = "Material slots on this renderer.",
                    OpenDoc = obj.SourceDoc,
                    OpenPathId = obj.GameObjectPathId
                };
                var matNode = new TreeNode($"Materials ({obj.SubMeshMaterialKeys.Count})") { Tag = matNodeTag };
                RegisterNode(matNode, matNodeTag.Key);
                for (int i = 0; i < obj.SubMeshMaterialKeys.Count; i++)
                {
                    string? mk = obj.SubMeshMaterialKeys[i];
                    if (scene != null && mk != null && scene.Materials.TryGetValue(mk, out var mat))
                    {
                        bool hasDoc = mat.SourceDoc != null && mat.MaterialPathId != 0;
                        var mTag = new InspectorTag
                        {
                            Key = $"{matNodeTag.Key}/{i}",
                            DetailText = $"Material slot [{i}]\nTexture: {mat.TextureLabel}\nUV Scale: ({mat.UvScale.X:0.##}, {mat.UvScale.Y:0.##}) Offset: ({mat.UvOffset.X:0.##}, {mat.UvOffset.Y:0.##})",
                            OpenDoc = hasDoc ? mat.SourceDoc : null,
                            OpenPathId = mat.MaterialPathId
                        };
                        var mNode = new TreeNode($"[{i}] {mat.Name}  ({mat.TextureLabel})") { Tag = mTag, ToolTipText = $"Material {mat.Name}" };
                        RegisterNode(mNode, mTag.Key);
                        matNode.Nodes.Add(mNode);
                    }
                    else
                    {
                        matNode.Nodes.Add(new TreeNode($"[{i}] (null or unloaded material)") { ForeColor = ThemeManager.Palette.MutedText });
                    }
                }
                rootNode.Nodes.Add(matNode);
            }

            // Components in serialized order (Transform, renderers, physics, MonoBehaviours)
            var components = ScriptFieldService.GetGameObjectComponents(_service, obj.SourceDoc, obj.GameObjectPathId);
            int scriptCount = 0;
            foreach (var comp in components)
            {
                string key = $"comp:{comp.PathId}";
                var compTag = new ComponentItemTag
                {
                    Key = key,
                    OwnerDoc = comp.OwnerDoc,
                    OwnerPathId = comp.PathId,
                    ComponentType = comp.TypeName,
                    DisplayTitle = comp.DisplayName,
                    IsScript = string.Equals(comp.TypeName, "MonoBehaviour", StringComparison.Ordinal),
                    IsEnabled = comp.IsEnabled,
                    OpenDoc = comp.IsUnresolved ? null : comp.OwnerDoc,
                    OpenPathId = comp.PathId
                };

                if (compTag.IsScript)
                {
                    compTag.Backend = ScriptFieldService.GetScriptBackendStatus(_service, comp.OwnerDoc, comp.ScriptMetadata);
                    string off = comp.IsEnabled ? string.Empty : "[off] ";
                    string label = $"{off}{comp.DisplayName}";
                    compTag.DetailText = BuildScriptHeaderDetail(comp, compTag);
                    var node = new TreeNode(label) { Tag = compTag, ToolTipText = compTag.DetailText };
                    RegisterNode(node, compTag.Key);
                    AttachLazyChildren(node, () => BuildScriptChildren(compTag, comp.ScriptMetadata));
                    rootNode.Nodes.Add(node);
                    scriptCount++;
                }
                else
                {
                    string label = BuildComponentLabel(obj, comp);
                    compTag.DetailText = $"{comp.TypeName} component (PathID #{comp.PathId})\n{label}";
                    var node = new TreeNode(label) { Tag = compTag, ToolTipText = label };
                    RegisterNode(node, compTag.Key);
                    AttachLazyChildren(node, () => BuildComponentFields(compTag));
                    rootNode.Nodes.Add(node);
                }
            }

            if (components.Count == 0)
            {
                rootNode.Nodes.Add(new TreeNode("No components could be read from m_Component.") { ForeColor = ThemeManager.Palette.MutedText });
            }

            _dataTree.Nodes.Add(rootNode);
            rootNode.Expand();

            // Expand script components so script fields are immediately visible without extra clicks.
            foreach (TreeNode child in rootNode.Nodes)
            {
                if (child.Tag is ComponentItemTag { IsScript: true })
                {
                    // Populate immediately so node count and default view are complete.
                    EnsureLazyChildren(child);
                    child.Expand();
                }
            }

            if (!preserveState)
            {
                _dataTree.SelectedNode = rootNode;
            }
            else
            {
                RestoreExpandedNodes(_dataTree.Nodes, expandedKeys);
                if (selectedKey != null && _nodesByKey.TryGetValue(selectedKey, out var selNode))
                    _dataTree.SelectedNode = selNode;
                else if (_dataTree.SelectedNode == null)
                    _dataTree.SelectedNode = rootNode;
            }
        }
        finally
        {
            _dataTree.EndUpdate();
        }

        ApplyNodeColors(_dataTree.Nodes, ThemeManager.Palette.Text, ThemeManager.Palette.MutedText);
        UpdateActionStates();
    }

    private static string BuildScriptHeaderDetail(GameObjectComponentSummary comp, ComponentItemTag compTag)
    {
        string asm = string.IsNullOrWhiteSpace(comp.ScriptMetadata?.AssemblyName) ? "(unknown assembly)" : comp.ScriptMetadata!.AssemblyName;
        string enabled = comp.IsEnabled ? "Enabled" : "Disabled";
        return $"MonoBehaviour: {comp.DisplayName}\nAssembly: {asm}  |  {enabled}  |  PathID #{comp.PathId}\n{compTag.Backend?.StatusMessage}";
    }

    private static string BuildComponentLabel(SceneRenderObject obj, GameObjectComponentSummary comp)
    {
        if (comp.IsUnresolved)
            return $"{comp.TypeName}  [file not loaded, #{comp.PathId}]";

        var physics = obj.AttachedComponents.FirstOrDefault(c => c.PathId == comp.PathId);
        if (physics != null && !string.IsNullOrWhiteSpace(physics.Summary))
            return $"{comp.TypeName}  -  {physics.Summary}";

        string off = string.Equals(comp.TypeName, "MonoBehaviour", StringComparison.Ordinal) || comp.IsEnabled ? string.Empty : "[off] ";
        return string.Equals(comp.TypeName, "Transform", StringComparison.Ordinal) || string.Equals(comp.TypeName, "RectTransform", StringComparison.Ordinal)
            ? $"{comp.TypeName}  (Transform)"
            : $"{off}{comp.TypeName}";
    }

    private void RegisterNode(TreeNode node, string key)
        => _nodesByKey[key] = node;

    private void AttachLazyChildren(TreeNode node, Func<List<TreeNode>> builder)
    {
        if (node.Tag is ComponentItemTag ct)
        {
            ct.ChildrenBuilder = builder;
            ct.ChildrenBuilt = false;
            node.Nodes.Add(new TreeNode("(expand to load fields)"));
        }
        else if (node.Tag is FieldItemTag ft)
        {
            ft.ChildrenBuilder = builder;
            ft.ChildrenBuilt = false;
            node.Nodes.Add(new TreeNode("(expand to load fields)"));
        }
    }

    private void EnsureLazyChildren(TreeNode node)
    {
        Func<List<TreeNode>>? builder = null;
        if (node.Tag is ComponentItemTag { ChildrenBuilt: false } ct)
        {
            builder = ct.ChildrenBuilder;
            ct.ChildrenBuilt = true;
        }
        else if (node.Tag is FieldItemTag { ChildrenBuilt: false } ft)
        {
            builder = ft.ChildrenBuilder;
            ft.ChildrenBuilt = true;
        }

        if (builder == null) return;

        node.Nodes.Clear();
        var built = builder();
        if (built.Count > 0)
            node.Nodes.AddRange(built.ToArray());
        else
            node.Nodes.Add(new TreeNode("(no fields exposed by schema)") { ForeColor = ThemeManager.Palette.MutedText });

        ApplyNodeColors(node.Nodes, ThemeManager.Palette.Text, ThemeManager.Palette.MutedText);
    }

    private void OnTreeBeforeExpand(object? sender, TreeViewCancelEventArgs e)
    {
        if (e.Node == null) return;
        EnsureLazyChildren(e.Node);
    }

    private List<TreeNode> BuildScriptChildren(ComponentItemTag compTag, MonoScriptMetadata? meta)
    {
        bool ensureMono = compTag.Backend?.Kind == ScriptBackendKind.Mono;
        var fields = ScriptFieldService.ReadScriptFields(
            _service, compTag.OwnerDoc, compTag.OwnerPathId, ensureMono, out int missingTrailingFields);

        var nodes = new List<TreeNode>();
        var enTag = new InspectorTag
        {
            Key = compTag.Key + "/enabled",
            DetailText = $"Script enabled state: {(compTag.IsEnabled ? "true" : "false")}",
            OpenDoc = compTag.OpenDoc,
            OpenPathId = compTag.OpenPathId,
            IsMuted = true
        };
        nodes.Add(new TreeNode($"m_Enabled: {(compTag.IsEnabled ? "true" : "false")}") { Tag = enTag });

        foreach (var f in fields)
            nodes.Add(MakeFieldTreeNode(f, compTag, isScriptField: true));

        if (fields.Count == 0)
        {
            string msg;
            if (compTag.Backend?.Kind == ScriptBackendKind.Mono)
            {
                var info = ScriptFieldService.InspectMonoScriptClass(_service, compTag.OwnerDoc, compTag.OwnerPathId);
                string display = string.IsNullOrWhiteSpace(compTag.DisplayTitle) ? "this script" : compTag.DisplayTitle;
                if (!info.DllFound)
                    msg = info.ManagedDirFound
                        ? $"Script DLL for '{display}' was not found in Managed."
                        : "No Managed/*.dll folder found for this script; cannot resolve serialized fields.";
                else if (!info.ClassFound)
                    msg = $"Script class '{display}' was not found in Managed/*.dll.";
                else if (info.SerializedFieldCount == 0)
                    msg = $"No serialized fields on '{display}': private fields without [SerializeField] are not stored in the asset.";
                else
                    msg = $"Serialized fields exist on '{display}', but the asset schema could not be read.";
            }
            else
            {
                msg = compTag.Backend?.Kind == ScriptBackendKind.IL2Cpp
                    ? "IL2CPP build: field schema is not embedded here. Reference editing requires a Mono build."
                    : "Custom fields unavailable: Mono Managed/*.dll schema not found.";
            }
            var noteTag = new InspectorTag { Key = compTag.Key + "/nofields", DetailText = msg, IsMuted = true };
            nodes.Add(new TreeNode(msg) { Tag = noteTag, ToolTipText = msg });
        }
        else if (missingTrailingFields > 0)
        {
            string note = $"{missingTrailingFields} trailing field(s) not stored in this asset (newer or modded script DLL); defaults shown.";
            var noteTag = new InspectorTag { Key = compTag.Key + "/trailing", DetailText = note, IsMuted = true };
            nodes.Add(new TreeNode(note) { Tag = noteTag, ToolTipText = note });
        }

        return nodes;
    }

    private List<TreeNode> BuildComponentFields(ComponentItemTag compTag)
    {
        if (compTag.OpenDoc == null && compTag.ComponentType != null)
        {
            var note = new TreeNode("Component data is unavailable (external file not loaded).") { ForeColor = ThemeManager.Palette.MutedText };
            return new List<TreeNode> { note };
        }

        var fields = ScriptFieldService.ReadComponentFields(_service, compTag.OwnerDoc, compTag.OwnerPathId);
        var nodes = new List<TreeNode>();
        foreach (var f in fields)
            nodes.Add(MakeFieldTreeNode(f, compTag, isScriptField: false));

        if (nodes.Count == 0)
            nodes.Add(new TreeNode("(no readable fields for this component)") { ForeColor = ThemeManager.Palette.MutedText });
        return nodes;
    }

    private TreeNode MakeInfoLeaf(string name, string value, OpenAssetsDocument? openDoc, long openPathId)
    {
        string text = string.IsNullOrEmpty(value) ? $"{name}: (empty)" : $"{name}: {value}";
        var tag = new InspectorTag
        {
            Key = $"info:{name}",
            DetailText = $"{name}: {value}",
            OpenDoc = openDoc,
            OpenPathId = openDoc != null && openPathId != 0 ? openPathId : 0
        };
        var node = new TreeNode(text)
        {
            Tag = tag,
            ToolTipText = text
        };
        _nodesByKey[tag.Key] = node;
        return node;
    }

    private TreeNode MakeFieldTreeNode(ScriptFieldEntry entry, ComponentItemTag parentComp, bool isScriptField)
    {
        string key = parentComp.Key + "/f:" + string.Join(".", entry.PathIndices);
        string text = FormatFieldNodeText(entry);
        string detail = FormatFieldDetailText(entry, parentComp, isScriptField);

        OpenAssetsDocument? openDoc = null;
        long openPathId = 0;
        if (entry.IsPPtr && entry.Reference?.TargetDoc != null && entry.Reference.TargetPathId != 0)
        {
            openDoc = entry.Reference.TargetDoc;
            openPathId = entry.Reference.TargetPathId;
        }

        var tag = new FieldItemTag
        {
            Key = key,
            OwnerDoc = parentComp.OwnerDoc,
            OwnerPathId = parentComp.OwnerPathId,
            Entry = entry,
            IsScriptField = isScriptField,
            Backend = isScriptField ? parentComp.Backend : null,
            DetailText = detail,
            OpenDoc = openDoc,
            OpenPathId = openPathId,
            IsMuted = entry.IsNotStoredInAsset
        };

        var node = new TreeNode(text)
        {
            Tag = tag,
            ToolTipText = BuildFieldToolTip(entry, isScriptField)
        };
        RegisterNode(node, key);

        if (entry.Children.Count > 0 && !entry.IsPPtr)
        {
            var captured = entry.Children.ToList();
            AttachLazyChildren(node, () =>
                captured.Select(c => MakeFieldTreeNode(c, parentComp, isScriptField)).ToList());
        }

        return node;
    }

    private static string FormatFieldNodeText(ScriptFieldEntry entry)
    {
        string val = entry.ValueText;
        string text = string.IsNullOrEmpty(val) ? $"{entry.FieldName}" : $"{entry.FieldName}: {val}";
        return entry.IsNotStoredInAsset ? text + "  (not stored, default)" : text;
    }

    private static string FormatFieldDetailText(ScriptFieldEntry entry, ComponentItemTag parentComp, bool isScriptField)
    {
        string ownerDesc = isScriptField ? $"Script field on {parentComp.DisplayTitle}" : $"Component field on {parentComp.ComponentType}";
        string missingNote = entry.IsNotStoredInAsset ? "\nNot stored in this asset (newer or modded script DLL): value shown is the default."
            : string.Empty;
        if (entry.IsPPtr)
        {
            long pId = entry.Reference?.TargetPathId ?? 0;
            string idInfo = pId != 0 ? $"  (PathID {pId})" : string.Empty;
            return $"{entry.FieldName}  [{entry.ExpectedTypeName} reference]\nValue: {entry.ValueText}{idInfo}\n{ownerDesc}{missingNote}";
        }
        return $"{entry.FieldName}  ({entry.TypeName})\nValue: {entry.FullValueText}\n{ownerDesc}{missingNote}";
    }

    private static string BuildFieldToolTip(ScriptFieldEntry entry, bool isScriptField)
    {
        string missingNote = entry.IsNotStoredInAsset
            ? "\nThis trailing field is not stored in the saved asset; its default value is shown."
            : string.Empty;
        if (entry.IsPPtr)
        {
            string baseText = $"{entry.FieldName} (PPtr to {entry.ExpectedTypeName}): {entry.FullValueText}";
            if (isScriptField)
                return baseText + "\nDouble-click or use Assign... to change on Mono projects; drag a GameObject from Hierarchy to assign." + missingNote;
            return baseText + "\nRead-only component reference. Double-click or use Open to open target in AssetSalad." + missingNote;
        }
        return $"{entry.FieldName} ({entry.TypeName}): {entry.FullValueText}" + missingNote;
    }

    private static void CollectExpandedKeys(TreeNodeCollection nodes, HashSet<string> keys)
    {
        foreach (TreeNode node in nodes)
        {
            if (node.IsExpanded && node.Tag is InspectorTag t)
                keys.Add(t.Key);
            CollectExpandedKeys(node.Nodes, keys);
        }
    }

    private void RestoreExpandedNodes(TreeNodeCollection nodes, HashSet<string> keys)
    {
        foreach (TreeNode node in nodes)
        {
            if (node.Tag is InspectorTag t && keys.Contains(t.Key))
                node.Expand();
            RestoreExpandedNodes(node.Nodes, keys);
        }
    }

    private bool CanAssignSelected(out FieldItemTag? fieldTag)
    {
        fieldTag = _dataTree.SelectedNode?.Tag as FieldItemTag;
        return fieldTag != null &&
               fieldTag.IsScriptField &&
               fieldTag.Entry.IsPPtr &&
               fieldTag.Backend != null &&
               fieldTag.Backend.CanEditReferences;
    }

    private void UpdateActionStates()
    {
        bool canAssign = CanAssignSelected(out var ft);
        bool hasValue = canAssign && ft!.Entry.Reference != null && ft.Entry.Reference.TargetPathId != 0;
        _assignBtn.Enabled = canAssign;
        _noneBtn.Enabled = hasValue;

        bool canOpen = false;
        if (_openInAssetSalad != null && _dataTree.SelectedNode?.Tag is InspectorTag tag)
            canOpen = tag.OpenDoc != null && tag.OpenPathId != 0;

        _openBtn.Enabled = canOpen;
        _selectBtn.Enabled = FindReferencedSceneObject() != null;

        UpdateDetailAndNotice(ft);
    }

    private void UpdateDetailAndNotice(FieldItemTag? ft)
    {
        var selectedTag = _dataTree.SelectedNode?.Tag as InspectorTag;
        _detailLabel.Text = selectedTag?.DetailText ?? (_obj != null
            ? $"{_obj.Name}: select a component or field to view its data."
            : "Select an object in the scene or hierarchy to inspect its data.");

        string? notice = _transientNotice;
        if (notice == null)
        {
            ScriptBackendStatus? backend = ft?.IsScriptField == true
                ? ft.Backend
                : (_dataTree.SelectedNode?.Tag as ComponentItemTag) is { IsScript: true } ct ? ct.Backend : null;

            if (backend != null && backend.Kind != ScriptBackendKind.Mono)
                notice = backend.StatusMessage;
        }

        _toolTip.SetLocalizedToolTip(_detailLabel, _detailLabel.Text);
        _noticeLabel.Text = notice ?? string.Empty;
        _noticeLabel.Visible = !string.IsNullOrEmpty(notice);
        UpdateNoticeVisuals();
    }

    private bool ActivateSelectedNode()
    {
        if (_dataTree.SelectedNode == null) return false;

        if (CanAssignSelected(out _))
        {
            BeginAssignDialog();
            return true;
        }

        if (_openBtn.Enabled && TryOpenSelectedTarget())
            return true;

        return false;
    }

    private bool TryOpenSelectedTarget()
    {
        if (_openInAssetSalad == null || _dataTree.SelectedNode?.Tag is not InspectorTag tag || tag.OpenDoc == null || tag.OpenPathId == 0)
            return false;

        _openInAssetSalad.Invoke(tag.OpenDoc, tag.OpenPathId);
        return true;
    }

    private void OpenSelectedItem() => TryOpenSelectedTarget();

    private (OpenAssetsDocument Doc, long GameObjectPathId)? GetSelectedGameObjectRef()
    {
        if (_dataTree.SelectedNode?.Tag is FieldItemTag { Entry.IsPPtr: true } ft)
        {
            var r = ft.Entry.Reference;
            if (r?.GameObjectDoc != null && r.GameObjectPathId != 0)
                return (r.GameObjectDoc, r.GameObjectPathId);
            if (r?.TargetDoc != null && string.Equals(r.TargetTypeName, "GameObject", StringComparison.Ordinal) && r.TargetPathId != 0)
                return (r.TargetDoc, r.TargetPathId);
        }
        return null;
    }

    private SceneRenderObject? FindReferencedSceneObject()
    {
        var goRef = GetSelectedGameObjectRef();
        var scene = _getScene();
        if (goRef == null || scene == null) return null;

        string goKey = $"{SceneViewerService.GetDocKey(goRef.Value.Doc)}#{goRef.Value.GameObjectPathId}";
        return scene.Objects.FirstOrDefault(o =>
            string.Equals($"{SceneViewerService.GetDocKey(o.SourceDoc)}#{o.GameObjectPathId}", goKey, StringComparison.OrdinalIgnoreCase));
    }

    private void SelectReferencedGameObject()
    {
        var match = FindReferencedSceneObject();
        if (match == null || _selectInScene == null) return;

        _selectInScene(match);
        _onStatusMessage?.Invoke($"Selected '{match.Name}' in scene.");
    }

    private string GetSelectedCopyText()
    {
        if (_dataTree.SelectedNode?.Tag is FieldItemTag ft)
            return ft.Entry.IsPPtr ? ft.Entry.FullValueText : ft.Entry.FullValueText;
        return _dataTree.SelectedNode?.Text ?? string.Empty;
    }

    private void BeginAssignDialog()
    {
        if (!CanAssignSelected(out var ft) || ft == null)
        {
            if (ft?.IsScriptField == true && ft.Backend != null && !ft.Backend.CanEditReferences)
            {
                _transientNotice = ft.Backend.StatusMessage;
                UpdateActionStates();
            }
            return;
        }

        _transientNotice = null;
        var scene = _getScene();
        using var dlg = new ScriptReferencePickerDialog(
            _service,
            scene?.Objects,
            _getOpenDocuments(),
            ft.Entry.FieldName,
            ft.Entry.ExpectedTypeName);

        var ownerForm = FindForm();
        if (dlg.ShowDialog(ownerForm) != DialogResult.OK || dlg.TargetDoc == null || dlg.TargetPathId == 0)
            return;

        ApplyReferenceToField(ft, dlg.TargetDoc, dlg.TargetPathId, $"Assigned '{dlg.SelectedCandidate?.Name}' to '{ft.Entry.FieldName}'. Press Ctrl+S to save.");
    }

    private void ClearSelectedReference()
    {
        if (!CanAssignSelected(out var ft) || ft == null)
            return;

        _transientNotice = null;
        ApplyReferenceToField(ft, null, 0, $"Cleared '{ft.Entry.FieldName}' to None. Press Ctrl+S to save.");
    }

    private void ApplyReferenceToField(FieldItemTag fieldTag, OpenAssetsDocument? targetDoc, long targetPathId, string successMessage)
    {
        if (!ScriptFieldService.TryAssignScriptPPtrReference(
                _service, fieldTag.OwnerDoc, fieldTag.OwnerPathId, fieldTag.Entry.PathIndices,
                targetDoc, targetPathId, out string? error))
        {
            _transientNotice = error ?? "Failed to update object reference.";
            _onStatusMessage?.Invoke($"Could not update '{fieldTag.Entry.FieldName}': {_transientNotice}");
            UpdateActionStates();
            return;
        }

        // Re-resolve the PPtr value from committed schema and update this node in place.
        var refreshed = RefreshSinglePPtrEntry(fieldTag);
        var node = _nodesByKey.TryGetValue(fieldTag.Key, out var n) ? n : _dataTree.SelectedNode;
        if (node != null && refreshed != null)
        {
            fieldTag.Entry = refreshed;
            fieldTag.OpenDoc = refreshed.Reference?.TargetDoc;
            fieldTag.OpenPathId = refreshed.Reference != null && refreshed.Reference.TargetDoc != null ? refreshed.Reference.TargetPathId : 0;
            fieldTag.DetailText = FormatFieldDetailText(refreshed, FindParentComponentTag(node) ?? fieldTag.AsComponentStub(), fieldTag.IsScriptField);
            node.Text = FormatFieldNodeText(refreshed);
            node.ToolTipText = BuildFieldToolTip(refreshed, fieldTag.IsScriptField);
        }

        _onDocumentModified(fieldTag.OwnerDoc);
        _onStatusMessage?.Invoke(successMessage);
        _transientNotice = null;
        UpdateActionStates();
    }

    private ScriptFieldEntry? RefreshSinglePPtrEntry(FieldItemTag fieldTag)
    {
        var root = _service.GetAssetBaseField(fieldTag.OwnerDoc, fieldTag.OwnerPathId);
        if (root == null) return null;

        AssetTypeValueField current = root;
        foreach (int idx in fieldTag.Entry.PathIndices)
        {
            if (current.Children == null || idx < 0 || idx >= current.Children.Count)
                return null;
            current = current.Children[idx];
        }

        if (!ScriptFieldService.IsPPtrField(current))
            return null;

        int fileId = current["m_FileID"].AsInt;
        long pathId = current["m_PathID"].AsLong;
        var target = ScriptFieldService.DescribePPtr(_service, fieldTag.OwnerDoc, fileId, pathId);
        return new ScriptFieldEntry
        {
            FieldName = fieldTag.Entry.FieldName,
            TypeName = fieldTag.Entry.TypeName,
            IsPPtr = true,
            ExpectedTypeName = fieldTag.Entry.ExpectedTypeName,
            PathIndices = fieldTag.Entry.PathIndices,
            ValueText = target.DisplayText,
            FullValueText = target.DisplayText,
            Reference = target
        };
    }

    private static ComponentItemTag? FindParentComponentTag(TreeNode node)
    {
        for (var p = node.Parent; p != null; p = p.Parent)
        {
            if (p.Tag is ComponentItemTag ct)
                return ct;
        }
        return null;
    }

    private void OnTreeDragEnterOrOver(object? sender, DragEventArgs e)
    {
        if (e.Data?.GetData(typeof(TreeNode)) is TreeNode src && src.Tag is SceneRenderObject)
        {
            var clientPt = _dataTree.PointToClient(new Point(e.X, e.Y));
            var targetNode = _dataTree.GetNodeAt(clientPt);
            if (targetNode != null && !ReferenceEquals(_dataTree.SelectedNode, targetNode) && targetNode.Tag is FieldItemTag)
                _dataTree.SelectedNode = targetNode;

            if (targetNode?.Tag is FieldItemTag ft && CanAssignFieldTag(ft))
                e.Effect = DragDropEffects.Copy;
            else
                e.Effect = DragDropEffects.None;
        }
        else
        {
            e.Effect = DragDropEffects.None;
        }
    }

    private bool CanAssignFieldTag(FieldItemTag ft)
        => ft.IsScriptField && ft.Entry.IsPPtr && ft.Backend != null && ft.Backend.CanEditReferences;

    private void OnTreeDragDrop(object? sender, DragEventArgs e)
    {
        if (e.Data?.GetData(typeof(TreeNode)) is not TreeNode src || src.Tag is not SceneRenderObject draggedObj)
            return;

        var clientPt = _dataTree.PointToClient(new Point(e.X, e.Y));
        var targetNode = _dataTree.GetNodeAt(clientPt);
        if (targetNode?.Tag is not FieldItemTag ft || !CanAssignFieldTag(ft))
            return;

        _dataTree.SelectedNode = targetNode;
        _transientNotice = null;

        if (!ScriptFieldService.ResolveGameObjectForExpectedType(
                _service, draggedObj.SourceDoc, draggedObj.GameObjectPathId, ft.Entry.ExpectedTypeName,
                out var resolvedDoc, out long resolvedPathId, out string? resolveError) || resolvedPathId == 0)
        {
            _transientNotice = resolveError ?? "Could not resolve matching component on dropped GameObject.";
            _onStatusMessage?.Invoke($"Cannot assign '{draggedObj.Name}': {_transientNotice}");
            UpdateActionStates();
            return;
        }

        ApplyReferenceToField(
            ft, resolvedDoc, resolvedPathId,
            $"Assigned '{draggedObj.Name}' to '{ft.Entry.FieldName}'. Press Ctrl+S to save.");
    }

    private class InspectorTag
    {
        public string Key { get; set; } = string.Empty;
        public string DetailText { get; set; } = string.Empty;
        public OpenAssetsDocument? OpenDoc { get; set; }
        public long OpenPathId { get; set; }
        public bool IsMuted { get; set; }
    }

    private sealed class ComponentItemTag : InspectorTag
    {
        public OpenAssetsDocument OwnerDoc { get; set; } = null!;
        public long OwnerPathId { get; set; }
        public string ComponentType { get; set; } = string.Empty;
        public string DisplayTitle { get; set; } = string.Empty;
        public bool IsScript { get; init; }
        public bool IsEnabled { get; init; } = true;
        public ScriptBackendStatus? Backend { get; set; }
        public bool ChildrenBuilt { get; set; }
        public Func<List<TreeNode>>? ChildrenBuilder { get; set; }
    }

    private sealed class FieldItemTag : InspectorTag
    {
        public OpenAssetsDocument OwnerDoc { get; set; } = null!;
        public long OwnerPathId { get; set; }
        public ScriptFieldEntry Entry { get; set; } = null!;
        public bool IsScriptField { get; init; }
        public ScriptBackendStatus? Backend { get; init; }
        public bool ChildrenBuilt { get; set; }
        public Func<List<TreeNode>>? ChildrenBuilder { get; set; }

        public ComponentItemTag AsComponentStub() => new()
        {
            DisplayTitle = OwnerDoc.FileName,
            ComponentType = "Component",
            OwnerDoc = OwnerDoc,
            OwnerPathId = OwnerPathId
        };
    }
}
