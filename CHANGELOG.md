# Changelog

## v1.3.0 (2026-12-24)

### Added
- **SaladViewer (Experimental):** standalone OpenGL 3D scene viewer and transform editor for open Unity scenes with hierarchy browsing, smooth orbit/pan/zoom camera, move/rotate/scale gizmo with snapping, undo/redo, object duplicate/delete/reparent, adding 3D objects and collider/physics components, material/mesh/texture swapping, simplified Inspector with Mono script object reference editing, scene saving, and PNG viewport capture.
- **Optional JSON localization:** English, Ukrainian, Russian, and Spanish interface catalogs stored in `Localization/*.json`; custom languages can be placed in `%APPDATA%\AssetSalad\Languages\*.json` and reloaded from Settings, with English fallback for missing keys.
- **Close All Tabs:** File menu command and Ctrl+Shift+W shortcut, toolbar button, and tab context menu (`Close Tab`, `Close Other Tabs`, `Close All Tabs`), with one combined save prompt and automatic SaladViewer close.
- **IL2CPP decompilation:** Cpp2IL-based MonoBehaviour metadata reconstruction for IL2CPP builds (`GameAssembly.dll` or `libil2cpp.so` + `global-metadata.dat`), including Android APK layouts.
- **Keyboard and accessibility:** keyboard controls for 3D previews and SaladViewer, visible focus indicators, accessible names/descriptions, and reduced-motion support on the website.
- **Standalone Windows build:** self-contained `AssetSalad-Release-Standalone.zip` with the .NET runtime bundled, in addition to the smaller framework-dependent package.

### Fixed
- Mono MonoBehaviour fields (Properties and C# field summary) no longer come up empty when a newer or modded `Assembly-CSharp.dll` declares trailing fields that are not present in the saved asset.
