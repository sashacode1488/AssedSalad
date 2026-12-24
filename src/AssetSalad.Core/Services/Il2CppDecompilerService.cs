using System.Reflection;
using System.Text;
using AssetRipper.Primitives;
using Cpp2IL.Core;
using Cpp2IL.Core.Api;
using Cpp2IL.Core.InstructionSets;
using Cpp2IL.Core.Model.Contexts;
using LibCpp2IL;

namespace AssetSalad.Core.Services;

/// <summary>
/// Reconstructs C# class metadata (fields, properties, events, constructors, methods, and RVAs)
/// from Unity IL2CPP builds using Cpp2IL (GameAssembly.dll + global-metadata.dat).
/// </summary>
public static class Il2CppDecompilerService
{
    private static readonly object Il2CppLock = new();
    private static bool _instructionSetsRegistered;
    private static string? _loadedBinaryPath;
    private static string? _loadedMetadataPath;
    private static ApplicationAnalysisContext? _cachedContext;

    public static bool TryFindIl2CppFiles(
        string assetFilePath,
        out string? binaryPath,
        out string? metadataPath)
    {
        binaryPath = null;
        metadataPath = null;

        try
        {
            string? dir = Path.GetDirectoryName(Path.GetFullPath(assetFilePath));
            for (int depth = 0; depth < 5 && !string.IsNullOrEmpty(dir); depth++)
            {
                string[] metaCandidates =
                {
                    // Desktop / standard IL2CPP layout
                    Path.Combine(dir, "il2cpp_data", "Metadata", "global-metadata.dat"),
                    // Android APK layout: assets/bin/Data/Managed/Metadata/global-metadata.dat
                    Path.Combine(dir, "Managed", "Metadata", "global-metadata.dat")
                };

                string? metaCandidate = metaCandidates.FirstOrDefault(File.Exists);
                if (metaCandidate != null)
                {
                    metadataPath = metaCandidate;

                    string[] binNames = { "GameAssembly.dll", "GameAssembly.so", "libil2cpp.so", "GameAssembly.dylib" };
                    var binSearchDirs = new List<string>();
                    string? sDir = dir;
                    for (int up = 0; up < 5 && !string.IsNullOrEmpty(sDir); up++)
                    {
                        binSearchDirs.Add(sDir);
                        sDir = Path.GetDirectoryName(sDir);
                    }

                    // Direct binary names in ancestor directories
                    foreach (string bDir in binSearchDirs)
                    {
                        foreach (string bName in binNames)
                        {
                            string bCandidate = Path.Combine(bDir, bName);
                            if (File.Exists(bCandidate))
                            {
                                binaryPath = bCandidate;
                                return true;
                            }
                        }
                    }

                    // Android ABI subfolders: <apkRoot>/lib/<abi>/libil2cpp.so
                    foreach (string bDir in binSearchDirs)
                    {
                        string libRoot = Path.Combine(bDir, "lib");
                        if (!Directory.Exists(libRoot)) continue;
                        try
                        {
                            foreach (string abiDir in Directory.EnumerateDirectories(libRoot))
                            {
                                string soPath = Path.Combine(abiDir, "libil2cpp.so");
                                if (File.Exists(soPath))
                                {
                                    binaryPath = soPath;
                                    return true;
                                }
                            }
                        }
                        catch
                        {
                            // Ignore filesystem enumeration errors
                        }
                    }

                    return false;
                }

                dir = Path.GetDirectoryName(dir);
            }
        }
        catch
        {
            // Ignore filesystem probe failures
        }

        return false;
    }

