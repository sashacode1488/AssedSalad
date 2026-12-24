using System.Runtime.InteropServices;

namespace AssetSalad.App.Services;

/// <summary>
/// Thread-safe, retry-enabled clipboard helper that prevents CLIPBRD_E_CANT_OPEN crashes
/// when another process briefly locks the Windows clipboard.
/// </summary>
internal static class SafeClipboard
{
    public static bool SetText(string? text, IWin32Window? owner = null)
    {
        if (string.IsNullOrEmpty(text))
            return false;

        for (int attempt = 0; attempt < 6; attempt++)
        {
            try
            {
                Clipboard.SetText(text);
                return true;
            }
            catch (ExternalException)
            {
                Thread.Sleep(30);
            }
            catch (ThreadStateException)
            {
                break;
            }
        }

        if (owner != null)
        {
            Localization.ShowMessageBox(
                owner,
                "The Windows clipboard is temporarily busy in another application. Please try again.",
                "Clipboard Busy",
                MessageBoxButtons.OK,
                MessageBoxIcon.Information);
        }
        return false;
    }
}
