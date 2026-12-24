using AssetSalad.App.Services;
using AssetSalad.Core.Services;

namespace AssetSalad.App;

internal static class Program
{
    [STAThread]
    private static int Main(string[] args)
    {
        if (args.Length >= 3 && string.Equals(args[0], "--export-all", StringComparison.OrdinalIgnoreCase))
        {
            return RunBatchExportCli(args[1], args[2]);
        }

        if (args.Length >= 4 && string.Equals(args[0], "--replace-texture", StringComparison.OrdinalIgnoreCase) &&
            long.TryParse(args[2], out long pathId))
        {
            return RunReplaceTextureCli(args[1], pathId, args[3]);
        }

        if (args.Length >= 4 && string.Equals(args[0], "--replace-audio", StringComparison.OrdinalIgnoreCase) &&
            long.TryParse(args[2], out long audioPathId))
        {
            return RunReplaceAudioCli(args[1], audioPathId, args[3]);
        }

        if (args.Length >= 4 && string.Equals(args[0], "--export-fbx", StringComparison.OrdinalIgnoreCase) &&
            long.TryParse(args[2], out long goPathId))
        {
            return RunExportFbxCli(args[1], goPathId, args[3]);
        }

        ApplicationConfiguration.Initialize();
        Application.SetUnhandledExceptionMode(UnhandledExceptionMode.CatchException);
        Application.ThreadException += (_, e) => HandleUnhandledException(e.Exception, isFatal: false);
        AppDomain.CurrentDomain.UnhandledException += (_, e) =>
        {
            if (e.ExceptionObject is Exception ex)
                LogCrash(ex);
        };
        TaskScheduler.UnobservedTaskException += (_, e) =>
        {
            LogCrash(e.Exception);
            e.SetObserved();
        };

        ThemeManager.InitializeStartupColorMode();
        Application.Run(new MainForm(args));
        return 0;
    }

