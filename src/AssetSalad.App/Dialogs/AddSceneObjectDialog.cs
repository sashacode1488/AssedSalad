using AssetSalad.App.Controls;
using AssetSalad.App.Services;
using AssetSalad.Core.Models;
using AssetSalad.Core.Services;

namespace AssetSalad.App.Dialogs;

internal enum SpawnPlacementMode
{
    InFrontOfCamera,
    ClickedPoint,
    WorldOrigin,
    AtSelectedObject
}

internal sealed class AddSceneObjectDialog : Form
{
    private readonly List<SceneMeshChoice> _allMeshes;
    private readonly List<SceneMaterialChoice> _allMaterials;
    private readonly List<OpenAssetsDocument> _sceneDocs;
    private readonly List<SpawnPlacementMode> _placementModes = new();
    private readonly SceneMaterialChoice? _selectedObjectMaterial;

    private readonly TextBox _nameBox;
    private readonly ComboBox _targetSceneBox;
    private readonly TextBox _meshSearchBox;
    private readonly ListBox _meshList;
    private readonly Label _meshCountLabel;
    private readonly TextBox _matSearchBox;
    private readonly ListBox _matList;
    private readonly Label _matCountLabel;
    private readonly Button _useSelectedMatBtn;
    private readonly ComboBox _placementBox;
    private readonly ComboBox _colliderBox;
    private readonly CheckBox _addRigidbodyCheck;
    private readonly Label _validationLabel;
    private readonly Button _createBtn;
    private readonly Button _cancelBtn;

    private bool _suppressNameChanged;
    private bool _nameManuallyEdited;
    private SceneMeshChoice? _chosenMesh;
    private SceneMaterialChoice? _chosenMaterial;

    public string ObjectName => _nameBox.Text.Trim();
    public OpenAssetsDocument TargetSceneDoc => _sceneDocs[Math.Clamp(_targetSceneBox.SelectedIndex, 0, Math.Max(0, _sceneDocs.Count - 1))];
    public SceneMeshChoice? SelectedMesh => _chosenMesh;
    public SceneMaterialChoice? SelectedMaterial => _chosenMaterial;
    public SpawnPlacementMode PlacementMode => _placementModes[Math.Clamp(_placementBox.SelectedIndex, 0, Math.Max(0, _placementModes.Count - 1))];
    public EssentialComponentKind? SelectedColliderKind => _colliderBox.SelectedIndex switch
    {
        0 => EssentialComponentKind.BoxCollider,
        1 => EssentialComponentKind.MeshCollider,
        2 => EssentialComponentKind.MeshCollider,
        3 => EssentialComponentKind.SphereCollider,
        4 => EssentialComponentKind.CapsuleCollider,
        _ => null
    };
    public bool MeshColliderConvex => _colliderBox.SelectedIndex == 2;
    public bool AddRigidbody => _addRigidbodyCheck.Checked;

