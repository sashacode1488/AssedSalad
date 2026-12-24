using System.Globalization;
using System.Numerics;
using AssetSalad.App.Controls;
using AssetSalad.App.Services;
using AssetSalad.Core.Models;
using AssetSalad.Core.Services;

namespace AssetSalad.App.Dialogs;

internal sealed class AddComponentDialog : Form
{
    private static readonly EssentialComponentKind[] Kinds =
    {
        EssentialComponentKind.BoxCollider,
        EssentialComponentKind.SphereCollider,
        EssentialComponentKind.CapsuleCollider,
        EssentialComponentKind.MeshCollider,
        EssentialComponentKind.Rigidbody,
        EssentialComponentKind.BoxCollider2D,
        EssentialComponentKind.CircleCollider2D,
        EssentialComponentKind.Rigidbody2D
    };

    private readonly AssetsFileService _service;
    private readonly OpenAssetsDocument _goDoc;
    private readonly long _goPathId;
    private readonly SceneRenderObject? _sceneObj;
    private readonly SaladSceneData? _scene;
    private readonly bool _hasRb3d;
    private readonly bool _hasRb2d;

    private readonly ListBox _kindList;
    private readonly Label _descLabel;
    private readonly Panel _propsHost;
    private readonly Label _validationLabel;
    private readonly Button _addBtn;
    private readonly Button _cancelBtn;

    private EssentialComponentKind _selectedKind = EssentialComponentKind.BoxCollider;
    private AddComponentOptions _options = new();

    // Dynamic property controls
    private CheckBox? _triggerCheck;
    private CheckBox? _convexCheck;
    private TextBox? _centerX, _centerY, _centerZ;
    private TextBox? _sizeX, _sizeY, _sizeZ;
    private TextBox? _radiusBox, _heightBox;
    private ComboBox? _directionBox;
    private TextBox? _massBox, _dragBox, _angDragBox, _gravityScaleBox;
    private CheckBox? _useGravityCheck, _kinematicCheck, _freezeRX, _freezeRY, _freezeRZ;
    private ComboBox? _collisionDetBox, _bodyType2DBox;

    public EssentialComponentKind SelectedKind => _selectedKind;
    public AddComponentOptions ConfiguredOptions => _options;

