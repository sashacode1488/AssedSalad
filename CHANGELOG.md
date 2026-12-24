# Changelog

## v1.3.0 (2026-12-24)

### Added
- **SaladViewer (Experimental):** standalone OpenGL 3D scene viewer and transform editor for open Unity scenes with hierarchy browsing, orbit/pan/zoom camera, move/rotate/scale gizmo with snapping, undo/redo, object duplicate/delete/reparent, adding 3D objects and collider/physics components, material/mesh/texture swapping, scene saving, and PNG viewport capture.
- **Simplified Inspector in SaladViewer:** browse GameObject, component, material, and script field data; assign, change, or clear script object references (PPtr) on Mono projects; drag GameObjects from the hierarchy onto script reference fields.
- **Optional JSON localization:** English, Ukrainian, Russian, and Spanish catalogs stored in `Localization/*.json`; custom languages can be placed in `%APPDATA%\AssetSalad\Languages\*.json` and reloaded from Settings, with English fallback for missing keys.
- **Close All Tabs:** File menu command and Ctrl+Shift+W shortcut, toolbar button, and tab context menu (`Close Tab`, `Close Other Tabs`, `Close All Tabs`), with one combined save prompt and automatic SaladViewer close.
- **IL2CPP decompilation:** Cpp2IL-based MonoBehaviour metadata reconstruction for IL2CPP builds (`GameAssembly.dll` or `libil2cpp.so` + `global-metadata.dat`), including Android APK layouts.
- **Keyboard and accessibility:** keyboard controls for 3D previews and SaladViewer, visible focus indicators, accessible names/descriptions, and reduced-motion support on the website.

### Fixed
- SaladViewer camera movement no longer jumps in discrete steps; orbit, pan, fly, focus, reset, and zoom are eased smoothly.
- Switching between different Unity projects in the same session no longer shows zero renderable objects; class database/template caches reset on version or managed assembly changes, and external documents unload after the last tab closes.
- Streamed textures stored inside `.unity3d` bundles now preview and export correctly, including Android IL2CPP layouts.
- Mono MonoBehaviour fields now resolve when a modded or newer `Assembly-CSharp.dll` has trailing fields that are not stored in the saved asset; those fields are marked as default values not stored in the asset.
- Script Inspector no longer reports a missing DLL or class for valid classes that simply have no serialized fields; diagnostics now distinguish missing DLLs, missing classes, empty scripts, and IL2CPP builds.
- Website: removed unverifiable statistics, added image dimensions and reduced-motion handling, and removed unused CSS.
- Documentation and website pages no longer use em dash typography.
