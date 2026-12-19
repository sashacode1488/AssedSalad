using AssetSalad.App.Controls;
using AssetSalad.Core.Services;

namespace AssetSalad.App;

internal sealed class MainForm : Form
{
    private readonly AssetsFileService _service = new();
    private readonly HashSet<string> _declinedBackups = new(StringComparer.OrdinalIgnoreCase);
    private readonly TabControl _documentsTabControl;
    private readonly StatusStrip _statusStrip;
    private readonly ToolStripStatusLabel _statusMainLabel;
    private readonly ToolStripStatusLabel _statusCountsLabel;
    private readonly Panel _emptyStatePanel;

    private ToolStripMenuItem _saveMenuItem = null!;
    private ToolStripMenuItem _saveAsMenuItem = null!;
    private ToolStripMenuItem _revertAllMenuItem = null!;
    private ToolStripMenuItem _exportAllMenuItem = null!;
    private ToolStripMenuItem _closeTabMenuItem = null!;
    private ToolStripMenuItem _revertAssetMenuItem = null!;
    private ToolStripMenuItem _cloneAssetMenuItem = null!;
    private ToolStripMenuItem _exportJsonMenuItem = null!;
    private ToolStripMenuItem _importJsonMenuItem = null!;
    private ToolStripMenuItem _exportRawMenuItem = null!;
    private ToolStripMenuItem _importRawMenuItem = null!;
    private ToolStripMenuItem _removeAssetMenuItem = null!;

    private ToolStripButton _saveToolButton = null!;
    private ToolStripButton _revertAllToolButton = null!;
    private ToolStripButton _exportAllToolButton = null!;
    private bool _suppressWarnings;

