<#
.SYNOPSIS
    Generates docs\api-data.js from C# source files, XML doc comments, and Release metadata across all 10 Morion.Document NuGet packages.
.DESCRIPTION
    Pure Windows PowerShell 5.1 script using an in-process C# 14 lexical/declaration parser (via Add-Type, zero `dotnet build` / MSBuild locks)
    combined with compiled Release XML doc fallbacks and Release DLL byte footprints across:
      - Morion.Document.Core
      - Morion.Document.OoxmlCommon
      - Morion.Document.Wordprocessing
      - Morion.Document.Presentation
      - Morion.Document.Spreadsheet
      - Morion.Document.Pdf
      - Morion.Document
      - Morion.Document.Graphics
      - Morion.Document.Markdown.Core
      - Morion.Document.Markdown
#>
[CmdletBinding()]
param(
    [string]$Configuration = "Release",
    [string]$OutputPath = ""
)

Set-StrictMode -Version Latest
$ErrorActionPreference = "Stop"

$docsDir = Split-Path -Parent $MyInvocation.MyCommand.Path
$repoRoot = Split-Path -Parent $docsDir
if ([string]::IsNullOrWhiteSpace($OutputPath)) {
    $OutputPath = Join-Path $docsDir "api-data.js"
}

$srcRoot = Join-Path $repoRoot "src"
if (-not (Test-Path $srcRoot)) {
    throw "Source root not found: $srcRoot"
}

$packages = @(
    "Morion.Document.Core",
    "Morion.Document.OoxmlCommon",
    "Morion.Document.Wordprocessing",
    "Morion.Document.Presentation",
    "Morion.Document.Spreadsheet",
    "Morion.Document.Pdf",
    "Morion.Document",
    "Morion.Document.Graphics",
    "Morion.Document.Markdown.Core",
    "Morion.Document.Markdown"
)

# Read package version from root Directory.Build.props
$version = "1.0.0"
$propsPath = Join-Path $repoRoot "Directory.Build.props"
if (Test-Path $propsPath) {
    [xml]$propsXml = Get-Content -Path $propsPath -Encoding UTF8
    foreach ($pg in @($propsXml.Project.PropertyGroup)) {
        if ($null -ne $pg -and $pg.PSObject.Properties["Version"] -and -not [string]::IsNullOrWhiteSpace($pg.Version)) {
            $version = $pg.Version.Trim()
            break
        }
    }
}

function Resolve-PackageMetadata {
    param(
        [string]$PkgRoot,
        [string]$PkgName,
        [string]$Config
    )
    $pkgDir = Join-Path $PkgRoot $PkgName
    if (-not (Test-Path $pkgDir)) {
        throw "Package directory not found: $pkgDir"
    }

    $dllCandidates = @(
        (Join-Path $pkgDir "bin\$Config\net10.0\$PkgName.dll"),
        (Join-Path $pkgDir "bin\x64\$Config\net10.0\$PkgName.dll")
    )

    $bestDll = $null
    $bestTime = [DateTime]::MinValue
    foreach ($cand in $dllCandidates) {
        if (Test-Path $cand) {
            $fi = [System.IO.FileInfo]::new($cand)
            if ($fi.LastWriteTimeUtc -gt $bestTime) {
                $bestTime = $fi.LastWriteTimeUtc
                $bestDll = $fi
            }
        }
    }

    if ($null -eq $bestDll) {
        $binDir = Join-Path $pkgDir "bin"
        if (Test-Path $binDir) {
            $found = Get-ChildItem -Path $binDir -Filter "$PkgName.dll" -Recurse -ErrorAction SilentlyContinue |
                Sort-Object LastWriteTimeUtc -Descending |
                Select-Object -First 1
            if ($null -ne $found) {
                $bestDll = $found
            }
        }
    }

    $dllBytes = if ($null -ne $bestDll) { [long]$bestDll.Length } else { 0L }
    $xmlPath = ""
    if ($null -ne $bestDll) {
        $candXml = [System.IO.Path]::ChangeExtension($bestDll.FullName, ".xml")
        if (Test-Path $candXml) {
            $xmlPath = $candXml
        }
    }

    return [PSCustomObject]@{
        Package  = $PkgName
        SrcDir   = $pkgDir
        DllBytes = $dllBytes
        XmlPath  = $xmlPath
    }
}

$pkgSpecs = @()
foreach ($pkg in $packages) {
    $pkgSpecs += Resolve-PackageMetadata -PkgRoot $srcRoot -PkgName $pkg -Config $Configuration
}

