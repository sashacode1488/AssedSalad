using System.Globalization;
using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Windows.Forms;

namespace AssetSalad.App.Services;

public sealed record AppLanguageInfo(string Code, string DisplayName, string SourcePath);

/// <summary>
/// Optional UI localization loaded from JSON language files.
/// Shipped languages live in Localization/*.json next to the app; custom or override
/// languages can be placed in %APPDATA%\AssetSalad\Languages\*.json.
/// Missing keys fall back to English, then to the key itself.
/// </summary>
public static class Localization
{
    public const string DefaultCode = "en";

    private static readonly object Sync = new();
    private static readonly string AppDataDir = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
        "AssetSalad");
    private static readonly string LanguageConfigPath = Path.Combine(AppDataDir, "language.json");
    private static readonly string LegacyLanguagePath = Path.Combine(AppDataDir, "language.txt");
    private static readonly string UserLanguagesDir = Path.Combine(AppDataDir, "Languages");

    private static readonly List<AppLanguageInfo> _languages = new();
    private static readonly Dictionary<string, Dictionary<string, string>> _catalogs =
        new(StringComparer.OrdinalIgnoreCase);
    private static string _currentCode = DefaultCode;
    private static bool _initialized;

    public static event EventHandler? LanguageChanged;

    public static string CurrentCode
    {
        get
        {
            lock (Sync)
                return _currentCode;
        }
    }

    public static IReadOnlyList<AppLanguageInfo> Languages
    {
        get
        {
            lock (Sync)
                return _languages.ToList();
        }
    }

    public static AppLanguageInfo? CurrentLanguage
    {
        get
        {
            lock (Sync)
                return _languages.FirstOrDefault(l => string.Equals(l.Code, _currentCode, StringComparison.OrdinalIgnoreCase));
        }
    }

    public static void Initialize()
    {
        lock (Sync)
        {
            if (_initialized)
                return;
            ReloadCatalogsLocked();
            _currentCode = LoadSavedLanguageLocked();
            EnsureCurrentLanguageLocked();
            _initialized = true;
        }
    }

    public static void Reload()
    {
        bool changed;
        lock (Sync)
        {
            ReloadCatalogsLocked();
            string previous = _currentCode;
            EnsureCurrentLanguageLocked();
            changed = !string.Equals(previous, _currentCode, StringComparison.OrdinalIgnoreCase);
        }
        LanguageChanged?.Invoke(null, EventArgs.Empty);
        ApplyToOpenForms();
    }

    private sealed class TextState
    {
        public readonly string?[] Source = new string?[5];
        public readonly string?[] Applied = new string?[5];
    }

    private static readonly ConditionalWeakTable<object, TextState> TextStates = new();

    private static void ApplySlot(object key, int slot, string? current, Action<string> setter)
    {
        if (string.IsNullOrEmpty(current))
            return;
        var state = TextStates.GetOrCreateValue(key);
        if (state.Applied[slot] == null || !string.Equals(state.Applied[slot], current, StringComparison.Ordinal))
            state.Source[slot] = current;
        string source = state.Source[slot]!;
        string translated = T(source);
        if (!string.Equals(current, translated, StringComparison.Ordinal))
            setter(translated);
        state.Applied[slot] = translated;
    }

    public static void ApplyToOpenForms()
    {
        try
        {
            foreach (Form form in Application.OpenForms)
            {
                if (form == null || form.IsDisposed) continue;
                ApplyToControlTree(form);
            }
            ToolTipLocalizationExtensions.ReapplyAll();
        }
        catch
        {
            // UI may be shutting down
        }
    }

    public static void ApplyToControlTree(Control root)
    {
        if (root == null || root.IsDisposed)
            return;
        try
        {
            ApplyToControl(root);
            foreach (Control child in root.Controls)
                ApplyToControlTree(child);
        }
        catch
        {
            // Translation must never break UI construction
        }
    }

    private static void ApplyToControl(Control c)
    {
        string? text = c switch
        {
            Label or ButtonBase or GroupBox or TabPage or Form or LinkLabel => c.Text,
            _ => null
        };
        if (text != null)
            ApplySlot(c, 0, text, v => c.Text = v);

        if (c is TextBox tb)
            ApplySlot(c, 2, tb.PlaceholderText, v => tb.PlaceholderText = v);

        ApplySlot(c, 3, c.AccessibleName, v => c.AccessibleName = v);
        ApplySlot(c, 4, c.AccessibleDescription, v => c.AccessibleDescription = v);

        if (c is ToolStrip ts)
        {
            ApplyToolStripItems(ts.Items);
            foreach (ToolStripItem item in ts.Items)
            {
                if (item is ToolStripControlHost host && host.Control != null)
                    ApplyToControlTree(host.Control);
            }
        }

        if (c.ContextMenuStrip != null)
            ApplyToolStripItems(c.ContextMenuStrip.Items);

        if (c is DataGridView dgv)
        {
            foreach (DataGridViewColumn col in dgv.Columns)
                ApplySlot(col, 0, col.HeaderText, v => col.HeaderText = v);
        }
        else if (c is ListView lv)
        {
            foreach (ColumnHeader col in lv.Columns)
                ApplySlot(col, 0, col.Text, v => col.Text = v);
        }
    }

    private static void ApplyToolStripItems(ToolStripItemCollection items)
    {
        foreach (ToolStripItem item in items)
        {
            ApplySlot(item, 0, item.Text, v => item.Text = v);
            ApplySlot(item, 1, item.ToolTipText, v => item.ToolTipText = v);
            ApplySlot(item, 3, item.AccessibleName, v => item.AccessibleName = v);
            ApplySlot(item, 4, item.AccessibleDescription, v => item.AccessibleDescription = v);
            if (item is ToolStripDropDownItem drop && drop.HasDropDownItems)
                ApplyToolStripItems(drop.DropDownItems);
        }
    }

    public static DialogResult ShowMessageBox(string text, string caption, MessageBoxButtons buttons, MessageBoxIcon icon)
        => MessageBox.Show(T(text), T(caption), buttons, icon);

    public static DialogResult ShowMessageBox(IWin32Window? owner, string text, string caption, MessageBoxButtons buttons, MessageBoxIcon icon)
        => MessageBox.Show(owner!, T(text), T(caption), buttons, icon);

    public static DialogResult ShowMessageBox(string text, string caption, MessageBoxButtons buttons, MessageBoxIcon icon, MessageBoxDefaultButton defaultButton)
        => MessageBox.Show(T(text), T(caption), buttons, icon, defaultButton);

    public static DialogResult ShowMessageBox(IWin32Window? owner, string text, string caption, MessageBoxButtons buttons, MessageBoxIcon icon, MessageBoxDefaultButton defaultButton)
        => MessageBox.Show(owner!, T(text), T(caption), buttons, icon, defaultButton);

    public static DialogResult ShowMessageBox(string text, string caption, MessageBoxButtons buttons, MessageBoxIcon icon, MessageBoxDefaultButton defaultButton, MessageBoxOptions options)
        => MessageBox.Show(T(text), T(caption), buttons, icon, defaultButton, options);

    public static DialogResult ShowMessageBox(IWin32Window? owner, string text, string caption, MessageBoxButtons buttons, MessageBoxIcon icon, MessageBoxDefaultButton defaultButton, MessageBoxOptions options)
        => MessageBox.Show(owner!, T(text), T(caption), buttons, icon, defaultButton, options);

    public static DialogResult ShowMessageBox(string text)
        => MessageBox.Show(T(text));

    public static DialogResult ShowMessageBox(IWin32Window? owner, string text)
        => MessageBox.Show(owner!, T(text));

    public static DialogResult ShowMessageBox(string text, string caption)
        => MessageBox.Show(T(text), T(caption));

    public static DialogResult ShowMessageBox(IWin32Window? owner, string text, string caption)
        => MessageBox.Show(owner!, T(text), T(caption));

    public static DialogResult ShowMessageBox(string text, string caption, MessageBoxButtons buttons)
        => MessageBox.Show(T(text), T(caption), buttons);

    public static void SetLanguage(string code)
    {
        if (string.IsNullOrWhiteSpace(code))
            code = DefaultCode;

        bool changed;
        lock (Sync)
        {
            bool found = _catalogs.ContainsKey(code);
            string next = found ? NormalizeCode(code) : DefaultCode;
            changed = !string.Equals(_currentCode, next, StringComparison.OrdinalIgnoreCase);
            _currentCode = next;
            if (changed)
                SaveLanguageLocked(next);
        }

        if (changed)
        {
            LanguageChanged?.Invoke(null, EventArgs.Empty);
            ApplyToOpenForms();
        }
    }

    public static string T(string key)
    {
        if (string.IsNullOrEmpty(key))
            return string.Empty;

        lock (Sync)
        {
            if (_catalogs.TryGetValue(_currentCode, out var current) &&
                current.TryGetValue(key, out string? value))
                return value;

            if (_catalogs.TryGetValue(DefaultCode, out var fallback) &&
                fallback.TryGetValue(key, out value))
                return value;
        }

        return key;
    }

    public static string Format(string key, params object[] args)
    {
        string template = T(key);
        try
        {
            return string.Format(CultureInfo.CurrentCulture, template, args);
        }
        catch (FormatException)
        {
            return template;
        }
    }

    public static string DisplayName(string code)
    {
        lock (Sync)
        {
            var info = _languages.FirstOrDefault(l => string.Equals(l.Code, code, StringComparison.OrdinalIgnoreCase));
            return info?.DisplayName ?? code;
        }
    }

    private static string NormalizeCode(string code) => code.Trim().ToLowerInvariant();

    private static void EnsureCurrentLanguageLocked()
    {
        if (!_catalogs.ContainsKey(_currentCode))
            _currentCode = _catalogs.ContainsKey(DefaultCode) ? DefaultCode : (_languages.FirstOrDefault()?.Code ?? DefaultCode);
    }

    private static void ReloadCatalogsLocked()
    {
        _catalogs.Clear();
        _languages.Clear();

        var files = new List<(string Path, bool UserSupplied)>();
        var shippedDirs = new List<string>();
        string baseDir = Path.Combine(AppContext.BaseDirectory, "Localization");
        shippedDirs.Add(baseDir);
        string? asmDir = Path.GetDirectoryName(typeof(Localization).Assembly.Location);
        if (!string.IsNullOrEmpty(asmDir))
        {
            string asmLoc = Path.Combine(asmDir, "Localization");
            if (!string.Equals(asmLoc, baseDir, StringComparison.OrdinalIgnoreCase))
                shippedDirs.Add(asmLoc);
        }
        foreach (string dir in shippedDirs)
            AddJsonFiles(dir, userSupplied: false, files);
        AddJsonFiles(UserLanguagesDir, userSupplied: true, files);

        foreach (var (path, userSupplied) in files)
        {
            try
            {
                string json = File.ReadAllText(path);
                using var doc = JsonDocument.Parse(json);
                if (doc.RootElement.ValueKind != JsonValueKind.Object)
                    continue;

                string code = Path.GetFileNameWithoutExtension(path);
                string? display = null;
                var strings = new Dictionary<string, string>(StringComparer.Ordinal);

                if (TryGetPropertyIgnoreCase(doc.RootElement, "code", out var codeEl) && codeEl.ValueKind == JsonValueKind.String)
                {
                    string? c = codeEl.GetString();
                    if (!string.IsNullOrWhiteSpace(c)) code = c;
                }
                if (TryGetPropertyIgnoreCase(doc.RootElement, "name", out var nameEl) && nameEl.ValueKind == JsonValueKind.String)
                    display = nameEl.GetString();

                if (TryGetPropertyIgnoreCase(doc.RootElement, "strings", out var stringsEl) && stringsEl.ValueKind == JsonValueKind.Object)
                {
                    foreach (var prop in stringsEl.EnumerateObject())
                    {
                        if (prop.Value.ValueKind == JsonValueKind.String)
                            strings[prop.Name] = prop.Value.GetString() ?? string.Empty;
                    }
                }
                else
                {
                    // Plain key/value JSON is accepted too, except for code/name metadata fields.
                    foreach (var prop in doc.RootElement.EnumerateObject())
                    {
                        if (prop.Value.ValueKind != JsonValueKind.String) continue;
                        if (prop.NameEquals("code") || prop.NameEquals("name") || prop.NameEquals("displayName")) continue;
                        strings[prop.Name] = prop.Value.GetString() ?? string.Empty;
                    }
                }

                code = NormalizeCode(code);
                if (!_catalogs.TryGetValue(code, out var catalog))
                {
                    catalog = new Dictionary<string, string>(StringComparer.Ordinal);
                    _catalogs[code] = catalog;
                }

                foreach (var kv in strings)
                    catalog[kv.Key] = kv.Value;

                string finalCode = code;
                string finalName = string.IsNullOrWhiteSpace(display) ? finalCode : display!;
                int existingIdx = _languages.FindIndex(l => string.Equals(l.Code, finalCode, StringComparison.OrdinalIgnoreCase));
                var info = new AppLanguageInfo(finalCode, finalName, path);
                if (existingIdx >= 0)
                {
                    // User-supplied language file overrides shipped metadata/name.
                    if (userSupplied)
                        _languages[existingIdx] = info;
                }
                else
                {
                    _languages.Add(info);
                }
            }
            catch
            {
                // Skip malformed JSON files: localization is optional and must not break startup.
            }
        }

        // English is always offered so the user can always switch back.
        if (!_catalogs.ContainsKey(DefaultCode))
            _catalogs[DefaultCode] = new Dictionary<string, string>(StringComparer.Ordinal);
        if (_languages.All(l => !string.Equals(l.Code, DefaultCode, StringComparison.OrdinalIgnoreCase)))
            _languages.Insert(0, new AppLanguageInfo(DefaultCode, "English", string.Empty));

        _languages.Sort((a, b) =>
        {
            bool aDefault = string.Equals(a.Code, DefaultCode, StringComparison.OrdinalIgnoreCase);
            bool bDefault = string.Equals(b.Code, DefaultCode, StringComparison.OrdinalIgnoreCase);
            if (aDefault != bDefault) return aDefault ? -1 : 1;
            return string.Compare(a.DisplayName, b.DisplayName, StringComparison.OrdinalIgnoreCase);
        });
    }

    private static void AddJsonFiles(string dir, bool userSupplied, List<(string Path, bool UserSupplied)> files)
    {
        try
        {
            if (!Directory.Exists(dir)) return;
            foreach (string file in Directory.EnumerateFiles(dir, "*.json", SearchOption.TopDirectoryOnly)
                         .OrderBy(f => f, StringComparer.OrdinalIgnoreCase))
            {
                files.Add((file, userSupplied));
            }
        }
        catch
        {
            // Ignore unreadable directories
        }
    }

    private static bool TryGetPropertyIgnoreCase(JsonElement obj, string name, out JsonElement value)
    {
        foreach (var prop in obj.EnumerateObject())
        {
            if (string.Equals(prop.Name, name, StringComparison.OrdinalIgnoreCase))
            {
                value = prop.Value;
                return true;
            }
        }
        value = default;
        return false;
    }

    private static string LoadSavedLanguageLocked()
    {
        try
        {
            if (File.Exists(LanguageConfigPath))
            {
                using var doc = JsonDocument.Parse(File.ReadAllText(LanguageConfigPath));
                if (doc.RootElement.ValueKind == JsonValueKind.Object &&
                    TryGetPropertyIgnoreCase(doc.RootElement, "code", out var codeEl) &&
                    codeEl.ValueKind == JsonValueKind.String)
                {
                    string? code = codeEl.GetString();
                    if (!string.IsNullOrWhiteSpace(code))
                    {
                        string normalized = NormalizeCode(code);
                        if (_catalogs.ContainsKey(normalized))
                            return normalized;
                    }
                }
            }

            // Backward compatibility with the old plain-text language file.
            if (File.Exists(LegacyLanguagePath))
            {
                string raw = NormalizeCode(File.ReadAllText(LegacyLanguagePath));
                if (_catalogs.ContainsKey(raw))
                    return raw;
            }
        }
        catch
        {
            // Default language is used when the config is unreadable
        }

        return DefaultCode;
    }

    private static void SaveLanguageLocked(string code)
    {
        try
        {
            Directory.CreateDirectory(AppDataDir);
            string json = "{\n  \"code\": \"" + code.Replace("\\", "\\\\").Replace("\"", "\\\"") + "\"\n}\n";
            File.WriteAllText(LanguageConfigPath, json);
        }
        catch
        {
            // Ignore config write errors
        }
    }
}
