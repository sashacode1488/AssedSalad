using System.Reflection;

namespace AssetSalad.App.Controls;

internal static class IconHelper
{
    public static Icon? LoadAppIcon()
    {
        try
        {
            var asm = Assembly.GetExecutingAssembly();
            using var stream = asm.GetManifestResourceStream("AssetSalad.App.Resources.AssetSalad.ico");
            return stream != null ? new Icon(stream) : null;
        }
        catch
        {
            return null;
        }
    }

    public static Image? LoadAppLogoImage()
    {
        try
        {
            var asm = Assembly.GetExecutingAssembly();
            using var stream = asm.GetManifestResourceStream("AssetSalad.App.Resources.AssetSalad.png");
            return stream != null ? Image.FromStream(stream) : null;
        }
        catch
        {
            return null;
        }
    }
}
