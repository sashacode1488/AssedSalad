# Changelog

## v1.3.0 (2026-12-24)

### Added
- **SaladViewer (Experimental):** standalone OpenGL 3D scene viewer and transform editor for open Unity scenes with hierarchy browsing, smooth orbit/pan/zoom camera, move/rotate/scale gizmo with snapping, undo/redo, object duplicate/delete/reparent, adding 3D objects and collider/physics components, material/mesh/texture swapping, scene saving, and PNG viewport capture.
- **Simplified Inspector in SaladViewer:** browse GameObject, component, material, and script field data; assign, change, or clear script object references (PPtr) on Mono projects; drag GameObjects from the hierarchy onto script reference fields.
- **Optional JSON localization:** English, Ukrainian, Russian, and Spanish catalogs stored in `Localization/*.json`; custom languages can be placed in `%APPDATA%\AssetSalad\Languages\*.json` and reloaded from Settings, with English fallback for missing keys.
- **Close All Tabs:** File menu command and Ctrl+Shift+W shortcut, toolbar button, and tab context menu (`Close Tab`, `Close Other Tabs`, `Close All Tabs`), with one combined save prompt and automatic SaladViewer close.
- **IL2CPP decompilation:** Cpp2IL-based MonoBehaviour metadata reconstruction for IL2CPP builds (`GameAssembly.dll` or `libil2cpp.so` + `global-metadata.dat`), including Android APK layouts.
- **Keyboard and accessibility:** keyboard controls for 3D previews and SaladViewer, visible focus indicators, accessible names/descriptions, and reduced-motion support on the website.

### Improved
- Smooth eased camera in SaladViewer (orbit, pan, fly, focus, reset and zoom no longer jump in discrete steps).
- Reliable switching between different Unity projects in the same session: class database/template caches reset on version or managed assembly changes, and external documents are unloaded after the last tab closes.
- Mono MonoBehaviour fields resolve even when a modded/newer `Assembly-CSharp.dll` contains trailing fields that are not stored in the saved asset; those fields are clearly marked as default values not stored in the asset.
- Clearer Inspector diagnostics for scripts with no serialized fields, missing script DLLs, or IL2CPP builds.
- Bundle-embedded streamed textures (including Android IL2CPP layouts) decode correctly in previews and PNG export.
- Updated `README.md` and `THIRD_PARTY_NOTICES.md` with new features and dependencies.

### Fixed
- SaladViewer no longer shows zero renderable objects after closing one game's tabs and opening another game without restarting.
- Texture previews no longer fail for streamed textures stored inside `.unity3d` bundles.
- Script Inspector no longer reports missing DLLs/classes for valid classes that simply have no serialized fields.
- Removed em dash typography from project documentation, UI site pages, and tests.
- Removed unverifiable statistics and added image dimensions and reduced-motion handling to the website.
- Cleaned dead website CSS and ignored local build/backup artifacts via `.gitignore`.
