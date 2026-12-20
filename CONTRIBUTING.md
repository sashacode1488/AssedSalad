# Contributing to AssetSalad

Thanks for wanting to help improve AssetSalad!

## Requirements

- Windows 10/11
- **.NET 10 SDK**

## Local Build & Tests

```powershell
dotnet build AssetSalad.slnx -c Release
dotnet test AssetSalad.slnx -c Release --no-build
```

## Guidelines

- Keep changes focused and small.
- **Do not commit** copyrighted game files (`.assets`, `.resS`, `.resource`, `.unity3d`, `.apk`, extracted textures/audio/models). Use synthetic files in `tests/` (see `SyntheticAssetsBuilder.cs`).
- Make sure both **Dark** and **Light** themes remain readable if you touch WinForms UI code.
- If you add a new third-party dependency, update [THIRD_PARTY_NOTICES.md](THIRD_PARTY_NOTICES.md).
- Run `dotnet test AssetSalad.slnx` before opening a pull request.

## Reporting Bugs

Use the **Bug Report** issue template and include the **Unity version** of the file (shown in the bottom-left status bar), container type, and a screenshot or error message if possible.