    public AddSceneObjectDialog(
        IReadOnlyList<OpenAssetsDocument> writableSceneDocs,
        OpenAssetsDocument? defaultSceneDoc,
        IReadOnlyList<SceneMeshChoice> meshes,
        IReadOnlyList<SceneMaterialChoice> materials,
        SceneMaterialChoice? selectedObjectMaterial,
        bool hasClickedPoint,
        bool hasSelectedObject)
    {
        _sceneDocs = writableSceneDocs.ToList();
        _allMeshes = meshes.ToList();
        _allMaterials = materials.ToList();
        _selectedObjectMaterial = selectedObjectMaterial;

        Text = "Add New 3D Object";
        FormBorderStyle = FormBorderStyle.FixedDialog;
        StartPosition = FormStartPosition.CenterParent;
        MinimizeBox = false;
        MaximizeBox = false;
        ShowInTaskbar = false;
        ClientSize = new Size(680, 570);
        Font = new Font("Segoe UI", 9.0F);
        KeyPreview = true;
        Icon = IconHelper.LoadAppIcon();

        var root = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 1,
            RowCount = 6,
            Padding = new Padding(12)
        };
        root.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
        root.RowStyles.Add(new RowStyle(SizeType.Absolute, 58F));  // Name + Target Scene
        root.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));  // Mesh / Material columns
        root.RowStyles.Add(new RowStyle(SizeType.Absolute, 56F));  // Spawn placement + quick mat button
        root.RowStyles.Add(new RowStyle(SizeType.Absolute, 52F));  // Collider + Rigidbody
        root.RowStyles.Add(new RowStyle(SizeType.Absolute, 24F));  // Validation text
        root.RowStyles.Add(new RowStyle(SizeType.Absolute, 36F));  // Buttons

        // Row 0: Object Name + Target Scene
        var topRow = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 2,
            RowCount = 2,
            Margin = new Padding(0, 0, 0, 8)
        };
        topRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 55F));
        topRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 45F));
        topRow.RowStyles.Add(new RowStyle(SizeType.Absolute, 20F));
        topRow.RowStyles.Add(new RowStyle(SizeType.Absolute, 28F));

        topRow.Controls.Add(new Label { Text = "Object Name:", Dock = DockStyle.Fill, TextAlign = ContentAlignment.BottomLeft, Margin = new Padding(0, 0, 8, 2) }, 0, 0);
        topRow.Controls.Add(new Label { Text = "Target Scene File:", Dock = DockStyle.Fill, TextAlign = ContentAlignment.BottomLeft, Margin = new Padding(8, 0, 0, 2) }, 1, 0);

        _nameBox = new TextBox
        {
            Text = "Cube",
            Dock = DockStyle.Fill,
            Margin = new Padding(0, 0, 8, 0),
            TabIndex = 0
        };
        _nameBox.TextChanged += (_, _) =>
        {
            if (!_suppressNameChanged)
                _nameManuallyEdited = true;
            UpdateValidationState();
        };

        _targetSceneBox = new ComboBox
        {
            DropDownStyle = ComboBoxStyle.DropDownList,
            Dock = DockStyle.Fill,
            Margin = new Padding(8, 0, 0, 0),
            TabIndex = 1
        };
        int defaultSceneIdx = 0;
        for (int i = 0; i < _sceneDocs.Count; i++)
        {
            var d = _sceneDocs[i];
            string label = string.IsNullOrEmpty(d.BundleEntryName) ? d.FileName : Path.GetFileName(d.BundleEntryName);
            _targetSceneBox.Items.Add(label);
            if (defaultSceneDoc != null && string.Equals(SceneViewerService.GetDocKey(d), SceneViewerService.GetDocKey(defaultSceneDoc), StringComparison.OrdinalIgnoreCase))
                defaultSceneIdx = i;
        }
        if (_targetSceneBox.Items.Count > 0)
            _targetSceneBox.SelectedIndex = defaultSceneIdx;

        topRow.Controls.Add(_nameBox, 0, 1);
        topRow.Controls.Add(_targetSceneBox, 1, 1);

        // Row 1: Mesh (Required) | Material (Required)
        var pickers = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 2,
            RowCount = 1,
            Margin = new Padding(0, 0, 0, 8)
        };
        pickers.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50F));
        pickers.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50F));
        pickers.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));

        // Mesh Column
        var meshCol = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 1,
            RowCount = 3,
            Margin = new Padding(0, 0, 8, 0)
        };
        meshCol.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
        meshCol.RowStyles.Add(new RowStyle(SizeType.Absolute, 22F));
        meshCol.RowStyles.Add(new RowStyle(SizeType.Absolute, 28F));
        meshCol.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));

        var meshHeader = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 1, Margin = new Padding(0) };
        meshHeader.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
        meshHeader.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        meshHeader.Controls.Add(new Label
        {
            Text = "Mesh (Required)",
            Font = new Font("Segoe UI", 9.0F, FontStyle.Bold),
            Dock = DockStyle.Fill,
            TextAlign = ContentAlignment.MiddleLeft
        }, 0, 0);
        _meshCountLabel = new Label
        {
            Tag = "MutedLabel",
            AutoSize = true,
            Anchor = AnchorStyles.Right,
            TextAlign = ContentAlignment.MiddleRight
        };
        meshHeader.Controls.Add(_meshCountLabel, 1, 0);

        _meshSearchBox = new TextBox
        {
            Dock = DockStyle.Fill,
            PlaceholderText = "Search meshes...",
            Margin = new Padding(0, 2, 0, 4),
            TabIndex = 2
        };
        _meshSearchBox.TextChanged += (_, _) => PopulateMeshes(_meshSearchBox.Text);

        _meshList = new ListBox
        {
            Dock = DockStyle.Fill,
            IntegralHeight = false,
            HorizontalScrollbar = true,
            TabIndex = 3
        };
        _meshList.SelectedIndexChanged += (_, _) =>
        {
            if (_meshList.SelectedItem is MeshItem mi)
            {
                _chosenMesh = mi.Choice;
                if (!_nameManuallyEdited)
                {
                    _suppressNameChanged = true;
                    _nameBox.Text = mi.Choice.MeshName;
                    _suppressNameChanged = false;
                }
            }
            else
            {
                _chosenMesh = null;
            }
            UpdateValidationState();
        };

        meshCol.Controls.Add(meshHeader, 0, 0);
        meshCol.Controls.Add(_meshSearchBox, 0, 1);
        meshCol.Controls.Add(_meshList, 0, 2);

        // Material Column
        var matCol = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 1,
            RowCount = 3,
            Margin = new Padding(8, 0, 0, 0)
        };
        matCol.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
        matCol.RowStyles.Add(new RowStyle(SizeType.Absolute, 22F));
        matCol.RowStyles.Add(new RowStyle(SizeType.Absolute, 28F));
        matCol.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));

        var matHeader = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 1, Margin = new Padding(0) };
        matHeader.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
        matHeader.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        matHeader.Controls.Add(new Label
        {
            Text = "Material (Required)",
            Font = new Font("Segoe UI", 9.0F, FontStyle.Bold),
            Dock = DockStyle.Fill,
            TextAlign = ContentAlignment.MiddleLeft
        }, 0, 0);
        _matCountLabel = new Label
        {
            Tag = "MutedLabel",
            AutoSize = true,
            Anchor = AnchorStyles.Right,
            TextAlign = ContentAlignment.MiddleRight
        };
        matHeader.Controls.Add(_matCountLabel, 1, 0);

        _matSearchBox = new TextBox
        {
            Dock = DockStyle.Fill,
            PlaceholderText = "Search materials...",
            Margin = new Padding(0, 2, 0, 4),
            TabIndex = 4
        };
        _matSearchBox.TextChanged += (_, _) => PopulateMaterials(_matSearchBox.Text);

        _matList = new ListBox
        {
            Dock = DockStyle.Fill,
            IntegralHeight = false,
            HorizontalScrollbar = true,
            TabIndex = 5
        };
        _matList.SelectedIndexChanged += (_, _) =>
        {
            _chosenMaterial = (_matList.SelectedItem as MatItem)?.Choice;
            UpdateValidationState();
        };
        _matList.DoubleClick += (_, _) =>
        {
            if (_createBtn != null && _createBtn.Enabled)
            {
                DialogResult = DialogResult.OK;
                Close();
            }
        };

        matCol.Controls.Add(matHeader, 0, 0);
        matCol.Controls.Add(_matSearchBox, 0, 1);
        matCol.Controls.Add(_matList, 0, 2);

        pickers.Controls.Add(meshCol, 0, 0);
        pickers.Controls.Add(matCol, 1, 0);

        // Row 2: Spawn Placement + Use Selected Object's Material
        var placementRow = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 2,
            RowCount = 2,
            Margin = new Padding(0, 0, 0, 4)
        };
        placementRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50F));
        placementRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50F));
        placementRow.RowStyles.Add(new RowStyle(SizeType.Absolute, 20F));
        placementRow.RowStyles.Add(new RowStyle(SizeType.Absolute, 30F));

        placementRow.Controls.Add(new Label { Text = "Spawn Position:", Dock = DockStyle.Fill, TextAlign = ContentAlignment.BottomLeft, Margin = new Padding(0, 0, 8, 2) }, 0, 0);
        placementRow.Controls.Add(new Label { Text = "", Dock = DockStyle.Fill }, 1, 0);

        _placementBox = new ComboBox
        {
            DropDownStyle = ComboBoxStyle.DropDownList,
            Dock = DockStyle.Fill,
            Margin = new Padding(0, 2, 8, 0),
            TabIndex = 6
        };
        if (hasClickedPoint)
        {
            _placementBox.Items.Add("At clicked 3D point");
            _placementModes.Add(SpawnPlacementMode.ClickedPoint);
        }
        _placementBox.Items.Add("In front of camera");
        _placementModes.Add(SpawnPlacementMode.InFrontOfCamera);
        _placementBox.Items.Add("World origin (0, 0, 0)");
        _placementModes.Add(SpawnPlacementMode.WorldOrigin);
        if (hasSelectedObject)
        {
            _placementBox.Items.Add("At selected object");
            _placementModes.Add(SpawnPlacementMode.AtSelectedObject);
        }
        _placementBox.SelectedIndex = 0;

        _useSelectedMatBtn = new Button
        {
            Text = "Use Selected Object's Material",
            Dock = DockStyle.Fill,
            Margin = new Padding(8, 2, 0, 2),
            Enabled = _selectedObjectMaterial != null,
            TabIndex = 7
        };
        _useSelectedMatBtn.Click += (_, _) =>
        {
            if (_selectedObjectMaterial == null)
                return;
            _matSearchBox.Clear();
            for (int i = 0; i < _matList.Items.Count; i++)
            {
                if (_matList.Items[i] is MatItem mi &&
                    mi.Choice.PathId == _selectedObjectMaterial.PathId &&
                    ReferenceEquals(mi.Choice.Doc, _selectedObjectMaterial.Doc))
                {
                    _matList.SelectedIndex = i;
                    break;
                }
            }
        };

        placementRow.Controls.Add(_placementBox, 0, 1);
        placementRow.Controls.Add(_useSelectedMatBtn, 1, 1);

        // Row 3: Physics & Collider defaults
        var physicsRow = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 2,
            RowCount = 2,
            Margin = new Padding(0, 0, 0, 4)
        };
        physicsRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50F));
        physicsRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50F));
        physicsRow.RowStyles.Add(new RowStyle(SizeType.Absolute, 18F));
        physicsRow.RowStyles.Add(new RowStyle(SizeType.Absolute, 28F));

        physicsRow.Controls.Add(new Label { Text = "Collider:", Dock = DockStyle.Fill, TextAlign = ContentAlignment.BottomLeft, Margin = new Padding(0, 0, 8, 2) }, 0, 0);
        physicsRow.Controls.Add(new Label { Text = "Physics:", Dock = DockStyle.Fill, TextAlign = ContentAlignment.BottomLeft, Margin = new Padding(8, 0, 0, 2) }, 1, 0);

        _colliderBox = new ComboBox
        {
            DropDownStyle = ComboBoxStyle.DropDownList,
            Dock = DockStyle.Fill,
            Margin = new Padding(0, 2, 8, 0),
            TabIndex = 7
        };
        _colliderBox.Items.AddRange(new object[]
        {
            "BoxCollider (Auto-fit)",
            "MeshCollider",
            "MeshCollider (Convex)",
            "SphereCollider (Auto-fit)",
            "CapsuleCollider (Auto-fit)",
            "None (No Collider)"
        });
        _colliderBox.SelectedIndex = 0;

        _addRigidbodyCheck = new CheckBox
        {
            Text = "Add Rigidbody (Gravity / Physics)",
            Dock = DockStyle.Fill,
            Checked = false,
            Margin = new Padding(8, 4, 0, 0),
            TabIndex = 8
        };

        physicsRow.Controls.Add(_colliderBox, 0, 1);
        physicsRow.Controls.Add(_addRigidbodyCheck, 1, 1);

        // Row 4: Validation message
        _validationLabel = new Label
        {
            Dock = DockStyle.Fill,
            TextAlign = ContentAlignment.MiddleLeft,
            Margin = new Padding(0)
        };

        // Row 5: Action buttons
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
            Width = 96,
            Height = 29,
            DialogResult = DialogResult.Cancel,
            Margin = new Padding(8, 0, 0, 0),
            TabIndex = 10
        };
        _createBtn = new Button
        {
            Text = "Create Object",
            Width = 122,
            Height = 29,
            DialogResult = DialogResult.OK,
            Tag = "PrimaryAccent",
            Enabled = false,
            Margin = new Padding(0),
            TabIndex = 9
        };

        btnBar.Controls.Add(_cancelBtn);
        btnBar.Controls.Add(_createBtn);

        root.Controls.Add(topRow, 0, 0);
        root.Controls.Add(pickers, 0, 1);
        root.Controls.Add(placementRow, 0, 2);
        root.Controls.Add(physicsRow, 0, 3);
        root.Controls.Add(_validationLabel, 0, 4);
        root.Controls.Add(btnBar, 0, 5);
        Controls.Add(root);

        AcceptButton = _createBtn;
        CancelButton = _cancelBtn;

        PopulateMeshes(string.Empty);
        PopulateMaterials(string.Empty);
        ThemeManager.ApplyTheme(this);
        UpdateValidationState();
    }

    private void PopulateMeshes(string query)
    {
        string q = query.Trim();
        var prev = _chosenMesh;
        _meshList.BeginUpdate();
        try
        {
            _meshList.Items.Clear();
            int restoreIdx = -1;
            foreach (var m in _allMeshes)
            {
                if (q.Length > 0 && !m.Label.Contains(q, StringComparison.OrdinalIgnoreCase))
                    continue;
                int idx = _meshList.Items.Add(new MeshItem(m));
                if (prev != null &&
                    prev.IsBuiltInCube == m.IsBuiltInCube &&
                    prev.PathId == m.PathId &&
                    ReferenceEquals(prev.Doc, m.Doc))
                {
                    restoreIdx = idx;
                }
            }

            if (restoreIdx >= 0)
                _meshList.SelectedIndex = restoreIdx;
            else if (_meshList.Items.Count > 0 && q.Length == 0)
                _meshList.SelectedIndex = 0; // Default to Built-in Cube
            else if (_meshList.Items.Count == 1)
                _meshList.SelectedIndex = 0;
            else
                _chosenMesh = null;

            _meshCountLabel.Text = $"{_meshList.Items.Count}";
        }
        finally
        {
            _meshList.EndUpdate();
        }
        UpdateValidationState();
    }

    private void PopulateMaterials(string query)
    {
        string q = query.Trim();
        var prev = _chosenMaterial;
        _matList.BeginUpdate();
        try
        {
            _matList.Items.Clear();
            int restoreIdx = -1;
            foreach (var m in _allMaterials)
            {
                if (q.Length > 0 && !m.Label.Contains(q, StringComparison.OrdinalIgnoreCase))
                    continue;
                int idx = _matList.Items.Add(new MatItem(m));
                if (prev != null &&
                    prev.PathId == m.PathId &&
                    ReferenceEquals(prev.Doc, m.Doc))
                {
                    restoreIdx = idx;
                }
            }

            if (restoreIdx >= 0)
                _matList.SelectedIndex = restoreIdx;
            else
                _matList.SelectedIndex = -1; // Require explicit material choice

            _matCountLabel.Text = $"{_matList.Items.Count}";
        }
        finally
        {
            _matList.EndUpdate();
        }
        UpdateValidationState();
    }

    private void UpdateValidationState()
    {
        var p = ThemeManager.Palette;
        if (_sceneDocs.Count == 0)
        {
            _createBtn.Enabled = false;
            _validationLabel.ForeColor = p.NoticeText;
            _validationLabel.Text = "No target scene file is open.";
            return;
        }
        if (_allMaterials.Count == 0)
        {
            _createBtn.Enabled = false;
            _validationLabel.ForeColor = p.NoticeText;
            _validationLabel.Text = "No Material assets found. Open sharedassets or resources first.";
            return;
        }
        if (string.IsNullOrWhiteSpace(_nameBox.Text))
        {
            _createBtn.Enabled = false;
            _validationLabel.ForeColor = p.NoticeText;
            _validationLabel.Text = "Enter an object name.";
            return;
        }
        if (_chosenMesh == null || _chosenMaterial == null)
        {
            _createBtn.Enabled = false;
            _validationLabel.ForeColor = p.NoticeText;
            _validationLabel.Text = _chosenMesh == null && _chosenMaterial == null
                ? "Select both a Mesh and a Material to add the object."
                : (_chosenMesh == null ? "Select a Mesh." : "Select a Material to enable Create Object.");
            return;
        }

        _createBtn.Enabled = true;
        _validationLabel.ForeColor = p.MutedText;
        _validationLabel.Text = $"Ready: {_chosenMesh.MeshName} + {_chosenMaterial.MaterialName}";
    }

    internal void SelectMaterialIndexForPreview(int index)
    {
        if (index >= -1 && index < _matList.Items.Count)
            _matList.SelectedIndex = index;
    }

    private sealed record MeshItem(SceneMeshChoice Choice)
    {
        public override string ToString() => Choice.Label;
    }

    private sealed record MatItem(SceneMaterialChoice Choice)
    {
        public override string ToString() => Choice.Label;
    }
}
