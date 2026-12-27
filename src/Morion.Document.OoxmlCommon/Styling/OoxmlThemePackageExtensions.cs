using System;
using System.IO;
using System.Runtime.CompilerServices;
using System.Xml.Linq;

namespace Morion.Document.Styling;

/// <summary>
/// OOXML package and DrawingML XML extension members for <see cref="OoxmlTheme"/>.
/// Kept separate from <see cref="OoxmlTheme"/> so pure Core/PDF assemblies avoid referencing
/// <c>OoxmlThemeXmlCodec</c>, <c>FlatOpcXmlConverter</c>, and <c>OoxmlFormatCatalog</c>.
/// </summary>
public static class OoxmlThemePackageExtensions
{
#pragma warning disable CA2255 // Library-level registration hook so pure Core/PDF builders can load non-JSON themes when OOXML assembly is loaded.
    [ModuleInitializer]
    internal static void RegisterPackageCodec()
    {
        EnsureRegistered();
    }
#pragma warning restore CA2255

    /// <summary>
    /// Ensures the OOXML theme package codec is registered with <see cref="OoxmlTheme"/> so non-JSON
    /// theme files (<c>.thmx</c>, <c>.xml</c>, Office packages) can be loaded through pure Core/PDF builders.
    /// </summary>
    public static void EnsureRegistered()
    {
        OoxmlTheme.PackageCodec ??= OoxmlThemePackageCodecImpl.Instance;
    }

    extension(OoxmlTheme)
    {
        /// <summary>Performs the load from office file operation.</summary>
        public static OoxmlTheme LoadFromOfficeFile(string path)
        {
            OoxmlFormatCatalog.ThrowIfMacroEnabled(path);
            return OoxmlThemeXmlCodec.ExtractThemeFromPackage(path);
        }

        /// <summary>Performs the load from office file operation.</summary>
        public static OoxmlTheme LoadFromOfficeFile(byte[] bytes) =>
            OoxmlThemeXmlCodec.ExtractThemeFromPackage(bytes);

        /// <summary>Performs the load from office file operation.</summary>
        public static OoxmlTheme LoadFromOfficeFile(Stream stream) =>
            OoxmlThemeXmlCodec.ExtractThemeFromPackage(stream);

        /// <summary>Performs the load operation.</summary>
        public static OoxmlTheme Load(string path)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(path);
            OoxmlFormatCatalog.ThrowIfMacroEnabled(path);
            string ext = Path.GetExtension(path);
            if (string.Equals(ext, ".json", StringComparison.OrdinalIgnoreCase))
            {
                return OoxmlTheme.LoadJson(path);
            }

            if (string.Equals(ext, ".xml", StringComparison.OrdinalIgnoreCase))
            {
                byte[] xmlBytes = File.ReadAllBytes(path);
                if (FlatOpcXmlConverter.IsFlatOpcXml(xmlBytes))
                {
                    return OoxmlTheme.LoadFromOfficeFile(xmlBytes);
                }

                using var ms = new MemoryStream(xmlBytes, writable: false);
                XDocument doc = OoxmlXmlSecurity.LoadSecureXDocument(ms);
                return OoxmlThemeXmlCodec.ParseDrawingMlThemeXmlWithFallback(doc, Path.GetFileNameWithoutExtension(path));
            }

            if (ext.Equals(".thmx", StringComparison.OrdinalIgnoreCase)
                || ext.Equals(".docx", StringComparison.OrdinalIgnoreCase)
                || ext.Equals(".dotx", StringComparison.OrdinalIgnoreCase)
                || ext.Equals(".pptx", StringComparison.OrdinalIgnoreCase)
                || ext.Equals(".potx", StringComparison.OrdinalIgnoreCase)
                || ext.Equals(".ppsx", StringComparison.OrdinalIgnoreCase)
                || ext.Equals(".sldx", StringComparison.OrdinalIgnoreCase)
                || ext.Equals(".xlsx", StringComparison.OrdinalIgnoreCase)
                || ext.Equals(".xltx", StringComparison.OrdinalIgnoreCase))
            {
                return OoxmlTheme.LoadFromOfficeFile(path);
            }

            throw new NotSupportedException(
                $"Unsupported theme source extension '{ext}'. Supported extensions: .json, .thmx, .xml, .docx, .dotx, .pptx, .potx, .ppsx, .sldx, .xlsx, .xltx.");
        }
    }

    extension(OoxmlTheme theme)
    {
        /// <summary>Performs the to thmx bytes operation.</summary>
        public byte[] ToThmxBytes() =>
            OoxmlThemeXmlCodec.BuildThmxPackage(theme);

        /// <summary>Performs the save thmx operation.</summary>
        public void SaveThmx(string path)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(path);
            OoxmlTheme.EnsureParentDirectory(path);
            File.WriteAllBytes(path, theme.ToThmxBytes());
        }

        /// <summary>Performs the to theme xml operation.</summary>
        public XDocument ToThemeXml() =>
            OoxmlThemeXmlCodec.BuildDrawingMlThemeXml(theme);
    }

    private sealed class OoxmlThemePackageCodecImpl : IOoxmlThemePackageCodec
    {
        public static readonly OoxmlThemePackageCodecImpl Instance = new();

        public OoxmlTheme Load(string path) => OoxmlTheme.Load(path);
    }
}