if (-not ("MorionDocApiExtractor.ApiGenerator" -as [type])) {
    $csharpSource = @'
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml.Linq;

namespace MorionDocApiExtractor
{
    public sealed class PackageInput
    {
        public string Id { get; set; }
        public string SrcDir { get; set; }
        public long DllBytes { get; set; }
        public string XmlPath { get; set; }
    }

    internal enum TokKind
    {
        Ident,
        Number,
        String,
        Char,
        Symbol,
        Eof
    }

    internal sealed class Tok
    {
        public TokKind Kind;
        public string Text;
        public string XmlDoc;
    }

    internal sealed class InterfaceRefModel
    {
        public string Name;
        public string Id;
    }

    internal sealed class ParamModel
    {
        public string Name;
        public string Type;
        public string RawType;
        public string TypeId;
        public string Modifier;
        public string DefaultVal;
    }

    internal sealed class CtorModel
    {
        public string Name;
        public string Sig;
        public List<ParamModel> Params = new List<ParamModel>();
        public string Summary = "";
    }

    internal sealed class PropModel
    {
        public string Name;
        public string Type;
        public string RawType;
        public string TypeId;
        public bool IsStatic;
        public string Sig;
        public string Summary = "";
    }

    internal sealed class MethodModel
    {
        public string Name;
        public string RawName;
        public int GenericArity;
        public string ReturnType;
        public string RawReturnType;
        public string ReturnTypeId;
        public bool IsStatic;
        public string Sig;
        public List<ParamModel> Params = new List<ParamModel>();
        public string Summary = "";
    }

    internal sealed class EventModel
    {
        public string Name;
        public string Type;
        public string RawType;
        public string TypeId;
        public bool IsStatic;
        public string Sig;
        public string Summary = "";
    }

    internal sealed class FieldModel
    {
        public string Name;
        public string Type;
        public string RawType;
        public string TypeId;
        public bool IsStatic;
        public string Sig;
        public string Summary = "";
    }

    internal sealed class EnumValModel
    {
        public string Name;
        public string Value;
        public string Summary = "";
    }

    internal sealed class TypeModel
    {
        public string Id;
        public string Name;
        public string SimpleName;
        public int GenericArity;
        public string DocTypeName;
        public string FullName;
        public string Ns;
        public string Pkg;
        public string BaseKind; // class, struct, interface, enum, delegate, record, record struct
        public bool IsStatic;
        public bool IsSealed;
        public bool IsAbstract;
        public bool IsReadOnly;
        public bool IsRef;
        public bool IsRecord;
        public string Kind;
        public string Decl;
        public string DelegateDecl;
        public string EnumUnderlying;
        public List<string> RawBases = new List<string>();
        public List<string> Usings = new List<string>();
        public string BaseType;
        public string BaseTypeId;
        public List<InterfaceRefModel> Interfaces = new List<InterfaceRefModel>();
        public string Summary = "";
        public Dictionary<string, string> ParamDocs = new Dictionary<string, string>(StringComparer.Ordinal);
        public List<CtorModel> Ctors = new List<CtorModel>();
        public List<PropModel> Props = new List<PropModel>();
        public List<MethodModel> Methods = new List<MethodModel>();
        public List<EventModel> Events = new List<EventModel>();
        public List<FieldModel> Fields = new List<FieldModel>();
        public List<EnumValModel> EnumValues = new List<EnumValModel>();
    }

    public static class ApiGenerator
    {
        internal static readonly HashSet<string> TypeModifiers = new HashSet<string>(StringComparer.Ordinal)
        {
            "public", "internal", "private", "protected", "file",
            "static", "sealed", "abstract", "readonly", "ref", "partial", "unsafe", "new"
        };

        internal static readonly HashSet<string> MemberModifiers = new HashSet<string>(StringComparer.Ordinal)
        {
            "public", "internal", "private", "protected", "file",
            "static", "sealed", "abstract", "virtual", "override",
            "readonly", "const", "volatile", "extern", "unsafe",
            "new", "async", "partial", "required", "fixed", "ref", "scoped"
        };

        private static readonly Dictionary<string, string> BuiltInAliases = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            { "Void", "void" }, { "System.Void", "void" },
            { "Boolean", "bool" }, { "System.Boolean", "bool" },
            { "Byte", "byte" }, { "System.Byte", "byte" },
            { "SByte", "sbyte" }, { "System.SByte", "sbyte" },
            { "Int16", "short" }, { "System.Int16", "short" },
            { "UInt16", "ushort" }, { "System.UInt16", "ushort" },
            { "Int32", "int" }, { "System.Int32", "int" },
            { "UInt32", "uint" }, { "System.UInt32", "uint" },
            { "Int64", "long" }, { "System.Int64", "long" },
            { "UInt64", "ulong" }, { "System.UInt64", "ulong" },
            { "Single", "float" }, { "System.Single", "float" },
            { "Double", "double" }, { "System.Double", "double" },
            { "Decimal", "decimal" }, { "System.Decimal", "decimal" },
            { "Char", "char" }, { "System.Char", "char" },
            { "String", "string" }, { "System.String", "string" },
            { "Object", "object" }, { "System.Object", "object" },
            { "IntPtr", "nint" }, { "System.IntPtr", "nint" },
            { "UIntPtr", "nuint" }, { "System.UIntPtr", "nuint" }
        };

        private static readonly HashSet<string> BuiltInKeywords = new HashSet<string>(StringComparer.Ordinal)
        {
            "void", "bool", "byte", "sbyte", "short", "ushort", "int", "uint",
            "long", "ulong", "float", "double", "decimal", "char", "string",
            "object", "nint", "nuint", "dynamic"
        };

        public static string Run(PackageInput[] packages, string version, string outputPath)
        {
            var utf8NoBom = new UTF8Encoding(false);
            var xmlSummaries = new Dictionary<string, string>(StringComparer.Ordinal);
            var xmlFallbacks = new Dictionary<string, string>(StringComparer.Ordinal);

            foreach (var pkg in packages)
            {
                if (!string.IsNullOrWhiteSpace(pkg.XmlPath) && File.Exists(pkg.XmlPath))
                {
                    LoadCompiledXmlDocs(pkg.XmlPath, utf8NoBom, xmlSummaries, xmlFallbacks);
                }
            }

            var typeByKey = new Dictionary<string, TypeModel>(StringComparer.Ordinal);
            var orderedTypes = new List<TypeModel>();

            foreach (var pkg in packages)
            {
                var csFiles = Directory.GetFiles(pkg.SrcDir, "*.cs", SearchOption.AllDirectories)
                    .Where(p => p.IndexOf("\\obj\\", StringComparison.OrdinalIgnoreCase) < 0
                             && p.IndexOf("\\bin\\", StringComparison.OrdinalIgnoreCase) < 0)
                    .OrderBy(p => p, StringComparer.OrdinalIgnoreCase)
                    .ToArray();

                foreach (var file in csFiles)
                {
                    string src;
                    using (var fs = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
                    using (var sr = new StreamReader(fs, utf8NoBom, true))
                    {
                        src = sr.ReadToEnd();
                    }

                    var tokens = Lexer.Tokenize(src);
                    var parser = new CsParser(tokens, pkg.Id, typeByKey, orderedTypes);
                    parser.ParseCompilationUnit();
                }
            }

            // Build lookup indexes for all discovered public Morion types
            var idToType = new Dictionary<string, TypeModel>(StringComparer.Ordinal);
            var docNameToType = new Dictionary<string, TypeModel>(StringComparer.Ordinal);
            var shortNameToTypes = new Dictionary<string, List<TypeModel>>(StringComparer.Ordinal);

            foreach (var tm in orderedTypes)
            {
                FinalizeKind(tm);
                idToType[tm.Id] = tm;
                docNameToType[tm.DocTypeName] = tm;
                List<TypeModel> bucket;
                if (!shortNameToTypes.TryGetValue(tm.SimpleName, out bucket))
                {
                    bucket = new List<TypeModel>();
                    shortNameToTypes[tm.SimpleName] = bucket;
                }
                bucket.Add(tm);
            }

            // Second pass: resolve baseType, interfaces, decl, member typeIds, and XML fallback summaries
            foreach (var tm in orderedTypes)
            {
                if (string.IsNullOrEmpty(tm.Summary))
                {
                    tm.Summary = LookupXml(xmlSummaries, xmlFallbacks, "T:" + tm.DocTypeName, null);
                }

                ResolveBasesAndDecl(tm, idToType, shortNameToTypes);

                // Sort & deduplicate members matching Morion Graphics conventions
                tm.Ctors = DedupeCtors(tm.Ctors);
                foreach (var c in tm.Ctors)
                {
                    ResolveParams(c.Params, tm, idToType, shortNameToTypes);
                    if (string.IsNullOrEmpty(c.Summary))
                    {
                        c.Summary = LookupXml(xmlSummaries, xmlFallbacks,
                            "M:" + tm.DocTypeName + ".#ctor" + BuildXmlParamSuffix(c.Params, tm, idToType, shortNameToTypes),
                            "M:" + tm.DocTypeName + ".#ctor");
                        if (string.IsNullOrEmpty(c.Summary) && tm.IsRecord && c.Params.Count > 0)
                        {
                            c.Summary = tm.Summary;
                        }
                    }
                }

                tm.Props = DedupeProps(tm.Props);
                foreach (var p in tm.Props)
                {
                    p.TypeId = ResolveMorionTypeId(p.RawType, tm, idToType, shortNameToTypes);
                    if (string.IsNullOrEmpty(p.Summary))
                    {
                        string propBaseName = p.Name.StartsWith("this[", StringComparison.Ordinal) ? "Item" : p.Name;
                        p.Summary = LookupXml(xmlSummaries, xmlFallbacks, "P:" + tm.DocTypeName + "." + propBaseName, "P:" + tm.DocTypeName + "." + propBaseName);
                        if (string.IsNullOrEmpty(p.Summary))
                        {
                            string paramDoc;
                            if (tm.ParamDocs.TryGetValue(p.Name, out paramDoc) && !string.IsNullOrEmpty(paramDoc))
                            {
                                p.Summary = paramDoc;
                            }
                        }
                    }
                }

                tm.Methods = DedupeMethods(tm.Methods);
                foreach (var m in tm.Methods)
                {
                    m.ReturnTypeId = ResolveMorionTypeId(m.RawReturnType, tm, idToType, shortNameToTypes);
                    ResolveParams(m.Params, tm, idToType, shortNameToTypes);
                    if (string.IsNullOrEmpty(m.Summary))
                    {
                        string aritySuffix = m.GenericArity > 0 ? "``" + m.GenericArity.ToString(CultureInfo.InvariantCulture) : "";
                        string exactKey = "M:" + tm.DocTypeName + "." + m.RawName + aritySuffix + BuildXmlParamSuffix(m.Params, tm, idToType, shortNameToTypes);
                        string fbKey = "M:" + tm.DocTypeName + "." + m.RawName + aritySuffix;
                        m.Summary = LookupXml(xmlSummaries, xmlFallbacks, exactKey, fbKey);
                    }
                }

                tm.Events = tm.Events
                    .GroupBy(e => e.Name, StringComparer.Ordinal)
                    .Select(g => g.First())
                    .OrderBy(e => e.Name, StringComparer.Ordinal)
                    .ToList();
                foreach (var ev in tm.Events)
                {
                    ev.TypeId = ResolveMorionTypeId(ev.RawType, tm, idToType, shortNameToTypes);
                    if (string.IsNullOrEmpty(ev.Summary))
                    {
                        ev.Summary = LookupXml(xmlSummaries, xmlFallbacks, "E:" + tm.DocTypeName + "." + ev.Name, null);
                    }
                }

                tm.Fields = tm.Fields
                    .GroupBy(f => f.Name, StringComparer.Ordinal)
                    .Select(g => g.First())
                    .OrderBy(f => f.Name, StringComparer.Ordinal)
                    .ToList();
                foreach (var f in tm.Fields)
                {
                    f.TypeId = ResolveMorionTypeId(f.RawType, tm, idToType, shortNameToTypes);
                    if (string.IsNullOrEmpty(f.Summary))
                    {
                        f.Summary = LookupXml(xmlSummaries, xmlFallbacks, "F:" + tm.DocTypeName + "." + f.Name, null);
                    }
                }

                foreach (var ev in tm.EnumValues)
                {
                    if (string.IsNullOrEmpty(ev.Summary))
                    {
                        ev.Summary = LookupXml(xmlSummaries, xmlFallbacks, "F:" + tm.DocTypeName + "." + ev.Name, null);
                    }
                }
            }

            var sortedTypes = orderedTypes
                .OrderBy(t => t.Ns, StringComparer.Ordinal)
                .ThenBy(t => t.Name, StringComparer.Ordinal)
                .ToList();

            var namespaces = sortedTypes
                .Select(t => t.Ns)
                .Where(ns => !string.IsNullOrEmpty(ns))
                .Distinct(StringComparer.Ordinal)
                .OrderBy(ns => ns, StringComparer.Ordinal)
                .ToList();

            var sb = new StringBuilder(1024 * 1024);
            sb.Append("window.MORION_API_DATA = ");
            WriteDocumentJson(sb, packages, version, namespaces, sortedTypes);
            sb.Append(";\n");

            string dir = Path.GetDirectoryName(outputPath);
            if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir))
            {
                Directory.CreateDirectory(dir);
            }
            File.WriteAllText(outputPath, sb.ToString(), utf8NoBom);

            int totalMembers = sortedTypes.Sum(t =>
                t.Ctors.Count + t.Props.Count + t.Methods.Count +
                t.Events.Count + t.Fields.Count + t.EnumValues.Count);
            long totalBytes = packages.Sum(p => p.DllBytes);

            var report = new StringBuilder();
            report.AppendLine(string.Format(CultureInfo.InvariantCulture, "Generated {0}", outputPath));
            report.AppendLine(string.Format(CultureInfo.InvariantCulture,
                "Version: {0} | Packages: {1} | Namespaces: {2} | Types: {3} | Members: {4} | Total DLL Size: {5:N0} bytes ({6:F2} MB)",
                version, packages.Length, namespaces.Count, sortedTypes.Count, totalMembers, totalBytes, totalBytes / 1024.0 / 1024.0));
            foreach (var p in packages)
            {
                int tc = sortedTypes.Count(t => t.Pkg == p.Id);
                report.AppendLine(string.Format(CultureInfo.InvariantCulture,
                    "  - {0}: {1} types, {2:N0} bytes ({3:F1} KB)",
                    p.Id, tc, p.DllBytes, p.DllBytes / 1024.0));
            }
            return report.ToString().TrimEnd();
        }

        private static List<CtorModel> DedupeCtors(List<CtorModel> list)
        {
            var map = new Dictionary<string, CtorModel>(StringComparer.Ordinal);
            foreach (var item in list)
            {
                CtorModel existing;
                if (map.TryGetValue(item.Sig, out existing))
                {
                    if (string.IsNullOrEmpty(existing.Summary) && !string.IsNullOrEmpty(item.Summary))
                        existing.Summary = item.Summary;
                }
                else
                {
                    map[item.Sig] = item;
                }
            }
            return map.Values
                .OrderBy(c => c.Params.Count)
                .ThenBy(c => c.Sig, StringComparer.Ordinal)
                .ToList();
        }

        private static List<PropModel> DedupeProps(List<PropModel> list)
        {
            var map = new Dictionary<string, PropModel>(StringComparer.Ordinal);
            foreach (var item in list)
            {
                // Explicit property wins over synthesized primary-ctor property
                PropModel existing;
                if (map.TryGetValue(item.Name, out existing))
                {
                    if (string.IsNullOrEmpty(existing.Summary) && !string.IsNullOrEmpty(item.Summary))
                        existing.Summary = item.Summary;
                }
                else
                {
                    map[item.Name] = item;
                }
            }
            return map.Values
                .OrderBy(p => p.Name, StringComparer.Ordinal)
                .ToList();
        }

        private static List<MethodModel> DedupeMethods(List<MethodModel> list)
        {
            var map = new Dictionary<string, MethodModel>(StringComparer.Ordinal);
            foreach (var item in list)
            {
                MethodModel existing;
                if (map.TryGetValue(item.Sig, out existing))
                {
                    if (string.IsNullOrEmpty(existing.Summary) && !string.IsNullOrEmpty(item.Summary))
                        existing.Summary = item.Summary;
                }
                else
                {
                    map[item.Sig] = item;
                }
            }
            return map.Values
                .OrderBy(m => m.Name, StringComparer.Ordinal)
                .ThenBy(m => m.Params.Count)
                .ThenBy(m => m.Sig, StringComparer.Ordinal)
                .ToList();
        }

        private static void FinalizeKind(TypeModel tm)
        {
            if (tm.BaseKind == "interface") tm.Kind = "interface";
            else if (tm.BaseKind == "enum") tm.Kind = "enum";
            else if (tm.BaseKind == "delegate") tm.Kind = "delegate";
            else if (tm.BaseKind == "record struct")
            {
                tm.Kind = tm.IsReadOnly ? "readonly record struct" : "record struct";
            }
            else if (tm.BaseKind == "struct")
            {
                if (tm.IsRef) tm.Kind = tm.IsReadOnly ? "readonly ref struct" : "ref struct";
                else tm.Kind = tm.IsReadOnly ? "readonly struct" : "struct";
            }
            else if (tm.BaseKind == "record")
            {
                if (tm.IsAbstract) tm.Kind = "abstract record";
                else if (tm.IsSealed) tm.Kind = "sealed record";
                else tm.Kind = "record";
            }
            else
            {
                if (tm.IsStatic) tm.Kind = "static class";
                else if (tm.IsAbstract) tm.Kind = "abstract class";
                else if (tm.IsSealed) tm.Kind = "sealed class";
                else tm.Kind = "class";
            }
        }

        private static void ResolveBasesAndDecl(
            TypeModel tm,
            Dictionary<string, TypeModel> idToType,
            Dictionary<string, List<TypeModel>> shortNameToTypes)
        {
            if (tm.Kind == "delegate")
            {
                tm.Decl = tm.DelegateDecl;
                return;
            }
            if (tm.Kind == "enum")
            {
                if (string.IsNullOrEmpty(tm.EnumUnderlying) || tm.EnumUnderlying == "int")
                    tm.Decl = "public enum " + tm.Name;
                else
                    tm.Decl = "public enum " + tm.Name + " : " + tm.EnumUnderlying;
                return;
            }

            bool canHaveClassBase = (tm.BaseKind == "class" || tm.BaseKind == "record") && !tm.IsStatic;
            for (int i = 0; i < tm.RawBases.Count; i++)
            {
                string rawBase = tm.RawBases[i];
                string dispBase = FormatDisplayType(rawBase);
                string resolvedId = ResolveMorionTypeId(rawBase, tm, idToType, shortNameToTypes);
                TypeModel targetModel = null;
                if (resolvedId != null)
                {
                    idToType.TryGetValue(resolvedId, out targetModel);
                }

                bool isClassBase = false;
                if (i == 0 && canHaveClassBase)
                {
                    if (targetModel != null)
                    {
                        isClassBase = targetModel.BaseKind == "class" || targetModel.BaseKind == "record";
                    }
                    else
                    {
                        string simple = StripGenericsAndQualifiers(dispBase);
                        bool looksLikeInterface = simple.Length >= 2 && simple[0] == 'I' && char.IsUpper(simple[1]);
                        isClassBase = !looksLikeInterface;
                    }
                }

                if (isClassBase)
                {
                    if (dispBase != "object" && dispBase != "ValueType")
                    {
                        tm.BaseType = dispBase;
                        tm.BaseTypeId = resolvedId;
                    }
                }
                else
                {
                    if (!tm.Interfaces.Any(x => x.Name == dispBase))
                    {
                        tm.Interfaces.Add(new InterfaceRefModel { Name = dispBase, Id = resolvedId });
                    }
                }
            }

            tm.Interfaces = tm.Interfaces.OrderBy(x => x.Name, StringComparer.Ordinal).ToList();

            var allBases = new List<string>();
            if (!string.IsNullOrEmpty(tm.BaseType)) allBases.Add(tm.BaseType);
            foreach (var iface in tm.Interfaces) allBases.Add(iface.Name);

            if (allBases.Count > 0)
                tm.Decl = string.Format(CultureInfo.InvariantCulture, "public {0} {1} : {2}", tm.Kind, tm.Name, string.Join(", ", allBases));
            else
                tm.Decl = string.Format(CultureInfo.InvariantCulture, "public {0} {1}", tm.Kind, tm.Name);
        }

        private static void ResolveParams(
            List<ParamModel> parameters,
            TypeModel owner,
            Dictionary<string, TypeModel> idToType,
            Dictionary<string, List<TypeModel>> shortNameToTypes)
        {
            foreach (var p in parameters)
            {
                p.TypeId = ResolveMorionTypeId(p.RawType, owner, idToType, shortNameToTypes);
            }
        }

        private static string ResolveMorionTypeId(
            string rawType,
            TypeModel owner,
            Dictionary<string, TypeModel> idToType,
            Dictionary<string, List<TypeModel>> shortNameToTypes)
        {
            if (string.IsNullOrWhiteSpace(rawType)) return null;
            string t = rawType.Trim();
            if (t.StartsWith("global::", StringComparison.Ordinal)) t = t.Substring(8).Trim();

            // Nullable, array, tuple, pointer, built-in -> null (matches Morion Graphics schema)
            if (t.EndsWith("?", StringComparison.Ordinal) || t.EndsWith("]", StringComparison.Ordinal) ||
                t.EndsWith("*", StringComparison.Ordinal) || t.StartsWith("(", StringComparison.Ordinal))
                return null;

            if (BuiltInKeywords.Contains(t) || BuiltInAliases.ContainsKey(t))
                return null;

            // Strip generic arguments to count arity and resolve generic definition
            int arity = 0;
            string basePart = t;
            int lt = t.IndexOf('<');
            if (lt >= 0 && t.EndsWith(">", StringComparison.Ordinal))
            {
                basePart = t.Substring(0, lt).Trim();
                string inner = t.Substring(lt + 1, t.Length - lt - 2);
                arity = CountTopLevelArgs(inner);
            }

            // 1. Direct full name match
            if (basePart.IndexOf('.') >= 0)
            {
                foreach (var kv in idToType)
                {
                    if (kv.Value.GenericArity == arity &&
                        (StripGenerics(kv.Key) == basePart || kv.Key.EndsWith("." + basePart, StringComparison.Ordinal)))
                    {
                        return kv.Key;
                    }
                }
            }

            // 2. Short name lookup scoped to owner's namespace + file usings
            string simple = basePart.IndexOf('.') >= 0 ? basePart.Substring(basePart.LastIndexOf('.') + 1) : basePart;
            List<TypeModel> candidates;
            if (!shortNameToTypes.TryGetValue(simple, out candidates))
                return null;

            var arityMatches = candidates.Where(c => c.GenericArity == arity).ToList();
            if (arityMatches.Count == 0) return null;
            if (arityMatches.Count == 1) return arityMatches[0].Id;

            var sameNs = arityMatches.FirstOrDefault(c => c.Ns == owner.Ns);
            if (sameNs != null) return sameNs.Id;

            foreach (var u in owner.Usings)
            {
                var fromUsing = arityMatches.FirstOrDefault(c => c.Ns == u);
                if (fromUsing != null) return fromUsing.Id;
            }

            return arityMatches[0].Id;
        }

        private static string BuildXmlParamSuffix(
            List<ParamModel> parameters,
            TypeModel owner,
            Dictionary<string, TypeModel> idToType,
            Dictionary<string, List<TypeModel>> shortNameToTypes)
        {
            if (parameters == null || parameters.Count == 0) return "";
            var parts = new List<string>(parameters.Count);
            foreach (var p in parameters)
            {
                string docRef = ToXmlDocParamType(p.RawType, owner, idToType, shortNameToTypes);
                if (p.Modifier == "ref" || p.Modifier == "out" || p.Modifier == "in")
                    docRef += "@";
                parts.Add(docRef);
            }
            return "(" + string.Join(",", parts) + ")";
        }

        private static string ToXmlDocParamType(
            string rawType,
            TypeModel owner,
            Dictionary<string, TypeModel> idToType,
            Dictionary<string, List<TypeModel>> shortNameToTypes)
        {
            string t = (rawType ?? "").Trim();
            if (t.StartsWith("global::", StringComparison.Ordinal)) t = t.Substring(8).Trim();
            if (t.EndsWith("[]", StringComparison.Ordinal))
                return ToXmlDocParamType(t.Substring(0, t.Length - 2), owner, idToType, shortNameToTypes) + "[]";

            if (t.EndsWith("?", StringComparison.Ordinal))
            {
                string under = t.Substring(0, t.Length - 1).Trim();
                if (under == "bool" || under == "byte" || under == "int" || under == "long" ||
                    under == "double" || under == "float" || under == "decimal" || under == "DateTimeOffset" || under == "DateTime" || under == "Guid")
                {
                    return "System.Nullable{" + ToXmlDocParamType(under, owner, idToType, shortNameToTypes) + "}";
                }
                return ToXmlDocParamType(under, owner, idToType, shortNameToTypes);
            }

            switch (t)
            {
                case "bool": return "System.Boolean";
                case "byte": return "System.Byte";
                case "sbyte": return "System.SByte";
                case "short": return "System.Int16";
                case "ushort": return "System.UInt16";
                case "int": return "System.Int32";
                case "uint": return "System.UInt32";
                case "long": return "System.Int64";
                case "ulong": return "System.UInt64";
                case "float": return "System.Single";
                case "double": return "System.Double";
                case "decimal": return "System.Decimal";
                case "char": return "System.Char";
                case "string": return "System.String";
                case "object": return "System.Object";
                case "Stream": return "System.IO.Stream";
                case "CancellationToken": return "System.Threading.CancellationToken";
                case "DateTimeOffset": return "System.DateTimeOffset";
                case "DateTime": return "System.DateTime";
                case "TimeSpan": return "System.TimeSpan";
                case "Guid": return "System.Guid";
                case "XElement": return "System.Xml.Linq.XElement";
                case "XDocument": return "System.Xml.Linq.XDocument";
                case "X509Certificate2": return "System.Security.Cryptography.X509Certificates.X509Certificate2";
            }

            int lt = t.IndexOf('<');
            if (lt >= 0 && t.EndsWith(">", StringComparison.Ordinal))
            {
                string gBase = t.Substring(0, lt).Trim();
                string gArgsRaw = t.Substring(lt + 1, t.Length - lt - 2);
                var gArgs = SplitTopLevel(gArgsRaw, ',').Select(a => ToXmlDocParamType(a, owner, idToType, shortNameToTypes));
                string mappedBase = MapWellKnownGenericBase(gBase);
                return mappedBase + "{" + string.Join(",", gArgs) + "}";
            }

            string morionId = ResolveMorionTypeId(t, owner, idToType, shortNameToTypes);
            if (morionId != null)
            {
                TypeModel found;
                if (idToType.TryGetValue(morionId, out found))
                    return found.DocTypeName;
            }
            return t;
        }

        private static string MapWellKnownGenericBase(string gBase)
        {
            switch (gBase)
            {
                case "IEnumerable": return "System.Collections.Generic.IEnumerable";
                case "IReadOnlyList": return "System.Collections.Generic.IReadOnlyList";
                case "IReadOnlyCollection": return "System.Collections.Generic.IReadOnlyCollection";
                case "IReadOnlyDictionary": return "System.Collections.Generic.IReadOnlyDictionary";
                case "IDictionary": return "System.Collections.Generic.IDictionary";
                case "IList": return "System.Collections.Generic.IList";
                case "List": return "System.Collections.Generic.List";
                case "Dictionary": return "System.Collections.Generic.Dictionary";
                case "ReadOnlySpan": return "System.ReadOnlySpan";
                case "Span": return "System.Span";
                case "ReadOnlyMemory": return "System.ReadOnlyMemory";
                case "Memory": return "System.Memory";
                case "Action": return "System.Action";
                case "Func": return "System.Func";
                case "Task": return "System.Threading.Tasks.Task";
                case "ValueTask": return "System.Threading.Tasks.ValueTask";
                default: return gBase;
            }
        }

        internal static string FormatDisplayType(string raw)
        {
            if (string.IsNullOrWhiteSpace(raw)) return "void";
            string s = raw.Trim();
            if (s.StartsWith("global::", StringComparison.Ordinal)) s = s.Substring(8).Trim();

            // Array suffix
            if (s.EndsWith("]", StringComparison.Ordinal))
            {
                int lb = s.LastIndexOf('[');
                if (lb > 0)
                {
                    string elem = s.Substring(0, lb);
                    string bracket = s.Substring(lb).Replace(" ", "");
                    return FormatDisplayType(elem) + bracket;
                }
            }

            // Nullable suffix
            if (s.EndsWith("?", StringComparison.Ordinal))
            {
                return FormatDisplayType(s.Substring(0, s.Length - 1)) + "?";
            }

            // Tuple
            if (s.StartsWith("(", StringComparison.Ordinal) && s.EndsWith(")", StringComparison.Ordinal))
            {
                string inner = s.Substring(1, s.Length - 2);
                var parts = SplitTopLevel(inner, ',');
                var formattedParts = new List<string>();
                foreach (var part in parts)
                {
                    string pTrim = part.Trim();
                    int lastSpace = FindTupleTypeNameSplit(pTrim);
                    if (lastSpace > 0)
                    {
                        string tPart = pTrim.Substring(0, lastSpace).Trim();
                        string nPart = pTrim.Substring(lastSpace + 1).Trim();
                        formattedParts.Add(FormatDisplayType(tPart) + " " + nPart);
                    }
                    else
                    {
                        formattedParts.Add(FormatDisplayType(pTrim));
                    }
                }
                return "(" + string.Join(", ", formattedParts) + ")";
            }

            // Generic
            int lt = s.IndexOf('<');
            if (lt >= 0 && s.EndsWith(">", StringComparison.Ordinal))
            {
                string baseName = s.Substring(0, lt).Trim();
                string inner = s.Substring(lt + 1, s.Length - lt - 2);
                var args = SplitTopLevel(inner, ',').Select(FormatDisplayType);
                string shortBase = ShortenQualifiedTypeName(baseName);
                if (shortBase == "Nullable")
                {
                    return string.Join(", ", args) + "?";
                }
                return shortBase + "<" + string.Join(", ", args) + ">";
            }

            string alias;
            if (BuiltInAliases.TryGetValue(s, out alias)) return alias;
            if (BuiltInKeywords.Contains(s)) return s;
            return ShortenQualifiedTypeName(s);
        }

        private static int FindTupleTypeNameSplit(string tupleElem)
        {
            int angle = 0, paren = 0, bracket = 0;
            int lastSpace = -1;
            for (int i = 0; i < tupleElem.Length; i++)
            {
                char c = tupleElem[i];
                if (c == '<') angle++;
                else if (c == '>') angle--;
                else if (c == '(') paren++;
                else if (c == ')') paren--;
                else if (c == '[') bracket++;
                else if (c == ']') bracket--;
                else if (char.IsWhiteSpace(c) && angle == 0 && paren == 0 && bracket == 0)
                    lastSpace = i;
            }
            return lastSpace;
        }

        private static string ShortenQualifiedTypeName(string name)
        {
            string n = name.Replace(" ", "");
            string alias;
            if (BuiltInAliases.TryGetValue(n, out alias)) return alias;
            int dot = n.LastIndexOf('.');
            if (dot >= 0)
            {
                string tail = n.Substring(dot + 1);
                if (BuiltInAliases.TryGetValue(tail, out alias)) return alias;
                return tail;
            }
            return n;
        }

        internal static string StripGenerics(string name)
        {
            int lt = name.IndexOf('<');
            return lt >= 0 ? name.Substring(0, lt) : name;
        }

        private static string StripGenericsAndQualifiers(string name)
        {
            string s = StripGenerics(name);
            int dot = s.LastIndexOf('.');
            return dot >= 0 ? s.Substring(dot + 1) : s;
        }

        internal static int CountTopLevelArgs(string inner)
        {
            if (string.IsNullOrWhiteSpace(inner)) return 0;
            return SplitTopLevel(inner, ',').Count;
        }

        internal static List<string> SplitTopLevel(string text, char sep)
        {
            var result = new List<string>();
            if (string.IsNullOrEmpty(text)) return result;
            int angle = 0, paren = 0, bracket = 0;
            int start = 0;
            for (int i = 0; i < text.Length; i++)
            {
                char c = text[i];
                if (c == '<') angle++;
                else if (c == '>' && angle > 0) angle--;
                else if (c == '(') paren++;
                else if (c == ')' && paren > 0) paren--;
                else if (c == '[') bracket++;
                else if (c == ']' && bracket > 0) bracket--;
                else if (c == sep && angle == 0 && paren == 0 && bracket == 0)
                {
                    result.Add(text.Substring(start, i - start).Trim());
                    start = i + 1;
                }
            }
            result.Add(text.Substring(start).Trim());
            return result;
        }

        private static void LoadCompiledXmlDocs(
            string xmlPath,
            Encoding utf8,
            Dictionary<string, string> summaries,
            Dictionary<string, string> fallbacks)
        {
            try
            {
                using (var fs = new FileStream(xmlPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
                using (var reader = new StreamReader(fs, utf8, true))
                {
                    var xdoc = XDocument.Load(reader);
                    var membersEl = xdoc.Root != null ? xdoc.Root.Element("members") : null;
                    if (membersEl == null) return;

                    foreach (var m in membersEl.Elements("member"))
                    {
                        var nameAttr = m.Attribute("name");
                        if (nameAttr == null || string.IsNullOrWhiteSpace(nameAttr.Value)) continue;
                        var summaryEl = m.Element("summary");
                        if (summaryEl == null) continue;

                        string formatted = XmlDocFormatter.FormatElement(summaryEl);
                        if (string.IsNullOrWhiteSpace(formatted)) continue;

                        string key = nameAttr.Value;
                        summaries[key] = formatted;

                        int paren = key.IndexOf('(');
                        string noParams = paren >= 0 ? key.Substring(0, paren) : key;
                        if (!fallbacks.ContainsKey(noParams))
                            fallbacks[noParams] = formatted;
                        else if (fallbacks[noParams] != formatted)
                            fallbacks[noParams] = "";
                    }
                }
            }
            catch
            {
                // Ignore transient XML parse issue if file is mid-write
            }
        }

        private static string LookupXml(
            Dictionary<string, string> summaries,
            Dictionary<string, string> fallbacks,
            string exactKey,
            string fallbackKey)
        {
            string val;
            if (!string.IsNullOrEmpty(exactKey) && summaries.TryGetValue(exactKey, out val) && !string.IsNullOrEmpty(val))
                return val;
            if (!string.IsNullOrEmpty(fallbackKey) && fallbacks.TryGetValue(fallbackKey, out val) && !string.IsNullOrEmpty(val))
                return val;
            return "";
        }

        private static void WriteDocumentJson(
            StringBuilder sb,
            PackageInput[] packages,
            string version,
            List<string> namespaces,
            List<TypeModel> types)
        {
            sb.Append('{');
            WriteProp(sb, "generatedAt", DateTime.UtcNow.ToString("yyyy-MM-ddTHH:mm:ssZ", CultureInfo.InvariantCulture), true);
            WriteProp(sb, "version", version, false);

            sb.Append(",\"packages\":[");
            for (int i = 0; i < packages.Length; i++)
            {
                if (i > 0) sb.Append(',');
                var p = packages[i];
                int tc = types.Count(t => t.Pkg == p.Id);
                sb.Append('{');
                WriteProp(sb, "id", p.Id, true);
                sb.Append(",\"typeCount\":").Append(tc.ToString(CultureInfo.InvariantCulture));
                sb.Append(",\"dllBytes\":").Append(p.DllBytes.ToString(CultureInfo.InvariantCulture));
                sb.Append('}');
            }
            sb.Append(']');

            sb.Append(",\"namespaces\":[");
            for (int i = 0; i < namespaces.Count; i++)
            {
                if (i > 0) sb.Append(',');
                WriteJsonString(sb, namespaces[i]);
            }
            sb.Append(']');

            sb.Append(",\"types\":[");
            for (int i = 0; i < types.Count; i++)
            {
                if (i > 0) sb.Append(',');
                WriteTypeJson(sb, types[i]);
            }
            sb.Append(']');
            sb.Append('}');
        }

        private static void WriteTypeJson(StringBuilder sb, TypeModel t)
        {
            sb.Append('{');
            WriteProp(sb, "id", t.Id, true);
            WriteProp(sb, "name", t.Name, false);
            WriteProp(sb, "fullName", t.FullName, false);
            WriteProp(sb, "ns", t.Ns, false);
            WriteProp(sb, "pkg", t.Pkg, false);
            WriteProp(sb, "kind", t.Kind, false);
            WriteProp(sb, "decl", t.Decl, false);
            WriteNullableProp(sb, "baseType", t.BaseType);
            WriteNullableProp(sb, "baseTypeId", t.BaseTypeId);

            sb.Append(",\"interfaces\":[");
            for (int i = 0; i < t.Interfaces.Count; i++)
            {
                if (i > 0) sb.Append(',');
                sb.Append('{');
                WriteProp(sb, "name", t.Interfaces[i].Name, true);
                WriteNullableProp(sb, "id", t.Interfaces[i].Id);
                sb.Append('}');
            }
            sb.Append(']');

            WriteProp(sb, "summary", t.Summary ?? "", false);

            sb.Append(",\"ctors\":[");
            for (int i = 0; i < t.Ctors.Count; i++)
            {
                if (i > 0) sb.Append(',');
                var c = t.Ctors[i];
                sb.Append('{');
                WriteProp(sb, "name", c.Name, true);
                WriteProp(sb, "sig", c.Sig, false);
                WriteParamsArray(sb, c.Params);
                WriteProp(sb, "summary", c.Summary ?? "", false);
                sb.Append('}');
            }
            sb.Append(']');

            sb.Append(",\"props\":[");
            for (int i = 0; i < t.Props.Count; i++)
            {
                if (i > 0) sb.Append(',');
                var p = t.Props[i];
                sb.Append('{');
                WriteProp(sb, "name", p.Name, true);
                WriteProp(sb, "type", p.Type, false);
                WriteNullableProp(sb, "typeId", p.TypeId);
                WriteBoolProp(sb, "isStatic", p.IsStatic);
                WriteProp(sb, "sig", p.Sig, false);
                WriteProp(sb, "summary", p.Summary ?? "", false);
                sb.Append('}');
            }
            sb.Append(']');

            sb.Append(",\"methods\":[");
            for (int i = 0; i < t.Methods.Count; i++)
            {
                if (i > 0) sb.Append(',');
                var m = t.Methods[i];
                sb.Append('{');
                WriteProp(sb, "name", m.Name, true);
                WriteProp(sb, "returnType", m.ReturnType, false);
                WriteNullableProp(sb, "returnTypeId", m.ReturnTypeId);
                WriteBoolProp(sb, "isStatic", m.IsStatic);
                WriteProp(sb, "sig", m.Sig, false);
                WriteParamsArray(sb, m.Params);
                WriteProp(sb, "summary", m.Summary ?? "", false);
                sb.Append('}');
            }
            sb.Append(']');

            sb.Append(",\"events\":[");
            for (int i = 0; i < t.Events.Count; i++)
            {
                if (i > 0) sb.Append(',');
                var ev = t.Events[i];
                sb.Append('{');
                WriteProp(sb, "name", ev.Name, true);
                WriteProp(sb, "type", ev.Type, false);
                WriteNullableProp(sb, "typeId", ev.TypeId);
                WriteBoolProp(sb, "isStatic", ev.IsStatic);
                WriteProp(sb, "sig", ev.Sig, false);
                WriteProp(sb, "summary", ev.Summary ?? "", false);
                sb.Append('}');
            }
            sb.Append(']');

            sb.Append(",\"fields\":[");
            for (int i = 0; i < t.Fields.Count; i++)
            {
                if (i > 0) sb.Append(',');
                var f = t.Fields[i];
                sb.Append('{');
                WriteProp(sb, "name", f.Name, true);
                WriteProp(sb, "type", f.Type, false);
                WriteNullableProp(sb, "typeId", f.TypeId);
                WriteBoolProp(sb, "isStatic", f.IsStatic);
                WriteProp(sb, "sig", f.Sig, false);
                WriteProp(sb, "summary", f.Summary ?? "", false);
                sb.Append('}');
            }
            sb.Append(']');

            sb.Append(",\"enumValues\":[");
            for (int i = 0; i < t.EnumValues.Count; i++)
            {
                if (i > 0) sb.Append(',');
                var ev = t.EnumValues[i];
                sb.Append('{');
                WriteProp(sb, "name", ev.Name, true);
                WriteProp(sb, "value", ev.Value ?? "", false);
                WriteProp(sb, "summary", ev.Summary ?? "", false);
                sb.Append('}');
            }
            sb.Append(']');

            sb.Append('}');
        }

        private static void WriteParamsArray(StringBuilder sb, List<ParamModel> list)
        {
            sb.Append(",\"params\":[");
            for (int i = 0; i < list.Count; i++)
            {
                if (i > 0) sb.Append(',');
                var p = list[i];
                sb.Append('{');
                WriteProp(sb, "name", p.Name, true);
                WriteProp(sb, "type", p.Type, false);
                WriteNullableProp(sb, "typeId", p.TypeId);
                WriteProp(sb, "modifier", p.Modifier ?? "", false);
                WriteProp(sb, "defaultVal", p.DefaultVal ?? "", false);
                sb.Append('}');
            }
            sb.Append(']');
        }

        private static void WriteProp(StringBuilder sb, string name, string val, bool first)
        {
            if (!first) sb.Append(',');
            WriteJsonString(sb, name);
            sb.Append(':');
            WriteJsonString(sb, val ?? "");
        }

        private static void WriteNullableProp(StringBuilder sb, string name, string val)
        {
            sb.Append(',');
            WriteJsonString(sb, name);
            sb.Append(':');
            if (val == null) sb.Append("null");
            else WriteJsonString(sb, val);
        }

        private static void WriteBoolProp(StringBuilder sb, string name, bool val)
        {
            sb.Append(',');
            WriteJsonString(sb, name);
            sb.Append(':').Append(val ? "true" : "false");
        }

        private static void WriteJsonString(StringBuilder sb, string s)
        {
            sb.Append('"');
            if (!string.IsNullOrEmpty(s))
            {
                for (int i = 0; i < s.Length; i++)
                {
                    char c = s[i];
                    switch (c)
                    {
                        case '"': sb.Append("\\\""); break;
                        case '\\': sb.Append("\\\\"); break;
                        case '\b': sb.Append("\\b"); break;
                        case '\f': sb.Append("\\f"); break;
                        case '\n': sb.Append("\\n"); break;
                        case '\r': sb.Append("\\r"); break;
                        case '\t': sb.Append("\\t"); break;
                        case '\u2028': sb.Append("\\u2028"); break;
                        case '\u2029': sb.Append("\\u2029"); break;
                        default:
                            if (c < 0x20)
                                sb.AppendFormat(CultureInfo.InvariantCulture, "\\u{0:x4}", (int)c);
                            else
                                sb.Append(c);
                            break;
                    }
                }
            }
            sb.Append('"');
        }
    }

    internal static class XmlDocFormatter
    {
        public static void ParseRawXmlComment(string rawXml, out string summary, Dictionary<string, string> paramDocs)
        {
            summary = "";
            if (string.IsNullOrWhiteSpace(rawXml)) return;

            string wrapped = "<root>" + rawXml + "</root>";
            try
            {
                var xdoc = XDocument.Parse(wrapped);
                var root = xdoc.Root;
                if (root == null) return;

                var sumEl = root.Element("summary");
                if (sumEl != null)
                {
                    summary = FormatElement(sumEl);
                }
                else
                {
                    // Plain text triple-slash without <summary> tag
                    string plain = FormatElement(root);
                    if (!string.IsNullOrEmpty(plain) && root.Element("inheritdoc") == null)
                        summary = plain;
                }

                if (paramDocs != null)
                {
                    foreach (var pEl in root.Elements("param"))
                    {
                        var nAttr = pEl.Attribute("name");
                        if (nAttr != null && !string.IsNullOrWhiteSpace(nAttr.Value))
                        {
                            string pText = FormatElement(pEl);
                            if (!string.IsNullOrEmpty(pText))
                                paramDocs[nAttr.Value.Trim()] = pText;
                        }
                    }
                }
            }
            catch
            {
                // Fallback regex extraction if raw XML comment had unescaped '<' or '&'
                var m = Regex.Match(rawXml, @"<summary>([\s\S]*?)</summary>", RegexOptions.IgnoreCase);
                string body = m.Success ? m.Groups[1].Value : rawXml;
                body = Regex.Replace(body, @"<see\s+cref=""([^""]+)""\s*/>", "[[$1|$1]]");
                body = Regex.Replace(body, @"<c>([^<]+)</c>", "`$1`");
                body = Regex.Replace(body, @"<paramref\s+name=""([^""]+)""\s*/>", "`$1`");
                body = Regex.Replace(body, @"<[^>]+>", " ");
                summary = Regex.Replace(body, @"\s+", " ").Trim();
            }
        }

        public static string FormatElement(XElement el)
        {
            var sb = new StringBuilder();
            AppendNodes(el.Nodes(), sb);
            return Regex.Replace(sb.ToString(), @"\s+", " ").Trim();
        }

        private static void AppendNodes(IEnumerable<XNode> nodes, StringBuilder sb)
        {
            foreach (var node in nodes)
            {
                var txt = node as XText;
                if (txt != null)
                {
                    sb.Append(txt.Value);
                    continue;
                }
                var child = node as XElement;
                if (child != null)
                {
                    string tag = child.Name.LocalName;
                    if (tag == "see" || tag == "seealso")
                    {
                        var lw = child.Attribute("langword");
                        if (lw != null && !string.IsNullOrEmpty(lw.Value))
                        {
                            sb.Append('`').Append(lw.Value).Append('`');
                            continue;
                        }
                        var crefAttr = child.Attribute("cref");
                        string inner = Regex.Replace(child.Value, @"\s+", " ").Trim();
                        if (crefAttr != null && !string.IsNullOrEmpty(crefAttr.Value))
                        {
                            string label = string.IsNullOrEmpty(inner) ? ShortLabelFromCref(crefAttr.Value) : inner;
                            sb.Append("[[").Append(crefAttr.Value).Append('|').Append(label).Append("]]");
                        }
                        else if (!string.IsNullOrEmpty(inner))
                        {
                            sb.Append(inner);
                        }
                    }
                    else if (tag == "c" || tag == "code")
                    {
                        string codeText = Regex.Replace(child.Value, @"\s+", " ").Trim();
                        if (!string.IsNullOrEmpty(codeText))
                            sb.Append('`').Append(codeText).Append('`');
                    }
                    else if (tag == "paramref" || tag == "typeparamref")
                    {
                        var nAttr = child.Attribute("name");
                        if (nAttr != null && !string.IsNullOrEmpty(nAttr.Value))
                            sb.Append('`').Append(nAttr.Value).Append('`');
                    }
                    else if (tag == "para")
                    {
                        if (sb.Length > 0 && !char.IsWhiteSpace(sb[sb.Length - 1])) sb.Append(' ');
                        AppendNodes(child.Nodes(), sb);
                        sb.Append(' ');
                    }
                    else
                    {
                        AppendNodes(child.Nodes(), sb);
                    }
                }
            }
        }

        private static string ShortLabelFromCref(string cref)
        {
            int colon = cref.IndexOf(':');
            string raw = colon >= 0 ? cref.Substring(colon + 1) : cref;
            int paren = raw.IndexOf('(');
            if (paren >= 0) raw = raw.Substring(0, paren);
            raw = Regex.Replace(raw, @"`+\d+", "");
            raw = raw.Replace('{', '<').Replace('}', '>');
            int lt = raw.IndexOf('<');
            string prefix = lt >= 0 ? raw.Substring(0, lt) : raw;
            string suffix = lt >= 0 ? raw.Substring(lt) : "";
            int lastDot = prefix.LastIndexOf('.');
            string shortPrefix = lastDot >= 0 ? prefix.Substring(lastDot + 1) : prefix;
            return shortPrefix + suffix;
        }
    }

    internal static class Lexer
    {
        public static List<Tok> Tokenize(string src)
        {
            var list = new List<Tok>(src.Length / 5 + 16);
            var xmlBuf = new StringBuilder();
            int i = 0;
            int n = src.Length;
            if (n > 0 && src[0] == '\uFEFF') i = 1;

            while (i < n)
            {
                char c = src[i];

                if (char.IsWhiteSpace(c))
                {
                    i++;
                    continue;
                }

                // Preprocessor directive at start of line
                if (c == '#')
                {
                    while (i < n && src[i] != '\n') i++;
                    continue;
                }

                // Comments
                if (c == '/' && i + 1 < n)
                {
                    if (src[i + 1] == '/')
                    {
                        bool isDoc = (i + 2 < n && src[i + 2] == '/') && !(i + 3 < n && src[i + 3] == '/');
                        int start = i + (isDoc ? 3 : 2);
                        i = start;
                        while (i < n && src[i] != '\n') i++;
                        if (isDoc)
                        {
                            string line = src.Substring(start, i - start).TrimEnd('\r');
                            if (line.Length > 0 && line[0] == ' ') line = line.Substring(1);
                            xmlBuf.AppendLine(line);
                        }
                        continue;
                    }
                    if (src[i + 1] == '*')
                    {
                        i += 2;
                        while (i + 1 < n && !(src[i] == '*' && src[i + 1] == '/')) i++;
                        i += 2;
                        continue;
                    }
                }

                // String literals: "...", @"...", $"...", $@"...", @$"...", """...""", $"""..."""
                if (c == '"' ||
                    (c == '@' && i + 1 < n && (src[i + 1] == '"' || src[i + 1] == '$')) ||
                    c == '$')
                {
                    int strEnd = TryScanAnyString(src, i);
                    if (strEnd > i)
                    {
                        Emit(list, TokKind.String, src.Substring(i, strEnd - i), xmlBuf);
                        i = strEnd;
                        continue;
                    }
                }

                // Char literal
                if (c == '\'')
                {
                    int start = i;
                    i++;
                    while (i < n && src[i] != '\'')
                    {
                        if (src[i] == '\\' && i + 1 < n) i += 2;
                        else i++;
                    }
                    if (i < n) i++;
                    Emit(list, TokKind.Char, src.Substring(start, i - start), xmlBuf);
                    continue;
                }

                // Identifier or @identifier
                if (char.IsLetter(c) || c == '_' || (c == '@' && i + 1 < n && (char.IsLetter(src[i + 1]) || src[i + 1] == '_')))
                {
                    int start = i;
                    if (c == '@') i++;
                    while (i < n && (char.IsLetterOrDigit(src[i]) || src[i] == '_')) i++;
                    string ident = src.Substring(start, i - start);
                    if (ident.Length > 1 && ident[0] == '@') ident = ident.Substring(1);
                    Emit(list, TokKind.Ident, ident, xmlBuf);
                    continue;
                }

                // Number literal
                if (char.IsDigit(c))
                {
                    int start = i;
                    while (i < n && (char.IsLetterOrDigit(src[i]) || src[i] == '_' ||
                           (src[i] == '.' && i + 1 < n && char.IsDigit(src[i + 1]))))
                    {
                        if ((src[i] == 'e' || src[i] == 'E') && i + 1 < n && (src[i + 1] == '+' || src[i + 1] == '-'))
                        {
                            i += 2;
                            continue;
                        }
                        i++;
                    }
                    Emit(list, TokKind.Number, src.Substring(start, i - start), xmlBuf);
                    continue;
                }

                // Multi-char operators (IMPORTANT: keep '<' and '>' single-char so nested generics List<List<T>> never merge into '>>')
                if (c == '=' && i + 1 < n && src[i + 1] == '>')
                {
                    Emit(list, TokKind.Symbol, "=>", xmlBuf);
                    i += 2;
                    continue;
                }
                if (c == ':' && i + 1 < n && src[i + 1] == ':')
                {
                    Emit(list, TokKind.Symbol, "::", xmlBuf);
                    i += 2;
                    continue;
                }
                if ((c == '=' || c == '!' || c == '+' || c == '-' || c == '*' || c == '/' || c == '%' || c == '&' || c == '|' || c == '^' || c == '?')
                    && i + 1 < n && src[i + 1] == '=')
                {
                    Emit(list, TokKind.Symbol, src.Substring(i, 2), xmlBuf);
                    i += 2;
                    continue;
                }

                // Clear dangling XML doc on structural block boundaries
                if (c == ';' || c == '}' || c == '{')
                {
                    xmlBuf.Clear();
                }

                Emit(list, TokKind.Symbol, c.ToString(), xmlBuf);
                i++;
            }

            list.Add(new Tok { Kind = TokKind.Eof, Text = "", XmlDoc = "" });
            return list;
        }

        private static void Emit(List<Tok> list, TokKind kind, string text, StringBuilder xmlBuf)
        {
            string doc = "";
            if (xmlBuf.Length > 0)
            {
                doc = xmlBuf.ToString();
                xmlBuf.Clear();
            }
            list.Add(new Tok { Kind = kind, Text = text, XmlDoc = doc });
        }

        private static int TryScanAnyString(string src, int pos)
        {
            int n = src.Length;
            int i = pos;
            int dollarCount = 0;
            bool isVerbatim = false;

            while (i < n && (src[i] == '$' || src[i] == '@'))
            {
                if (src[i] == '$') dollarCount++;
                else isVerbatim = true;
                i++;
            }

            if (i >= n || src[i] != '"') return -1;

            int quoteCount = 0;
            int qPos = i;
            while (qPos < n && src[qPos] == '"')
            {
                quoteCount++;
                qPos++;
            }

            // Raw string literal: 3 or more quotes (e.g. """...""" or $"""...""")
            if (quoteCount >= 3 && !isVerbatim)
            {
                i = qPos;
                while (i < n)
                {
                    if (src[i] == '"')
                    {
                        int run = 0;
                        while (i < n && src[i] == '"') { run++; i++; }
                        if (run >= quoteCount) return i;
                    }
                    else
                    {
                        i++;
                    }
                }
                return n;
            }

            // Empty string ""
            if (quoteCount == 2 && !isVerbatim && dollarCount == 0)
            {
                return i + 2;
            }

            // Standard, verbatim, or interpolated string starting at src[i] == '"'
            i++; // consume opening '"'
            while (i < n)
            {
                char ch = src[i];
                if (!isVerbatim && ch == '\\')
                {
                    i += 2;
                    continue;
                }
                if (isVerbatim && ch == '"' && i + 1 < n && src[i + 1] == '"')
                {
                    i += 2;
                    continue;
                }
                if (dollarCount > 0 && ch == '{')
                {
                    if (i + 1 < n && src[i + 1] == '{')
                    {
                        i += 2;
                        continue;
                    }
                    // Scan balanced interpolation hole { ... }
                    i = SkipBalancedBracesInRawSource(src, i);
                    continue;
                }
                if (ch == '"')
                {
                    return i + 1;
                }
                i++;
            }
            return n;
        }

        private static int SkipBalancedBracesInRawSource(string src, int openBracePos)
        {
            int n = src.Length;
            int i = openBracePos + 1;
            int depth = 1;
            while (i < n && depth > 0)
            {
                char c = src[i];
                if (c == '/' && i + 1 < n && src[i + 1] == '/')
                {
                    i += 2;
                    while (i < n && src[i] != '\n') i++;
                    continue;
                }
                if (c == '/' && i + 1 < n && src[i + 1] == '*')
                {
                    i += 2;
                    while (i + 1 < n && !(src[i] == '*' && src[i + 1] == '/')) i++;
                    i += 2;
                    continue;
                }
                if (c == '\'')
                {
                    i++;
                    while (i < n && src[i] != '\'')
                    {
                        if (src[i] == '\\' && i + 1 < n) i += 2;
                        else i++;
                    }
                    if (i < n) i++;
                    continue;
                }
                if (c == '"' || c == '$' || c == '@')
                {
                    int sEnd = TryScanAnyString(src, i);
                    if (sEnd > i)
                    {
                        i = sEnd;
                        continue;
                    }
                }
                if (c == '{') depth++;
                else if (c == '}') depth--;
                i++;
            }
            return i;
        }
    }

    internal sealed class CsParser
    {
        private readonly List<Tok> _toks;
        private readonly string _pkg;
        private readonly Dictionary<string, TypeModel> _typeByKey;
        private readonly List<TypeModel> _orderedTypes;
        private readonly List<string> _fileUsings = new List<string>();
        private int _pos;

        public CsParser(
            List<Tok> toks,
            string pkg,
            Dictionary<string, TypeModel> typeByKey,
            List<TypeModel> orderedTypes)
        {
            _toks = toks;
            _pkg = pkg;
            _typeByKey = typeByKey;
            _orderedTypes = orderedTypes;
        }

        private Tok Cur { get { return _toks[_pos]; } }
        private Tok Peek(int offset)
        {
            int idx = _pos + offset;
            return idx >= 0 && idx < _toks.Count ? _toks[idx] : _toks[_toks.Count - 1];
        }

        public void ParseCompilationUnit()
        {
            ParseNamespaceBody("");
        }

        private void ParseNamespaceBody(string currentNs)
        {
            while (Cur.Kind != TokKind.Eof && Cur.Text != "}")
            {
                if (Cur.Text == ";")
                {
                    _pos++;
                    continue;
                }

                if (Cur.Text == "[" && (Peek(1).Text == "assembly" || Peek(1).Text == "module") && Peek(2).Text == ":")
                {
                    SkipBalanced("[", "]");
                    continue;
                }

                if (Cur.Text == "using" || (Cur.Text == "global" && Peek(1).Text == "using"))
                {
                    ParseUsingDirective();
                    continue;
                }

                if (Cur.Text == "extern" && Peek(1).Text == "alias")
                {
                    SkipToSemicolon();
                    continue;
                }

                if (Cur.Text == "namespace")
                {
                    _pos++;
                    string nsName = ReadQualifiedIdentifier();
                    string fullNs = string.IsNullOrEmpty(currentNs) ? nsName : currentNs + "." + nsName;
                    if (Cur.Text == ";")
                    {
                        _pos++;
                        currentNs = fullNs;
                        continue;
                    }
                    if (Cur.Text == "{")
                    {
                        _pos++;
                        ParseNamespaceBody(fullNs);
                        if (Cur.Text == "}") _pos++;
                        continue;
                    }
                }

                string xmlDoc = CollectAttributesAndXmlDoc();
                var mods = CollectModifiers(ApiGenerator.TypeModifiers, ref xmlDoc);

                if (IsTypeDeclarationKeyword())
                {
                    ParseTypeDeclaration(currentNs, null, true, mods, xmlDoc);
                }
                else
                {
                    SkipStatementOrBlock();
                }
            }
        }

        private void ParseUsingDirective()
        {
            if (Cur.Text == "global") _pos++;
            if (Cur.Text == "using") _pos++;
            if (Cur.Text == "static")
            {
                SkipToSemicolon();
                return;
            }
            var sb = new StringBuilder();
            bool hasEquals = false;
            while (Cur.Kind != TokKind.Eof && Cur.Text != ";")
            {
                if (Cur.Text == "=") hasEquals = true;
                sb.Append(Cur.Text);
                _pos++;
            }
            if (Cur.Text == ";") _pos++;
            if (!hasEquals)
            {
                string u = sb.ToString().Trim();
                if (!string.IsNullOrEmpty(u) && !_fileUsings.Contains(u))
                    _fileUsings.Add(u);
            }
        }

        private bool IsTypeDeclarationKeyword()
        {
            string t = Cur.Text;
            if (t == "class" || t == "struct" || t == "interface" || t == "enum" || t == "delegate")
                return true;
            if (t == "record")
            {
                string next = Peek(1).Text;
                if (next == "class" || next == "struct" || Peek(1).Kind == TokKind.Ident)
                    return true;
            }
            return false;
        }

        private void ParseTypeDeclaration(
            string ns,
            TypeModel parentType,
            bool parentIsPublic,
            HashSet<string> mods,
            string rawXmlDoc)
        {
            bool isPublic = parentIsPublic && mods.Contains("public") && !mods.Contains("private") && !mods.Contains("internal") && !mods.Contains("protected") && !mods.Contains("file");

            // Delegate declaration
            if (Cur.Text == "delegate")
            {
                _pos++;
                string rawRet = ReadTypeString();
                string dispRet = ApiGenerator.FormatDisplayType(rawRet);
                string simpleName = Cur.Kind == TokKind.Ident ? Cur.Text : "Delegate";
                if (Cur.Kind == TokKind.Ident) _pos++;
                int genArity;
                string genSuffix = ReadGenericParamDecl(out genArity);
                List<ParamModel> delParams = Cur.Text == "(" ? ReadParameterList(false) : new List<ParamModel>();
                SkipWhereClauses();
                if (Cur.Text == ";") _pos++;

                if (isPublic)
                {
                    string displayShort = parentType != null ? parentType.Name + "." + simpleName + genSuffix : simpleName + genSuffix;
                    string docTypeName = BuildDocTypeName(ns, parentType, simpleName, genArity);
                    var tm = GetOrCreateTypeModel(ns, displayShort, simpleName, genArity, docTypeName, "delegate");
                    tm.DelegateDecl = string.Format(CultureInfo.InvariantCulture,
                        "public delegate {0} {1}({2});",
                        dispRet, displayShort, FormatParamListSig(delParams));
                    ApplyTypeXmlDoc(tm, rawXmlDoc);
                }
                return;
            }

            string baseKind = Cur.Text;
            bool isRecord = false;
            _pos++;
            if (baseKind == "record")
            {
                isRecord = true;
                if (Cur.Text == "struct")
                {
                    baseKind = "record struct";
                    _pos++;
                }
                else if (Cur.Text == "class")
                {
                    baseKind = "record";
                    _pos++;
                }
            }

            string typeSimpleName = Cur.Kind == TokKind.Ident ? Cur.Text : "Unknown";
            if (Cur.Kind == TokKind.Ident) _pos++;

            int typeGenArity;
            string typeGenSuffix = ReadGenericParamDecl(out typeGenArity);

            // Optional primary constructor parameters: public record Foo(int X, string Y)
            List<ParamModel> primaryCtorParams = null;
            if (Cur.Text == "(" && baseKind != "enum" && baseKind != "interface")
            {
                primaryCtorParams = ReadParameterList(false);
            }

            // Optional base list (: BaseClass(args), IFoo, IBar<T>)
            var rawBases = new List<string>();
            string enumUnderlying = null;
            if (Cur.Text == ":")
            {
                _pos++;
                if (baseKind == "enum")
                {
                    string uRaw = ReadTypeString();
                    enumUnderlying = ApiGenerator.FormatDisplayType(uRaw);
                }
                else
                {
                    while (Cur.Kind != TokKind.Eof && Cur.Text != "{" && Cur.Text != ";" && Cur.Text != "where")
                    {
                        string bType = ReadTypeString();
                        // Skip primary-constructor base invocation arguments `: Base(x, y)`
                        if (Cur.Text == "(")
                        {
                            SkipBalanced("(", ")");
                        }
                        if (!string.IsNullOrWhiteSpace(bType))
                            rawBases.Add(bType);
                        if (Cur.Text == ",") _pos++;
                        else break;
                    }
                }
            }

            SkipWhereClauses();

            if (!isPublic)
            {
                // Skip entire non-public type body cleanly
                if (Cur.Text == "{") SkipBalanced("{", "}");
                else if (Cur.Text == ";") _pos++;
                return;
            }

            string fullShortName = parentType != null
                ? parentType.Name + "." + typeSimpleName + typeGenSuffix
                : typeSimpleName + typeGenSuffix;
            string docName = BuildDocTypeName(ns, parentType, typeSimpleName, typeGenArity);

            var model = GetOrCreateTypeModel(ns, fullShortName, typeSimpleName, typeGenArity, docName, baseKind);
            if (isRecord) model.IsRecord = true;
            if (mods.Contains("static")) model.IsStatic = true;
            if (mods.Contains("sealed")) model.IsSealed = true;
            if (mods.Contains("abstract")) model.IsAbstract = true;
            if (mods.Contains("readonly")) model.IsReadOnly = true;
            if (mods.Contains("ref")) model.IsRef = true;
            if (!string.IsNullOrEmpty(enumUnderlying)) model.EnumUnderlying = enumUnderlying;
            foreach (var rb in rawBases)
            {
                if (!model.RawBases.Contains(rb)) model.RawBases.Add(rb);
            }
            foreach (var u in _fileUsings)
            {
                if (!model.Usings.Contains(u)) model.Usings.Add(u);
            }

            ApplyTypeXmlDoc(model, rawXmlDoc);

            // Synthesize primary constructor & positional record properties
            if (primaryCtorParams != null)
            {
                if (!model.IsAbstract && !model.IsStatic)
                {
                    string ctorSig = string.Format(CultureInfo.InvariantCulture,
                        "public {0}({1})", typeSimpleName, FormatParamListSig(primaryCtorParams));
                    model.Ctors.Add(new CtorModel
                    {
                        Name = typeSimpleName,
                        Sig = ctorSig,
                        Params = primaryCtorParams,
                        Summary = model.Summary
                    });
                }

                if (isRecord)
                {
                    string setAcc = (baseKind == "record struct" && !model.IsReadOnly) ? "set;" : "init;";
                    foreach (var prm in primaryCtorParams)
                    {
                        string pSummary = "";
                        model.ParamDocs.TryGetValue(prm.Name, out pSummary);
                        model.Props.Add(new PropModel
                        {
                            Name = prm.Name,
                            Type = prm.Type,
                            RawType = prm.RawType,
                            IsStatic = false,
                            Sig = string.Format(CultureInfo.InvariantCulture, "public {0} {1} {{ get; {2} }}", prm.Type, prm.Name, setAcc),
                            Summary = pSummary ?? ""
                        });
                    }
                }
            }

            if (Cur.Text == ";")
            {
                _pos++;
                return;
            }

            if (Cur.Text == "{")
            {
                _pos++;
                if (baseKind == "enum")
                    ParseEnumBody(model);
                else
                    ParseTypeBody(model);
                if (Cur.Text == "}") _pos++;
            }
        }

        private void ParseEnumBody(TypeModel enumModel)
        {
            long nextVal = 0;
            var knownVals = new Dictionary<string, long>(StringComparer.Ordinal);

            while (Cur.Kind != TokKind.Eof && Cur.Text != "}")
            {
                if (Cur.Text == ",")
                {
                    _pos++;
                    continue;
                }

                string xmlDoc = CollectAttributesAndXmlDoc();
                if (Cur.Text == "}") break;
                if (Cur.Kind != TokKind.Ident)
                {
                    _pos++;
                    continue;
                }

                string memberName = Cur.Text;
                if (string.IsNullOrEmpty(xmlDoc) && !string.IsNullOrEmpty(Cur.XmlDoc))
                    xmlDoc = Cur.XmlDoc;
                _pos++;

                string valStr;
                if (Cur.Text == "=")
                {
                    _pos++;
                    var exprTokens = new List<string>();
                    while (Cur.Kind != TokKind.Eof && Cur.Text != "," && Cur.Text != "}")
                    {
                        exprTokens.Add(Cur.Text);
                        _pos++;
                    }
                    long computed;
                    if (TryEvalEnumExpr(exprTokens, knownVals, out computed))
                    {
                        knownVals[memberName] = computed;
                        nextVal = computed + 1;
                        valStr = computed.ToString(CultureInfo.InvariantCulture);
                    }
                    else
                    {
                        valStr = string.Join("", exprTokens);
                    }
                }
                else
                {
                    knownVals[memberName] = nextVal;
                    valStr = nextVal.ToString(CultureInfo.InvariantCulture);
                    nextVal++;
                }

                string summary;
                XmlDocFormatter.ParseRawXmlComment(xmlDoc, out summary, null);
                enumModel.EnumValues.Add(new EnumValModel
                {
                    Name = memberName,
                    Value = valStr,
                    Summary = summary
                });

                if (Cur.Text == ",") _pos++;
            }
        }

        private static bool TryEvalEnumExpr(List<string> toks, Dictionary<string, long> known, out long value)
        {
            value = 0;
            if (toks == null || toks.Count == 0) return false;
            string expr = string.Join(" ", toks);
            // Strip casts like (uint) or (byte)
            expr = Regex.Replace(expr, @"\(\s*(?:byte|sbyte|short|ushort|int|uint|long|ulong)\s*\)", "");
            string[] orParts = expr.Split('|');
            long acc = 0;
            foreach (var rawOr in orParts)
            {
                string part = rawOr.Trim().Trim('(', ')').Trim();
                if (string.IsNullOrEmpty(part)) continue;
                long term;
                if (!TryEvalSimpleTerm(part, known, out term)) return false;
                acc |= term;
            }
            value = acc;
            return true;
        }

        private static bool TryEvalSimpleTerm(string part, Dictionary<string, long> known, out long val)
        {
            val = 0;
            // Shift a < < b (note '<' '<' are separate tokens!)
            var shiftMatch = Regex.Match(part, @"^([^\s<]+)\s*<\s*<\s*(\d+)$");
            if (shiftMatch.Success)
            {
                long lhs;
                int rhs;
                if (TryParseSingleIntOrIdent(shiftMatch.Groups[1].Value, known, out lhs) &&
                    int.TryParse(shiftMatch.Groups[2].Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out rhs))
                {
                    val = lhs << rhs;
                    return true;
                }
            }
            return TryParseSingleIntOrIdent(part.Replace(" ", ""), known, out val);
        }

        private static bool TryParseSingleIntOrIdent(string s, Dictionary<string, long> known, out long val)
        {
            val = 0;
            if (string.IsNullOrEmpty(s)) return false;
            int sign = 1;
            if (s[0] == '-') { sign = -1; s = s.Substring(1); }
            else if (s[0] == '+') { s = s.Substring(1); }

            s = s.Replace("_", "").TrimEnd('u', 'U', 'l', 'L');
            if (known.TryGetValue(s, out val))
            {
                val *= sign;
                return true;
            }
            int dot = s.LastIndexOf('.');
            if (dot >= 0 && known.TryGetValue(s.Substring(dot + 1), out val))
            {
                val *= sign;
                return true;
            }
            if (s.StartsWith("0x", StringComparison.OrdinalIgnoreCase))
            {
                long hex;
                if (long.TryParse(s.Substring(2), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out hex))
                {
                    val = hex * sign;
                    return true;
                }
            }
            if (s.StartsWith("0b", StringComparison.OrdinalIgnoreCase))
            {
                try
                {
                    val = Convert.ToInt64(s.Substring(2), 2) * sign;
                    return true;
                }
                catch { return false; }
            }
            long dec;
            if (long.TryParse(s, NumberStyles.Integer, CultureInfo.InvariantCulture, out dec))
            {
                val = dec * sign;
                return true;
            }
            return false;
        }

        private void ParseTypeBody(TypeModel tm)
        {
            ParseTypeBodyCore(tm, null, false);
        }

        private bool IsExtensionBlockHere()
        {
            if (Cur.Kind != TokKind.Ident || Cur.Text != "extension") return false;
            int saved = _pos;
            try
            {
                _pos++;
                if (Cur.Text == "<")
                {
                    if (TryReadBalancedAngles() == null) return false;
                }
                if (Cur.Text != "(") return false;
                SkipBalanced("(", ")");
                SkipWhereClauses();
                return Cur.Text == "{";
            }
            finally
            {
                _pos = saved;
            }
        }

        private string ReadExtensionHeader(out bool hasReceiverName)
        {
            hasReceiverName = false;
            var sb = new StringBuilder();
            sb.Append("extension");
            _pos++; // consume 'extension'
            if (Cur.Text == "<")
            {
                string gen = TryReadBalancedAngles();
                if (!string.IsNullOrEmpty(gen)) sb.Append(gen);
            }
            if (Cur.Text == "(")
            {
                _pos++;
                var innerTokens = new List<string>();
                int depth = 1;
                while (Cur.Kind != TokKind.Eof && depth > 0)
                {
                    if (Cur.Text == "(") depth++;
                    else if (Cur.Text == ")")
                    {
                        depth--;
                        if (depth == 0) { _pos++; break; }
                    }
                    innerTokens.Add(Cur.Text);
                    _pos++;
                }
                // Receiver has a parameter name when >= 2 tokens and last token is an identifier not preceded by generic/punctuation closing
                string joined = string.Join(" ", innerTokens)
                    .Replace(" < ", "<").Replace("< ", "<").Replace(" >", ">")
                    .Replace(" ,", ",").Replace(" . ", ".").Replace(" ?", "?")
                    .Replace(" [", "[").Replace("[ ", "[");
                if (innerTokens.Count >= 2)
                {
                    string last = innerTokens[innerTokens.Count - 1];
                    string prev = innerTokens[innerTokens.Count - 2];
                    if (last != ">" && last != "]" && last != "?" && prev != "." && prev != "<" && prev != "," && prev != "(")
                    {
                        hasReceiverName = true;
                    }
                }
                sb.Append('(').Append(joined.Trim()).Append(')');
            }
            SkipWhereClauses();
            return sb.ToString();
        }

        private static string ApplyExtensionNote(string summary, string extLabel)
        {
            if (string.IsNullOrEmpty(extLabel)) return summary ?? "";
            string tag = "`" + extLabel + "`";
            if (string.IsNullOrWhiteSpace(summary)) return tag;
            return tag + " — " + summary;
        }

        private void ParseTypeBodyCore(TypeModel tm, string extLabel, bool isExtensionBlock)
        {
            bool isInterface = !isExtensionBlock && tm.BaseKind == "interface";

            while (Cur.Kind != TokKind.Eof && Cur.Text != "}")
            {
                if (Cur.Text == ";")
                {
                    _pos++;
                    continue;
                }

                if (Cur.Text == "[" && (Peek(1).Text == "assembly" || Peek(1).Text == "module") && Peek(2).Text == ":")
                {
                    SkipBalanced("[", "]");
                    continue;
                }

                string xmlDoc = CollectAttributesAndXmlDoc();
                if (Cur.Text == "}") break;

                var mods = CollectModifiers(ApiGenerator.MemberModifiers, ref xmlDoc);

                // C# 14 extension(...) { ... } block inside static class
                if (!isExtensionBlock && tm.BaseKind == "class" && tm.IsStatic && mods.Count == 0 && IsExtensionBlockHere())
                {
                    bool hasRecvName;
                    string header = ReadExtensionHeader(out hasRecvName);
                    if (Cur.Text == "{")
                    {
                        _pos++;
                        ParseTypeBodyCore(tm, header, true);
                        if (Cur.Text == "}") _pos++;
                    }
                    continue;
                }

                // Nested type check
                if (!isExtensionBlock && IsNestedTypeHere())
                {
                    ParseTypeDeclaration(tm.Ns, tm, true, mods, xmlDoc);
                    continue;
                }

                // Destructor ~Foo()
                if (Cur.Text == "~")
                {
                    SkipMemberBodyOrStatement();
                    continue;
                }

                bool isMemberPublic = isInterface
                    ? (!mods.Contains("private") && !mods.Contains("internal") && !mods.Contains("protected"))
                    : (mods.Contains("public") && !mods.Contains("private") && !mods.Contains("internal") && !mods.Contains("protected"));

                bool isStatic = mods.Contains("static") || mods.Contains("const");

                // Event
                if (Cur.Text == "event")
                {
                    _pos++;
                    string evRawType = ReadTypeString();
                    string evDispType = ApiGenerator.FormatDisplayType(evRawType);
                    string evName = ReadMemberName();
                    bool explicitIface = evName.IndexOf('.') >= 0;
                    if (Cur.Text == "{") SkipBalanced("{", "}");
                    else SkipToSemicolon();

                    if (isMemberPublic && !explicitIface)
                    {
                        string sum;
                        XmlDocFormatter.ParseRawXmlComment(xmlDoc, out sum, null);
                        string staticMod = isStatic ? "static " : "";
                        tm.Events.Add(new EventModel
                        {
                            Name = evName,
                            Type = evDispType,
                            RawType = evRawType,
                            IsStatic = isStatic,
                            Sig = string.Format(CultureInfo.InvariantCulture, "public {0}event {1} {2};", staticMod, evDispType, evName),
                            Summary = sum
                        });
                    }
                    continue;
                }

                // Constructor: SimpleName(...)
                if (Cur.Kind == TokKind.Ident && Cur.Text == tm.SimpleName && Peek(1).Text == "(")
                {
                    _pos++; // consume constructor name
                    var ctorParams = ReadParameterList(false);
                    if (Cur.Text == ":")
                    {
                        _pos++;
                        if (Cur.Text == "base" || Cur.Text == "this") _pos++;
                        if (Cur.Text == "(") SkipBalanced("(", ")");
                    }
                    SkipMethodBody();

                    if (isMemberPublic && !isStatic)
                    {
                        string sum;
                        XmlDocFormatter.ParseRawXmlComment(xmlDoc, out sum, null);
                        tm.Ctors.Add(new CtorModel
                        {
                            Name = tm.SimpleName,
                            Sig = string.Format(CultureInfo.InvariantCulture, "public {0}({1})", tm.SimpleName, FormatParamListSig(ctorParams)),
                            Params = ctorParams,
                            Summary = sum
                        });
                    }
                    continue;
                }

                // Conversion operator: public static implicit/explicit operator TargetType(Source s)
                if ((Cur.Text == "implicit" || Cur.Text == "explicit") && Peek(1).Text == "operator")
                {
                    string convKind = Cur.Text;
                    _pos += 2;
                    string targetRaw = ReadTypeString();
                    string targetDisp = ApiGenerator.FormatDisplayType(targetRaw);
                    var opParams = Cur.Text == "(" ? ReadParameterList(false) : new List<ParamModel>();
                    SkipMethodBody();

                    if (isMemberPublic)
                    {
                        string sum;
                        XmlDocFormatter.ParseRawXmlComment(xmlDoc, out sum, null);
                        string rawOpName = convKind == "implicit" ? "op_Implicit" : "op_Explicit";
                        tm.Methods.Add(new MethodModel
                        {
                            Name = rawOpName,
                            RawName = rawOpName,
                            GenericArity = 0,
                            ReturnType = targetDisp,
                            RawReturnType = targetRaw,
                            IsStatic = true,
                            Sig = string.Format(CultureInfo.InvariantCulture, "public static {0} {1}({2})", targetDisp, rawOpName, FormatParamListSig(opParams)),
                            Params = opParams,
                            Summary = sum
                        });
                    }
                    continue;
                }

                // Standard typed member (method, property, indexer, operator, or field)
                string rawMemberType = ReadTypeString();
                if (string.IsNullOrEmpty(rawMemberType))
                {
                    SkipMemberBodyOrStatement();
                    continue;
                }
                string dispMemberType = ApiGenerator.FormatDisplayType(rawMemberType);

                // Indexer: this[...]
                if (Cur.Text == "this" && Peek(1).Text == "[")
                {
                    _pos++;
                    var idxParams = ReadBracketParameterList();
                    List<string> accessors = ParsePropertyAccessorsOrArrow();
                    if (isMemberPublic && accessors.Count > 0)
                    {
                        string sum;
                        XmlDocFormatter.ParseRawXmlComment(xmlDoc, out sum, null);
                        string idxName = "this[" + FormatParamListSig(idxParams) + "]";
                        string staticMod = isStatic ? "static " : "";
                        tm.Props.Add(new PropModel
                        {
                            Name = idxName,
                            Type = dispMemberType,
                            RawType = rawMemberType,
                            IsStatic = isStatic,
                            Sig = string.Format(CultureInfo.InvariantCulture, "public {0}{1} {2} {{ {3} }}", staticMod, dispMemberType, idxName, string.Join(" ", accessors)),
                            Summary = sum
                        });
                    }
                    continue;
                }

                // Operator overload: public static T operator +(T a, T b)
                if (Cur.Text == "operator")
                {
                    _pos++;
                    var opSym = new StringBuilder();
                    while (Cur.Kind != TokKind.Eof && Cur.Text != "(")
                    {
                        opSym.Append(Cur.Text);
                        _pos++;
                    }
                    var opParams = Cur.Text == "(" ? ReadParameterList(false) : new List<ParamModel>();
                    SkipMethodBody();

                    if (isMemberPublic)
                    {
                        string sum;
                        XmlDocFormatter.ParseRawXmlComment(xmlDoc, out sum, null);
                        string opName = MapOperatorMethodName(opSym.ToString(), opParams.Count);
                        tm.Methods.Add(new MethodModel
                        {
                            Name = opName,
                            RawName = opName,
                            GenericArity = 0,
                            ReturnType = dispMemberType,
                            RawReturnType = rawMemberType,
                            IsStatic = true,
                            Sig = string.Format(CultureInfo.InvariantCulture, "public static {0} {1}({2})", dispMemberType, opName, FormatParamListSig(opParams)),
                            Params = opParams,
                            Summary = ApplyExtensionNote(sum, extLabel)
                        });
                    }
                    continue;
                }

                // Read member name (may be explicit interface `IFoo.Bar` or `IFoo.this[...]`)
                string memberName = ReadMemberName();
                if (string.IsNullOrEmpty(memberName))
                {
                    SkipMemberBodyOrStatement();
                    continue;
                }

                // Explicit interface indexer `T IFoo.this[int i]`
                if (memberName.EndsWith(".this", StringComparison.Ordinal) && Cur.Text == "[")
                {
                    ReadBracketParameterList();
                    ParsePropertyAccessorsOrArrow();
                    continue;
                }

                bool isExplicitInterfaceMember = memberName.IndexOf('.') >= 0;
                int methodGenArity = 0;
                string methodGenSuffix = "";
                if (Cur.Text == "<")
                {
                    methodGenSuffix = ReadGenericParamDecl(out methodGenArity);
                }

                // Method
                if (Cur.Text == "(")
                {
                    var mParams = ReadParameterList(tm.IsStatic);
                    SkipWhereClauses();
                    SkipMethodBody();

                    if (isMemberPublic && !isExplicitInterfaceMember)
                    {
                        string sum;
                        XmlDocFormatter.ParseRawXmlComment(xmlDoc, out sum, null);
                        string dispName = memberName + methodGenSuffix;
                        string staticMod = isStatic ? "static " : "";
                        tm.Methods.Add(new MethodModel
                        {
                            Name = dispName,
                            RawName = memberName,
                            GenericArity = methodGenArity,
                            ReturnType = dispMemberType,
                            RawReturnType = rawMemberType,
                            IsStatic = isStatic,
                            Sig = string.Format(CultureInfo.InvariantCulture, "public {0}{1} {2}({3})", staticMod, dispMemberType, dispName, FormatParamListSig(mParams)),
                            Params = mParams,
                            Summary = ApplyExtensionNote(sum, extLabel)
                        });
                    }
                    continue;
                }

                // Property (`{ get; set; }` or `=> expr;`)
                if (Cur.Text == "{" || Cur.Text == "=>")
                {
                    List<string> accessors = ParsePropertyAccessorsOrArrow();
                    if (isMemberPublic && !isExplicitInterfaceMember && accessors.Count > 0)
                    {
                        string sum;
                        XmlDocFormatter.ParseRawXmlComment(xmlDoc, out sum, null);
                        string staticMod = isStatic ? "static " : "";
                        tm.Props.Add(new PropModel
                        {
                            Name = memberName,
                            Type = dispMemberType,
                            RawType = rawMemberType,
                            IsStatic = isStatic,
                            Sig = string.Format(CultureInfo.InvariantCulture, "public {0}{1} {2} {{ {3} }}", staticMod, dispMemberType, memberName, string.Join(" ", accessors)),
                            Summary = ApplyExtensionNote(sum, extLabel)
                        });
                    }
                    continue;
                }

                // Field or Constant (supports comma-separated declarators)
                if (Cur.Text == "=" || Cur.Text == ";" || Cur.Text == ",")
                {
                    string sum;
                    XmlDocFormatter.ParseRawXmlComment(xmlDoc, out sum, null);
                    bool isConst = mods.Contains("const");
                    bool isReadOnlyField = mods.Contains("readonly");

                    string curFieldName = memberName;
                    while (true)
                    {
                        string initText = "";
                        if (Cur.Text == "=")
                        {
                            _pos++;
                            initText = ReadInitializerUpToCommaOrSemicolon();
                        }

                        if (isMemberPublic && !isExplicitInterfaceMember && !string.IsNullOrEmpty(curFieldName))
                        {
                            string sig;
                            if (isConst && !string.IsNullOrEmpty(initText))
                            {
                                sig = string.Format(CultureInfo.InvariantCulture, "public const {0} {1} = {2};", dispMemberType, curFieldName, initText);
                            }
                            else
                            {
                                var fMods = new List<string> { "public" };
                                if (isStatic) fMods.Add("static");
                                if (isReadOnlyField) fMods.Add("readonly");
                                sig = string.Format(CultureInfo.InvariantCulture, "{0} {1} {2};", string.Join(" ", fMods), dispMemberType, curFieldName);
                            }

                            tm.Fields.Add(new FieldModel
                            {
                                Name = curFieldName,
                                Type = dispMemberType,
                                RawType = rawMemberType,
                                IsStatic = isStatic,
                                Sig = sig,
                                Summary = sum
                            });
                        }

                        if (Cur.Text == ",")
                        {
                            _pos++;
                            curFieldName = Cur.Kind == TokKind.Ident ? Cur.Text : "";
                            if (Cur.Kind == TokKind.Ident) _pos++;
                            continue;
                        }
                        break;
                    }
                    if (Cur.Text == ";") _pos++;
                    continue;
                }

                SkipMemberBodyOrStatement();
            }
        }

        private bool IsNestedTypeHere()
        {
            string t = Cur.Text;
            if (t == "class" || t == "struct" || t == "interface" || t == "enum" || t == "delegate")
                return true;
            if (t == "record")
            {
                string n1 = Peek(1).Text;
                if (n1 == "class" || n1 == "struct") return true;
                if (Peek(1).Kind == TokKind.Ident)
                {
                    string n2 = Peek(2).Text;
                    if (n2 == "(" || n2 == "{" || n2 == ":" || n2 == "<" || n2 == ";")
                        return true;
                }
            }
            return false;
        }

        private List<string> ParsePropertyAccessorsOrArrow()
        {
            var accessors = new List<string>();
            if (Cur.Text == "=>")
            {
                accessors.Add("get;");
                SkipToSemicolon();
                return accessors;
            }

            if (Cur.Text == "{")
            {
                _pos++;
                while (Cur.Kind != TokKind.Eof && Cur.Text != "}")
                {
                    CollectAttributesOnly();
                    bool restricted = false;
                    while (Cur.Text == "private" || Cur.Text == "internal" || Cur.Text == "protected" || Cur.Text == "readonly")
                    {
                        if (Cur.Text != "readonly") restricted = true;
                        _pos++;
                    }

                    if (Cur.Text == "get" || Cur.Text == "set" || Cur.Text == "init")
                    {
                        string acc = Cur.Text + ";";
                        _pos++;
                        if (!restricted && !accessors.Contains(acc))
                            accessors.Add(acc);

                        if (Cur.Text == "{") SkipBalanced("{", "}");
                        else if (Cur.Text == "=>") SkipToSemicolon();
                        else if (Cur.Text == ";") _pos++;
                    }
                    else
                    {
                        _pos++;
                    }
                }
                if (Cur.Text == "}") _pos++;

                // Optional property initializer `= default;`
                if (Cur.Text == "=")
                {
                    SkipToSemicolon();
                }
            }
            return accessors;
        }

        private static string MapOperatorMethodName(string sym, int arity)
        {
            switch (sym)
            {
                case "==": return "op_Equality";
                case "!=": return "op_Inequality";
                case "+": return arity == 1 ? "op_UnaryPlus" : "op_Addition";
                case "-": return arity == 1 ? "op_UnaryNegation" : "op_Subtraction";
                case "*": return "op_Multiply";
                case "/": return "op_Division";
                case "%": return "op_Modulus";
                case "<": return "op_LessThan";
                case ">": return "op_GreaterThan";
                case "<=": return "op_LessThanOrEqual";
                case ">=": return "op_GreaterThanOrEqual";
                case "&": return "op_BitwiseAnd";
                case "|": return "op_BitwiseOr";
                case "^": return "op_ExclusiveOr";
                case "!": return "op_LogicalNot";
                case "~": return "op_OnesComplement";
                case "<<": return "op_LeftShift";
                case ">>": return "op_RightShift";
                default: return "operator " + sym;
            }
        }

        private TypeModel GetOrCreateTypeModel(
            string ns,
            string displayShortName,
            string simpleName,
            int genArity,
            string docTypeName,
            string baseKind)
        {
            string id = string.IsNullOrEmpty(ns) ? displayShortName : ns + "." + displayShortName;
            string key = _pkg + "|" + id;
            TypeModel existing;
            if (_typeByKey.TryGetValue(key, out existing))
                return existing;

            var created = new TypeModel
            {
                Id = id,
                Name = displayShortName,
                SimpleName = simpleName,
                GenericArity = genArity,
                DocTypeName = docTypeName,
                FullName = id,
                Ns = ns,
                Pkg = _pkg,
                BaseKind = baseKind
            };
            _typeByKey[key] = created;
            _orderedTypes.Add(created);
            return created;
        }

        private static string BuildDocTypeName(string ns, TypeModel parentType, string simpleName, int genArity)
        {
            string own = genArity > 0 ? simpleName + "`" + genArity.ToString(CultureInfo.InvariantCulture) : simpleName;
            if (parentType != null)
                return parentType.DocTypeName + "." + own;
            return string.IsNullOrEmpty(ns) ? own : ns + "." + own;
        }

        private static void ApplyTypeXmlDoc(TypeModel tm, string rawXmlDoc)
        {
            if (string.IsNullOrWhiteSpace(rawXmlDoc)) return;
            string summary;
            XmlDocFormatter.ParseRawXmlComment(rawXmlDoc, out summary, tm.ParamDocs);
            if (string.IsNullOrEmpty(tm.Summary) && !string.IsNullOrEmpty(summary))
                tm.Summary = summary;
        }

        private string CollectAttributesAndXmlDoc()
        {
            var xml = new StringBuilder();
            if (!string.IsNullOrEmpty(Cur.XmlDoc)) xml.Append(Cur.XmlDoc);

            while (Cur.Text == "[")
            {
                if (!string.IsNullOrEmpty(Cur.XmlDoc) && xml.Length == 0)
                    xml.Append(Cur.XmlDoc);
                SkipBalanced("[", "]");
                if (!string.IsNullOrEmpty(Cur.XmlDoc))
                    xml.Append(Cur.XmlDoc);
            }
            return xml.ToString();
        }

        private void CollectAttributesOnly()
        {
            while (Cur.Text == "[")
            {
                SkipBalanced("[", "]");
            }
        }

        private HashSet<string> CollectModifiers(HashSet<string> allowed, ref string xmlDoc)
        {
            var mods = new HashSet<string>(StringComparer.Ordinal);
            while (Cur.Kind == TokKind.Ident && allowed.Contains(Cur.Text))
            {
                // Watch out for `record` or `ref`: `ref` before `struct` is a type modifier; `ref` before return type in member is handled too
                if (string.IsNullOrEmpty(xmlDoc) && !string.IsNullOrEmpty(Cur.XmlDoc))
                    xmlDoc = Cur.XmlDoc;
                mods.Add(Cur.Text);
                _pos++;
                CollectAttributesOnly();
            }
            if (string.IsNullOrEmpty(xmlDoc) && !string.IsNullOrEmpty(Cur.XmlDoc))
                xmlDoc = Cur.XmlDoc;
            return mods;
        }

        private string ReadQualifiedIdentifier()
        {
            var sb = new StringBuilder();
            while (Cur.Kind == TokKind.Ident || Cur.Text == ".")
            {
                sb.Append(Cur.Text);
                _pos++;
            }
            return sb.ToString();
        }

        private string ReadMemberName()
        {
            if (Cur.Kind != TokKind.Ident && Cur.Text != "this") return "";
            var sb = new StringBuilder();
            sb.Append(Cur.Text);
            _pos++;

            // Support explicit interface member qualification: `IDisposable.Dispose` or `IFoo<Bar>.Baz`
            while (Cur.Text == "<" || Cur.Text == ".")
            {
                if (Cur.Text == "<")
                {
                    int saved = _pos;
                    string g = TryReadBalancedAngles();
                    if (g != null && Cur.Text == ".")
                    {
                        sb.Append(g);
                        continue;
                    }
                    // Not an interface prefix; rewind so method generic args `<T>` remain for caller
                    _pos = saved;
                    break;
                }
                if (Cur.Text == ".")
                {
                    sb.Append('.');
                    _pos++;
                    if (Cur.Kind == TokKind.Ident || Cur.Text == "this")
                    {
                        sb.Append(Cur.Text);
                        _pos++;
                    }
                    else break;
                }
            }
            return sb.ToString();
        }

        private string ReadGenericParamDecl(out int arity)
        {
            arity = 0;
            if (Cur.Text != "<") return "";
            _pos++;
            int depth = 1;
            var names = new List<string>();
            var curArg = new List<string>();

            while (Cur.Kind != TokKind.Eof && depth > 0)
            {
                if (Cur.Text == "[")
                {
                    SkipBalanced("[", "]");
                    continue;
                }
                if (Cur.Text == "<") { depth++; curArg.Add("<"); _pos++; continue; }
                if (Cur.Text == ">")
                {
                    depth--;
                    _pos++;
                    if (depth == 0)
                    {
                        string cleaned = ExtractTypeParamName(curArg);
                        if (!string.IsNullOrEmpty(cleaned)) names.Add(cleaned);
                        break;
                    }
                    curArg.Add(">");
                    continue;
                }
                if (Cur.Text == "," && depth == 1)
                {
                    string cleaned = ExtractTypeParamName(curArg);
                    if (!string.IsNullOrEmpty(cleaned)) names.Add(cleaned);
                    curArg.Clear();
                    _pos++;
                    continue;
                }
                curArg.Add(Cur.Text);
                _pos++;
            }
            arity = names.Count;
            return arity > 0 ? "<" + string.Join(", ", names) + ">" : "";
        }

        private static string ExtractTypeParamName(List<string> tokens)
        {
            if (tokens.Count == 0) return "";
            // Strip variance `in` / `out`
            for (int i = tokens.Count - 1; i >= 0; i--)
            {
                string t = tokens[i];
                if (t != "in" && t != "out") return t;
            }
            return tokens[tokens.Count - 1];
        }

        private string ReadTypeString()
        {
            var sb = new StringBuilder();
            if (Cur.Text == "scoped") _pos++;
            if (Cur.Text == "ref")
            {
                _pos++;
                if (Cur.Text == "readonly") _pos++;
            }

            // Tuple type `(int X, string Y)`
            if (Cur.Text == "(")
            {
                sb.Append(ReadBalancedText("(", ")"));
            }
            else if (Cur.Text == "delegate" && Peek(1).Text == "*")
            {
                sb.Append("delegate*");
                _pos += 2;
                if (Cur.Kind == TokKind.Ident) { sb.Append(' ').Append(Cur.Text); _pos++; }
                if (Cur.Text == "<") sb.Append(ReadBalancedText("<", ">"));
            }
            else
            {
                if (Cur.Text == "global" && Peek(1).Text == "::")
                {
                    _pos += 2;
                }

                if (Cur.Kind != TokKind.Ident) return "";
                sb.Append(Cur.Text);
                _pos++;

                while (true)
                {
                    if (Cur.Text == "<")
                    {
                        string g = TryReadBalancedAngles();
                        if (g != null) sb.Append(g);
                        else break;
                    }
                    else if (Cur.Text == "." && Peek(1).Kind == TokKind.Ident)
                    {
                        sb.Append('.');
                        _pos++;
                        sb.Append(Cur.Text);
                        _pos++;
                    }
                    else
                    {
                        break;
                    }
                }
            }

            // Trailing `*`, `?`, and array brackets `[...]` (only when `[` is an array rank `[` + `]`/`,`, NOT an indexer `this[...]`)
            while (true)
            {
                if (Cur.Text == "?" && Peek(1).Text != "?" && Peek(1).Text != ".")
                {
                    sb.Append('?');
                    _pos++;
                }
                else if (Cur.Text == "*")
                {
                    sb.Append('*');
                    _pos++;
                }
                else if (Cur.Text == "[" && (Peek(1).Text == "]" || Peek(1).Text == ","))
                {
                    sb.Append(ReadBalancedText("[", "]"));
                }
                else
                {
                    break;
                }
            }

            return sb.ToString();
        }

        private string TryReadBalancedAngles()
        {
            if (Cur.Text != "<") return null;
            int saved = _pos;
            var sb = new StringBuilder();
            sb.Append('<');
            _pos++;
            int depth = 1;
            string prev = "<";
            while (Cur.Kind != TokKind.Eof && depth > 0)
            {
                string t = Cur.Text;
                if (t == ";" || t == "{" || t == "}")
                {
                    _pos = saved;
                    return null;
                }
                if (t == "<") depth++;
                else if (t == ">") depth--;

                if (t == ",") sb.Append(", ");
                else
                {
                    if (prev != "," && NeedsSpaceBetween(prev, t)) sb.Append(' ');
                    sb.Append(t);
                }
                prev = t;
                _pos++;
            }
            return depth == 0 ? sb.ToString() : null;
        }

        private string ReadBalancedText(string open, string close)
        {
            var sb = new StringBuilder();
            if (Cur.Text != open) return "";
            sb.Append(open);
            _pos++;
            int depth = 1;
            string prev = open;
            while (Cur.Kind != TokKind.Eof && depth > 0)
            {
                string t = Cur.Text;
                if (t == open) depth++;
                else if (t == close) depth--;

                if (NeedsSpaceBetween(prev, t)) sb.Append(' ');
                sb.Append(t);
                prev = t;
                _pos++;
            }
            return sb.ToString();
        }

        private static bool NeedsSpaceBetween(string a, string b)
        {
            if (string.IsNullOrEmpty(a) || string.IsNullOrEmpty(b)) return false;
            if (a == ",") return true;
            char ca = a[a.Length - 1];
            char cb = b[0];
            bool aWord = char.IsLetterOrDigit(ca) || ca == '_' || ca == '>' || ca == '?' || ca == ']';
            bool bWord = char.IsLetterOrDigit(cb) || cb == '_';
            return aWord && bWord;
        }

        private List<ParamModel> ReadParameterList(bool allowThisExtension)
        {
            return ReadParamsCore("(", ")", allowThisExtension);
        }

        private List<ParamModel> ReadBracketParameterList()
        {
            return ReadParamsCore("[", "]", false);
        }

        private List<ParamModel> ReadParamsCore(string open, string close, bool allowThisExtension)
        {
            var list = new List<ParamModel>();
            if (Cur.Text != open) return list;
            _pos++;

            int index = 0;
            while (Cur.Kind != TokKind.Eof && Cur.Text != close)
            {
                CollectAttributesOnly();

                string mod = "";
                while (Cur.Text == "this" || Cur.Text == "params" || Cur.Text == "ref" ||
                       Cur.Text == "out" || Cur.Text == "in" || Cur.Text == "scoped" || Cur.Text == "readonly")
                {
                    if (Cur.Text == "this" && allowThisExtension && index == 0) mod = "this";
                    else if (Cur.Text == "params") mod = "params";
                    else if (Cur.Text == "out") mod = "out";
                    else if (Cur.Text == "in") mod = "in";
                    else if (Cur.Text == "ref")
                    {
                        mod = (Peek(1).Text == "readonly") ? "in" : "ref";
                    }
                    _pos++;
                }

                if (Cur.Text == close) break;

                string rawType = ReadTypeString();
                string dispType = ApiGenerator.FormatDisplayType(rawType);
                string pName = Cur.Kind == TokKind.Ident ? Cur.Text : "arg" + index.ToString(CultureInfo.InvariantCulture);
                if (Cur.Kind == TokKind.Ident) _pos++;

                string defVal = "";
                if (Cur.Text == "=")
                {
                    _pos++;
                    defVal = ReadDefaultValueExpr(close);
                }

                list.Add(new ParamModel
                {
                    Name = pName,
                    Type = dispType,
                    RawType = rawType,
                    Modifier = mod,
                    DefaultVal = defVal
                });

                index++;
                if (Cur.Text == ",") _pos++;
                else if (Cur.Text != close)
                {
                    while (Cur.Kind != TokKind.Eof && Cur.Text != "," && Cur.Text != close) _pos++;
                    if (Cur.Text == ",") _pos++;
                }
            }
            if (Cur.Text == close) _pos++;
            return list;
        }

        private string ReadDefaultValueExpr(string closingBracket)
        {
            var toks = new List<string>();
            int paren = 0, bracket = 0, brace = 0;
            while (Cur.Kind != TokKind.Eof)
            {
                string t = Cur.Text;
                if (paren == 0 && bracket == 0 && brace == 0 && (t == "," || t == closingBracket))
                    break;

                if (t == "(") paren++;
                else if (t == ")") paren--;
                else if (t == "[") bracket++;
                else if (t == "]") bracket--;
                else if (t == "{") brace++;
                else if (t == "}") brace--;

                toks.Add(t);
                _pos++;
            }
            return FormatExprTokens(toks);
        }

        private string ReadInitializerUpToCommaOrSemicolon()
        {
            var toks = new List<string>();
            int paren = 0, bracket = 0, brace = 0;
            while (Cur.Kind != TokKind.Eof)
            {
                string t = Cur.Text;
                if (paren == 0 && bracket == 0 && brace == 0 && (t == "," || t == ";"))
                    break;

                if (t == "(") paren++;
                else if (t == ")") paren--;
                else if (t == "[") bracket++;
                else if (t == "]") bracket--;
                else if (t == "{") brace++;
                else if (t == "}") brace--;

                toks.Add(t);
                _pos++;
            }
            return FormatExprTokens(toks);
        }

        private static string FormatExprTokens(List<string> toks)
        {
            if (toks.Count == 0) return "";
            if (toks.Count == 1 && toks[0] == "default") return "default";
            if (toks.Count == 3 && toks[0] == "default" && toks[1] == "(" && toks[2] == ")") return "default";

            var sb = new StringBuilder();
            for (int i = 0; i < toks.Count; i++)
            {
                if (i > 0 && NeedsSpaceBetween(toks[i - 1], toks[i]))
                    sb.Append(' ');
                sb.Append(toks[i]);
            }
            string raw = sb.ToString().Trim();
            // Shorten qualified enum defaults e.g. Morion.Document.Pdf.PdfPageSize.A4 -> PdfPageSize.A4
            int dotCount = raw.Count(ch => ch == '.');
            if (dotCount >= 2 && !raw.StartsWith("\"", StringComparison.Ordinal) && Regex.IsMatch(raw, @"^[A-Za-z0-9_.]+$"))
            {
                string[] segs = raw.Split('.');
                return segs[segs.Length - 2] + "." + segs[segs.Length - 1];
            }
            return raw;
        }

        private static string FormatParamListSig(List<ParamModel> parameters)
        {
            if (parameters == null || parameters.Count == 0) return "";
            var parts = new List<string>(parameters.Count);
            foreach (var p in parameters)
            {
                var sb = new StringBuilder();
                if (!string.IsNullOrEmpty(p.Modifier)) sb.Append(p.Modifier).Append(' ');
                sb.Append(p.Type).Append(' ').Append(p.Name);
                if (!string.IsNullOrEmpty(p.DefaultVal))
                    sb.Append(" = ").Append(p.DefaultVal);
                parts.Add(sb.ToString());
            }
            return string.Join(", ", parts);
        }

        private void SkipWhereClauses()
        {
            while (Cur.Text == "where")
            {
                _pos++;
                while (Cur.Kind != TokKind.Eof && Cur.Text != "where" && Cur.Text != "{" && Cur.Text != ";" && Cur.Text != "=>")
                {
                    if (Cur.Text == "(") SkipBalanced("(", ")");
                    else _pos++;
                }
            }
        }

        private void SkipMethodBody()
        {
            if (Cur.Text == "{") SkipBalanced("{", "}");
            else if (Cur.Text == "=>") SkipToSemicolon();
            else if (Cur.Text == ";") _pos++;
        }

        private void SkipMemberBodyOrStatement()
        {
            while (Cur.Kind != TokKind.Eof && Cur.Text != ";" && Cur.Text != "{" && Cur.Text != "}")
            {
                if (Cur.Text == "(") SkipBalanced("(", ")");
                else if (Cur.Text == "[") SkipBalanced("[", "]");
                else _pos++;
            }
            if (Cur.Text == "{")
            {
                SkipBalanced("{", "}");
                if (Cur.Text == "=") SkipToSemicolon();
                else if (Cur.Text == ";") _pos++;
            }
            else if (Cur.Text == ";")
            {
                _pos++;
            }
        }

        private void SkipStatementOrBlock()
        {
            if (Cur.Text == "{") { SkipBalanced("{", "}"); return; }
            while (Cur.Kind != TokKind.Eof && Cur.Text != ";" && Cur.Text != "{")
            {
                _pos++;
            }
            if (Cur.Text == "{") SkipBalanced("{", "}");
            else if (Cur.Text == ";") _pos++;
        }

        private void SkipToSemicolon()
        {
            int brace = 0, paren = 0, bracket = 0;
            while (Cur.Kind != TokKind.Eof)
            {
                string t = Cur.Text;
                if (t == ";" && brace == 0 && paren == 0 && bracket == 0)
                {
                    _pos++;
                    return;
                }
                if (t == "{") brace++;
                else if (t == "}")
                {
                    if (brace == 0) return;
                    brace--;
                }
                else if (t == "(") paren++;
                else if (t == ")") { if (paren > 0) paren--; }
                else if (t == "[") bracket++;
                else if (t == "]") { if (bracket > 0) bracket--; }
                _pos++;
            }
        }

        private void SkipBalanced(string open, string close)
        {
            if (Cur.Text != open) return;
            _pos++;
            int depth = 1;
            while (Cur.Kind != TokKind.Eof && depth > 0)
            {
                if (Cur.Text == open) depth++;
                else if (Cur.Text == close) depth--;
                _pos++;
            }
        }
    }
}
'@
    Add-Type -TypeDefinition $csharpSource -ReferencedAssemblies @("System.Core", "System.Xml", "System.Xml.Linq") -Language CSharp
}

$inputs = @()
foreach ($spec in $pkgSpecs) {
    $inp = New-Object MorionDocApiExtractor.PackageInput
    $inp.Id = $spec.Package
    $inp.SrcDir = $spec.SrcDir
    $inp.DllBytes = $spec.DllBytes
    $inp.XmlPath = $spec.XmlPath
    $inputs += $inp
}

$summaryReport = [MorionDocApiExtractor.ApiGenerator]::Run($inputs, $version, $OutputPath)
Write-Host $summaryReport
