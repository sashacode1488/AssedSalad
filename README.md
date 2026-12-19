# AssetSalad

Simple, classic C# / .NET 10 WinForms tool for **viewing and editing** Unity `.assets`, `level*`, `globalgamemanagers`, and `.unity3d` / `.bundle` files in one place.

## Download

- **[AssetSalad-Release.zip](releases/AssetSalad-Release.zip)** (Windows x64, requires .NET 10 Desktop Runtime)

## Features

- **Containers & Navigation:** Open `.assets`, extensionless scene/manager files (`level0`, `globalgamemanagers`), and LZ4/LZMA `.unity3d` / `.bundle` AssetBundles. Virtualized asset list handles 30,000+ entries smoothly, with `Jump to PPtr` across `m_Externals`.
- **AudioClip (FSB5):** Play embedded or `.resource`-streamed audio, export to `.wav` or raw `.fsb`, and replace any `AudioClip` from `.wav`, `.mp3`, or `.ogg` (repacked into valid `FSB5 PCM16` and `.resource`).
- **Textures & Sprites:** Decode `Texture2D` (including Unity 2022.3 `.resS` streams) and cropped `Sprite` atlas regions to PNG, and replace textures from PNG/JPG/BMP/TGA with selectable `RGBA32`, `DXT5`, or `DXT1` encoding.
- **3D Meshes, GameObjects & Particles:** Interactive 3D viewport (LMB rotate, RMB/MMB pan, wheel zoom) with perspective-correct UV texturing, optional lighting, `StaticBatch` submesh merging, binary `.fbx` export (with bones), `.obj` export, and live 3D `ParticleSystem` simulation (`UVModule` sheets & `m_Bursts`).
- **VideoClip, Fonts, Text & Schemas:** Export/replace `VideoClip` (MP4/WebM/OGV) and `Font` (TTF/OTF), edit `TextAsset` / `Material` / `AnimationClip` / `Transform`, inspect `MonoBehaviour` via `Managed/*.dll` (`MonoCecil`), add/remove dynamic `Array` items (e.g. `TagManager`), clone assets, and import/export JSON.
- **Safe Editing:** Automatic `.bak` backup on first save (`File → Auto-Backup (.bak) on Save`) and per-asset revert.

## Build & Run

Requires **.NET 10 SDK** on Windows:

```powershell
dotnet build AssetSalad.slnx -c Release
dotnet test AssetSalad.slnx -c Release --no-build
.\src\AssetSalad.App\bin\Release\net10.0-windows\AssetSalad.App.exe
```

## License & Notices

Licensed under the **GNU General Public License v3.0** ([LICENSE](LICENSE)). See [THIRD_PARTY_NOTICES.md](THIRD_PARTY_NOTICES.md) for third-party libraries and licenses.

AssetSalad is an independent open-source tool and is **not** affiliated with, endorsed by, or sponsored by Unity Technologies. Use at your own risk — always keep backups of original game files before editing.
