# AssetSalad

[![CI](https://github.com/sashacode1488/AssetSalad/actions/workflows/ci.yml/badge.svg)](https://github.com/sashacode1488/AssetSalad/actions/workflows/ci.yml)
[![Latest Release](https://img.shields.io/github/v/release/sashacode1488/AssetSalad?label=release)](https://github.com/sashacode1488/AssetSalad/releases/latest)
[![.NET 10](https://img.shields.io/badge/.NET-10.0-512BD4)](https://dotnet.microsoft.com/)
[![License: GPLv3](https://img.shields.io/badge/license-GPLv3-green.svg)](LICENSE)
[![Website](https://img.shields.io/badge/website-GitHub%20Pages-1d7a36)](https://sashacode1488.github.io/AssetSalad/)

Simple, classic C# / .NET 10 WinForms tool for **viewing and editing** Unity `.assets`, `level*`, `globalgamemanagers`, and `.unity3d` / `.bundle` files in one place.

## Download

- **[AssetSalad-Release.zip](releases/AssetSalad-Release.zip)** (Windows x64, requires .NET 10 Desktop Runtime)

## Features

- **Containers & Navigation:** Open `.assets`, extensionless scene/manager files (`level0`, `globalgamemanagers`), `.unity3d` / `.bundle` AssetBundles, and Android `.apk` files (with automatic `.split*` reassembly). Fast virtual `DataGridView` with `Name` / `Type` / `Size` sorting, `GameObject (With Mesh)` filter (validates real resolvable meshes), `GameObject` child hierarchy tree, and `Jump to PPtr` across `m_Externals`.
- **Built-in APK Repack & Signing:** Repack modified Unity assets straight back into `.apk` (`File → Repack to APK...`) with automatic signature stripping, `STORE` preservation (`resources.arsc`, `.resS`, `.resource`, `.unity3d`), **built-in C# `zipalign`** (4-byte / 4KB `.so`), and **built-in APK Signature Scheme v2 signer** (no Android SDK or Java required).
- **AudioClip (FSB5 & Waveform Player):** Interactive `NAudio` waveform player (Play/Pause/Resume, Stop, Loop, click/drag seek, volume slider, sample rate/channels/duration), export to `.wav` or raw `.fsb`, and replace any `AudioClip` from `.wav`, `.mp3`, or `.ogg` (repacked into valid `FSB5 PCM16` and `.resource`).
- **Textures & Sprites:** Async downscaled preview (keeps full resolution for export), background switcher (`Checker`, `White`, `Gray`), decode `Texture2D` (including Unity 2022.3 `.resS` streams) and cropped `Sprite` atlas regions to PNG, and replace textures from PNG/JPG/BMP/TGA with selectable `RGBA32`, `DXT5`, or `DXT1` encoding.
- **3D Meshes, GameObjects & Particles:** Interactive 3D viewport (LMB rotate, RMB/MMB pan, wheel zoom) with perspective-correct UV texturing, optional lighting, `StaticBatch` submesh merging, binary `.fbx` export (with bones), `.obj` export, and live 3D `ParticleSystem` simulation (`UVModule` sheets & `m_Bursts`).
- **Themes, Decompiler & Updates:** Crisp **Dark / Light** theme switcher (toolbar toggle + `Settings → Theme`), built-in `ICSharpCode.Decompiler` C# viewer for `MonoBehaviour` / `MonoScript`, async `Export All` progress bar, and automatic non-blocking GitHub Releases update check (`Help → Check for Updates...`).
- **VideoClip, Fonts, Text & Schemas:** Export/replace `VideoClip` (MP4/WebM/OGV) and `Font` (TTF/OTF), edit `TextAsset` / `Material` / `AnimationClip` / `Transform`, inspect `MonoBehaviour` via `Managed/*.dll` (`MonoCecil`), add/remove dynamic `Array` items (e.g. `TagManager`), clone assets, and import/export JSON.
- **Safe Editing:** Automatic `.bak` backup on first save (`Settings → Auto-Backup (.bak) on Save`) and per-asset / full revert.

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
