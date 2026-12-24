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
    private ToolStripMenuItem _saveAllMenuItem = null!;
    private ToolStripMenuItem _saveAsMenuItem = null!;
    private ToolStripMenuItem _revertAllMenuItem = null!;
    private ToolStripMenuItem _exportAllMenuItem = null!;
    private ToolStripMenuItem _repackApkMenuItem = null!;
    private ToolStripMenuItem _autoBackupMenuItem = null!;
    private ToolStripMenuItem _suppressWarningsMenuItem = null!;
    private ToolStripMenuItem _loadTpkMenuItem = null!;
    private ToolStripMenuItem _closeTabMenuItem = null!;
    private ToolStripMenuItem _closeAllTabsMenuItem = null!;
    private ToolStripMenuItem _exitMenuItem = null!;
    private ToolStripMenuItem _assetMenu = null!;
    private ToolStripMenuItem _newGameObjectMenuItem = null!;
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
    private ToolStripMenuItem _languageMenu = null!;
    private ToolStripMenuItem _helpMenu = null!;
    private ToolStripMenuItem _checkUpdatesMenuItem = null!;
    private ToolStripMenuItem _aboutMenuItem = null!;

    private ToolStripButton _openToolButton = null!;
    private ToolStripButton _openFolderToolButton = null!;
    private ToolStripButton _saveToolButton = null!;
    private ToolStripButton _saveAllToolButton = null!;
    private ToolStripLabel _saveStatusBadge = null!;
    private DateTime? _lastSavedAtLocal;
    private ToolStripButton _revertAllToolButton = null!;
    private ToolStripButton _exportAllToolButton = null!;
    private ToolStripButton _combinedViewToolButton = null!;
    private ToolStripButton _saladViewerToolButton = null!;
    private ToolStripButton _closeAllToolButton = null!;
    private ToolStripMenuItem _saladViewerMenuItem = null!;
    private SaladViewerForm? _saladViewerForm;
    private TabPage? _combinedTab;
    private CombinedWorkspaceControl? _combinedWorkspace;
    private bool _batchOpening;
    private ToolStripButton _themeToggleButton = null!;
    private Label _emptyHintLabel = null!;
    private Button _emptyOpenButton = null!;
    private bool _suppressWarnings;

    public MainForm(string[]? initialFiles = null)
    {
        Localization.Initialize();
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
        _documentsTabControl.MouseUp += OnDocumentsTabMouseUp;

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
        Localization.LanguageChanged += OnLanguageChanged;
        ApplyLanguage();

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
        _saveAllMenuItem = new ToolStripMenuItem("Save &All", null, (_, _) => SaveAllDirtyDocuments())
        {
            ShortcutKeys = Keys.Control | Keys.Alt | Keys.S
        };
        _saveAsMenuItem = new ToolStripMenuItem("Save &As...", null, (_, _) => SaveCurrentDocumentAs())
        {
            ShortcutKeys = Keys.Control | Keys.Shift | Keys.S
        };
        _revertAllMenuItem = new ToolStripMenuItem("&Revert All Changes", null, (_, _) => RevertAllForCurrentTab());
        _exportAllMenuItem = new ToolStripMenuItem("&Export All Assets...", null, (_, _) => ExportAllMediaForCurrentTab());
        _repackApkMenuItem = new ToolStripMenuItem("Repack to &APK...", null, (_, _) => OpenRepackApkDialog());
        _saladViewerMenuItem = new ToolStripMenuItem("Open Salad&Viewer (Experimental)...", null, (_, _) => OpenSaladViewer())
        {
            Enabled = false
        };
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
        _closeAllTabsMenuItem = new ToolStripMenuItem("Close &All Tabs", null, (_, _) => CloseAllTabs())
        {
            ShortcutKeys = Keys.Control | Keys.Shift | Keys.W,
            Enabled = false
        };
        _exitMenuItem = new ToolStripMenuItem("E&xit", null, (_, _) => Close());

        _fileMenu.DropDownItems.AddRange(new ToolStripItem[]
        {
            _openMenuItem,
            _openFolderMenuItem,
            _saveMenuItem,
            _saveAllMenuItem,
            _saveAsMenuItem,
            _revertAllMenuItem,
            new ToolStripSeparator(),
            _exportAllMenuItem,
            _repackApkMenuItem,
            _saladViewerMenuItem,
            new ToolStripSeparator(),
            _closeTabMenuItem,
            _closeAllTabsMenuItem,
            _exitMenuItem
        });

        _assetMenu = new ToolStripMenuItem("&Asset");
        _newGameObjectMenuItem = new ToolStripMenuItem("&New 3D GameObject...", null, (_, _) => CurrentWorkspace?.CreateNew3DGameObjectDialog())
        {
            ShortcutKeys = Keys.Control | Keys.N
        };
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
            _newGameObjectMenuItem,
            new ToolStripSeparator(),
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

        _languageMenu = new ToolStripMenuItem("&Language");
        RebuildLanguageMenu();

        _settingsMenu = new ToolStripMenuItem("&Settings");
        _settingsMenu.DropDownItems.AddRange(new ToolStripItem[]
        {
            _autoBackupMenuItem,
            _suppressWarningsMenuItem,
            new ToolStripSeparator(),
            _loadTpkMenuItem,
            new ToolStripSeparator(),
            _themeMenu,
            _languageMenu
        });

        _helpMenu = new ToolStripMenuItem("&Help");
        _checkUpdatesMenuItem = new ToolStripMenuItem("Check for &Updates...", null, (_, _) => _ = CheckForUpdatesAsync(silent: false));
        _aboutMenuItem = new ToolStripMenuItem("&About AssetSalad", null, (_, _) =>
        {
            using var dlg = new AboutDialog();
            dlg.ShowDialog(this);
        });
        _helpMenu.DropDownItems.AddRange(new ToolStripItem[] { _checkUpdatesMenuItem, new ToolStripSeparator(), _aboutMenuItem });

        menu.Items.AddRange(new ToolStripItem[] { _fileMenu, _assetMenu, _settingsMenu, _helpMenu });
        return menu;
    }

    private void OnThemeChanged(object? sender, EventArgs e)
    {
        if (!IsDisposed)
            ApplyCurrentTheme();
    }

    private void OnLanguageChanged(object? sender, EventArgs e)
    {
        if (!IsDisposed)
            ApplyLanguage();
    }

    private void RebuildLanguageMenu()
    {
        _languageMenu.DropDownItems.Clear();
        foreach (var language in Localization.Languages)
        {
            string code = language.Code;
            var item = new ToolStripMenuItem(language.DisplayName, null, (_, _) => Localization.SetLanguage(code))
            {
                Checked = string.Equals(Localization.CurrentCode, code, StringComparison.OrdinalIgnoreCase)
            };
            _languageMenu.DropDownItems.Add(item);
        }
        _languageMenu.DropDownItems.Add(new ToolStripSeparator());
        _languageMenu.DropDownItems.Add(new ToolStripMenuItem(
            Localization.T("menu_language_reload"), null, (_, _) => Localization.Reload()));
    }

    private void ApplyLanguage()
    {
        if (IsDisposed)
            return;

        _fileMenu.Text = T("menu_file");
        _openMenuItem.Text = T("menu_open");
        _openFolderMenuItem.Text = T("menu_open_folder");
        _saveMenuItem.Text = T("menu_save");
        _saveAllMenuItem.Text = T("menu_save_all");
        _saveAsMenuItem.Text = T("menu_save_as");
        _revertAllMenuItem.Text = T("menu_revert_all");
        _exportAllMenuItem.Text = T("menu_export_all");
        _repackApkMenuItem.Text = T("menu_repack_apk");
        _saladViewerMenuItem.Text = T("menu_saladviewer");
        _closeTabMenuItem.Text = T("menu_close_tab");
        _closeAllTabsMenuItem.Text = T("menu_close_all_tabs");
        _exitMenuItem.Text = T("menu_exit");

        _assetMenu.Text = T("menu_asset");
        _newGameObjectMenuItem.Text = T("menu_new_gameobject");
        _revertAssetMenuItem.Text = T("menu_revert_asset");
        _cloneAssetMenuItem.Text = T("menu_clone_asset");
        _exportJsonMenuItem.Text = T("menu_export_json");
        _importJsonMenuItem.Text = T("menu_import_json");
        _exportRawMenuItem.Text = T("menu_export_raw");
        _importRawMenuItem.Text = T("menu_import_raw");
        _removeAssetMenuItem.Text = T("menu_mark_removed");

        _settingsMenu.Text = T("menu_settings");
        _autoBackupMenuItem.Text = T("menu_auto_backup");
        _suppressWarningsMenuItem.Text = T("menu_disable_warnings");
        _loadTpkMenuItem.Text = T("menu_load_tpk");
        _themeMenu.Text = T("menu_theme");
        _themeDarkItem.Text = T("menu_theme_dark");
        _themeLightItem.Text = T("menu_theme_light");
        _languageMenu.Text = T("menu_language");
        _helpMenu.Text = T("menu_help");
        _checkUpdatesMenuItem.Text = T("menu_check_updates");
        _aboutMenuItem.Text = T("menu_about");

        _openToolButton.Text = T("tb_open");
        _openFolderToolButton.Text = T("tb_open_folder");
        _openFolderToolButton.ToolTipText = T("tb_open_folder_tip");
        _saveToolButton.ToolTipText = T("tb_save_tip");
        _saveAllToolButton.ToolTipText = T("tb_save_all_tip");
        _revertAllToolButton.Text = T("tb_revert");
        _revertAllToolButton.ToolTipText = T("tb_revert_tip");
        _combinedViewToolButton.Text = T("tb_all_files");
        _combinedViewToolButton.ToolTipText = T("tb_all_files_tip");
        _saladViewerToolButton.Text = T("tb_saladviewer");
        _saladViewerToolButton.ToolTipText = T("tb_saladviewer_tip");
        _closeAllToolButton.Text = T("tb_close_all");
        _closeAllToolButton.ToolTipText = T("tb_close_all_tip");
        _themeToggleButton.Text = ThemeManager.IsDark ? T("tb_light_theme") : T("tb_dark_theme");
        _themeToggleButton.ToolTipText = ThemeManager.IsDark ? T("tb_to_light") : T("tb_to_dark");

        _emptyHintLabel.Text = "AssetSalad\n" + T("empty_hint");
        _emptyOpenButton.Text = T("empty_open_btn");

        RebuildLanguageMenu();
        UpdateWindowState();
        RefreshCombinedTab();
    }

    private static string T(string key) => Localization.T(key);

    private void ApplyCurrentTheme()
    {
        _themeDarkItem.Checked = ThemeManager.IsDark;
        _themeLightItem.Checked = !ThemeManager.IsDark;
        _themeToggleButton.Text = ThemeManager.IsDark ? T("tb_light_theme") : T("tb_dark_theme");
        _themeToggleButton.ToolTipText = ThemeManager.IsDark ? T("tb_to_light") : T("tb_to_dark");

        ThemeManager.ApplyTheme(this);
    }

    private ToolStrip BuildToolStrip()
    {
        var ts = new ToolStrip { GripStyle = ToolStripGripStyle.Hidden };

        _openToolButton = new ToolStripButton("Open", null, (_, _) => OpenFileDialogAndLoad());
        _openFolderToolButton = new ToolStripButton("Open Folder", null, (_, _) => OpenFolderDialogAndLoad())
        {
            ToolTipText = "Open a Unity folder and choose which files to load (Ctrl+Shift+O)"
        };
        _saveToolButton = new ToolStripButton("Save", null, (_, _) => SaveCurrentDocument())
        {
            ToolTipText = "Save current file (Ctrl+S)"
        };
        _saveAllToolButton = new ToolStripButton("Save All", null, (_, _) => SaveAllDirtyDocuments())
        {
            ToolTipText = "Save all modified Unity files (Ctrl+Alt+S)",
            Visible = false
        };
        _saveStatusBadge = new ToolStripLabel("Saved")
        {
            Tag = "CustomColor",
            Font = new Font("Segoe UI", 8.5F, FontStyle.Regular),
            Padding = new Padding(7, 2, 7, 2),
            Margin = new Padding(6, 2, 4, 2),
            Visible = false
        };
        _revertAllToolButton = new ToolStripButton("Revert", null, (_, _) => RevertAllForCurrentTab())
        {
            ToolTipText = "Revert all unsaved changes back to the last saved state"
        };
        _exportAllToolButton = new ToolStripButton("Export All", null, (_, _) => ExportAllMediaForCurrentTab());
        _combinedViewToolButton = new ToolStripButton("All Files", null, (_, _) => FocusOrOpenCombinedTab())
        {
            ToolTipText = "View all open files together in one table",
            Enabled = false
        };
        _saladViewerToolButton = new ToolStripButton("SaladViewer (Exp.)", null, (_, _) => OpenSaladViewer())
        {
            ToolTipText = "Experimental 3D scene viewer with materials in a separate window",
            Enabled = false
        };
        _closeAllToolButton = new ToolStripButton("Close All", null, (_, _) => CloseAllTabs())
        {
            ToolTipText = "Close all open tabs and the SaladViewer window (Ctrl+Shift+W)",
            Enabled = false
        };
        _themeToggleButton = new ToolStripButton("Light Theme", null, (_, _) => ThemeManager.ToggleTheme())
        {
            Alignment = ToolStripItemAlignment.Right
        };

        ts.Items.AddRange(new ToolStripItem[]
        {
            _openToolButton,
            _openFolderToolButton,
            new ToolStripSeparator(),
            _saveToolButton,
            _saveAllToolButton,
            _revertAllToolButton,
            new ToolStripSeparator(),
            _exportAllToolButton,
            _combinedViewToolButton,
            _saladViewerToolButton,
            _closeAllToolButton,
            _saveStatusBadge,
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
            Localization.ShowMessageBox(this, "ClassData loaded. Re-open any stripped .assets tabs to apply.", "ClassData Loaded", MessageBoxButtons.OK, MessageBoxIcon.Information);
        }
        catch (Exception ex)
        {
            Localization.ShowMessageBox(this, $"Failed to load .tpk:\n{ex.Message}", "Open Error", MessageBoxButtons.OK, MessageBoxIcon.Error);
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
            Localization.ShowMessageBox(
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
            Localization.ShowMessageBox(
                this,
                $"No Unity .assets / bundle files were found in '{Path.GetFileName(dir)}'.",
                "Open Folder...",
                MessageBoxButtons.OK,
                MessageBoxIcon.Information);
            return;
        }

        bool focusCombined = false;
        List<string> toOpen = files;
        if (files.Count > 1)
        {
            var picked = ShowFolderFilePicker(dir, files, out focusCombined);
            if (picked == null || picked.Count == 0)
                return;
            toOpen = picked;
        }

        _ = OpenFolderFilesAsync(toOpen, focusCombined);
    }

    private async Task OpenFolderFilesAsync(List<string> toOpen, bool focusCombined)
    {
        Cursor? oldCursor = Cursor;
        Cursor = Cursors.WaitCursor;
        _batchOpening = true;
        _documentsTabControl.SuspendLayout();
        TabPage? lastOpenedTab = null;
        try
        {
            for (int i = 0; i < toOpen.Count; i++)
            {
                string file = toOpen[i];
                string fullPath = Path.GetFullPath(file);
                bool alreadyOpen = false;
                foreach (TabPage tab in _documentsTabControl.TabPages)
                {
                    if (tab.Tag is DocumentWorkspaceControl ws &&
                        string.Equals(ws.Document.FilePath, fullPath, StringComparison.OrdinalIgnoreCase))
                    {
                        alreadyOpen = true;
                        lastOpenedTab = tab;
                        break;
                    }
                }
                if (alreadyOpen)
                    continue;

                _statusMainLabel.Text = $"Opening {i + 1}/{toOpen.Count}: {Path.GetFileName(fullPath)}...";
                await Task.Yield();
                try
                {
                    var docs = await Task.Run(() => _service.OpenAnyFile(fullPath));
                    if (IsDisposed)
                        return;

                    foreach (var doc in docs)
                    {
                        var ws = CreateWorkspaceControl(doc);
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
                        UpdateTabTitle(tab, ws);
                        ThemeManager.ApplyTheme(tab);
                        lastOpenedTab = tab;
                    }
                }
                catch (Exception ex)
                {
                    if (!IsDisposed)
                        Localization.ShowMessageBox(this, string.Format(Localization.T("dlg_open_error_body"), Path.GetFileName(file), ex.Message), Localization.T("dlg_open_error_title"), MessageBoxButtons.OK, MessageBoxIcon.Error);
                }
            }
        }
        finally
        {
            if (!IsDisposed)
            {
                _batchOpening = false;
                _documentsTabControl.ResumeLayout();
                RefreshCombinedTab();
                if (focusCombined && _combinedTab != null && _documentsTabControl.TabPages.Contains(_combinedTab))
                    _documentsTabControl.SelectedTab = _combinedTab;
                else if (lastOpenedTab != null && _documentsTabControl.TabPages.Contains(lastOpenedTab))
                    _documentsTabControl.SelectedTab = lastOpenedTab;
                UpdateWindowState();
                Cursor = oldCursor;
            }
        }
    }

    private List<string>? ShowFolderFilePicker(string rootDir, List<string> files, out bool openCombinedTab)
    {
        openCombinedTab = true;
        using var dlg = new Form
        {
            Text = $"Open Folder - {Path.GetFileName(rootDir)} ({files.Count} files)",
            Width = 520,
            Height = 460,
            StartPosition = FormStartPosition.CenterParent,
            FormBorderStyle = FormBorderStyle.SizableToolWindow,
            MinimumSize = new Size(380, 300),
            Icon = IconHelper.LoadAppIcon(),
            Font = new Font("Segoe UI", 9F)
        };

        var hint = new Label
        {
            Text = "Select the Unity files to open (pick 2+ to view them together in 'All Files'):",
            Dock = DockStyle.Top,
            Height = 28,
            Padding = new Padding(10, 8, 10, 0)
        };

        var list = new CheckedListBox
        {
            Dock = DockStyle.Fill,
            CheckOnClick = true,
            IntegralHeight = false
        };
        foreach (string f in files)
        {
            string rel = Path.GetRelativePath(rootDir, f);
            long bytes = 0;
            try { bytes = new FileInfo(f).Length; } catch { /* ignore */ }
            string size = bytes >= 1024 * 1024
                ? $"{bytes / (1024.0 * 1024.0):F1} MB"
                : $"{bytes / 1024.0:F0} KB";
            list.Items.Add($"{rel}   ({size})", isChecked: true);
        }

        var combinedCheck = new CheckBox
        {
            Text = "Focus 'All Files' combined table after opening",
            Checked = true,
            Dock = DockStyle.Bottom,
            Height = 26,
            Padding = new Padding(10, 2, 10, 2)
        };

        var bar = new Panel { Dock = DockStyle.Bottom, Height = 42, Padding = new Padding(8, 6, 8, 6) };
        var selectAllBtn = new Button { Text = "All", Width = 54, Height = 28, Dock = DockStyle.Left };
        var selectNoneBtn = new Button { Text = "None", Width = 60, Height = 28, Dock = DockStyle.Left };
        selectAllBtn.Click += (_, _) => { for (int i = 0; i < list.Items.Count; i++) list.SetItemChecked(i, true); };
        selectNoneBtn.Click += (_, _) => { for (int i = 0; i < list.Items.Count; i++) list.SetItemChecked(i, false); };

        var openBtn = new Button { Text = "Open Selected", DialogResult = DialogResult.OK, Width = 112, Height = 28, Dock = DockStyle.Right, Tag = "PrimaryAccent" };
        var cancelBtn = new Button { Text = "Cancel", DialogResult = DialogResult.Cancel, Width = 80, Height = 28, Dock = DockStyle.Right };

        bar.Controls.Add(selectNoneBtn);
        bar.Controls.Add(selectAllBtn);
        bar.Controls.Add(openBtn);
        bar.Controls.Add(cancelBtn);

        dlg.Controls.Add(list);
        dlg.Controls.Add(combinedCheck);
        dlg.Controls.Add(bar);
        dlg.Controls.Add(hint);
        dlg.AcceptButton = openBtn;
        dlg.CancelButton = cancelBtn;
        ThemeManager.ApplyTheme(dlg);

        if (dlg.ShowDialog(this) != DialogResult.OK)
            return null;

        openCombinedTab = combinedCheck.Checked;
        var selected = new List<string>();
        foreach (int idx in list.CheckedIndices)
            selected.Add(files[idx]);
        return selected;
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

        _batchOpening = true;
        try
        {
            foreach (string file in ofd.FileNames)
                OpenFile(file);
        }
        finally
        {
            _batchOpening = false;
            RefreshCombinedTab();
            UpdateWindowState();
        }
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
                var choice = Localization.ShowMessageBox(
                    this,
                    string.Format(Localization.T("dlg_stream_confirm"), Path.GetFileName(fullPath), Path.GetFileName(companion)),
                    Localization.T("dlg_stream_title"),
                    MessageBoxButtons.YesNo,
                    MessageBoxIcon.Information);
                if (choice == DialogResult.Yes)
                    OpenFile(companion);
            }
            else
            {
                Localization.ShowMessageBox(
                    this,
                    string.Format(Localization.T("dlg_stream_info"), Path.GetFileName(fullPath)),
                    Localization.T("dlg_stream_title"),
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
                Localization.ShowMessageBox(this, string.Format(Localization.T("dlg_no_entries_body"), Path.GetFileName(fullPath)), Localization.T("dlg_no_entries_title"), MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }

            foreach (var doc in docs)
            {
                var ws = CreateWorkspaceControl(doc);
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
            if (!_batchOpening)
            {
                RefreshCombinedTab();
                UpdateWindowState();
            }
        }
        catch (Exception ex)
        {
            Localization.ShowMessageBox(this, string.Format(Localization.T("dlg_open_error_body"), Path.GetFileName(path), ex.Message), Localization.T("dlg_open_error_title"), MessageBoxButtons.OK, MessageBoxIcon.Error);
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

        var ws = CreateWorkspaceControl(targetDoc);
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
        RefreshCombinedTab();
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

        var res = Localization.ShowMessageBox(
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
        if (ReferenceEquals(_documentsTabControl.SelectedTab, _combinedTab) && _combinedTab != null)
        {
            ExportAllOpenDocuments();
            return;
        }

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
                : Localization.Format("dlg_export_title", doc.FileName),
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
            Text = Localization.T("dlg_export_prep"),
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
            cancelBtn.Text = Localization.T("dlg_stopping");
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
            Localization.ShowMessageBox(this, string.Format(Localization.T("dlg_export_failed_body"), exportError.Message), Localization.T("dlg_export_failed_title"), MessageBoxButtons.OK, MessageBoxIcon.Error);
            return;
        }

        if (res == null) return;

        string title = cts.IsCancellationRequested ? Localization.T("dlg_export_cancelled") : Localization.T("dlg_export_done");
        Localization.ShowMessageBox(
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

    private void ExportAllOpenDocuments()
    {
        var docs = new List<AssetSalad.Core.Models.OpenAssetsDocument>();
        foreach (TabPage tab in _documentsTabControl.TabPages)
        {
            if (tab.Tag is DocumentWorkspaceControl ws)
                docs.Add(ws.Document);
        }
        if (docs.Count == 0) return;

        using var fbd = new FolderBrowserDialog
        {
            Description = $"Choose output folder to export ALL assets from {docs.Count} open files (one subfolder per file)"
        };
        if (fbd.ShowDialog(this) != DialogResult.OK) return;

        int totalExported = 0, totalAssets = 0, totalErrors = 0;
        Cursor? oldCursor = Cursor;
        Cursor = Cursors.WaitCursor;
        try
        {
            foreach (var doc in docs)
            {
                string subOut = Path.Combine(fbd.SelectedPath, Path.GetFileNameWithoutExtension(doc.FileName));
                var res = _service.ExportAllMedia(doc, subOut);
                totalExported += res.ExportedAssets;
                totalAssets += res.TotalAssets;
                totalErrors += res.Errors.Count;
            }
        }
        finally
        {
            Cursor = oldCursor;
        }

        Localization.ShowMessageBox(
            this,
            string.Format(Localization.T("dlg_export_complete_body"), totalExported, totalAssets, docs.Count, totalErrors),
            Localization.T("dlg_export_complete_title"),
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
            var res = Localization.ShowMessageBox(
                this,
                string.Format(Localization.T("dlg_backup_body"), Path.GetFileName(destination)),
                Localization.T("dlg_backup_title"),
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
        if (ws == null)
        {
            SaveAllDirtyDocuments();
            return;
        }

        try
        {
            SaveWithBackupPrompt(ws.Document);
            ws.RefreshWorkspaceAfterSaveOrReload();
            _lastSavedAtLocal = DateTime.Now;
            UpdateTabTitle(_documentsTabControl.SelectedTab!, ws);
            UpdateWindowState();

            var remaining = _service.GetDirtyDocuments();
            _statusMainLabel.Text = remaining.Count == 0
                ? string.Format(Localization.T("status_saved_file"), ws.Document.FileName, _lastSavedAtLocal.Value.ToString("HH:mm:ss"))
                : string.Format(Localization.T("status_saved_file_other"), ws.Document.FileName, remaining.Count);
        }
        catch (Exception ex)
        {
            Localization.ShowMessageBox(this, string.Format(Localization.T("dlg_save_error_body"), ex.Message), Localization.T("dlg_save_error_title"), MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }

    public bool SaveAllDirtyDocuments()
    {
        var dirtyDocs = _service.GetDirtyDocuments();
        if (dirtyDocs.Count == 0)
            return true;

        var errors = new List<string>();
        int savedCount = 0;
        foreach (var doc in dirtyDocs)
        {
            try
            {
                SaveWithBackupPrompt(doc);
                savedCount++;
                foreach (TabPage tab in _documentsTabControl.TabPages)
                {
                    if (tab.Tag is DocumentWorkspaceControl ws && ReferenceEquals(ws.Document, doc))
                    {
                        ws.RefreshWorkspaceAfterSaveOrReload();
                        UpdateTabTitle(tab, ws);
                        break;
                    }
                }
            }
            catch (Exception ex)
            {
                errors.Add($"{doc.FileName}: {ex.Message}");
            }
        }

        if (_combinedWorkspace != null)
            _combinedWorkspace.SetDocuments(GetOpenDocuments());

        if (savedCount > 0)
            _lastSavedAtLocal = DateTime.Now;

        UpdateWindowState();

        if (errors.Count > 0)
        {
            Localization.ShowMessageBox(this, string.Format(Localization.T("dlg_save_all_errors_body"), savedCount, string.Join("\n", errors)), Localization.T("dlg_save_all_errors_title"), MessageBoxButtons.OK, MessageBoxIcon.Error);
            return false;
        }

        _statusMainLabel.Text = string.Format(Localization.T("status_all_saved"), savedCount, _lastSavedAtLocal!.Value.ToString("HH:mm:ss"));
        return true;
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
            _lastSavedAtLocal = DateTime.Now;
            UpdateTabTitle(_documentsTabControl.SelectedTab!, ws);
            UpdateWindowState();
            _statusMainLabel.Text = string.Format(Localization.T("status_saved_file"), ws.Document.FileName, _lastSavedAtLocal.Value.ToString("HH:mm:ss"));
        }
        catch (Exception ex)
        {
            Localization.ShowMessageBox(this, string.Format(Localization.T("dlg_save_error_body"), ex.Message), Localization.T("dlg_save_error_title"), MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }

    private bool CloseTab(TabPage tab)
    {
        if (ReferenceEquals(tab, _combinedTab))
        {
            _documentsTabControl.TabPages.Remove(tab);
            tab.Dispose();
            _combinedTab = null;
            _combinedWorkspace = null;
            UpdateWindowState();
            return true;
        }

        if (tab.Tag is DocumentWorkspaceControl ws)
        {
            if (ws.Document.IsDirty)
            {
                var res = Localization.ShowMessageBox(
                    this,
                    $"Save changes to '{ws.Document.FileName}' before closing?",
                    "Unsaved Changes",
                    MessageBoxButtons.YesNoCancel,
                    MessageBoxIcon.Warning);

                if (res == DialogResult.Cancel) return false;
                if (res == DialogResult.Yes)
                {
                    try
                    {
                        SaveWithBackupPrompt(ws.Document);
                    }
                    catch (Exception ex)
                    {
                        Localization.ShowMessageBox(
                            this,
                            $"Failed to save '{ws.Document.FileName}':\n{ex.Message}\n\nThe tab was kept open so you don't lose changes.",
                            "Save Error",
                            MessageBoxButtons.OK,
                            MessageBoxIcon.Error);
                        return false;
                    }
                }
            }
            _service.CloseDocument(ws.Document);
        }

        _documentsTabControl.TabPages.Remove(tab);
        tab.Dispose();
        RefreshCombinedTab();
        UpdateWindowState();
        return true;
    }

    private List<AssetSalad.Core.Models.OpenAssetsDocument> GetOpenDocuments()
    {
        var openDocs = new List<AssetSalad.Core.Models.OpenAssetsDocument>();
        foreach (TabPage tab in _documentsTabControl.TabPages)
        {
            if (tab.Tag is DocumentWorkspaceControl ws)
                openDocs.Add(ws.Document);
        }
        return openDocs;
    }

    private DocumentWorkspaceControl CreateWorkspaceControl(AssetSalad.Core.Models.OpenAssetsDocument doc)
    {
        var ws = new DocumentWorkspaceControl(_service, doc)
        {
            GetOpenDocuments = GetOpenDocuments,
            ExternalDocumentModified = modifiedDoc =>
            {
                if (IsDisposed) return;
                foreach (TabPage tab in _documentsTabControl.TabPages)
                {
                    if (tab.Tag is DocumentWorkspaceControl existingWs && ReferenceEquals(existingWs.Document, modifiedDoc))
                    {
                        UpdateTabTitle(tab, existingWs);
                        break;
                    }
                }
                UpdateWindowState();
            }
        };
        ws.OpenPrefabInViewerRequested += (targetDoc, rootGoPathId, prefabName) =>
            OpenSaladViewerForPrefab(targetDoc, rootGoPathId, prefabName);
        return ws;
    }

    private void OpenSaladViewerForPrefab(AssetSalad.Core.Models.OpenAssetsDocument doc, long rootGoPathId, string prefabName)
    {
        if (_saladViewerForm == null || _saladViewerForm.IsDisposed)
        {
            OpenSaladViewer();
        }
        if (_saladViewerForm != null && !_saladViewerForm.IsDisposed)
        {
            _saladViewerForm.BringToFront();
            _saladViewerForm.Focus();
            _saladViewerForm.EnterIsolatedPrefabMode(doc, rootGoPathId, prefabName);
        }
    }

    private void OpenSaladViewer()
    {
        if (GetOpenDocuments().Count == 0)
        {
            Localization.ShowMessageBox(this, "Open a Unity scene or .assets file first.", "SaladViewer (Experimental)", MessageBoxButtons.OK, MessageBoxIcon.Information);
            return;
        }

        if (_saladViewerForm != null && !_saladViewerForm.IsDisposed)
        {
            _saladViewerForm.SetPreferredScene(CurrentWorkspace?.Document);
            _saladViewerForm.BringToFront();
            _saladViewerForm.Focus();
            _ = _saladViewerForm.LoadSceneAsync();
            return;
        }

        _saladViewerForm = new SaladViewerForm(
            _service,
            GetOpenDocuments,
            (doc, pathId) =>
            {
                if (IsDisposed) return;
                BringToFront();
                Focus();
                NavigateToDocumentAndAsset(doc, pathId);
            },
            CurrentWorkspace?.Document,
            modifiedDoc =>
            {
                if (IsDisposed) return;
                foreach (TabPage tab in _documentsTabControl.TabPages)
                {
                    if (tab.Tag is DocumentWorkspaceControl ws && ReferenceEquals(ws.Document, modifiedDoc))
                    {
                        UpdateTabTitle(tab, ws);
                        break;
                    }
                }
                if (_combinedWorkspace != null)
                    _combinedWorkspace.SetDocuments(GetOpenDocuments());
                UpdateWindowState();
            },
            SaveAllDirtyDocuments);
        _saladViewerForm.FormClosed += (_, _) => _saladViewerForm = null;
        _saladViewerForm.Show();
    }

    private void FocusOrOpenCombinedTab()
    {
        RefreshCombinedTab();
        if (_combinedTab != null && _documentsTabControl.TabPages.Contains(_combinedTab))
            _documentsTabControl.SelectedTab = _combinedTab;
    }

    private void RefreshCombinedTab()
    {
        var openDocs = new List<AssetSalad.Core.Models.OpenAssetsDocument>();
        foreach (TabPage tab in _documentsTabControl.TabPages)
        {
            if (tab.Tag is DocumentWorkspaceControl ws)
                openDocs.Add(ws.Document);
        }

        _combinedViewToolButton.Enabled = openDocs.Count >= 2;

        if (openDocs.Count < 2)
        {
            if (_combinedTab != null)
            {
                _documentsTabControl.TabPages.Remove(_combinedTab);
                _combinedTab.Dispose();
                _combinedTab = null;
                _combinedWorkspace = null;
            }
            return;
        }

        if (_combinedTab == null || _combinedWorkspace == null)
        {
            _combinedWorkspace = new CombinedWorkspaceControl(_service);
            _combinedWorkspace.NavigateRequested += (_, target) => NavigateToDocumentAndAsset(target.Doc, target.PathId);
            _combinedTab = new TabPage(string.Format(Localization.T("combined_tab_label"), openDocs.Count)) { Tag = _combinedWorkspace };
            _combinedTab.Controls.Add(_combinedWorkspace);
            _documentsTabControl.TabPages.Insert(0, _combinedTab);
            ThemeManager.ApplyTheme(_combinedTab);
        }
        else
        {
            _combinedTab.Text = string.Format(Localization.T("combined_tab_label"), openDocs.Count);
        }

        _combinedWorkspace.SetDocuments(openDocs);
    }

    private void CloseCurrentTab()
    {
        if (_documentsTabControl.SelectedTab != null)
            CloseTab(_documentsTabControl.SelectedTab);
    }

    private void OnDocumentsTabMouseUp(object? sender, MouseEventArgs e)
    {
        if (e.Button != MouseButtons.Right)
            return;

        for (int i = 0; i < _documentsTabControl.TabCount; i++)
        {
            if (!_documentsTabControl.GetTabRect(i).Contains(e.Location))
                continue;

            _documentsTabControl.SelectedIndex = i;
            var tab = _documentsTabControl.TabPages[i];
            bool isCombined = ReferenceEquals(tab, _combinedTab);
            bool hasOtherDocs = _documentsTabControl.TabPages.Cast<TabPage>()
                .Any(t => !ReferenceEquals(t, tab) && t.Tag is DocumentWorkspaceControl);

            var menu = new ContextMenuStrip { ShowImageMargin = false };
            ThemeManager.ApplyTheme(menu);
            menu.Items.Add(new ToolStripMenuItem("Close Tab", null, (_, _) => CloseTab(tab)));
            menu.Items.Add(new ToolStripMenuItem("Close Other Tabs", null, (_, _) => CloseOtherTabs(tab))
            {
                Enabled = !isCombined && hasOtherDocs
            });
            menu.Items.Add(new ToolStripMenuItem("Close All Tabs", null, (_, _) => CloseAllTabs())
            {
                ShortcutKeyDisplayString = "Ctrl+Shift+W"
            });
            menu.Closed += (_, _) => BeginInvoke(() => { if (!menu.IsDisposed) menu.Dispose(); });
            menu.Show(_documentsTabControl, e.Location);
            return;
        }
    }

    private void CloseAllTabs()
    {
        var tabs = _documentsTabControl.TabPages.Cast<TabPage>().ToList();
        if (tabs.Count == 0)
            return;

        var docTabs = tabs.Where(t => t.Tag is DocumentWorkspaceControl).ToList();
        if (!ConfirmCloseTabs(docTabs, "dlg_close_all_title"))
            return;

        CloseTabsCore(tabs);
        if (_documentsTabControl.TabPages.Count == 0)
        {
            if (_saladViewerForm != null && !_saladViewerForm.IsDisposed)
                _saladViewerForm.Close();
            _statusMainLabel.Text = Localization.T("status_all_tabs_closed");
        }
    }

    private void CloseOtherTabs(TabPage keepTab)
    {
        if (ReferenceEquals(keepTab, _combinedTab) || keepTab.Tag is not DocumentWorkspaceControl)
            return;

        var otherDocs = _documentsTabControl.TabPages.Cast<TabPage>()
            .Where(t => !ReferenceEquals(t, keepTab) && t.Tag is DocumentWorkspaceControl)
            .ToList();
        if (otherDocs.Count == 0)
            return;

        if (!ConfirmCloseTabs(otherDocs, "dlg_close_other_title"))
            return;

        CloseTabsCore(otherDocs);
        _documentsTabControl.SelectedTab = keepTab;
        _statusMainLabel.Text = string.Format(Localization.T("status_closed_other_tabs"), otherDocs.Count);
    }

    private bool ConfirmCloseTabs(IReadOnlyList<TabPage> tabs, string title)
    {
        var dirtyDocs = tabs
            .Select(t => (t.Tag as DocumentWorkspaceControl)?.Document)
            .Where(d => d != null && d.IsDirty)
            .Distinct()
            .ToList();
        if (dirtyDocs.Count == 0)
            return true;

        string list = string.Join("\n", dirtyDocs.Take(8).Select(d => $"- {d!.FileName}"));
        if (dirtyDocs.Count > 8)
            list += $"\n... +{dirtyDocs.Count - 8}";
        var res = Localization.ShowMessageBox(
            this,
            string.Format(Localization.T("dlg_close_tabs_body"), tabs.Count, dirtyDocs.Count, list),
            Localization.T(title),
            MessageBoxButtons.YesNoCancel,
            MessageBoxIcon.Warning);

        if (res == DialogResult.Cancel)
            return false;
        if (res == DialogResult.Yes)
            return SaveAllDirtyDocuments();
        return true;
    }

    private void CloseTabsCore(IReadOnlyList<TabPage> tabs)
    {
        _documentsTabControl.SuspendLayout();
        try
        {
            foreach (var tab in tabs)
            {
                if (ReferenceEquals(tab, _combinedTab))
                {
                    _combinedTab = null;
                    _combinedWorkspace = null;
                }
                else if (tab.Tag is DocumentWorkspaceControl ws)
                {
                    _service.CloseDocument(ws.Document);
                }

                if (_documentsTabControl.TabPages.Contains(tab))
                    _documentsTabControl.TabPages.Remove(tab);
                tab.Dispose();
            }
        }
        finally
        {
            _documentsTabControl.ResumeLayout();
        }

        RefreshCombinedTab();
        UpdateWindowState();
    }

    private static void UpdateTabTitle(TabPage tab, DocumentWorkspaceControl ws)
    {
        tab.Text = ws.Document.IsDirty ? $"{ws.Document.FileName} *" : ws.Document.FileName;
    }

    private void UpdateWindowState()
    {
        if (_batchOpening)
            return;
        bool hasDocs = _documentsTabControl.TabPages.Count > 0;
        _documentsTabControl.Visible = hasDocs;
        _emptyStatePanel.Visible = !hasDocs;
        _saladViewerToolButton.Enabled = hasDocs;
        _saladViewerMenuItem.Enabled = hasDocs;
        _closeAllTabsMenuItem.Enabled = hasDocs;
        _closeAllToolButton.Enabled = hasDocs;

        var ws = CurrentWorkspace;
        bool hasCurrent = ws != null;
        bool onCombinedTab = _combinedTab != null && ReferenceEquals(_documentsTabControl.SelectedTab, _combinedTab);
        bool hasAsset = ws?.SelectedEntry != null;

        var dirtyDocs = _service.GetDirtyDocuments();
        int totalOpen = GetOpenDocuments().Count;
        bool currentDirty = hasCurrent && ws!.Document.IsDirty;
        bool saveCurrentEnabled = currentDirty || (onCombinedTab && dirtyDocs.Count > 0);

        _saveMenuItem.Enabled = saveCurrentEnabled;
        _saveToolButton.Enabled = saveCurrentEnabled;
        _saveToolButton.Text = onCombinedTab && dirtyDocs.Count > 0
            ? string.Format(Localization.T("tb_save_all_count"), dirtyDocs.Count)
            : (currentDirty ? Localization.T("tb_save") + " *" : Localization.T("tb_save"));
        _saveToolButton.Tag = saveCurrentEnabled ? "SavePending" : null;

        bool showSaveAll = totalOpen > 1 || dirtyDocs.Count > 1 ||
            (dirtyDocs.Count == 1 && (!hasCurrent || !ReferenceEquals(dirtyDocs[0], ws!.Document)));
        _saveAllToolButton.Visible = showSaveAll && !onCombinedTab;
        _saveAllToolButton.Enabled = dirtyDocs.Count > 0;
        _saveAllToolButton.Text = dirtyDocs.Count > 0
            ? string.Format(Localization.T("tb_save_all_count"), dirtyDocs.Count)
            : Localization.T("tb_save_all");
        _saveAllToolButton.Tag = dirtyDocs.Count > 0 ? "SavePending" : null;
        _saveAllMenuItem.Enabled = dirtyDocs.Count > 0;

        var p = ThemeManager.Palette;
        _saveStatusBadge.Visible = totalOpen > 0 || dirtyDocs.Count > 0;
        if (dirtyDocs.Count > 0)
        {
            string namesPreview = string.Join(", ", dirtyDocs.Take(2).Select(d => d.FileName)) +
                                  (dirtyDocs.Count > 2 ? $" +{dirtyDocs.Count - 2}" : string.Empty);
            _saveStatusBadge.BackColor = p.NoticeBack;
            _saveStatusBadge.ForeColor = p.NoticeText;
            _saveStatusBadge.Text = $"{string.Format(Localization.T("status_unsaved"), dirtyDocs.Count)}: {namesPreview}";
            _saveStatusBadge.ToolTipText = string.Format(
                Localization.T("status_unsaved_tip"),
                string.Join(", ", dirtyDocs.Select(d => d.FileName)));
            Text = $"AssetSalad - Unity .assets Viewer & Editor (Unsaved: {dirtyDocs.Count})";
        }
        else
        {
            _saveStatusBadge.BackColor = p.ModifiedBack;
            _saveStatusBadge.ForeColor = p.ModifiedText;
            _saveStatusBadge.Text = _lastSavedAtLocal.HasValue
                ? string.Format(Localization.T("status_saved_time"), _lastSavedAtLocal.Value.ToString("HH:mm:ss"))
                : Localization.T("status_saved");
            _saveStatusBadge.ToolTipText = Localization.T("status_saved_tip");
            Text = "AssetSalad - Unity .assets Viewer & Editor";
        }

        _saveAsMenuItem.Enabled = hasCurrent;
        _revertAllMenuItem.Enabled = currentDirty;
        _revertAllToolButton.Enabled = currentDirty;

        if (_saladViewerForm != null && !_saladViewerForm.IsDisposed)
            _saladViewerForm.RefreshSaveStateUI();
        _exportAllMenuItem.Enabled = hasCurrent || onCombinedTab;
        _exportAllToolButton.Enabled = hasCurrent || onCombinedTab;
        if (onCombinedTab)
        {
            _exportAllToolButton.Text = Localization.T("tb_export_all_open");
            _exportAllMenuItem.Text = Localization.T("menu_export_all_open");
        }
        else if (hasCurrent && ws!.IsFiltered)
        {
            string label = string.Format(Localization.T("tb_export_filtered"), ws.ActiveFilterLabel, ws.FilteredEntries.Count);
            _exportAllToolButton.Text = label;
            _exportAllMenuItem.Text = label + "...";
        }
        else
        {
            _exportAllToolButton.Text = Localization.T("tb_export_all");
            _exportAllMenuItem.Text = Localization.T("menu_export_all");
        }
        _closeTabMenuItem.Enabled = hasCurrent;

        _newGameObjectMenuItem.Enabled = ws != null;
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
            _statusMainLabel.Text = Localization.T("status_ready");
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

            var choice = Localization.ShowMessageBox(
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
            Localization.ShowMessageBox(this, $"Could not check for updates:\n{error}", "Check for Updates", MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }
        else
        {
            Localization.ShowMessageBox(this, $"You are running the latest version ({UpdateCheckService.CurrentVersionDisplay}).", "Check for Updates", MessageBoxButtons.OK, MessageBoxIcon.Information);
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

        var remainingDirty = _service.GetDirtyDocuments();
        if (remainingDirty.Count > 0)
        {
            string names = string.Join("\n", remainingDirty.Select(d => $"- {d.FileName}"));
            var res = Localization.ShowMessageBox(
                this,
                $"The following modified files are still unsaved:\n\n{names}\n\nSave them before exiting?",
                "Unsaved Changes",
                MessageBoxButtons.YesNoCancel,
                MessageBoxIcon.Warning);

            if (res == DialogResult.Cancel)
            {
                e.Cancel = true;
                return;
            }
            if (res == DialogResult.Yes && !SaveAllDirtyDocuments())
            {
                e.Cancel = true;
                return;
            }
        }

        ThemeManager.ThemeChanged -= OnThemeChanged;
        Localization.LanguageChanged -= OnLanguageChanged;
        _service.Dispose();
    }
}
