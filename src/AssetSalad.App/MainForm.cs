using AssetSalad.App.Controls;
using AssetSalad.App.Services;
using AssetSalad.Core.Services;

namespace AssetSalad.App;

internal sealed class MainForm : Form
{
    private readonly AssetsFileService _service = new();
    private readonly HashSet<string> _declinedBackups = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, string> _extractDirToSourceApk = new(StringComparer.OrdinalIgnoreCase);
    private readonly ThemedTabControl _documentsTabControl;
    private readonly StatusStrip _statusStrip;
    private readonly ToolStripStatusLabel _statusMainLabel;
    private readonly ToolStripStatusLabel _statusCountsLabel;
    private readonly Panel _emptyStatePanel;

    private ToolStripMenuItem _fileMenu = null!;
    private ToolStripMenuItem _openMenuItem = null!;
    private ToolStripMenuItem _openFolderMenuItem = null!;
    private ToolStripMenuItem _saveMenuItem = null!;
    private ToolStripMenuItem _saveAsMenuItem = null!;
    private ToolStripMenuItem _revertAllMenuItem = null!;
    private ToolStripMenuItem _exportAllMenuItem = null!;
    private ToolStripMenuItem _repackApkMenuItem = null!;
    private ToolStripMenuItem _autoBackupMenuItem = null!;
    private ToolStripMenuItem _suppressWarningsMenuItem = null!;
    private ToolStripMenuItem _loadTpkMenuItem = null!;
    private ToolStripMenuItem _closeTabMenuItem = null!;
    private ToolStripMenuItem _exitMenuItem = null!;
    private ToolStripMenuItem _assetMenu = null!;
    private ToolStripMenuItem _revertAssetMenuItem = null!;
    private ToolStripMenuItem _cloneAssetMenuItem = null!;
    private ToolStripMenuItem _exportJsonMenuItem = null!;
    private ToolStripMenuItem _importJsonMenuItem = null!;
    private ToolStripMenuItem _exportRawMenuItem = null!;
    private ToolStripMenuItem _importRawMenuItem = null!;
    private ToolStripMenuItem _removeAssetMenuItem = null!;
    private ToolStripMenuItem _settingsMenu = null!;
    private ToolStripMenuItem _themeMenu = null!;
    private ToolStripMenuItem _themeDarkItem = null!;
    private ToolStripMenuItem _themeLightItem = null!;
    private ToolStripMenuItem _helpMenu = null!;
    private ToolStripMenuItem _aboutMenuItem = null!;

    private ToolStripButton _openToolButton = null!;
    private ToolStripButton _saveToolButton = null!;
    private ToolStripButton _revertAllToolButton = null!;
    private ToolStripButton _exportAllToolButton = null!;
    private ToolStripButton _themeToggleButton = null!;
    private Label _emptyHintLabel = null!;
    private Button _emptyOpenButton = null!;
    private bool _suppressWarnings;

    public MainForm(string[]? initialFiles = null)
    {
        Text = "AssetSalad - Unity .assets Viewer & Editor";
        Width = 1200;
        Height = 760;
        MinimumSize = new Size(860, 540);
        StartPosition = FormStartPosition.CenterScreen;
        Icon = IconHelper.LoadAppIcon();
        AllowDrop = true;

        var menuStrip = BuildMenuStrip();
        var toolStrip = BuildToolStrip();

        _documentsTabControl = new ThemedTabControl
        {
            Dock = DockStyle.Fill,
            Visible = false
        };
        _documentsTabControl.SelectedIndexChanged += (_, _) => UpdateWindowState();

        _emptyStatePanel = BuildEmptyStatePanel();

        _statusStrip = new StatusStrip { ShowItemToolTips = true };
        _statusMainLabel = new ToolStripStatusLabel("Ready - Open or drop a Unity .assets file to start")
        {
            Spring = true,
            TextAlign = ContentAlignment.MiddleLeft
        };
        _statusCountsLabel = new ToolStripStatusLabel(string.Empty)
        {
            TextAlign = ContentAlignment.MiddleRight
        };
        _statusStrip.Items.AddRange(new ToolStripItem[] { _statusMainLabel, _statusCountsLabel });

        Controls.Add(_documentsTabControl);
        Controls.Add(_emptyStatePanel);
        Controls.Add(toolStrip);
        Controls.Add(menuStrip);
        Controls.Add(_statusStrip);
        MainMenuStrip = menuStrip;

        DragEnter += OnFormDragEnter;
        DragDrop += OnFormDragDrop;
        FormClosing += OnFormClosing;
        Shown += (_, _) => _ = CheckForUpdatesAsync(silent: true);

        TryAutoLoadClassPackage();
        ApplyCurrentTheme();
        UpdateWindowState();
        ThemeManager.ThemeChanged += OnThemeChanged;

        if (initialFiles != null)
        {
            foreach (string path in initialFiles)
            {
                if (File.Exists(path))
                    OpenFile(path);
            }
        }
    }

