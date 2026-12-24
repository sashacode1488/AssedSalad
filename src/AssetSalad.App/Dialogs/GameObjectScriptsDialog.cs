using AssetSalad.App.Controls;
using AssetSalad.App.Services;
using AssetSalad.Core.Models;
using AssetSalad.Core.Services;

namespace AssetSalad.App.Dialogs;

/// <summary>
/// Displays all MonoBehaviour scripts attached to a GameObject (and optionally its child hierarchy),
/// resolving MonoScript metadata even on IL2CPP builds and decompiling full C# source on Mono builds.
/// </summary>
public sealed class GameObjectScriptsDialog : Form
{
    private readonly AssetsFileService _service;
    private readonly OpenAssetsDocument _doc;
    private readonly long _rootGoPathId;
    private readonly Action<OpenAssetsDocument, long>? _openAsset;

    private readonly ComboBox _scriptSelector;
    private readonly CheckBox _includeChildrenCheck;
    private readonly Button _openCompBtn;
    private readonly Button _copyBtn;
    private readonly Label _infoLabel;
    private readonly TextBox _codeBox;

    private List<GameObjectScriptAttachment> _attachments = new();
    private int _loadVersion;

    public GameObjectScriptsDialog(
        AssetsFileService service,
        OpenAssetsDocument doc,
        long rootGoPathId,
        string rootGoName,
        Action<OpenAssetsDocument, long>? openAsset = null)
    {
        _service = service;
        _doc = doc;
        _rootGoPathId = rootGoPathId;
        _openAsset = openAsset;

        Text = $"Scripts - {rootGoName} ({doc.FileName})";
        Width = 920;
        Height = 640;
        MinimumSize = new Size(640, 420);
        StartPosition = FormStartPosition.CenterParent;
        Icon = IconHelper.LoadAppIcon();
        KeyPreview = true;

        var layout = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 1,
            RowCount = 3,
            Padding = new Padding(10)
        };
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));

        var topBar = new TableLayoutPanel
        {
            Dock = DockStyle.Top,
            ColumnCount = 4,
            RowCount = 1,
            AutoSize = true,
            Margin = new Padding(0, 0, 0, 6)
        };
        topBar.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
        topBar.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        topBar.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        topBar.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));

        _scriptSelector = new ComboBox
        {
            Dock = DockStyle.Fill,
            DropDownStyle = ComboBoxStyle.DropDownList,
            Margin = new Padding(0, 2, 8, 0)
        };
        _scriptSelector.SelectedIndexChanged += (_, _) => _ = LoadSelectedScriptAsync();

        _includeChildrenCheck = new CheckBox
        {
            Text = "Include children",
            Checked = true,
            AutoSize = true,
            Anchor = AnchorStyles.Left,
            Margin = new Padding(0, 4, 8, 0)
        };
        _includeChildrenCheck.CheckedChanged += (_, _) => ReloadAttachments();

        _openCompBtn = new Button
        {
            Text = "Open Component",
            AutoSize = true,
            Height = 28,
            Enabled = false,
            Margin = new Padding(0, 0, 6, 0)
        };
        _openCompBtn.Click += (_, _) =>
        {
            if (_scriptSelector.SelectedIndex >= 0 && _scriptSelector.SelectedIndex < _attachments.Count)
            {
                var att = _attachments[_scriptSelector.SelectedIndex];
                _openAsset?.Invoke(att.OwnerDoc, att.MonoBehaviourPathId);
            }
        };

        _copyBtn = new Button
        {
            Text = "Copy C#",
            AutoSize = true,
            Height = 28,
            Enabled = false,
            Margin = new Padding(0)
        };
        _copyBtn.Click += (_, _) =>
        {
            if (_codeBox != null && !string.IsNullOrEmpty(_codeBox.Text))
                SafeClipboard.SetText(_codeBox.Text);
        };

        topBar.Controls.Add(_scriptSelector, 0, 0);
        topBar.Controls.Add(_includeChildrenCheck, 1, 0);
        topBar.Controls.Add(_openCompBtn, 2, 0);
        topBar.Controls.Add(_copyBtn, 3, 0);

        _infoLabel = new Label
        {
            Dock = DockStyle.Top,
            AutoSize = true,
            Margin = new Padding(2, 0, 0, 6),
            Text = "Scanning attached MonoBehaviour scripts..."
        };

        _codeBox = new TextBox
        {
            Dock = DockStyle.Fill,
            Multiline = true,
            ReadOnly = true,
            ScrollBars = ScrollBars.Both,
            WordWrap = false,
            Font = new Font("Consolas", 9.5F, FontStyle.Regular)
        };

        layout.Controls.Add(topBar, 0, 0);
        layout.Controls.Add(_infoLabel, 0, 1);
        layout.Controls.Add(_codeBox, 0, 2);
        Controls.Add(layout);

        KeyDown += (_, e) =>
        {
            if (e.KeyCode == Keys.Escape)
            {
                Close();
                e.Handled = true;
            }
        };

        ThemeManager.ApplyTheme(this);
        ReloadAttachments();
    }

    private void ReloadAttachments()
    {
        bool includeChildren = _includeChildrenCheck.Checked;
        _attachments = MonoScriptDecompilerService.CollectGameObjectScripts(_service, _doc, _rootGoPathId, includeChildren);
        _scriptSelector.Items.Clear();

        if (_attachments.Count == 0)
        {
            _openCompBtn.Enabled = false;
            _copyBtn.Enabled = false;
            _infoLabel.Text = includeChildren
                ? "No MonoBehaviour scripts found on this GameObject or its children."
                : "No MonoBehaviour scripts attached directly to this GameObject.";
            _codeBox.Text = includeChildren
                ? "// No scripts found in this hierarchy."
                : "// No scripts attached directly. Check 'Include children' to inspect child objects.";
            return;
        }

        foreach (var att in _attachments)
        {
            string scope = att.IsOnChild ? att.HierarchyPath : "Self";
            string asm = string.IsNullOrWhiteSpace(att.Metadata.AssemblyName)
                ? string.Empty
                : $" ({Path.GetFileNameWithoutExtension(att.Metadata.AssemblyName)})";
            string off = att.Metadata.IsEnabled ? string.Empty : "[off] ";
            _scriptSelector.Items.Add($"[{scope}] {off}{att.Metadata.FullTypeName}{asm}");
        }

        _scriptSelector.SelectedIndex = 0;
    }

    private async Task LoadSelectedScriptAsync()
    {
        int idx = _scriptSelector.SelectedIndex;
        if (idx < 0 || idx >= _attachments.Count)
            return;

        var att = _attachments[idx];
        int reqId = ++_loadVersion;
        _openCompBtn.Enabled = _openAsset != null;
        _copyBtn.Enabled = false;

        string asmDisplay = string.IsNullOrWhiteSpace(att.Metadata.AssemblyName) ? "(unknown)" : att.Metadata.AssemblyName;
        _infoLabel.Text = $"Type: {att.Metadata.FullTypeName}  |  Assembly: {asmDisplay}  |  Object: {att.HierarchyPath} (#{att.MonoBehaviourPathId})";
        _codeBox.Text = "// Loading script metadata and decompiling C# source...";

        var (ok, decompiled, fieldsSummary, err) = await Task.Run(() =>
        {
            string fields = MonoScriptDecompilerService.FormatMonoBehaviourFieldsSummary(_service, att.OwnerDoc, att.MonoBehaviourPathId);
            bool success = MonoScriptDecompilerService.TryDecompileScriptMetadata(att.Metadata, att.OwnerDoc.FilePath, out var res, out var error);
            return (success, res, fields, error);
        });

        if (IsDisposed || reqId != _loadVersion)
            return;

        var sb = new System.Text.StringBuilder();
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

        _codeBox.Text = sb.ToString().Replace("\r\n", "\n").Replace("\n", Environment.NewLine);
        _copyBtn.Enabled = _codeBox.TextLength > 0;
    }
}