    public MainForm(string[]? initialFiles = null)
    {
        Text = "AssetSalad — Unity .assets Viewer & Editor";
        Width = 1200;
        Height = 760;
        MinimumSize = new Size(860, 540);
        StartPosition = FormStartPosition.CenterScreen;
        Icon = IconHelper.LoadAppIcon();
        AllowDrop = true;

        var menuStrip = BuildMenuStrip();
        var toolStrip = BuildToolStrip();

        _documentsTabControl = new TabControl
        {
            Dock = DockStyle.Fill,
            Visible = false
        };
        _documentsTabControl.SelectedIndexChanged += (_, _) => UpdateWindowState();

        _emptyStatePanel = BuildEmptyStatePanel();

        _statusStrip = new StatusStrip { ShowItemToolTips = true };
        _statusMainLabel = new ToolStripStatusLabel("Ready — Open or drop a Unity .assets file to start")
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

        TryAutoLoadClassPackage();
        UpdateWindowState();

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

        var fileMenu = new ToolStripMenuItem("&File");
        var openItem = new ToolStripMenuItem("&Open...", null, (_, _) => OpenFileDialogAndLoad())
        {
            ShortcutKeys = Keys.Control | Keys.O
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
        var autoBackupItem = new ToolStripMenuItem("Auto-&Backup (.bak) on Save")
        {
            Checked = _service.AutoBackupOnSave,
            CheckOnClick = true
        };
        autoBackupItem.CheckedChanged += (_, _) => _service.AutoBackupOnSave = autoBackupItem.Checked;
        var suppressWarningsItem = new ToolStripMenuItem("Disable &Warnings (Not Recommended)")
        {
            Checked = _suppressWarnings,
            CheckOnClick = true
        };
        suppressWarningsItem.CheckedChanged += (_, _) =>
        {
            _suppressWarnings = suppressWarningsItem.Checked;
            DocumentWorkspaceControl.SuppressWarnings = _suppressWarnings;
        };
        var loadTpkItem = new ToolStripMenuItem("Load &ClassData (.tpk)...", null, (_, _) => LoadClassPackageDialog());
        _closeTabMenuItem = new ToolStripMenuItem("&Close Tab", null, (_, _) => CloseCurrentTab())
        {
            ShortcutKeys = Keys.Control | Keys.W
        };
        var exitItem = new ToolStripMenuItem("E&xit", null, (_, _) => Close());

        fileMenu.DropDownItems.AddRange(new ToolStripItem[]
        {
            openItem,
            _saveMenuItem,
            _saveAsMenuItem,
            _revertAllMenuItem,
            new ToolStripSeparator(),
            _exportAllMenuItem,
            autoBackupItem,
            suppressWarningsItem,
            loadTpkItem,
            new ToolStripSeparator(),
            _closeTabMenuItem,
            exitItem
        });

        var assetMenu = new ToolStripMenuItem("&Asset");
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
        assetMenu.DropDownItems.AddRange(new ToolStripItem[]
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

        var helpMenu = new ToolStripMenuItem("&Help");
        helpMenu.DropDownItems.Add(new ToolStripMenuItem("&About AssetSalad", null, (_, _) =>
        {
            using var dlg = new AboutDialog();
            dlg.ShowDialog(this);
        }));

        menu.Items.AddRange(new ToolStripItem[] { fileMenu, assetMenu, helpMenu });
        return menu;
    }

    private ToolStrip BuildToolStrip()
    {
        var ts = new ToolStrip { GripStyle = ToolStripGripStyle.Hidden };

        var openBtn = new ToolStripButton("Open", null, (_, _) => OpenFileDialogAndLoad());
        _saveToolButton = new ToolStripButton("Save", null, (_, _) => SaveCurrentDocument());
        _revertAllToolButton = new ToolStripButton("Revert", null, (_, _) => RevertAllForCurrentTab())
        {
            ToolTipText = "Revert all unsaved changes back to the last saved state"
        };
        _exportAllToolButton = new ToolStripButton("Export All", null, (_, _) => ExportAllMediaForCurrentTab());

        ts.Items.AddRange(new ToolStripItem[]
        {
            openBtn,
            _saveToolButton,
            _revertAllToolButton,
            _exportAllToolButton
        });

        return ts;
    }

    private Panel BuildEmptyStatePanel()
    {
        var panel = new Panel { Dock = DockStyle.Fill, BackColor = SystemColors.Window };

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

        var label = new Label
        {
            Text = "AssetSalad\nOpen or drop a Unity .assets file to start",
            TextAlign = ContentAlignment.MiddleCenter,
            Font = new Font("Segoe UI", 11F),
            AutoSize = true,
            Padding = new Padding(10),
            Anchor = AnchorStyles.None
        };

        var openBtn = new Button
        {
            Text = "Open .assets...",
            AutoSize = true,
            Padding = new Padding(14, 6, 14, 6),
            Anchor = AnchorStyles.None
        };
        openBtn.Click += (_, _) => OpenFileDialogAndLoad();

        centerBox.Controls.Add(logo, 0, 0);
        centerBox.Controls.Add(label, 0, 1);
        centerBox.Controls.Add(openBtn, 0, 2);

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
            MessageBox.Show(this, $"Failed to load .tpk:\n{ex.Message}", "Error", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }

    private void OpenFileDialogAndLoad()
    {
        using var ofd = new OpenFileDialog
        {
            Title = "Open Unity .assets or Bundle File",
            Filter = "Unity Files (*.assets;*.unity3d;*.bundle;*.assetbundle;globalgamemanagers;mainData;level*)|*.assets;*.unity3d;*.bundle;*.assetbundle;globalgamemanagers;mainData;level*|All Files (*.*)|*.*",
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
                    $"'{Path.GetFileName(fullPath)}' is a raw streaming data file (.resource / .resS), not a standalone .assets container.\n\nOpen the corresponding .assets file instead — AssetSalad loads .resource / .resS streams automatically.",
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
                ws.NavigateToAssetRequested += (_, target) => NavigateToDocumentAndAsset(target.Doc, target.PathId);

                _documentsTabControl.TabPages.Add(tab);
                _documentsTabControl.SelectedTab = tab;
                UpdateTabTitle(tab, ws);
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
        ws.NavigateToAssetRequested += (_, target) => NavigateToDocumentAndAsset(target.Doc, target.PathId);

        _documentsTabControl.TabPages.Add(tab);
        _documentsTabControl.SelectedTab = tab;
        UpdateTabTitle(tab, ws);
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

        using var fbd = new FolderBrowserDialog
        {
            Description = $"Choose output folder to export ALL assets from {ws.Document.FileName}"
        };
        if (fbd.ShowDialog(this) != DialogResult.OK) return;

        var res = _service.ExportAllMedia(ws.Document, fbd.SelectedPath);
        MessageBox.Show(
            this,
            $"Exported: {res.ExportedAssets} / {res.TotalAssets} assets\n\n" +
            $"Textures:   {res.TexturesExported} / {res.TexturesTotal}\n" +
            $"Sprites:    {res.SpritesExported}\n" +
            $"Sounds:     {res.SoundsExported} / {res.SoundsTotal}\n" +
            $"Meshes:     {res.MeshesExported} / {res.MeshesTotal}\n" +
            $"Animations: {res.AnimationsExported}\n" +
            $"Texts/Font: {res.TextsExported} / {res.FontsExported}\n" +
            $"Other JSON: {res.OtherExported}\n" +
            $"Raw (.bin): {res.RawFallbackCount}\n" +
            $"Errors:     {res.Errors.Count}",
            "Export All Assets",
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
                $"No backup exists yet for '{Path.GetFileName(destination)}'.\n\n" +
                $"Create a one-time backup (.bak) before saving?\n" +
                $"(If Yes, it will be created once and never touched again.)",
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
            MessageBox.Show(this, $"Failed to save:\n{ex.Message}", "Save As Error", MessageBoxButtons.OK, MessageBoxIcon.Error);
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
            _statusMainLabel.Text = "Ready — Open or drop a Unity .assets file to start";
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
            foreach (string file in files)
            {
                if (File.Exists(file))
                    OpenFile(file);
            }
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
        _service.Dispose();
    }
}