    private MenuStrip BuildMenuStrip()
    {
        var menu = new MenuStrip();

        _fileMenu = new ToolStripMenuItem("&File");
        _openMenuItem = new ToolStripMenuItem("&Open...", null, (_, _) => OpenFileDialogAndLoad())
        {
            ShortcutKeys = Keys.Control | Keys.O
        };
        _openFolderMenuItem = new ToolStripMenuItem("Open &Folder...", null, (_, _) => OpenFolderDialogAndLoad())
        {
            ShortcutKeys = Keys.Control | Keys.Shift | Keys.O
        };
        _saveMenuItem = new ToolStripMenuItem("&Save", null, (_, _) => SaveCurrentDocument())
        {
            ShortcutKeys = Keys.Control | Keys.S
        };
        _saveAsMenuItem = new ToolStripMenuItem("Save &As...", null, (_, _) => SaveCurrentDocumentAs())
        {
            ShortcutKeys = Keys.Control | Keys.Shift | Keys.S
        };
        _revertAllMenuItem = new ToolStripMenuItem("&Revert All Changes", null, (_, _) => RevertAllForCurrentTab());
        _exportAllMenuItem = new ToolStripMenuItem("&Export All Assets...", null, (_, _) => ExportAllMediaForCurrentTab());
        _repackApkMenuItem = new ToolStripMenuItem("Repack to &APK...", null, (_, _) => OpenRepackApkDialog());
        _autoBackupMenuItem = new ToolStripMenuItem("Auto-&Backup (.bak) on Save")
        {
            Checked = _service.AutoBackupOnSave,
            CheckOnClick = true
        };
        _autoBackupMenuItem.CheckedChanged += (_, _) => _service.AutoBackupOnSave = _autoBackupMenuItem.Checked;
        _suppressWarningsMenuItem = new ToolStripMenuItem("Disable &Warnings (Not Recommended)")
        {
            Checked = _suppressWarnings,
            CheckOnClick = true
        };
        _suppressWarningsMenuItem.CheckedChanged += (_, _) =>
        {
            _suppressWarnings = _suppressWarningsMenuItem.Checked;
            DocumentWorkspaceControl.SuppressWarnings = _suppressWarnings;
        };
        _loadTpkMenuItem = new ToolStripMenuItem("Load &ClassData (.tpk)...", null, (_, _) => LoadClassPackageDialog());
        _closeTabMenuItem = new ToolStripMenuItem("&Close Tab", null, (_, _) => CloseCurrentTab())
        {
            ShortcutKeys = Keys.Control | Keys.W
        };
        _exitMenuItem = new ToolStripMenuItem("E&xit", null, (_, _) => Close());

        _fileMenu.DropDownItems.AddRange(new ToolStripItem[]
        {
            _openMenuItem,
            _openFolderMenuItem,
            _saveMenuItem,
            _saveAsMenuItem,
            _revertAllMenuItem,
            new ToolStripSeparator(),
            _exportAllMenuItem,
            _repackApkMenuItem,
            new ToolStripSeparator(),
            _closeTabMenuItem,
            _exitMenuItem
        });

        _assetMenu = new ToolStripMenuItem("&Asset");
        _revertAssetMenuItem = new ToolStripMenuItem("&Revert Asset", null, (_, _) => CurrentWorkspace?.RevertSelectedAsset())
        {
            ShortcutKeys = Keys.Control | Keys.Shift | Keys.Z
        };
        _cloneAssetMenuItem = new ToolStripMenuItem("&Clone Asset", null, (_, _) => CurrentWorkspace?.CloneSelectedAsset());
        _exportJsonMenuItem = new ToolStripMenuItem("Export &JSON...", null, (_, _) => CurrentWorkspace?.ExportSelectedJson());
        _importJsonMenuItem = new ToolStripMenuItem("Import &JSON...", null, (_, _) => CurrentWorkspace?.ImportSelectedJson());
        _exportRawMenuItem = new ToolStripMenuItem("&Export Raw (.bin)...", null, (_, _) => CurrentWorkspace?.ExportSelectedRaw());
        _importRawMenuItem = new ToolStripMenuItem("&Import Raw (.bin)...", null, (_, _) => CurrentWorkspace?.ImportSelectedRaw());
        _removeAssetMenuItem = new ToolStripMenuItem("&Mark Removed", null, (_, _) => CurrentWorkspace?.MarkSelectedRemoved());
        _assetMenu.DropDownItems.AddRange(new ToolStripItem[]
        {
            _revertAssetMenuItem,
            _cloneAssetMenuItem,
            new ToolStripSeparator(),
            _exportJsonMenuItem,
            _importJsonMenuItem,
            _exportRawMenuItem,
            _importRawMenuItem,
            new ToolStripSeparator(),
            _removeAssetMenuItem
        });

        _themeMenu = new ToolStripMenuItem("&Theme");
        _themeDarkItem = new ToolStripMenuItem("&Dark", null, (_, _) => ThemeManager.SetTheme(AppThemeMode.Dark));
        _themeLightItem = new ToolStripMenuItem("&Light", null, (_, _) => ThemeManager.SetTheme(AppThemeMode.Light));
        _themeMenu.DropDownItems.AddRange(new ToolStripItem[] { _themeDarkItem, _themeLightItem });

        _settingsMenu = new ToolStripMenuItem("&Settings");
        _settingsMenu.DropDownItems.AddRange(new ToolStripItem[]
        {
            _autoBackupMenuItem,
            _suppressWarningsMenuItem,
            new ToolStripSeparator(),
            _loadTpkMenuItem,
            new ToolStripSeparator(),
            _themeMenu
        });

        _helpMenu = new ToolStripMenuItem("&Help");
        var checkUpdatesMenuItem = new ToolStripMenuItem("Check for &Updates...", null, (_, _) => _ = CheckForUpdatesAsync(silent: false));
        _aboutMenuItem = new ToolStripMenuItem("&About AssetSalad", null, (_, _) =>
        {
            using var dlg = new AboutDialog();
            dlg.ShowDialog(this);
        });
        _helpMenu.DropDownItems.AddRange(new ToolStripItem[] { checkUpdatesMenuItem, new ToolStripSeparator(), _aboutMenuItem });

        menu.Items.AddRange(new ToolStripItem[] { _fileMenu, _assetMenu, _settingsMenu, _helpMenu });
        return menu;
    }