    private static readonly string CrashLogPath = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
        "AssetSalad",
        "crash.log");

    private static void HandleUnhandledException(Exception ex, bool isFatal)
    {
        LogCrash(ex);
        try
        {
            Localization.ShowMessageBox(
                $"An unexpected error occurred:\n{ex.Message}\n\nDetails were logged to:\n{CrashLogPath}",
                isFatal ? "AssetSalad Fatal Error" : "AssetSalad Error",
                MessageBoxButtons.OK,
                MessageBoxIcon.Error);
        }
        catch
        {
            // Ignore UI errors while displaying error dialog
        }
    }

    private static void LogCrash(Exception ex)
    {
        try
        {
            string? dir = Path.GetDirectoryName(CrashLogPath);
            if (!string.IsNullOrEmpty(dir))
                Directory.CreateDirectory(dir);
            string entry = $"[{DateTime.Now:yyyy-MM-dd HH:mm:ss}] {ex.GetType().Name}: {ex.Message}\n{ex.StackTrace}\n\n";
            File.AppendAllText(CrashLogPath, entry);
        }
        catch
        {
            // Ignore logging errors
        }
    }

    private static int RunBatchExportCli(string inputPath, string outputDir)
    {
        using var service = new AssetsFileService();
        string defaultTpk = Path.Combine(AppContext.BaseDirectory, "classdata.tpk");
        if (File.Exists(defaultTpk))
            service.LoadClassPackage(defaultTpk);

        var files = Directory.Exists(inputPath)
            ? Directory.GetFiles(inputPath, "*.assets").OrderBy(p => p, StringComparer.OrdinalIgnoreCase).ToArray()
            : File.Exists(inputPath) ? new[] { inputPath } : Array.Empty<string>();

        if (files.Length == 0)
        {
            Console.Error.WriteLine($"No .assets files found at: {inputPath}");
            return 1;
        }

        int totAssets = 0, expAssets = 0, totTex = 0, expTex = 0, expSprite = 0, totMesh = 0, expMesh = 0, totSnd = 0, expSnd = 0, expAnim = 0, expOther = 0, rawFb = 0, totErr = 0;
        foreach (string file in files)
        {
            string fileName = Path.GetFileName(file);
            string subOut = Path.Combine(outputDir, Path.GetFileNameWithoutExtension(file));
            var doc = service.OpenAssetsFile(file);
            var res = service.ExportAllMedia(doc, subOut);

            totAssets += res.TotalAssets; expAssets += res.ExportedAssets;
            totTex += res.TexturesTotal; expTex += res.TexturesExported;
            expSprite += res.SpritesExported;
            totMesh += res.MeshesTotal; expMesh += res.MeshesExported;
            totSnd += res.SoundsTotal; expSnd += res.SoundsExported;
            expAnim += res.AnimationsExported;
            expOther += res.OtherExported + res.TextsExported + res.FontsExported;
            rawFb += res.RawFallbackCount;
            totErr += res.Errors.Count;

            Console.WriteLine($"{fileName}: Total={res.ExportedAssets}/{res.TotalAssets} | Tex={res.TexturesExported}/{res.TexturesTotal} | Sprite={res.SpritesExported} | Mesh={res.MeshesExported}/{res.MeshesTotal} | Sound={res.SoundsExported}/{res.SoundsTotal} | Anim={res.AnimationsExported} | Other={res.OtherExported + res.TextsExported + res.FontsExported} | RawBin={res.RawFallbackCount} | Errors={res.Errors.Count}");
            foreach (string err in res.Errors.Take(10))
                Console.WriteLine($"  ERR: {err}");

            service.CloseDocument(doc);
        }

        Console.WriteLine($"TOTALS: Total={expAssets}/{totAssets} | Tex={expTex}/{totTex} | Sprite={expSprite} | Mesh={expMesh}/{totMesh} | Sound={expSnd}/{totSnd} | Anim={expAnim} | Other={expOther} | RawBin={rawFb} | Errors={totErr}");
        return 0;
    }

    private static int RunReplaceTextureCli(string assetsFile, long pathId, string imagePath)
    {
        using var service = new AssetsFileService();
        string defaultTpk = Path.Combine(AppContext.BaseDirectory, "classdata.tpk");
        if (File.Exists(defaultTpk))
            service.LoadClassPackage(defaultTpk);

        var doc = service.OpenAssetsFile(assetsFile);
        if (!service.ReplaceTextureFromImage(doc, pathId, imagePath, out string? error))
        {
            Console.Error.WriteLine($"ReplaceTexture failed: {error}");
            return 1;
        }
        service.SaveDocument(doc);
        Console.WriteLine($"Replaced Texture2D #{pathId} in {Path.GetFileName(assetsFile)} with {Path.GetFileName(imagePath)} and saved.");
        return 0;
    }

    private static int RunReplaceAudioCli(string assetsFile, long pathId, string audioPath)
    {
        using var service = new AssetsFileService();
        string defaultTpk = Path.Combine(AppContext.BaseDirectory, "classdata.tpk");
        if (File.Exists(defaultTpk))
            service.LoadClassPackage(defaultTpk);

        var doc = service.OpenAssetsFile(assetsFile);
        if (!service.ReplaceAudioFromFile(doc, pathId, audioPath, out string? error))
        {
            Console.Error.WriteLine($"ReplaceAudio failed: {error}");
            return 1;
        }
        service.SaveDocument(doc);
        Console.WriteLine($"Replaced AudioClip #{pathId} in {Path.GetFileName(assetsFile)} with {Path.GetFileName(audioPath)} and saved.");
        return 0;
    }

    private static int RunExportFbxCli(string assetsFile, long goPathId, string outputFbxPath)
    {
        using var service = new AssetsFileService();
        string defaultTpk = Path.Combine(AppContext.BaseDirectory, "classdata.tpk");
        if (File.Exists(defaultTpk))
            service.LoadClassPackage(defaultTpk);

        var doc = service.OpenAssetsFile(assetsFile);
        if (!FbxExportService.ExportGameObjectToFbx(service, doc, goPathId, outputFbxPath, out var res, out string? error))
        {
            Console.Error.WriteLine($"ExportFBX failed: {error}");
            return 1;
        }
        Console.WriteLine($"Exported FBX: Nodes={res.NodesExported} | Meshes={res.MeshesExported} | Materials={res.MaterialsExported} | Textures={res.TexturesExported} | Bones={res.BonesExported} | Warnings={res.Warnings.Count}");
        return 0;
    }
}