    public static bool TryDecompileType(
        string ownerAssetFilePath,
        string? unityVersionString,
        string fullTypeName,
        string? assemblyName,
        out ScriptDecompileResult? result,
        out string? error)
    {
        result = null;
        error = null;

        if (!TryFindIl2CppFiles(ownerAssetFilePath, out string? binaryPath, out string? metadataPath) ||
            binaryPath == null || metadataPath == null)
        {
            error = "Could not locate IL2CPP files (GameAssembly.dll or libil2cpp.so + global-metadata.dat).";
            return false;
        }

        try
        {
            ApplicationAnalysisContext appContext;
            lock (Il2CppLock)
            {
                if (_cachedContext != null &&
                    string.Equals(_loadedBinaryPath, binaryPath, StringComparison.OrdinalIgnoreCase) &&
                    string.Equals(_loadedMetadataPath, metadataPath, StringComparison.OrdinalIgnoreCase))
                {
                    appContext = _cachedContext;
                }
                else
                {
                    if (_cachedContext != null)
                    {
                        try { Cpp2IlApi.ResetInternalState(); } catch { /* ignore */ }
                        _cachedContext = null;
                        _loadedBinaryPath = null;
                        _loadedMetadataPath = null;
                    }

                    if (!_instructionSetsRegistered)
                    {
                        InstructionSetRegistry.RegisterInstructionSet<X86InstructionSet>(DefaultInstructionSets.X86_32);
                        InstructionSetRegistry.RegisterInstructionSet<X86InstructionSet>(DefaultInstructionSets.X86_64);
                        InstructionSetRegistry.RegisterInstructionSet<NewArmV8InstructionSet>(DefaultInstructionSets.ARM_V8);
                        InstructionSetRegistry.RegisterInstructionSet<ArmV7InstructionSet>(DefaultInstructionSets.ARM_V7);
                        _instructionSetsRegistered = true;
                    }

                    UnityVersion uv = ParseUnityVersionOrDefault(unityVersionString);
                    Cpp2IlApi.InitializeLibCpp2Il(binaryPath, metadataPath, uv);
                    appContext = Cpp2IlApi.CurrentAppContext
                        ?? throw new InvalidOperationException("Cpp2IL initialized but produced no ApplicationAnalysisContext.");

                    _loadedBinaryPath = binaryPath;
                    _loadedMetadataPath = metadataPath;
                    _cachedContext = appContext;
                }
            }

            string targetAsmName = string.IsNullOrWhiteSpace(assemblyName)
                ? "Assembly-CSharp"
                : Path.GetFileNameWithoutExtension(assemblyName);

            TypeAnalysisContext? matchedType = FindType(appContext, targetAsmName, fullTypeName);
            if (matchedType == null)
            {
                error = $"Type '{fullTypeName}' was not found in IL2CPP metadata ({Path.GetFileName(binaryPath)}).";
                return false;
            }

            string code = FormatTypeAsCSharp(matchedType, binaryPath);
            string resolvedAsm = matchedType.DeclaringAssembly.Name;
            if (!resolvedAsm.EndsWith(".dll", StringComparison.OrdinalIgnoreCase))
                resolvedAsm += ".dll";

            result = new ScriptDecompileResult
            {
                AssemblyName = resolvedAsm,
                FullTypeName = fullTypeName,
                DllPath = binaryPath,
                SourceCode = code
            };
            return true;
        }
        catch (Exception ex)
        {
            error = $"Cpp2IL analysis failed: {ex.Message}";
            return false;
        }
    }

    private static UnityVersion ParseUnityVersionOrDefault(string? unityVersionString)
    {
        if (!string.IsNullOrWhiteSpace(unityVersionString))
        {
            try
            {
                return UnityVersion.Parse(unityVersionString);
            }
            catch
            {
                // Fall back below
            }
        }
        return new UnityVersion(2022, 3, 0, UnityVersionType.Final, 1);
    }

    private static TypeAnalysisContext? FindType(
        ApplicationAnalysisContext appContext,
        string preferredAsmName,
        string fullTypeName)
    {
        // Prefer matching assembly first.
        foreach (var asm in appContext.Assemblies)
        {
            if (!string.Equals(asm.Name, preferredAsmName, StringComparison.OrdinalIgnoreCase))
                continue;
            var hit = FindTypeInAssembly(asm, fullTypeName);
            if (hit != null)
                return hit;
        }

        // Fall back to searching all assemblies.
        foreach (var asm in appContext.Assemblies)
        {
            var hit = FindTypeInAssembly(asm, fullTypeName);
            if (hit != null)
                return hit;
        }

        return null;
    }

    private static TypeAnalysisContext? FindTypeInAssembly(AssemblyAnalysisContext asm, string fullTypeName)
    {
        foreach (var t in asm.Types)
        {
            if (string.Equals(t.FullName, fullTypeName, StringComparison.Ordinal) ||
                string.Equals(t.Name, fullTypeName, StringComparison.Ordinal))
            {
                return t;
            }
        }
        return null;
    }