    private void OnThemeChanged(object? sender, EventArgs e)
    {
        if (!IsDisposed)
            ApplyCurrentTheme();
    }

    private void ApplyCurrentTheme()
    {
        _themeDarkItem.Checked = ThemeManager.IsDark;
        _themeLightItem.Checked = !ThemeManager.IsDark;
        _themeToggleButton.Text = ThemeManager.IsDark ? "Light Theme" : "Dark Theme";
        _themeToggleButton.ToolTipText = ThemeManager.IsDark ? "Switch to Light Theme" : "Switch to Dark Theme";

        ThemeManager.ApplyTheme(this);
    }

    private ToolStrip BuildToolStrip()
    {
        var ts = new ToolStrip { GripStyle = ToolStripGripStyle.Hidden };

        _openToolButton = new ToolStripButton("Open", null, (_, _) => OpenFileDialogAndLoad());
        _saveToolButton = new ToolStripButton("Save", null, (_, _) => SaveCurrentDocument());
        _revertAllToolButton = new ToolStripButton("Revert", null, (_, _) => RevertAllForCurrentTab())
        {
            ToolTipText = "Revert all unsaved changes back to the last saved state"
        };
        _exportAllToolButton = new ToolStripButton("Export All", null, (_, _) => ExportAllMediaForCurrentTab());
        _themeToggleButton = new ToolStripButton("Light Theme", null, (_, _) => ThemeManager.ToggleTheme())
        {
            Alignment = ToolStripItemAlignment.Right
        };

        ts.Items.AddRange(new ToolStripItem[]
        {
            _openToolButton,
            new ToolStripSeparator(),
            _saveToolButton,
            _revertAllToolButton,
            new ToolStripSeparator(),
            _exportAllToolButton,
            _themeToggleButton
        });

        return ts;
    }

