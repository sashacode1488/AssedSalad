using AssetSalad.App.Controls;
using AssetSalad.App.Services;
using AssetSalad.Core.Services;

namespace AssetSalad.App;

internal sealed class ApkRepackDialog : Form
{
    private readonly TextBox _sourceApkBox;
    private readonly TextBox _dataDirBox;
    private readonly TextBox _outputApkBox;
    private readonly CheckBox _zipAlignCheck;
    private readonly CheckBox _signCheck;
    private readonly CheckBox _customKeystoreCheck;
    private readonly TextBox _keystoreBox;
    private readonly Button _keystoreBrowseBtn;
    private readonly TextBox _aliasBox;
    private readonly TextBox _passwordBox;
    private readonly Button _repackBtn;
    private readonly Button _cancelBtn;

    public ApkRepackDialog(string? defaultSourceApk, string? defaultDataDir)
    {
        Text = "Repack Unity Assets to APK";
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = false;
        MinimizeBox = false;
        StartPosition = FormStartPosition.CenterParent;
        ClientSize = new Size(560, 372);
        Icon = IconHelper.LoadAppIcon();
        Font = new Font("Segoe UI", 9F);

        var hasZipAlign = ApkExtractService.FindAndroidBuildTool("zipalign") != null;
        var hasApkSigner = ApkExtractService.FindAndroidBuildTool("apksigner") != null;

        var layout = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 3,
            RowCount = 10,
            Padding = new Padding(14)
        };
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));

        // Row 0: Source APK
        layout.Controls.Add(new Label { Text = "Source APK:", AutoSize = true, Anchor = AnchorStyles.Left, Margin = new Padding(0, 6, 8, 6) }, 0, 0);
        _sourceApkBox = new TextBox { Dock = DockStyle.Fill, Text = defaultSourceApk ?? string.Empty, Margin = new Padding(0, 4, 6, 4) };
        var srcBrowse = new Button { Text = "Browse...", Width = 84, Height = 26, Margin = new Padding(0, 3, 0, 3) };
        srcBrowse.Click += (_, _) =>
        {
            using var ofd = new OpenFileDialog { Title = "Select Original APK", Filter = "Android APK (*.apk)|*.apk|All Files (*.*)|*.*" };
            if (ofd.ShowDialog(this) != DialogResult.OK) return;
            _sourceApkBox.Text = ofd.FileName;
            if (_outputApkBox != null && string.IsNullOrWhiteSpace(_outputApkBox.Text))
                _outputApkBox.Text = SuggestOutputPath(ofd.FileName);
        };
        layout.Controls.Add(_sourceApkBox, 1, 0);
        layout.Controls.Add(srcBrowse, 2, 0);

        // Row 1: Modified Data Dir
        layout.Controls.Add(new Label { Text = "Data Folder:", AutoSize = true, Anchor = AnchorStyles.Left, Margin = new Padding(0, 6, 8, 6) }, 0, 1);
        _dataDirBox = new TextBox { Dock = DockStyle.Fill, Text = defaultDataDir ?? string.Empty, Margin = new Padding(0, 4, 6, 4) };
        var dirBrowse = new Button { Text = "Browse...", Width = 84, Height = 26, Margin = new Padding(0, 3, 0, 3) };
        dirBrowse.Click += (_, _) =>
        {
            using var fbd = new FolderBrowserDialog { Description = "Select folder containing modified Unity assets (assets/bin/Data)" };
            if (fbd.ShowDialog(this) == DialogResult.OK)
                _dataDirBox.Text = fbd.SelectedPath;
        };
        layout.Controls.Add(_dataDirBox, 1, 1);
        layout.Controls.Add(dirBrowse, 2, 1);

        // Row 2: Output APK
        layout.Controls.Add(new Label { Text = "Output APK:", AutoSize = true, Anchor = AnchorStyles.Left, Margin = new Padding(0, 6, 8, 6) }, 0, 2);
        _outputApkBox = new TextBox
        {
            Dock = DockStyle.Fill,
            Text = !string.IsNullOrWhiteSpace(defaultSourceApk) ? SuggestOutputPath(defaultSourceApk) : string.Empty,
            Margin = new Padding(0, 4, 6, 4)
        };
        var outBrowse = new Button { Text = "Save As...", Width = 84, Height = 26, Margin = new Padding(0, 3, 0, 3) };
        outBrowse.Click += (_, _) =>
        {
            using var sfd = new SaveFileDialog
            {
                Title = "Save Repacked APK As",
                Filter = "Android APK (*.apk)|*.apk",
                FileName = Path.GetFileName(string.IsNullOrWhiteSpace(_outputApkBox.Text) ? "modded.apk" : _outputApkBox.Text)
            };
            if (sfd.ShowDialog(this) == DialogResult.OK)
                _outputApkBox.Text = sfd.FileName;
        };
        layout.Controls.Add(_outputApkBox, 1, 2);
        layout.Controls.Add(outBrowse, 2, 2);

        // Row 3: ZipAlign (always available via built-in C# aligner)
        _zipAlignCheck = new CheckBox
        {
            Text = hasZipAlign
                ? "Align APK (-p 4, SDK zipalign detected)"
                : "Align APK (built-in zipalign, 4-byte / 4KB .so)",
            Checked = true,
            AutoSize = true,
            Margin = new Padding(0, 12, 0, 4)
        };
        layout.SetColumnSpan(_zipAlignCheck, 3);
        layout.Controls.Add(_zipAlignCheck, 0, 3);

        // Row 4: Sign checkbox (always available via built-in C# v2 signer)
        _signCheck = new CheckBox
        {
            Text = "Sign APK (built-in v2 signer, Android 7+)",
            Checked = true,
            AutoSize = true,
            Margin = new Padding(0, 4, 0, 4)
        };
        layout.SetColumnSpan(_signCheck, 3);
        layout.Controls.Add(_signCheck, 0, 4);

        // Row 5: Optional custom keystore checkbox
        _customKeystoreCheck = new CheckBox
        {
            Text = hasApkSigner
                ? "Use custom keystore (SDK apksigner detected)"
                : "Use custom keystore (requires apksigner in PATH/SDK)",
            Checked = false,
            AutoSize = true,
            Margin = new Padding(18, 2, 0, 6)
        };
        layout.SetColumnSpan(_customKeystoreCheck, 3);
        layout.Controls.Add(_customKeystoreCheck, 0, 5);

        // Row 6: Keystore
        layout.Controls.Add(new Label { Text = "Keystore:", AutoSize = true, Anchor = AnchorStyles.Left, Margin = new Padding(0, 6, 8, 6) }, 0, 6);
        _keystoreBox = new TextBox { Dock = DockStyle.Fill, Enabled = false, Margin = new Padding(0, 4, 6, 4) };
        _keystoreBrowseBtn = new Button { Text = "Browse...", Width = 84, Height = 26, Enabled = false, Margin = new Padding(0, 3, 0, 3) };
        _keystoreBrowseBtn.Click += (_, _) =>
        {
            using var ofd = new OpenFileDialog { Title = "Select Keystore", Filter = "Keystore Files (*.keystore;*.jks)|*.keystore;*.jks|All Files (*.*)|*.*" };
            if (ofd.ShowDialog(this) == DialogResult.OK)
                _keystoreBox.Text = ofd.FileName;
        };
        layout.Controls.Add(_keystoreBox, 1, 6);
        layout.Controls.Add(_keystoreBrowseBtn, 2, 6);

        // Row 7: Alias
        layout.Controls.Add(new Label { Text = "Key Alias:", AutoSize = true, Anchor = AnchorStyles.Left, Margin = new Padding(0, 6, 8, 6) }, 0, 7);
        _aliasBox = new TextBox { Dock = DockStyle.Fill, Enabled = false, PlaceholderText = "Optional (if single key)", Margin = new Padding(0, 4, 6, 4) };
        layout.SetColumnSpan(_aliasBox, 2);
        layout.Controls.Add(_aliasBox, 1, 7);

        // Row 8: Password
        layout.Controls.Add(new Label { Text = "Password:", AutoSize = true, Anchor = AnchorStyles.Left, Margin = new Padding(0, 6, 8, 6) }, 0, 8);
        _passwordBox = new TextBox { Dock = DockStyle.Fill, Enabled = false, UseSystemPasswordChar = true, Margin = new Padding(0, 4, 6, 4) };
        layout.SetColumnSpan(_passwordBox, 2);
        layout.Controls.Add(_passwordBox, 1, 8);

        void UpdateSigningControls()
        {
            _customKeystoreCheck.Enabled = _signCheck.Checked;
            bool enKs = _signCheck.Checked && _customKeystoreCheck.Checked;
            _keystoreBox.Enabled = enKs;
            _keystoreBrowseBtn.Enabled = enKs;
            _aliasBox.Enabled = enKs;
            _passwordBox.Enabled = enKs;
        }
        _signCheck.CheckedChanged += (_, _) => UpdateSigningControls();
        _customKeystoreCheck.CheckedChanged += (_, _) => UpdateSigningControls();

        // Row 9: Buttons
        var btnRow = new FlowLayoutPanel
        {
            Dock = DockStyle.Bottom,
            FlowDirection = FlowDirection.RightToLeft,
            AutoSize = true,
            Padding = new Padding(0, 12, 0, 0)
        };
        _cancelBtn = new Button { Text = "Cancel", DialogResult = DialogResult.Cancel, Width = 88, Height = 30 };
        _repackBtn = new Button { Text = "Repack APK", Width = 112, Height = 30, Margin = new Padding(0, 0, 8, 0), Tag = "PrimaryAccent" };
        _repackBtn.Click += async (_, _) => await RunRepackAsync();
        btnRow.Controls.AddRange(new Control[] { _cancelBtn, _repackBtn });
        layout.SetColumnSpan(btnRow, 3);
        layout.Controls.Add(btnRow, 0, 9);

        Controls.Add(layout);
        AcceptButton = _repackBtn;
        CancelButton = _cancelBtn;
        ThemeManager.ApplyTheme(this);
    }

    private async Task RunRepackAsync()
    {
        string srcApk = _sourceApkBox.Text.Trim();
        string dataDir = _dataDirBox.Text.Trim();
        string outApk = _outputApkBox.Text.Trim();

        if (!File.Exists(srcApk))
        {
            Localization.ShowMessageBox(this, "Select a valid source APK file.", "Repack APK", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }
        if (!Directory.Exists(dataDir))
        {
            Localization.ShowMessageBox(this, "Select a valid folder containing modified Unity assets.", "Repack APK", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }
        if (string.IsNullOrWhiteSpace(outApk))
        {
            Localization.ShowMessageBox(this, "Specify an output APK path.", "Repack APK", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }

        bool zipAlign = _zipAlignCheck.Checked;
        bool useBuiltInSigner = _signCheck.Checked && !_customKeystoreCheck.Checked;
        string? ksPath = (_signCheck.Checked && _customKeystoreCheck.Checked) ? _keystoreBox.Text.Trim() : null;
        string? ksAlias = (_signCheck.Checked && _customKeystoreCheck.Checked) ? _aliasBox.Text.Trim() : null;
        string? ksPass = (_signCheck.Checked && _customKeystoreCheck.Checked) ? _passwordBox.Text : null;

        _repackBtn.Enabled = false;
        _cancelBtn.Enabled = false;
        _repackBtn.Text = "Repacking...";
        Cursor = Cursors.WaitCursor;

        try
        {
            var outcome = await Task.Run(() =>
            {
                bool ok = ApkExtractService.TryRepackUnityApk(
                    srcApk,
                    dataDir,
                    outApk,
                    zipAlign,
                    ksPath,
                    ksPass,
                    ksAlias,
                    out var res,
                    out string? err,
                    useBuiltInSigner: useBuiltInSigner);
                return (ok, res, err);
            });

            if (!outcome.ok)
            {
                Localization.ShowMessageBox(this, outcome.err ?? "APK repack failed.", "Repack APK Error", MessageBoxButtons.OK, MessageBoxIcon.Error);
                return;
            }

            var r = outcome.res;
            string alignLabel = !r.ZipAligned ? "No" : (r.UsedBuiltInZipAlign ? "Yes (built-in)" : "Yes (SDK)");
            string signLabel = !r.Signed ? "No" : (r.UsedBuiltInSigner ? "Yes (built-in v2)" : "Yes (apksigner)");
            string warnings = r.Warnings.Count > 0
                ? "\n\nNotes:\n- " + string.Join("\n- ", r.Warnings)
                : string.Empty;

            Localization.ShowMessageBox(
                this,
                $"Saved: {r.OutputApkPath}\n\n" +
                $"Replaced: {r.EntriesReplaced}   Added: {r.EntriesAdded}   Copied: {r.EntriesCopied}\n" +
                $"Split parts collapsed: {r.SplitEntriesCollapsed}   Old signatures stripped: {r.SignaturesStripped}\n" +
                $"zipalign: {alignLabel}   Signed: {signLabel}" +
                warnings,
                "Repack APK Complete",
                MessageBoxButtons.OK,
                r.Warnings.Count > 0 ? MessageBoxIcon.Warning : MessageBoxIcon.Information);

            DialogResult = DialogResult.OK;
            Close();
        }
        finally
        {
            Cursor = Cursors.Default;
            if (!IsDisposed)
            {
                _repackBtn.Enabled = true;
                _cancelBtn.Enabled = true;
                _repackBtn.Text = "Repack APK";
            }
        }
    }

    private static string SuggestOutputPath(string sourceApk)
    {
        string dir = Path.GetDirectoryName(sourceApk) ?? string.Empty;
        string name = Path.GetFileNameWithoutExtension(sourceApk);
        return Path.Combine(dir, $"{name}_mod.apk");
    }
}