    public AddComponentDialog(
        AssetsFileService service,
        OpenAssetsDocument goDoc,
        long goPathId,
        string objectName,
        SceneRenderObject? sceneObj = null,
        SaladSceneData? scene = null)
    {
        _service = service;
        _goDoc = goDoc;
        _goPathId = goPathId;
        _sceneObj = sceneObj;
        _scene = scene;

        var existing = ComponentEditService.GetAttachedComponents(service, goDoc, goPathId, onlyCollidersAndPhysics: true);
        _hasRb3d = existing.Any(c => string.Equals(c.TypeName, "Rigidbody", StringComparison.OrdinalIgnoreCase));
        _hasRb2d = existing.Any(c => string.Equals(c.TypeName, "Rigidbody2D", StringComparison.OrdinalIgnoreCase));

        Text = $"Add Component - {objectName}";
        FormBorderStyle = FormBorderStyle.FixedDialog;
        StartPosition = FormStartPosition.CenterParent;
        MinimizeBox = false;
        MaximizeBox = false;
        ShowInTaskbar = false;
        ClientSize = new Size(560, 440);
        Font = new Font("Segoe UI", 9.0F);
        KeyPreview = true;
        Icon = IconHelper.LoadAppIcon();

        var root = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 1,
            RowCount = 3,
            Padding = new Padding(12)
        };
        root.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
        root.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));
        root.RowStyles.Add(new RowStyle(SizeType.Absolute, 24F));
        root.RowStyles.Add(new RowStyle(SizeType.Absolute, 36F));

        var split = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 2,
            RowCount = 1,
            Margin = new Padding(0, 0, 0, 6)
        };
        split.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 200F));
        split.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
        split.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));

        var leftCol = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 1,
            RowCount = 2,
            Margin = new Padding(0, 0, 10, 0)
        };
        leftCol.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
        leftCol.RowStyles.Add(new RowStyle(SizeType.Absolute, 22F));
        leftCol.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));
        leftCol.Controls.Add(new Label
        {
            Text = "Collider / Physics",
            Font = new Font("Segoe UI", 9.0F, FontStyle.Bold),
            Dock = DockStyle.Fill,
            TextAlign = ContentAlignment.MiddleLeft
        }, 0, 0);

        _kindList = new ListBox
        {
            Dock = DockStyle.Fill,
            IntegralHeight = false,
            TabIndex = 0
        };
        foreach (var k in Kinds)
            _kindList.Items.Add(ComponentEditService.GetDisplayName(k));
        _kindList.SelectedIndexChanged += (_, _) =>
        {
            if (_kindList.SelectedIndex >= 0 && _kindList.SelectedIndex < Kinds.Length)
            {
                _selectedKind = Kinds[_kindList.SelectedIndex];
                RebuildOptionsPanel();
            }
        };
        leftCol.Controls.Add(_kindList, 0, 1);

        var rightCol = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 1,
            RowCount = 2,
            Margin = new Padding(0)
        };
        rightCol.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
        rightCol.RowStyles.Add(new RowStyle(SizeType.Absolute, 40F));
        rightCol.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));

        _descLabel = new Label
        {
            Dock = DockStyle.Fill,
            Tag = "MutedLabel",
            TextAlign = ContentAlignment.MiddleLeft,
            Margin = new Padding(0, 0, 0, 6)
        };

        _propsHost = new Panel
        {
            Dock = DockStyle.Fill,
            BorderStyle = BorderStyle.FixedSingle,
            Padding = new Padding(10),
            AutoScroll = true
        };

        rightCol.Controls.Add(_descLabel, 0, 0);
        rightCol.Controls.Add(_propsHost, 0, 1);

        split.Controls.Add(leftCol, 0, 0);
        split.Controls.Add(rightCol, 1, 0);

        _validationLabel = new Label
        {
            Dock = DockStyle.Fill,
            TextAlign = ContentAlignment.MiddleLeft,
            Margin = new Padding(0)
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
        _addBtn = new Button
        {
            Text = "Add Component",
            Width = 128,
            Height = 29,
            Tag = "PrimaryAccent",
            Margin = new Padding(0),
            TabIndex = 2
        };
        _addBtn.Click += (_, _) =>
        {
            if (TryReadOptionsFromUI(out string? err))
            {
                DialogResult = DialogResult.OK;
                Close();
            }
            else
            {
                _validationLabel.ForeColor = ThemeManager.Palette.NoticeText;
                _validationLabel.Text = err ?? "Invalid component values.";
            }
        };
        btnBar.Controls.Add(_cancelBtn);
        btnBar.Controls.Add(_addBtn);

        root.Controls.Add(split, 0, 0);
        root.Controls.Add(_validationLabel, 0, 1);
        root.Controls.Add(btnBar, 0, 2);
        Controls.Add(root);

        AcceptButton = _addBtn;
        CancelButton = _cancelBtn;

        _kindList.SelectedIndex = 0;
        ThemeManager.ApplyTheme(this);
        UpdateValidationBanner();
    }

    private void RebuildOptionsPanel()
    {
        _triggerCheck = null;
        _convexCheck = null;
        _centerX = _centerY = _centerZ = null;
        _sizeX = _sizeY = _sizeZ = null;
        _radiusBox = _heightBox = null;
        _directionBox = null;
        _massBox = _dragBox = _angDragBox = _gravityScaleBox = null;
        _useGravityCheck = _kinematicCheck = _freezeRX = _freezeRY = _freezeRZ = null;
        _collisionDetBox = _bodyType2DBox = null;

        _options = ComponentEditService.BuildDefaultOptions(_service, _goDoc, _goPathId, _selectedKind, _sceneObj, _scene);
        _descLabel.Text = ComponentEditService.GetDescription(_selectedKind);

        _propsHost.SuspendLayout();
        _propsHost.Controls.Clear();

        var grid = new TableLayoutPanel
        {
            Dock = DockStyle.Top,
            AutoSize = true,
            ColumnCount = 4,
            Margin = new Padding(0)
        };
        grid.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 112F));
        grid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 33.33F));
        grid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 33.33F));
        grid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 33.34F));

        int row = 0;
        switch (_selectedKind)
        {
            case EssentialComponentKind.BoxCollider:
                _triggerCheck = AddCheckRow(grid, ref row, "Is Trigger", _options.IsTrigger);
                AddVec3Row(grid, ref row, "Center (X,Y,Z)", _options.Center, out _centerX, out _centerY, out _centerZ);
                AddVec3Row(grid, ref row, "Size (X,Y,Z)", _options.Size, out _sizeX, out _sizeY, out _sizeZ);
                AddAutoFitButtonRow(grid, ref row);
                break;

            case EssentialComponentKind.SphereCollider:
                _triggerCheck = AddCheckRow(grid, ref row, "Is Trigger", _options.IsTrigger);
                AddVec3Row(grid, ref row, "Center (X,Y,Z)", _options.Center, out _centerX, out _centerY, out _centerZ);
                _radiusBox = AddSingleFloatRow(grid, ref row, "Radius", _options.Radius);
                AddAutoFitButtonRow(grid, ref row);
                break;

            case EssentialComponentKind.CapsuleCollider:
                _triggerCheck = AddCheckRow(grid, ref row, "Is Trigger", _options.IsTrigger);
                AddVec3Row(grid, ref row, "Center (X,Y,Z)", _options.Center, out _centerX, out _centerY, out _centerZ);
                _radiusBox = AddSingleFloatRow(grid, ref row, "Radius", _options.Radius);
                _heightBox = AddSingleFloatRow(grid, ref row, "Height", _options.Height);
                _directionBox = AddComboRow(grid, ref row, "Direction", new[] { "X-Axis", "Y-Axis", "Z-Axis" }, _options.Direction);
                AddAutoFitButtonRow(grid, ref row);
                break;

            case EssentialComponentKind.MeshCollider:
                _triggerCheck = AddCheckRow(grid, ref row, "Is Trigger", _options.IsTrigger);
                _convexCheck = AddCheckRow(grid, ref row, "Convex (required for Trigger / dynamic Rigidbody)", _options.Convex);
                var note = new Label
                {
                    Text = "MeshCollider links automatically to this GameObject's MeshFilter/SkinnedMeshRenderer mesh.",
                    Tag = "MutedLabel",
                    AutoSize = true,
                    MaximumSize = new Size(300, 0),
                    Margin = new Padding(0, 8, 0, 0)
                };
                grid.SetColumnSpan(note, 4);
                grid.Controls.Add(note, 0, row++);
                break;

            case EssentialComponentKind.Rigidbody:
                _massBox = AddSingleFloatRow(grid, ref row, "Mass", _options.Mass);
                _dragBox = AddSingleFloatRow(grid, ref row, "Drag", _options.Drag);
                _angDragBox = AddSingleFloatRow(grid, ref row, "Angular Drag", _options.AngularDrag);
                _useGravityCheck = AddCheckRow(grid, ref row, "Use Gravity", _options.UseGravity);
                _kinematicCheck = AddCheckRow(grid, ref row, "Is Kinematic", _options.IsKinematic);
                _collisionDetBox = AddComboRow(grid, ref row, "Collision Det.", new[] { "Discrete", "Continuous", "Continuous Dynamic" }, _options.CollisionDetection);
                AddFreezeRotationRow(grid, ref row, out _freezeRX, out _freezeRY, out _freezeRZ);
                break;

            case EssentialComponentKind.BoxCollider2D:
                _triggerCheck = AddCheckRow(grid, ref row, "Is Trigger", _options.IsTrigger);
                AddVec2Row(grid, ref row, "Offset (X,Y)", _options.Center.X, _options.Center.Y, out _centerX, out _centerY);
                AddVec2Row(grid, ref row, "Size (X,Y)", _options.Size.X, _options.Size.Y, out _sizeX, out _sizeY);
                AddAutoFitButtonRow(grid, ref row);
                break;

            case EssentialComponentKind.CircleCollider2D:
                _triggerCheck = AddCheckRow(grid, ref row, "Is Trigger", _options.IsTrigger);
                AddVec2Row(grid, ref row, "Offset (X,Y)", _options.Center.X, _options.Center.Y, out _centerX, out _centerY);
                _radiusBox = AddSingleFloatRow(grid, ref row, "Radius", _options.Radius);
                AddAutoFitButtonRow(grid, ref row);
                break;

            case EssentialComponentKind.Rigidbody2D:
                _bodyType2DBox = AddComboRow(grid, ref row, "Body Type", new[] { "Dynamic", "Kinematic", "Static" }, _options.BodyType2D);
                _massBox = AddSingleFloatRow(grid, ref row, "Mass", _options.Mass);
                _dragBox = AddSingleFloatRow(grid, ref row, "Linear Drag", _options.Drag);
                _angDragBox = AddSingleFloatRow(grid, ref row, "Angular Drag", _options.AngularDrag);
                _gravityScaleBox = AddSingleFloatRow(grid, ref row, "Gravity Scale", _options.GravityScale2D);
                _freezeRZ = AddCheckRow(grid, ref row, "Freeze Rotation Z", _options.FreezeRotationZ);
                break;
        }

        _propsHost.Controls.Add(grid);
        _propsHost.ResumeLayout();
        ThemeManager.ApplyTheme(_propsHost);
        UpdateValidationBanner();
    }

    private void UpdateValidationBanner()
    {
        var p = ThemeManager.Palette;
        if (_selectedKind == EssentialComponentKind.Rigidbody && (_hasRb3d || _hasRb2d))
        {
            _addBtn.Enabled = false;
            _validationLabel.ForeColor = p.NoticeText;
            _validationLabel.Text = _hasRb3d
                ? "This GameObject already has a Rigidbody."
                : "Cannot add 3D Rigidbody when Rigidbody2D is attached.";
            return;
        }
        if (_selectedKind == EssentialComponentKind.Rigidbody2D && (_hasRb2d || _hasRb3d))
        {
            _addBtn.Enabled = false;
            _validationLabel.ForeColor = p.NoticeText;
            _validationLabel.Text = _hasRb2d
                ? "This GameObject already has a Rigidbody2D."
                : "Cannot add Rigidbody2D when 3D Rigidbody is attached.";
            return;
        }

        _addBtn.Enabled = true;
        _validationLabel.ForeColor = p.MutedText;
        _validationLabel.Text = $"Ready to add {ComponentEditService.GetDisplayName(_selectedKind)}.";
    }

    private void AddAutoFitButtonRow(TableLayoutPanel grid, ref int row)
    {
        var btn = new Button
        {
            Text = "Auto-Fit to Mesh Bounds",
            AutoSize = true,
            Padding = new Padding(8, 2, 8, 2),
            Margin = new Padding(0, 8, 0, 0)
        };
        btn.Click += (_, _) =>
        {
            var fit = ComponentEditService.BuildDefaultOptions(_service, _goDoc, _goPathId, _selectedKind, _sceneObj, _scene);
            if (_centerX != null) _centerX.Text = Fmt(fit.Center.X);
            if (_centerY != null) _centerY.Text = Fmt(fit.Center.Y);
            if (_centerZ != null) _centerZ.Text = Fmt(fit.Center.Z);
            if (_sizeX != null) _sizeX.Text = Fmt(fit.Size.X);
            if (_sizeY != null) _sizeY.Text = Fmt(fit.Size.Y);
            if (_sizeZ != null) _sizeZ.Text = Fmt(fit.Size.Z);
            if (_radiusBox != null) _radiusBox.Text = Fmt(fit.Radius);
            if (_heightBox != null) _heightBox.Text = Fmt(fit.Height);
            if (_directionBox != null) _directionBox.SelectedIndex = Math.Clamp(fit.Direction, 0, 2);
        };
        grid.SetColumnSpan(btn, 4);
        grid.Controls.Add(btn, 0, row++);
    }

    private static CheckBox AddCheckRow(TableLayoutPanel grid, ref int row, string text, bool initial)
    {
        var cb = new CheckBox
        {
            Text = text,
            Checked = initial,
            AutoSize = true,
            Margin = new Padding(0, 4, 0, 4)
        };
        grid.SetColumnSpan(cb, 4);
        grid.Controls.Add(cb, 0, row++);
        return cb;
    }

    private static void AddVec3Row(TableLayoutPanel grid, ref int row, string label, Vector3 v, out TextBox x, out TextBox y, out TextBox z)
    {
        grid.Controls.Add(new Label { Text = label, Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleLeft, Margin = new Padding(0, 3, 6, 3) }, 0, row);
        x = MakeNumBox(v.X);
        y = MakeNumBox(v.Y);
        z = MakeNumBox(v.Z);
        grid.Controls.Add(x, 1, row);
        grid.Controls.Add(y, 2, row);
        grid.Controls.Add(z, 3, row);
        row++;
    }

    private static void AddVec2Row(TableLayoutPanel grid, ref int row, string label, float vx, float vy, out TextBox x, out TextBox y)
    {
        grid.Controls.Add(new Label { Text = label, Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleLeft, Margin = new Padding(0, 3, 6, 3) }, 0, row);
        x = MakeNumBox(vx);
        y = MakeNumBox(vy);
        grid.Controls.Add(x, 1, row);
        grid.Controls.Add(y, 2, row);
        row++;
    }

    private static TextBox AddSingleFloatRow(TableLayoutPanel grid, ref int row, string label, float value)
    {
        grid.Controls.Add(new Label { Text = label, Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleLeft, Margin = new Padding(0, 3, 6, 3) }, 0, row);
        var tb = MakeNumBox(value);
        grid.Controls.Add(tb, 1, row);
        row++;
        return tb;
    }

    private static ComboBox AddComboRow(TableLayoutPanel grid, ref int row, string label, string[] items, int selectedIndex)
    {
        grid.Controls.Add(new Label { Text = label, Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleLeft, Margin = new Padding(0, 3, 6, 3) }, 0, row);
        var cb = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Dock = DockStyle.Fill, Margin = new Padding(2, 3, 2, 3) };
        cb.Items.AddRange(items);
        cb.SelectedIndex = Math.Clamp(selectedIndex, 0, Math.Max(0, items.Length - 1));
        grid.SetColumnSpan(cb, 2);
        grid.Controls.Add(cb, 1, row);
        row++;
        return cb;
    }

    private static void AddFreezeRotationRow(TableLayoutPanel grid, ref int row, out CheckBox rx, out CheckBox ry, out CheckBox rz)
    {
        grid.Controls.Add(new Label { Text = "Freeze Rotation", Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleLeft, Margin = new Padding(0, 3, 6, 3) }, 0, row);
        var flow = new FlowLayoutPanel { AutoSize = true, Margin = new Padding(0, 2, 0, 2) };
        rx = new CheckBox { Text = "X", AutoSize = true, Margin = new Padding(0, 2, 8, 2) };
        ry = new CheckBox { Text = "Y", AutoSize = true, Margin = new Padding(0, 2, 8, 2) };
        rz = new CheckBox { Text = "Z", AutoSize = true, Margin = new Padding(0, 2, 0, 2) };
        flow.Controls.AddRange(new Control[] { rx, ry, rz });
        grid.SetColumnSpan(flow, 3);
        grid.Controls.Add(flow, 1, row);
        row++;
    }

    private static TextBox MakeNumBox(float v) => new()
    {
        Text = Fmt(v),
        Dock = DockStyle.Fill,
        Font = new Font("Consolas", 8.5F),
        Margin = new Padding(2, 3, 2, 3)
    };

    private static string Fmt(float v) => (MathF.Abs(v) < 0.0005f ? 0f : v).ToString("0.###", CultureInfo.InvariantCulture);

    private static bool TryParse(TextBox? tb, float fallback, out float val)
    {
        if (tb == null)
        {
            val = fallback;
            return true;
        }
        return float.TryParse(tb.Text.Trim().Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out val) && float.IsFinite(val);
    }

    private bool TryReadOptionsFromUI(out string? error)
    {
        error = null;
        if (!TryParse(_centerX, _options.Center.X, out float cx) ||
            !TryParse(_centerY, _options.Center.Y, out float cy) ||
            !TryParse(_centerZ, _options.Center.Z, out float cz) ||
            !TryParse(_sizeX, _options.Size.X, out float sx) ||
            !TryParse(_sizeY, _options.Size.Y, out float sy) ||
            !TryParse(_sizeZ, _options.Size.Z, out float sz) ||
            !TryParse(_radiusBox, _options.Radius, out float rad) ||
            !TryParse(_heightBox, _options.Height, out float h) ||
            !TryParse(_massBox, _options.Mass, out float mass) ||
            !TryParse(_dragBox, _options.Drag, out float drag) ||
            !TryParse(_angDragBox, _options.AngularDrag, out float angDrag) ||
            !TryParse(_gravityScaleBox, _options.GravityScale2D, out float gravScale))
        {
            error = "Enter valid numeric values in all fields.";
            return false;
        }

        _options.IsTrigger = _triggerCheck?.Checked ?? false;
        _options.Convex = _convexCheck?.Checked ?? false;
        _options.Center = new Vector3(cx, cy, cz);
        _options.Size = new Vector3(Math.Max(0.001f, sx), Math.Max(0.001f, sy), Math.Max(0.001f, sz));
        _options.Radius = Math.Max(0.001f, rad);
        _options.Height = Math.Max(0.001f, h);
        _options.Direction = _directionBox != null ? Math.Clamp(_directionBox.SelectedIndex, 0, 2) : 1;
        _options.Mass = Math.Max(0.0001f, mass);
        _options.Drag = Math.Max(0f, drag);
        _options.AngularDrag = Math.Max(0f, angDrag);
        _options.UseGravity = _useGravityCheck?.Checked ?? true;
        _options.IsKinematic = _kinematicCheck?.Checked ?? false;
        _options.CollisionDetection = _collisionDetBox != null ? Math.Max(0, _collisionDetBox.SelectedIndex) : 0;
        _options.FreezeRotationX = _freezeRX?.Checked ?? false;
        _options.FreezeRotationY = _freezeRY?.Checked ?? false;
        _options.FreezeRotationZ = _freezeRZ?.Checked ?? false;
        _options.BodyType2D = _bodyType2DBox != null ? Math.Max(0, _bodyType2DBox.SelectedIndex) : 0;
        _options.GravityScale2D = gravScale;
        return true;
    }
}