    private static string FormatTypeAsCSharp(TypeAnalysisContext type, string binaryPath)
    {
        var sb = new StringBuilder();
        sb.AppendLine($"// Reconstructed with Cpp2IL from {Path.GetFileName(binaryPath)} + global-metadata.dat");
        sb.AppendLine($"// Assembly: {type.DeclaringAssembly.Name}");
        sb.AppendLine("// Note: IL2CPP compiles method bodies to native machine code; signatures, fields, and RVAs are shown below.");
        sb.AppendLine();

        string indent = string.Empty;
        if (!string.IsNullOrWhiteSpace(type.Namespace))
        {
            sb.Append("namespace ").AppendLine(type.Namespace);
            sb.AppendLine("{");
            indent = "    ";
        }

        string kind = type.IsEnumType ? "enum"
            : type.IsValueType ? "struct"
            : type.IsInterface ? "interface"
            : "class";

        var modifiers = new List<string> { FormatAccess(type.Attributes) };
        if (kind == "class")
        {
            if (type.Attributes.HasFlag(TypeAttributes.Abstract) && type.Attributes.HasFlag(TypeAttributes.Sealed))
                modifiers.Add("static");
            else if (type.Attributes.HasFlag(TypeAttributes.Abstract))
                modifiers.Add("abstract");
            else if (type.Attributes.HasFlag(TypeAttributes.Sealed))
                modifiers.Add("sealed");
        }

        var baseList = new List<string>();
        if (type.BaseType != null &&
            type.BaseType.FullName != "System.Object" &&
            type.BaseType.FullName != "System.ValueType" &&
            type.BaseType.FullName != "System.Enum")
        {
            baseList.Add(type.BaseType.Name);
        }
        foreach (var iface in type.InterfaceContexts)
            baseList.Add(iface.Name);

        sb.Append(indent)
          .Append(string.Join(" ", modifiers))
          .Append(' ')
          .Append(kind)
          .Append(' ')
          .Append(type.Name);
        if (baseList.Count > 0)
            sb.Append(" : ").Append(string.Join(", ", baseList));
        sb.AppendLine();
        sb.Append(indent).AppendLine("{");

        string mIndent = indent + "    ";

        if (type.Fields.Count > 0)
        {
            sb.Append(mIndent).AppendLine("// Fields");
            foreach (var f in type.Fields)
            {
                var fMods = new List<string> { FormatFieldAccess(f.Attributes) };
                if (f.Attributes.HasFlag(FieldAttributes.Literal))
                    fMods.Add("const");
                else if (f.IsStatic)
                    fMods.Add("static");
                if (f.Attributes.HasFlag(FieldAttributes.InitOnly))
                    fMods.Add("readonly");

                string fType = f.FieldType?.Name ?? "object";
                string offsetNote = f.Offset != 0 ? $" // 0x{f.Offset:X}" : string.Empty;
                sb.Append(mIndent)
                  .Append(string.Join(" ", fMods))
                  .Append(' ')
                  .Append(fType)
                  .Append(' ')
                  .Append(f.Name)
                  .Append(';')
                  .AppendLine(offsetNote);
            }
            sb.AppendLine();
        }

        if (type.Properties.Count > 0)
        {
            sb.Append(mIndent).AppendLine("// Properties");
            foreach (var p in type.Properties)
            {
                string pType = p.PropertyType?.Name ?? "object";
                string getter = p.Getter != null ? " get;" : string.Empty;
                string setter = p.Setter != null ? " set;" : string.Empty;
                sb.Append(mIndent)
                  .Append("public ")
                  .Append(pType)
                  .Append(' ')
                  .Append(p.Name)
                  .Append(" {")
                  .Append(getter)
                  .Append(setter)
                  .AppendLine(" }");
            }
            sb.AppendLine();
        }

        if (type.Methods.Count > 0)
        {
            sb.Append(mIndent).AppendLine("// Methods");
            foreach (var m in type.Methods)
            {
                var mMods = new List<string> { FormatMethodAccess(m.Attributes) };
                if (m.IsStatic) mMods.Add("static");
                else if (m.Attributes.HasFlag(MethodAttributes.Abstract)) mMods.Add("abstract");
                else if (m.Attributes.HasFlag(MethodAttributes.Virtual)) mMods.Add("virtual");

                string rvaNote = m.UnderlyingPointer != 0 ? $"// RVA: 0x{m.UnderlyingPointer:X}" : "// RVA: (abstract/generic)";
                sb.Append(mIndent).AppendLine(rvaNote);

                string retType = m.ReturnType?.Name ?? "void";
                var parms = m.Parameters.Select(pr => $"{pr.ParameterType?.Name ?? "object"} {pr.Name}");
                if (m.Name == ".ctor")
                {
                    sb.Append(mIndent)
                      .Append(string.Join(" ", mMods))
                      .Append(' ')
                      .Append(type.Name)
                      .Append('(')
                      .Append(string.Join(", ", parms))
                      .AppendLine(") { }");
                }
                else
                {
                    sb.Append(mIndent)
                      .Append(string.Join(" ", mMods))
                      .Append(' ')
                      .Append(retType)
                      .Append(' ')
                      .Append(m.Name)
                      .Append('(')
                      .Append(string.Join(", ", parms))
                      .AppendLine(") { }");
                }
            }
        }

        sb.Append(indent).AppendLine("}");
        if (!string.IsNullOrWhiteSpace(type.Namespace))
            sb.AppendLine("}");

        return sb.ToString();
    }

    private static string FormatAccess(TypeAttributes attrs)
    {
        var vis = attrs & TypeAttributes.VisibilityMask;
        return vis switch
        {
            TypeAttributes.Public or TypeAttributes.NestedPublic => "public",
            TypeAttributes.NestedPrivate => "private",
            TypeAttributes.NestedFamily => "protected",
            TypeAttributes.NestedAssembly => "internal",
            _ => "internal"
        };
    }

    private static string FormatFieldAccess(FieldAttributes attrs) => (attrs & FieldAttributes.FieldAccessMask) switch
    {
        FieldAttributes.Public => "public",
        FieldAttributes.Private => "private",
        FieldAttributes.Family => "protected",
        FieldAttributes.Assembly => "internal",
        _ => "private"
    };

    private static string FormatMethodAccess(MethodAttributes attrs) => (attrs & MethodAttributes.MemberAccessMask) switch
    {
        MethodAttributes.Public => "public",
        MethodAttributes.Private => "private",
        MethodAttributes.Family => "protected",
        MethodAttributes.Assembly => "internal",
        _ => "private"
    };
}
