namespace AssetSalad.App.Services;

/// <summary>
/// Drop-in replacement for ToolTip.SetToolTip that registers the English source text
/// so tooltips can be re-translated when the UI language changes.
/// </summary>
public static class ToolTipLocalizationExtensions
{
    private sealed class Entry
    {
        public WeakReference<Control> ControlRef { get; init; } = null!;
        public WeakReference<ToolTip> TipRef { get; init; } = null!;
        public string Source { get; init; } = string.Empty;
    }

    private static readonly object Sync = new();
    private static readonly List<Entry> Entries = new();

    public static void SetLocalizedToolTip(this ToolTip tip, Control control, string? text)
    {
        if (control == null || tip == null)
            return;
        if (string.IsNullOrEmpty(text))
        {
            tip.SetToolTip(control, text);
            return;
        }

        lock (Sync)
        {
            for (int i = Entries.Count - 1; i >= 0; i--)
            {
                var e = Entries[i];
                if (!e.ControlRef.TryGetTarget(out var c) || !e.TipRef.TryGetTarget(out var t) || c == null || t == null || c.IsDisposed)
                {
                    Entries.RemoveAt(i);
                    continue;
                }
                if (ReferenceEquals(c, control) && ReferenceEquals(t, tip))
                    Entries.RemoveAt(i);
            }
            Entries.Add(new Entry
            {
                ControlRef = new WeakReference<Control>(control),
                TipRef = new WeakReference<ToolTip>(tip),
                Source = text
            });
        }

        tip.SetToolTip(control, Localization.T(text));
    }

    internal static void ReapplyAll()
    {
        lock (Sync)
        {
            for (int i = Entries.Count - 1; i >= 0; i--)
            {
                var e = Entries[i];
                if (!e.ControlRef.TryGetTarget(out var control) || !e.TipRef.TryGetTarget(out var tip) || control == null || tip == null || control.IsDisposed)
                {
                    Entries.RemoveAt(i);
                    continue;
                }
                try
                {
                    tip.SetToolTip(control, Localization.T(e.Source));
                }
                catch
                {
                    // Ignore controls disposed during shutdown
                }
            }
        }
    }
}