    private Panel BuildEmptyStatePanel()
    {
        var panel = new Panel { Dock = DockStyle.Fill };

        var centerBox = new TableLayoutPanel
        {
            AutoSize = true,
            ColumnCount = 1,
            RowCount = 3,
            Anchor = AnchorStyles.None
        };

        var logo = new PictureBox
        {
            Image = IconHelper.LoadAppLogoImage(),
            SizeMode = PictureBoxSizeMode.Zoom,
            Size = new Size(128, 128),
            Anchor = AnchorStyles.None
        };

        _emptyHintLabel = new Label
        {
            Text = "AssetSalad\nOpen or drop a Unity .assets file to start",
            TextAlign = ContentAlignment.MiddleCenter,
            Font = new Font("Segoe UI", 11F),
            AutoSize = true,
            Padding = new Padding(10),
            Anchor = AnchorStyles.None
        };

        _emptyOpenButton = new Button
        {
            Text = "Open .assets...",
            AutoSize = true,
            Padding = new Padding(14, 6, 14, 6),
            Anchor = AnchorStyles.None,
            Tag = "PrimaryAccent"
        };
        _emptyOpenButton.Click += (_, _) => OpenFileDialogAndLoad();

        centerBox.Controls.Add(logo, 0, 0);
        centerBox.Controls.Add(_emptyHintLabel, 0, 1);
        centerBox.Controls.Add(_emptyOpenButton, 0, 2);

        var wrapper = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 1,
            RowCount = 1
        };
        wrapper.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
        wrapper.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));
        wrapper.Controls.Add(centerBox, 0, 0);

        panel.Controls.Add(wrapper);
        return panel;
    }

    private DocumentWorkspaceControl? CurrentWorkspace =>
        _documentsTabControl.SelectedTab?.Tag as DocumentWorkspaceControl;

    private void TryAutoLoadClassPackage()
    {
        string defaultTpk = Path.Combine(AppContext.BaseDirectory, "classdata.tpk");
        if (File.Exists(defaultTpk))
        {
            try
            {
                _service.LoadClassPackage(defaultTpk);
            }
            catch
            {
                // Ignore invalid optional tpk
            }
        }
    }

    private void LoadClassPackageDialog()
    {
        using var ofd = new OpenFileDialog
        {
            Title = "Load Unity ClassData Package (.tpk)",
            Filter = "ClassData Package (*.tpk)|*.tpk|All Files (*.*)|*.*"
        };
        if (ofd.ShowDialog(this) != DialogResult.OK) return;

        try
        {
            _service.LoadClassPackage(ofd.FileName);
            MessageBox.Show(this, "ClassData loaded. Re-open any stripped .assets tabs to apply.", "ClassData Loaded", MessageBoxButtons.OK, MessageBoxIcon.Information);
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, $"Failed to load .tpk:\n{ex.Message}", "Open Error", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }

    private void OpenApkFile(string apkPath)
    {
        Cursor? oldCursor = Cursor;
        Cursor = Cursors.WaitCursor;
        _statusMainLabel.Text = $"Extracting APK '{Path.GetFileName(apkPath)}'...";
        Application.DoEvents();

        bool ok;
        string? extractDir;
        string[] primaryFiles;
        string? error;
        try
        {
            ok = ApkExtractService.TryExtractUnityApk(apkPath, out extractDir, out primaryFiles, out error);
        }
        finally
        {
            Cursor = oldCursor;
        }

        if (!ok || primaryFiles.Length == 0)
        {
            UpdateWindowState();
            string errMsg = string.IsNullOrWhiteSpace(error)
                ? "This APK is not a Unity game (no 'assets/bin/Data/' Unity asset files found)."
                : error;
            MessageBox.Show(
                this,
                errMsg,
                "Not a Unity APK",
                MessageBoxButtons.OK,
                MessageBoxIcon.Warning);
            return;
        }

        if (!string.IsNullOrEmpty(extractDir))
            _extractDirToSourceApk[Path.GetFullPath(extractDir)] = Path.GetFullPath(apkPath);

        if (primaryFiles.Length == 1 ||
            string.Equals(Path.GetFileName(primaryFiles[0]), "data.unity3d", StringComparison.OrdinalIgnoreCase))
        {
            OpenFile(primaryFiles[0]);
            return;
        }

        using var picker = new Form
        {
            Text = "Select Unity File from APK",
            Width = 420,
            Height = 380,
            FormBorderStyle = FormBorderStyle.FixedDialog,
            StartPosition = FormStartPosition.CenterParent,
            MaximizeBox = false,
            MinimizeBox = false,
            Font = new Font("Segoe UI", 9F)
        };
        var hint = new Label
        {
            Text = $"Extracted '{Path.GetFileName(apkPath)}'. Choose a container to open:",
            Dock = DockStyle.Top,
            Height = 34,
            Padding = new Padding(10, 8, 10, 4)
        };
        var list = new ListBox
        {
            Dock = DockStyle.Fill,
            IntegralHeight = false
        };
        foreach (string f in primaryFiles)
            list.Items.Add(Path.GetFileName(f));
        list.SelectedIndex = 0;

        var openBtn = new Button
        {
            Text = "Open",
            DialogResult = DialogResult.OK,
            Width = 90,
            Height = 28,
            Dock = DockStyle.Right,
            Tag = "PrimaryAccent"
        };
        var cancelBtn = new Button
        {
            Text = "Cancel",
            DialogResult = DialogResult.Cancel,
            Width = 90,
            Height = 28,
            Dock = DockStyle.Right
        };
        var btnBar = new Panel { Dock = DockStyle.Bottom, Height = 40, Padding = new Padding(8, 6, 8, 6) };
        btnBar.Controls.Add(openBtn);
        btnBar.Controls.Add(cancelBtn);
        list.DoubleClick += (_, _) => { if (list.SelectedIndex >= 0) { picker.DialogResult = DialogResult.OK; picker.Close(); } };

        picker.Controls.Add(list);
        picker.Controls.Add(hint);
        picker.Controls.Add(btnBar);
        picker.AcceptButton = openBtn;
        picker.CancelButton = cancelBtn;
        ThemeManager.ApplyTheme(picker);

        if (picker.ShowDialog(this) == DialogResult.OK && list.SelectedIndex >= 0)
        {
            OpenFile(primaryFiles[list.SelectedIndex]);
        }
        else
        {
            UpdateWindowState();
        }
    }

    private void OpenRepackApkDialog()
    {
        string? defaultSrcApk = null;
        string? defaultDataDir = null;

        var ws = CurrentWorkspace;
        if (ws != null)
        {
            string? docDir = Path.GetDirectoryName(Path.GetFullPath(ws.Document.FilePath));
            if (!string.IsNullOrEmpty(docDir) && _extractDirToSourceApk.TryGetValue(docDir, out string? mappedApk))
            {
                defaultSrcApk = mappedApk;
                defaultDataDir = docDir;
            }
        }

        if (defaultSrcApk == null && _extractDirToSourceApk.Count > 0)
        {
            var last = _extractDirToSourceApk.Last();
            defaultDataDir = last.Key;
            defaultSrcApk = last.Value;
        }

        using var dlg = new ApkRepackDialog(defaultSrcApk, defaultDataDir);
        dlg.ShowDialog(this);
    }

    private void OpenFolderDialogAndLoad()
    {
        using var fbd = new FolderBrowserDialog
        {
            Description = "Open Unity Folder (e.g. <Game>_Data)",
            UseDescriptionForTitle = true
        };
        if (fbd.ShowDialog(this) != DialogResult.OK) return;

        OpenFolder(fbd.SelectedPath);
    }

    public void OpenFolder(string folderPath)
    {
        string dir = Path.GetFullPath(folderPath);
        if (!Directory.Exists(dir)) return;

        var files = FindUnityContainersInFolder(dir);
        if (files.Count == 0)
        {
            // Also check immediate *_Data subfolders if the user picked a game root folder.
            foreach (string sub in Directory.GetDirectories(dir))
            {
                if (Path.GetFileName(sub).EndsWith("_Data", StringComparison.OrdinalIgnoreCase))
                    files.AddRange(FindUnityContainersInFolder(sub));
            }
        }

        if (files.Count == 0)
        {
            MessageBox.Show(
                this,
                $"No Unity .assets / bundle files were found in '{Path.GetFileName(dir)}'.",
                "Open Folder...",
                MessageBoxButtons.OK,
                MessageBoxIcon.Information);
            return;
        }

        if (files.Count > 15)
        {
            var confirm = MessageBox.Show(
                this,
                $"Found {files.Count} Unity files in '{Path.GetFileName(dir)}'.\n\nOpen all of them as tabs?",
                "Open Many Files?",
                MessageBoxButtons.YesNo,
                MessageBoxIcon.Question);
            if (confirm != DialogResult.Yes) return;
        }

        Cursor? oldCursor = Cursor;
        Cursor = Cursors.WaitCursor;
        try
        {
            foreach (string file in files)
            {
                // Skip if this exact file is already open in a tab.
                bool alreadyOpen = false;
                foreach (TabPage tab in _documentsTabControl.TabPages)
                {
                    if (tab.Tag is DocumentWorkspaceControl ws &&
                        string.Equals(ws.Document.FilePath, Path.GetFullPath(file), StringComparison.OrdinalIgnoreCase))
                    {
                        alreadyOpen = true;
                        break;
                    }
                }
                if (!alreadyOpen)
                    OpenFile(file);
            }
        }
        finally
        {
            Cursor = oldCursor;
        }
    }

    private static List<string> FindUnityContainersInFolder(string dir)
    {
        var result = new List<string>();
        foreach (string file in Directory.GetFiles(dir, "*", SearchOption.TopDirectoryOnly))
        {
            string name = Path.GetFileName(file);
            if (name.EndsWith(".bak", StringComparison.OrdinalIgnoreCase) ||
                name.EndsWith(".tmp", StringComparison.OrdinalIgnoreCase) ||
                name.EndsWith(".resS", StringComparison.OrdinalIgnoreCase) ||
                name.EndsWith(".resource", StringComparison.OrdinalIgnoreCase) ||
                name.Contains(".split", StringComparison.OrdinalIgnoreCase))
                continue;

            bool isContainer =
                name.EndsWith(".assets", StringComparison.OrdinalIgnoreCase) ||
                name.EndsWith(".unity3d", StringComparison.OrdinalIgnoreCase) ||
                name.EndsWith(".bundle", StringComparison.OrdinalIgnoreCase) ||
                name.EndsWith(".assetbundle", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(name, "globalgamemanagers", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(name, "mainData", StringComparison.OrdinalIgnoreCase) ||
                (name.StartsWith("level", StringComparison.OrdinalIgnoreCase) &&
                 name.Length > 5 &&
                 name[5..].All(char.IsDigit));

            if (isContainer)
                result.Add(file);
        }

        result.Sort(static (a, b) => string.Compare(Path.GetFileName(a), Path.GetFileName(b), StringComparison.OrdinalIgnoreCase));
        return result;
    }

    private void OpenFileDialogAndLoad()
    {
        using var ofd = new OpenFileDialog
        {
            Title = "Open Unity .assets, Bundle, or APK File",
            Filter = "Unity Files (*.assets;*.unity3d;*.bundle;*.assetbundle;*.apk;globalgamemanagers;mainData;level*)|*.assets;*.unity3d;*.bundle;*.assetbundle;*.apk;globalgamemanagers;mainData;level*|Android APK (*.apk)|*.apk|All Files (*.*)|*.*",
            AddExtension = false,
            Multiselect = true
        };
        if (ofd.ShowDialog(this) != DialogResult.OK) return;

        foreach (string file in ofd.FileNames)
            OpenFile(file);
    }

    public void OpenFile(string path)
    {
        string fullPath = Path.GetFullPath(path);
        string ext = Path.GetExtension(fullPath);
        if (string.Equals(ext, ".apk", StringComparison.OrdinalIgnoreCase))
        {
            OpenApkFile(fullPath);
            return;
        }
        if (string.Equals(ext, ".resource", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(ext, ".resS", StringComparison.OrdinalIgnoreCase))
        {
            string? companion = FindCompanionAssetsFile(fullPath);
            if (companion != null)
            {
                var choice = MessageBox.Show(
                    this,
                    $"'{Path.GetFileName(fullPath)}' is a raw streaming data file (used for AudioClip / Texture2D / VideoClip streams), not a standalone .assets container.\n\nOpen its companion '{Path.GetFileName(companion)}' instead?",
                    "Streaming Resource File",
                    MessageBoxButtons.YesNo,
                    MessageBoxIcon.Information);
                if (choice == DialogResult.Yes)
                    OpenFile(companion);
            }
            else
            {
                MessageBox.Show(
                    this,
                    $"'{Path.GetFileName(fullPath)}' is a raw streaming data file (.resource / .resS), not a standalone .assets container.\n\nOpen the corresponding .assets file instead: AssetSalad loads .resource / .resS streams automatically.",
                    "Streaming Resource File",
                    MessageBoxButtons.OK,
                    MessageBoxIcon.Information);
            }
            return;
        }

        // Focus existing tab if already open
        foreach (TabPage existingTab in _documentsTabControl.TabPages)
        {
            if (existingTab.Tag is DocumentWorkspaceControl existingWs &&
                string.Equals(existingWs.Document.FilePath, fullPath, StringComparison.OrdinalIgnoreCase))
            {
                _documentsTabControl.SelectedTab = existingTab;
                return;
            }
        }

        try
        {
            var docs = _service.OpenAnyFile(fullPath);
            if (docs.Count == 0)
            {
                MessageBox.Show(this, $"No readable .assets entries were found in '{Path.GetFileName(fullPath)}'.", "Open", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }

            foreach (var doc in docs)
            {
                var ws = new DocumentWorkspaceControl(_service, doc);
                var tab = new TabPage(doc.FileName) { Tag = ws };
                tab.Controls.Add(ws);

                ws.DocumentChanged += (_, _) =>
                {
                    UpdateTabTitle(tab, ws);
                    UpdateWindowState();
                };
                ws.FilterChanged += (_, _) => UpdateWindowState();
                ws.NavigateToAssetRequested += (_, target) => NavigateToDocumentAndAsset(target.Doc, target.PathId);

                _documentsTabControl.TabPages.Add(tab);
                _documentsTabControl.SelectedTab = tab;
                UpdateTabTitle(tab, ws);
                ThemeManager.ApplyTheme(tab);
            }
            UpdateWindowState();
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, $"Could not open '{Path.GetFileName(path)}':\n{ex.Message}", "Open Error", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }

    private void NavigateToDocumentAndAsset(AssetSalad.Core.Models.OpenAssetsDocument targetDoc, long pathId)
    {
        foreach (TabPage existingTab in _documentsTabControl.TabPages)
        {
            if (existingTab.Tag is DocumentWorkspaceControl existingWs &&
                string.Equals(existingWs.Document.FilePath, targetDoc.FilePath, StringComparison.OrdinalIgnoreCase) &&
                existingWs.Document.BundleEntryIndex == targetDoc.BundleEntryIndex)
            {
                _documentsTabControl.SelectedTab = existingTab;
                existingWs.SelectAssetByPathId(pathId);
                return;
            }
        }

        var ws = new DocumentWorkspaceControl(_service, targetDoc);
        var tab = new TabPage(targetDoc.FileName) { Tag = ws };
        tab.Controls.Add(ws);
        ws.DocumentChanged += (_, _) =>
        {
            UpdateTabTitle(tab, ws);
            UpdateWindowState();
        };
        ws.FilterChanged += (_, _) => UpdateWindowState();
        ws.NavigateToAssetRequested += (_, target) => NavigateToDocumentAndAsset(target.Doc, target.PathId);

        _documentsTabControl.TabPages.Add(tab);
        _documentsTabControl.SelectedTab = tab;
        UpdateTabTitle(tab, ws);
        ThemeManager.ApplyTheme(tab);
        UpdateWindowState();
        ws.SelectAssetByPathId(pathId);
    }

    private static string? FindCompanionAssetsFile(string resourcePath)
    {
        string dir = Path.GetDirectoryName(resourcePath) ?? string.Empty;
        string nameNoExt = Path.GetFileNameWithoutExtension(resourcePath);

        // e.g. sharedassets1.assets.resS -> sharedassets1.assets
        string direct = Path.Combine(dir, nameNoExt);
        if (File.Exists(direct) && !string.Equals(direct, resourcePath, StringComparison.OrdinalIgnoreCase))
            return direct;

        // e.g. sharedassets1.resource -> sharedassets1.assets
        string withAssets = Path.Combine(dir, nameNoExt + ".assets");
        if (File.Exists(withAssets))
            return withAssets;

        return null;
    }

    private void RevertAllForCurrentTab()
    {
        var ws = CurrentWorkspace;
        if (ws == null || !ws.Document.IsDirty) return;

        var res = MessageBox.Show(
            this,
            $"Discard all unsaved changes in '{ws.Document.FileName}'?",
            "Revert All Changes",
            MessageBoxButtons.YesNo,
            MessageBoxIcon.Question);
        if (res != DialogResult.Yes) return;

        ws.RevertAllChanges();
        _statusMainLabel.Text = $"Reverted all changes in {ws.Document.FileName}";
    }

    private void ExportAllMediaForCurrentTab()
    {
        var ws = CurrentWorkspace;
        if (ws == null) return;

        var doc = ws.Document;
        bool exportFiltered = ws.IsFiltered;
        IReadOnlyList<AssetSalad.Core.Models.AssetEntry>? entriesToExport = exportFiltered ? ws.FilteredEntries.ToList() : null;
        int expectedCount = entriesToExport?.Count ?? doc.Entries.Count;
        string filterLabel = ws.ActiveFilterLabel;

        using var fbd = new FolderBrowserDialog
        {
            Description = exportFiltered
                ? $"Choose output folder to export {expectedCount} filtered '{filterLabel}' asset(s) from {doc.FileName}"
                : $"Choose output folder to export ALL assets from {doc.FileName}"
        };
        if (fbd.ShowDialog(this) != DialogResult.OK) return;

        string outputDir = fbd.SelectedPath;
        using var cts = new CancellationTokenSource();

        using var progressForm = new Form
        {
            Text = exportFiltered
                ? $"Exporting {filterLabel} ({expectedCount:N0})..."
                : $"Exporting {doc.FileName}...",
            Width = 460,
            Height = 155,
            FormBorderStyle = FormBorderStyle.FixedDialog,
            StartPosition = FormStartPosition.CenterParent,
            MaximizeBox = false,
            MinimizeBox = false,
            ControlBox = false,
            Font = new Font("Segoe UI", 9F)
        };

        var currentLabel = new Label
        {
            Text = "Preparing export...",
            AutoEllipsis = true,
            Dock = DockStyle.Top,
            Height = 24,
            TextAlign = ContentAlignment.MiddleLeft
        };
        var bar = new ProgressBar
        {
            Dock = DockStyle.Top,
            Height = 24,
            Minimum = 0,
            Maximum = Math.Max(1, doc.Entries.Count),
            Style = ProgressBarStyle.Continuous
        };
        var countLabel = new Label
        {
            Text = "0 / 0 (0%)",
            Dock = DockStyle.Left,
            AutoSize = true,
            TextAlign = ContentAlignment.MiddleLeft
        };
        var cancelBtn = new Button
        {
            Text = "Cancel",
            Width = 92,
            Height = 28,
            Dock = DockStyle.Right
        };
        cancelBtn.Click += (_, _) =>
        {
            cancelBtn.Enabled = false;
            cancelBtn.Text = "Stopping...";
            cts.Cancel();
        };

        var bottomRow = new Panel { Dock = DockStyle.Bottom, Height = 32, Padding = new Padding(0, 4, 0, 0) };
        bottomRow.Controls.Add(countLabel);
        bottomRow.Controls.Add(cancelBtn);

        var pad = new Panel { Dock = DockStyle.Fill, Padding = new Padding(14, 12, 14, 12) };
        pad.Controls.Add(bottomRow);
        pad.Controls.Add(bar);
        pad.Controls.Add(currentLabel);
        progressForm.Controls.Add(pad);
        ThemeManager.ApplyTheme(progressForm);

        var progress = new Progress<(int Current, int Total, string CurrentLabel)>(p =>
        {
            if (progressForm.IsDisposed) return;
            int total = Math.Max(1, p.Total);
            if (bar.Maximum != total) bar.Maximum = total;
            bar.Value = Math.Clamp(p.Current, 0, bar.Maximum);
            int pct = (int)((long)p.Current * 100 / total);
            currentLabel.Text = p.CurrentLabel;
            countLabel.Text = $"{p.Current:N0} / {p.Total:N0} ({pct}%)";
        });

        BatchExportResult? res = null;
        Exception? exportError = null;
        progressForm.Shown += async (_, _) =>
        {
            try
            {
                res = await Task.Run(() => _service.ExportAllMedia(doc, outputDir, progress, cts.Token, entriesToExport));
            }
            catch (Exception ex)
            {
                exportError = ex;
            }
            finally
            {
                if (!progressForm.IsDisposed)
                    progressForm.Close();
            }
        };

        progressForm.ShowDialog(this);

        if (exportError != null)
        {
            MessageBox.Show(this, $"Export failed:\n{exportError.Message}", "Export Error", MessageBoxButtons.OK, MessageBoxIcon.Error);
            return;
        }

        if (res == null) return;

        string title = cts.IsCancellationRequested ? "Export Cancelled" : "Export All Assets";
        MessageBox.Show(
            this,
            $"Exported: {res.ExportedAssets} / {res.TotalAssets} assets{(cts.IsCancellationRequested ? " (cancelled)" : string.Empty)}\n\n" +
            $"Textures:   {res.TexturesExported} / {res.TexturesTotal}\n" +
            $"Sprites:    {res.SpritesExported}\n" +
            $"Sounds:     {res.SoundsExported} / {res.SoundsTotal}\n" +
            $"Meshes:     {res.MeshesExported} / {res.MeshesTotal}\n" +
            $"Animations: {res.AnimationsExported}\n" +
            $"Texts/Font: {res.TextsExported} / {res.FontsExported}\n" +
            $"Other JSON: {res.OtherExported}\n" +
            $"Raw (.bin): {res.RawFallbackCount}\n" +
            $"Errors:     {res.Errors.Count}",
            title,
            MessageBoxButtons.OK,
            MessageBoxIcon.Information);
    }

    private void SaveWithBackupPrompt(AssetSalad.Core.Models.OpenAssetsDocument doc, string? targetPath = null)
    {
        string destination = string.IsNullOrWhiteSpace(targetPath)
            ? doc.FilePath
            : Path.GetFullPath(targetPath);
        string bakPath = destination + ".bak";

        bool? createBackup = null;
        if (!_suppressWarnings &&
            _service.AutoBackupOnSave &&
            File.Exists(destination) &&
            !File.Exists(bakPath) &&
            !_declinedBackups.Contains(destination))
        {
            var res = MessageBox.Show(
                this,
                $"No backup exists yet for '{Path.GetFileName(destination)}'.\n\nCreate a one-time backup (.bak) before saving?\n(If Yes, it will be created once and never touched again.)",
                "Create One-Time Backup?",
                MessageBoxButtons.YesNo,
                MessageBoxIcon.Question);

            if (res == DialogResult.Yes)
            {
                createBackup = true;
            }
            else
            {
                _declinedBackups.Add(destination);
                createBackup = false;
            }
        }

        _service.SaveDocument(doc, targetPath, createBackup);
    }

    private void SaveCurrentDocument()
    {
        var ws = CurrentWorkspace;
        if (ws == null) return;

        try
        {
            SaveWithBackupPrompt(ws.Document);
            ws.RefreshWorkspaceAfterSaveOrReload();
            UpdateTabTitle(_documentsTabControl.SelectedTab!, ws);
            UpdateWindowState();
            _statusMainLabel.Text = $"Saved {ws.Document.FileName}";
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, $"Failed to save:\n{ex.Message}", "Save Error", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }

    private void SaveCurrentDocumentAs()
    {
        var ws = CurrentWorkspace;
        if (ws == null) return;

        using var sfd = new SaveFileDialog
        {
            Title = "Save .assets As",
            Filter = "Unity Assets Files (*.assets)|*.assets|All Files (*.*)|*.*",
            FileName = ws.Document.FileName
        };
        if (sfd.ShowDialog(this) != DialogResult.OK) return;

        try
        {
            SaveWithBackupPrompt(ws.Document, sfd.FileName);
            ws.RefreshWorkspaceAfterSaveOrReload();
            UpdateTabTitle(_documentsTabControl.SelectedTab!, ws);
            UpdateWindowState();
            _statusMainLabel.Text = $"Saved {ws.Document.FileName}";
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, $"Failed to save:\n{ex.Message}", "Save Error", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }

    private bool CloseTab(TabPage tab)
    {
        if (tab.Tag is DocumentWorkspaceControl ws)
        {
            if (ws.Document.IsDirty)
            {
                var res = MessageBox.Show(
                    this,
                    $"Save changes to '{ws.Document.FileName}' before closing?",
                    "Unsaved Changes",
                    MessageBoxButtons.YesNoCancel,
                    MessageBoxIcon.Warning);

                if (res == DialogResult.Cancel) return false;
                if (res == DialogResult.Yes)
                {
                    SaveWithBackupPrompt(ws.Document);
                }
            }
            _service.CloseDocument(ws.Document);
        }

        _documentsTabControl.TabPages.Remove(tab);
        tab.Dispose();
        UpdateWindowState();
        return true;
    }

    private void CloseCurrentTab()
    {
        if (_documentsTabControl.SelectedTab != null)
            CloseTab(_documentsTabControl.SelectedTab);
    }

    private static void UpdateTabTitle(TabPage tab, DocumentWorkspaceControl ws)
    {
        tab.Text = ws.Document.IsDirty ? $"{ws.Document.FileName} *" : ws.Document.FileName;
    }

    private void UpdateWindowState()
    {
        bool hasDocs = _documentsTabControl.TabPages.Count > 0;
        _documentsTabControl.Visible = hasDocs;
        _emptyStatePanel.Visible = !hasDocs;

        var ws = CurrentWorkspace;
        bool hasCurrent = ws != null;
        bool hasAsset = ws?.SelectedEntry != null;

        _saveMenuItem.Enabled = hasCurrent && ws!.Document.IsDirty;
        _saveToolButton.Enabled = hasCurrent && ws!.Document.IsDirty;
        _saveAsMenuItem.Enabled = hasCurrent;
        _revertAllMenuItem.Enabled = hasCurrent && ws!.Document.IsDirty;
        _revertAllToolButton.Enabled = hasCurrent && ws!.Document.IsDirty;
        _exportAllMenuItem.Enabled = hasCurrent;
        _exportAllToolButton.Enabled = hasCurrent;
        if (hasCurrent && ws!.IsFiltered)
        {
            string label = $"Export {ws.ActiveFilterLabel} ({ws.FilteredEntries.Count})";
            _exportAllToolButton.Text = label;
            _exportAllMenuItem.Text = label + "...";
        }
        else
        {
            _exportAllToolButton.Text = "Export All";
            _exportAllMenuItem.Text = "&Export All Assets...";
        }
        _closeTabMenuItem.Enabled = hasCurrent;

        _revertAssetMenuItem.Enabled = hasAsset && (ws!.SelectedEntry!.IsModified || ws.SelectedEntry.IsRemoved);
        _cloneAssetMenuItem.Enabled = hasAsset && !ws!.SelectedEntry!.IsRemoved;
        _exportJsonMenuItem.Enabled = hasAsset;
        _importJsonMenuItem.Enabled = hasAsset && !ws!.SelectedEntry!.IsRemoved;
        _exportRawMenuItem.Enabled = hasAsset;
        _importRawMenuItem.Enabled = hasAsset && !ws!.SelectedEntry!.IsRemoved;
        _removeAssetMenuItem.Enabled = hasAsset && !ws!.SelectedEntry!.IsRemoved;

        if (ws != null)
        {
            var d = ws.Document;
            _statusMainLabel.Text = $"{d.FileName}  •  Unity {d.UnityVersion}";
            _statusMainLabel.ToolTipText = d.FilePath;

            int modCount = d.ModifiedFields.Keys
                .Concat(d.PendingAudioReplacements.Keys)
                .Concat(d.PendingVideoReplacements.Keys)
                .Concat(d.ModifiedRawAssets)
                .Distinct()
                .Count();
            string counts = $"Assets: {d.Entries.Count:N0}";
            if (modCount > 0)
                counts += $"  •  Modified: {modCount}";
            if (d.RemovedAssets.Count > 0)
                counts += $"  •  Removed: {d.RemovedAssets.Count}";
            _statusCountsLabel.Text = counts;
        }
        else
        {
            _statusMainLabel.Text = "Ready - Open or drop a Unity .assets file to start";
            _statusMainLabel.ToolTipText = string.Empty;
            _statusCountsLabel.Text = string.Empty;
        }
    }

    private static void OnFormDragEnter(object? sender, DragEventArgs e)
    {
        if (e.Data?.GetDataPresent(DataFormats.FileDrop) == true)
            e.Effect = DragDropEffects.Copy;
    }

    private void OnFormDragDrop(object? sender, DragEventArgs e)
    {
        if (e.Data?.GetData(DataFormats.FileDrop) is string[] files)
        {
            foreach (string path in files)
            {
                if (Directory.Exists(path))
                    OpenFolder(path);
                else if (File.Exists(path))
                    OpenFile(path);
            }
        }
    }

    private async Task CheckForUpdatesAsync(bool silent)
    {
        var (available, info, error) = await UpdateCheckService.CheckForUpdatesAsync();
        if (IsDisposed)
            return;

        if (available && info != null)
        {
            string notesPreview = string.Empty;
            if (!string.IsNullOrWhiteSpace(info.Notes))
            {
                string trimmed = info.Notes.Trim();
                if (trimmed.Length > 300)
                    trimmed = trimmed[..300] + "...";
                notesPreview = $"\n\n{trimmed}";
            }

            var choice = MessageBox.Show(
                this,
                $"A new version of AssetSalad is available: {info.TagName} (current: {UpdateCheckService.CurrentVersionDisplay}).{notesPreview}\n\nOpen the release page on GitHub?",
                "Update Available",
                MessageBoxButtons.YesNo,
                MessageBoxIcon.Information);

            if (choice == DialogResult.Yes)
            {
                try
                {
                    System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(info.ReleaseUrl)
                    {
                        UseShellExecute = true
                    });
                }
                catch
                {
                    // Ignore shell launch error
                }
            }
            return;
        }

        if (silent)
            return;

        if (!string.IsNullOrEmpty(error))
        {
            MessageBox.Show(this, $"Could not check for updates:\n{error}", "Check for Updates", MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }
        else
        {
            MessageBox.Show(this, $"You are running the latest version ({UpdateCheckService.CurrentVersionDisplay}).", "Check for Updates", MessageBoxButtons.OK, MessageBoxIcon.Information);
        }
    }

    private void OnFormClosing(object? sender, FormClosingEventArgs e)
    {
        while (_documentsTabControl.TabPages.Count > 0)
        {
            if (!CloseTab(_documentsTabControl.TabPages[0]))
            {
                e.Cancel = true;
                return;
            }
        }
        ThemeManager.ThemeChanged -= OnThemeChanged;
        _service.Dispose();
    }
}
