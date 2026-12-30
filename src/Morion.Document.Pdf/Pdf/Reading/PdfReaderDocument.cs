using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Unicode;
using System.Xml.Linq;
using Morion.Document.Equations;
using Morion.Document.Pdf.Rendering;

namespace Morion.Document.Pdf;

/// <summary>
/// Represents a single page in a parsed <see cref="PdfReaderDocument"/> with dimensions,
/// reading-order text extraction, word bounding boxes, and embedded Image XObjects.
/// </summary>
public sealed class PdfReaderPage
{
    private readonly PdfReaderDocument _doc;
    private readonly PdfDict _inheritedResources;
    private readonly byte[]? _syntheticStreamBytes;
    private bool _extracted;
    private string _text = string.Empty;
    private IReadOnlyList<PdfExtractedWord> _words = [];
    private IReadOnlyList<PdfExtractedImage> _images = [];

    internal PdfReaderPage(
        PdfReaderDocument doc,
        int pageNumber,
        int objectNumber,
        PdfDict pageDict,
        PdfRect mediaBox,
        PdfRect cropBox,
        int rotationDegrees,
        PdfDict inheritedResources,
        byte[]? syntheticStreamBytes = null)
    {
        _doc = doc;
        PageNumber = pageNumber;
        ObjectNumber = objectNumber;
        PageDict = pageDict;
        MediaBox = mediaBox;
        CropBox = cropBox;
        RotationDegrees = rotationDegrees;
        _inheritedResources = inheritedResources;
        _syntheticStreamBytes = syntheticStreamBytes;
    }

    /// <summary>Gets or sets the page number.</summary>
    public int PageNumber { get; }
    /// <summary>Gets or sets the page index.</summary>
    public int PageIndex => PageNumber - 1;
    /// <summary>Gets or sets the media box.</summary>
    public PdfRect MediaBox { get; }
    /// <summary>Gets or sets the crop box.</summary>
    public PdfRect CropBox { get; }
    /// <summary>Gets or sets the rotation degrees.</summary>
    public int RotationDegrees { get; }
    /// <summary>Gets or sets the width pt.</summary>
    public double WidthPt => (RotationDegrees % 180 == 90) ? CropBox.Height : CropBox.Width;
    /// <summary>Gets or sets the height pt.</summary>
    public double HeightPt => (RotationDegrees % 180 == 90) ? CropBox.Width : CropBox.Height;

    internal int ObjectNumber { get; }
    internal PdfDict PageDict { get; }
    internal PdfDict EffectiveResources => _inheritedResources;

    /// <summary>Performs the extract text operation.</summary>
    public string ExtractText()
    {
        EnsureExtracted();
        return _text;
    }

    /// <summary>Performs the get words operation.</summary>
    public IReadOnlyList<PdfExtractedWord> GetWords()
    {
        EnsureExtracted();
        return _words;
    }

    /// <summary>Performs the get images operation.</summary>
    public IReadOnlyList<PdfExtractedImage> GetImages()
    {
        EnsureExtracted();
        return _images;
    }

    /// <summary>Extracts clickable <c>/Subtype /Link</c> annotations (<c>/URI</c> and internal page destinations) defined on this page.</summary>
    public IReadOnlyList<PdfLinkAnnotationDefinition> GetLinkAnnotations() =>
        _doc.ExtractPageLinkAnnotations(this);

    private void EnsureExtracted()
    {
        if (_extracted) return;
        _extracted = true;

        if (_syntheticStreamBytes is not null)
        {
            (_text, List<PdfExtractedWord> w) = PdfContentStreamExtractor.ExtractStandaloneStream(_syntheticStreamBytes);
            _words = w;
            _images = [];
            return;
        }

        (string fullText, List<PdfExtractedWord> words, List<PdfExtractedImage> images) =
            PdfContentStreamExtractor.ExtractPageContent(_doc, PageNumber, PageDict, _inheritedResources);
        _text = fullText;
        _words = words;
        _images = images;
    }
}

/// <summary>
/// Pure managed, zero-dependency, NativeAOT-compatible PDF 1.0–2.0 document reader supporting
/// classic xref tables, incremental updates, PDF 1.5–2.0 XRef streams and Object Streams (/ObjStm),
/// RC4/AES-128/AES-256 decryption, stream filters/predictors, ToUnicode CMaps, word bounding boxes,
/// and embedded image extraction.
/// </summary>
public sealed class PdfReaderDocument : IDisposable
{
    private static readonly Dictionary<string, PdfFontDecoder> EmptyFontMap = new(StringComparer.Ordinal);
    private readonly PdfXrefParser _xref;
    private readonly List<PdfReaderPage> _pages = [];
    private readonly List<int> _pageObjectNumbers = [];
    private readonly Dictionary<PdfDict, PdfFontDecoder> _fontDecoderCache = new(ReferenceEqualityComparer.Instance);
    private readonly Dictionary<PdfDict, Dictionary<string, PdfFontDecoder>> _fontTableCache = new(ReferenceEqualityComparer.Instance);

    private PdfReaderDocument(byte[] bytes, PdfReadOptions? options)
    {
        SourceBytes = bytes;
        _xref = new PdfXrefParser(bytes);

        ConfigureEncryptionIfPresent(options?.Password);

        if (_xref.Trailer.GetRef("Root") is { } rootRef)
        {
            CatalogObjectNumber = rootRef.ObjectNumber;
            Catalog = ResolveObject(rootRef.ObjectNumber) as PdfDict;
        }
        else if (_xref.Trailer.GetDict("Root") is { } inlineRoot)
        {
            Catalog = inlineRoot;
        }
        else
        {
            // Fallback: locate a /Type /Catalog object in synthetic PDFs without trailer
            foreach (int objId in _xref.KnownObjectNumbers)
            {
                if (ResolveObject(objId) is PdfDict d && string.Equals(d.GetName("Type"), "Catalog", StringComparison.Ordinal))
                {
                    CatalogObjectNumber = objId;
                    Catalog = d;
                    break;
                }
            }
        }

        PdfVersion = ResolveEffectiveVersion(_xref.PdfVersion, Catalog);
        Metadata = ReadMetadata();
        BuildPageList();
    }

    /// <summary>Gets or sets the pdf version.</summary>
    public string PdfVersion { get; }
    /// <summary>Gets or sets the page count.</summary>
    public int PageCount => _pages.Count;
    /// <summary>Gets or sets the is encrypted.</summary>
    public bool IsEncrypted { get; private set; }
    internal int EncryptionPermissions { get; private set; }
    internal bool AuthenticatedAsOwner { get; private set; }
    /// <summary>Gets or sets the has valid xref.</summary>
    public bool HasValidXref => _xref.HasValidXref;
    /// <summary>Gets or sets the has eof marker.</summary>
    public bool HasEofMarker => _xref.HasEofMarker;
    /// <summary>Gets or sets the metadata.</summary>
    public PdfDocumentMetadata Metadata { get; }
    /// <summary>Gets or sets the pages.</summary>
    public IReadOnlyList<PdfReaderPage> Pages => _pages;

    internal byte[] SourceBytes { get; }
    internal PdfDict? Catalog { get; }
    internal PdfDict Trailer => _xref.Trailer;
    internal int CatalogObjectNumber { get; }
    internal int MaxObjectId => _xref.MaxObjectId;
    internal int ObjectCount => _xref.ActiveObjectCount;
    internal bool UsesXrefStream => _xref.UsesXrefStream;
    internal long LastXrefOffset => _xref.LastXrefOffset;
    internal IReadOnlyList<int> PageObjectNumbers => _pageObjectNumbers;
    internal IReadOnlyCollection<int> KnownObjectNumbers => _xref.KnownObjectNumbers;

    /// <summary>Performs the open operation.</summary>
    public static PdfReaderDocument Open(byte[] bytes, PdfReadOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(bytes);
        return new PdfReaderDocument(bytes, options);
    }

    /// <summary>Performs the open operation.</summary>
    public static PdfReaderDocument Open(string path, PdfReadOptions? options = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        return new PdfReaderDocument(File.ReadAllBytes(path), options);
    }

    /// <summary>Performs the open operation.</summary>
    public static PdfReaderDocument Open(Stream stream, PdfReadOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(stream);
        using var ms = new MemoryStream();
        stream.CopyTo(ms);
        return new PdfReaderDocument(ms.ToArray(), options);
    }

    /// <summary>Performs the get page operation.</summary>
    public PdfReaderPage GetPage(int pageNumber1Based)
    {
        if (pageNumber1Based < 1 || pageNumber1Based > _pages.Count)
            throw new ArgumentOutOfRangeException(nameof(pageNumber1Based), pageNumber1Based, "Page number is out of range.");
        return _pages[pageNumber1Based - 1];
    }

    /// <summary>Performs the extract all text operation.</summary>
    public string ExtractAllText()
    {
        if (_pages.Count == 0) return string.Empty;
        var sb = new StringBuilder(_pages.Count * 1024);
        for (int i = 0; i < _pages.Count; i++)
        {
            string pageText = _pages[i].ExtractText();
            if (string.IsNullOrWhiteSpace(pageText)) continue;
            if (sb.Length > 0) sb.Append('\n');
            sb.Append(pageText);
        }
        return sb.ToString();
    }

    /// <summary>
    /// Extracts top-down visual render scenes (<see cref="PdfPageRenderScene"/>) directly from this already-opened document
    /// without re-parsing cross-reference tables or object streams.
    /// </summary>
    public IReadOnlyList<PdfPageRenderScene> ExtractPageRenderScenes(IEnumerable<int>? pageNumbers1Based = null) =>
        PdfRasterizationPipeline.ExtractScenes(this, pageNumbers1Based);

    /// <summary>
    /// Extracts persisted <see cref="PdfEquationAnnotation"/> round-trip metadata markers directly from this already-opened document.
    /// </summary>
    public IReadOnlyList<PdfEquationAnnotation> ExtractEquationMetadata() =>
        PdfEquationOverlayWriter.ExtractMetadata(this);

    /// <summary>
    /// Parses interactive <c>/AcroForm</c> field definitions directly from this already-opened document.
    /// </summary>
    public IReadOnlyList<PdfFormFieldDefinition> GetFormFields() =>
        PdfAcroFormParser.Parse(this);

    /// <summary>
    /// Extracts clickable <c>/Subtype /Link</c> annotations across all pages of this already-opened document.
    /// </summary>
    public IReadOnlyList<PdfLinkAnnotationDefinition> GetLinkAnnotations()
    {
        if (_pages.Count == 0) return [];
        List<PdfLinkAnnotationDefinition>? all = null;
        for (int i = 0; i < _pages.Count; i++)
        {
            IReadOnlyList<PdfLinkAnnotationDefinition> pageLinks = ExtractPageLinkAnnotations(_pages[i]);
            if (pageLinks.Count > 0)
            {
                all ??= [];
                for (int k = 0; k < pageLinks.Count; k++)
                    all.Add(pageLinks[k]);
            }
        }
        return (IReadOnlyList<PdfLinkAnnotationDefinition>?)all ?? [];
    }

    /// <summary>Performs the dispose operation.</summary>
    public void Dispose()
    {
        // Pure managed memory buffer; nothing unmanaged to release.
    }

    internal PdfFontDecoder GetOrCreateFontDecoder(PdfDict fontDict)
    {
        if (_fontDecoderCache.TryGetValue(fontDict, out PdfFontDecoder? cached))
            return cached;

        PdfFontDecoder created = PdfFontDecoder.FromFontDict(fontDict, Resolve, GetStreamBytes);
        _fontDecoderCache[fontDict] = created;
        return created;
    }

    internal Dictionary<string, PdfFontDecoder> GetResourceFonts(PdfDict resources)
    {
        if (!resources.TryGet("Font", out PdfObject? rawFonts) || Resolve(rawFonts) is not PdfDict fontTable || fontTable.Entries.Count == 0)
            return EmptyFontMap;

        if (_fontTableCache.TryGetValue(fontTable, out Dictionary<string, PdfFontDecoder>? cachedMap))
            return cachedMap;

        var map = new Dictionary<string, PdfFontDecoder>(fontTable.Entries.Count, StringComparer.Ordinal);
        foreach (KeyValuePair<string, PdfObject> kvp in fontTable.Entries)
        {
            if (Resolve(kvp.Value) is PdfDict fontDict)
                map[kvp.Key] = GetOrCreateFontDecoder(fontDict);
        }

        _fontTableCache[fontTable] = map;
        return map;
    }

    internal IReadOnlyList<PdfLinkAnnotationDefinition> ExtractPageLinkAnnotations(PdfReaderPage page)
    {
        if (!page.PageDict.TryGet("Annots", out PdfObject? rawAnnots) ||
            ResolveArray(rawAnnots) is not { Count: > 0 } annots)
        {
            return [];
        }

        List<PdfLinkAnnotationDefinition>? list = null;
        for (int i = 0; i < annots.Count; i++)
        {
            if (ResolveDict(annots[i]) is not { } annotDict) continue;
            if (!string.Equals(annotDict.GetName("Subtype"), "Link", StringComparison.Ordinal)) continue;
            if (!annotDict.TryGet("Rect", out PdfObject? rawRect) ||
                ResolveArray(rawRect) is not { } rectArr ||
                !rectArr.TryToRect(out PdfRect rect))
            {
                continue;
            }

            string? uri = null;
            int? targetPage = null;

            if (annotDict.TryGet("A", out PdfObject? rawAction) && ResolveDict(rawAction) is { } actionDict)
            {
                string? actionType = actionDict.GetName("S");
                if (actionDict.TryGet("URI", out PdfObject? rawUri) && Resolve(rawUri) is PdfString uriStr)
                {
                    uri = DecodeUriString(uriStr);
                }
                else if (string.Equals(actionType, "GoTo", StringComparison.Ordinal) &&
                         actionDict.TryGet("D", out PdfObject? rawDest))
                {
                    targetPage = TryResolveDestinationPage1Based(rawDest);
                }
            }
            else if (annotDict.TryGet("URI", out PdfObject? directUri) && Resolve(directUri) is PdfString directUriStr)
            {
                uri = DecodeUriString(directUriStr);
            }
            else if (annotDict.TryGet("Dest", out PdfObject? rawDest))
            {
                targetPage = TryResolveDestinationPage1Based(rawDest);
            }

            if (!string.IsNullOrWhiteSpace(uri) || targetPage.HasValue)
            {
                list ??= [];
                list.Add(new PdfLinkAnnotationDefinition(page.PageNumber, rect, uri, targetPage));
            }
        }

        return (IReadOnlyList<PdfLinkAnnotationDefinition>?)list ?? [];
    }

    private int? TryResolveDestinationPage1Based(PdfObject? rawDest)
    {
        if (ResolveArray(rawDest) is not { Count: > 0 } destArr) return null;
        if (destArr[0] is PdfIndirectRef pageRef && pageRef.ObjectNumber > 0)
        {
            for (int i = 0; i < _pageObjectNumbers.Count; i++)
            {
                if (_pageObjectNumbers[i] == pageRef.ObjectNumber)
                    return i + 1;
            }
        }
        return null;
    }

    private static string DecodeUriString(PdfString str)
    {
        byte[] raw = str.RawBytes;
        if (raw.Length == 0) return string.Empty;
        if (raw.Length >= 2 && raw[0] == 0xFE && raw[1] == 0xFF)
            return Encoding.BigEndianUnicode.GetString(raw, 2, raw.Length - 2);
        if (raw.Length >= 2 && raw[0] == 0xFF && raw[1] == 0xFE)
            return Encoding.Unicode.GetString(raw, 2, raw.Length - 2);
        if (raw.Length >= 3 && raw[0] == 0xEF && raw[1] == 0xBB && raw[2] == 0xBF)
            return Encoding.UTF8.GetString(raw, 3, raw.Length - 3);
        return Utf8.IsValid(raw) ? Encoding.UTF8.GetString(raw) : PdfString.DecodePdfDocEncoding(raw);
    }

    internal PdfObject? ResolveObject(int objectNumber) => _xref.ResolveObject(objectNumber);
    internal long? GetObjectByteOffset(int objectNumber) => _xref.GetObjectByteOffset(objectNumber);
    internal PdfObject? Resolve(PdfObject? obj) => _xref.Resolve(obj);
    internal PdfDict? ResolveDict(PdfObject? obj) => _xref.Resolve(obj) as PdfDict;
    internal PdfArray? ResolveArray(PdfObject? obj) => _xref.Resolve(obj) as PdfArray;
    internal PdfStream? ResolveStream(PdfObject? obj) => _xref.Resolve(obj) as PdfStream;
    internal byte[] GetStreamBytes(PdfStream stream) => _xref.GetStreamBytes(stream);

    private void ConfigureEncryptionIfPresent(string? password)
    {
        if (!_xref.Trailer.TryGet("Encrypt", out PdfObject? rawEnc))
            return;

        int encryptObjNum = rawEnc is PdfIndirectRef encRef ? encRef.ObjectNumber : -1;
        PdfDict? encDict = ResolveDict(rawEnc);
        if (encDict is null) return;

        IsEncrypted = true;
        int version = encDict.GetInt("V") ?? 0;
        int revision = encDict.GetInt("R") ?? 2;
        int keyLenBits = encDict.GetInt("Length") ?? (version == 1 ? 40 : version == 5 ? 256 : 128);
        byte[] ownerEntry = encDict.GetPdfString("O")?.RawBytes ?? [];
        byte[] userEntry = encDict.GetPdfString("U")?.RawBytes ?? [];
        byte[]? ownerEncKey = encDict.GetPdfString("OE")?.RawBytes;
        byte[]? userEncKey = encDict.GetPdfString("UE")?.RawBytes;
        byte[]? permsEntry = encDict.GetPdfString("Perms")?.RawBytes;
        int permissions = encDict.GetInt("P") ?? 0;
        bool encryptMetadata = encDict.GetBool("EncryptMetadata") ?? true;

        byte[]? firstId = null;
        if (_xref.Trailer.TryGet("ID", out PdfObject? rawId) && ResolveArray(rawId) is { Count: > 0 } idArr)
        {
            if (Resolve(idArr[0]) is PdfString idStr) firstId = idStr.RawBytes;
        }

        string stmMethod = ResolveCryptFilterMethod(encDict, "StmF", version);
        string strMethod = ResolveCryptFilterMethod(encDict, "StrF", version);

        var encParams = new PdfEncryptParams(
            Version: version,
            Revision: revision,
            KeyLengthBits: keyLenBits,
            OwnerEntry: ownerEntry,
            UserEntry: userEntry,
            OwnerEncKey: ownerEncKey,
            UserEncKey: userEncKey,
            Permissions: permissions,
            FirstFileId: firstId,
            EncryptMetadata: encryptMetadata,
            StreamFilterMethod: stmMethod,
            StringFilterMethod: strMethod,
            PermsEntry: permsEntry);

        PdfSecurityHandler handler = PdfSecurityHandler.Create(encParams, password);
        EncryptionPermissions = handler.Permissions;
        AuthenticatedAsOwner = handler.AuthenticatedAsOwner;
        _xref.ConfigureDecryption(
            encryptObjNum,
            handler.DecryptString,
            stm => DecryptStreamForEntry(stm, encDict, version, handler));
    }

    private byte[] DecryptStreamForEntry(PdfStream stm, PdfDict encDict, int version, PdfSecurityHandler handler)
    {
        if (TryResolveStreamCryptFilterMethod(stm.Dict, encDict, version, out string? explicitMethod))
        {
            if (string.Equals(explicitMethod, "None", StringComparison.Ordinal) ||
                string.Equals(explicitMethod, "Identity", StringComparison.Ordinal))
            {
                return stm.RawData;
            }

            return handler.DecryptBytes(
                stm.RawData,
                stm.ObjectNumber,
                stm.GenerationNumber,
                filterMethodOverride: explicitMethod);
        }

        if (version >= 4 &&
            string.Equals(stm.Dict.GetName("Type"), "EmbeddedFile", StringComparison.Ordinal) &&
            !string.IsNullOrEmpty(encDict.GetName("EFF")))
        {
            string effMethod = ResolveCryptFilterMethod(encDict, "EFF", version);
            if (string.Equals(effMethod, "None", StringComparison.Ordinal) ||
                string.Equals(effMethod, "Identity", StringComparison.Ordinal))
            {
                return stm.RawData;
            }

            return handler.DecryptBytes(
                stm.RawData,
                stm.ObjectNumber,
                stm.GenerationNumber,
                filterMethodOverride: effMethod);
        }

        return handler.DecryptStream(
            stm.RawData,
            stm.ObjectNumber,
            stm.GenerationNumber,
            isMetadataStream: string.Equals(stm.Dict.GetName("Type"), "Metadata", StringComparison.Ordinal));
    }

    private bool TryResolveStreamCryptFilterMethod(PdfDict streamDict, PdfDict encDict, int version, out string? method)
    {
        method = null;
        if (version < 4 || !streamDict.TryGet("Filter", out PdfObject? rawFilter))
            return false;

        PdfObject? filterObj = Resolve(rawFilter);
        int cryptIndex = -1;
        if (filterObj is PdfName singleFilter)
        {
            if (string.Equals(singleFilter.Name, "Crypt", StringComparison.Ordinal))
                cryptIndex = 0;
        }
        else if (filterObj is PdfArray filterArr)
        {
            for (int i = 0; i < filterArr.Count; i++)
            {
                if (Resolve(filterArr[i]) is PdfName fn && string.Equals(fn.Name, "Crypt", StringComparison.Ordinal))
                {
                    cryptIndex = i;
                    break;
                }
            }
        }

        if (cryptIndex < 0)
            return false;

        PdfDict? parmsDict = null;
        if (streamDict.TryGet("DecodeParms", out PdfObject? rawParms))
        {
            PdfObject? parmsObj = Resolve(rawParms);
            if (parmsObj is PdfDict singleParms)
            {
                parmsDict = singleParms;
            }
            else if (parmsObj is PdfArray parmsArr && cryptIndex < parmsArr.Count)
            {
                parmsDict = ResolveDict(parmsArr[cryptIndex]);
            }
        }

        // ISO 32000-1 §7.4.10 Table 14: /Name inside CryptFilterDecodeParms defaults to /Identity.
        string cfName = parmsDict?.GetName("Name") ?? "Identity";
        method = ResolveNamedCryptFilterMethod(encDict, cfName, version);
        return true;
    }

    private string ResolveCryptFilterMethod(PdfDict encDict, string key, int version)
    {
        if (version < 4) return "V2";
        string? filterName = encDict.GetName(key);
        return ResolveNamedCryptFilterMethod(encDict, filterName, version);
    }

    private string ResolveNamedCryptFilterMethod(PdfDict encDict, string? filterName, int version)
    {
        if (version < 4) return "V2";
        if (string.Equals(filterName, "Identity", StringComparison.Ordinal)) return "None";

        if (!string.IsNullOrEmpty(filterName) &&
            encDict.TryGet("CF", out PdfObject? rawCf) &&
            ResolveDict(rawCf) is { } cfDict &&
            cfDict.TryGet(filterName, out PdfObject? rawEntry) &&
            ResolveDict(rawEntry) is { } entryDict)
        {
            string? cfm = entryDict.GetName("CFM");
            if (!string.IsNullOrEmpty(cfm)) return cfm;
        }

        return version >= 5 ? "AESV3" : "AESV2";
    }

    private static string ResolveEffectiveVersion(string headerVersion, PdfDict? catalog)
    {
        string? catVer = catalog?.GetName("Version");
        if (!string.IsNullOrEmpty(catVer) &&
            string.CompareOrdinal(catVer, headerVersion) > 0)
            return catVer;
        return headerVersion;
    }

    private PdfDocumentMetadata ReadMetadata()
    {
        string? title = null, author = null, subject = null, keywords = null, creator = null, producer = null;
        if (_xref.Trailer.TryGet("Info", out PdfObject? rawInfo) && ResolveDict(rawInfo) is { } info)
        {
            title = info.GetString("Title");
            author = info.GetString("Author");
            subject = info.GetString("Subject");
            keywords = info.GetString("Keywords");
            creator = info.GetString("Creator");
            producer = info.GetString("Producer");
        }

        if (Catalog is not null &&
            (title is null || author is null || subject is null || creator is null || producer is null) &&
            Catalog.TryGet("Metadata", out PdfObject? rawMeta) &&
            ResolveStream(rawMeta) is { } metaStream)
        {
            TryFillFromXmp(GetStreamBytes(metaStream), ref title, ref author, ref subject, ref keywords, ref creator, ref producer);
        }

        return new PdfDocumentMetadata(title, author, subject, keywords, creator, producer);
    }

    private static void TryFillFromXmp(
        byte[] xmpBytes,
        ref string? title, ref string? author, ref string? subject,
        ref string? keywords, ref string? creator, ref string? producer)
    {
        if (xmpBytes.Length == 0) return;
        try
        {
            using var ms = new MemoryStream(xmpBytes, writable: false);
            XDocument doc = OoxmlXmlSecurity.LoadSecureXDocument(ms);
            if (doc.Root is null) return;
            title ??= FindXmpValue(doc.Root, "title");
            author ??= FindXmpValue(doc.Root, "creator");
            subject ??= FindXmpValue(doc.Root, "description");
            keywords ??= FindXmpValue(doc.Root, "Keywords");
            creator ??= FindXmpValue(doc.Root, "CreatorTool");
            producer ??= FindXmpValue(doc.Root, "Producer");
        }
        catch (Exception ex) when (ex is System.Xml.XmlException or IOException or InvalidDataException)
        {
            // Ignore malformed XMP streams
        }
    }

    private static string? FindXmpValue(XElement root, string localName)
    {
        XElement? el = root.Descendants().FirstOrDefault(e => string.Equals(e.Name.LocalName, localName, StringComparison.Ordinal));
        if (el is null) return null;
        XElement? li = el.Descendants().FirstOrDefault(e => string.Equals(e.Name.LocalName, "li", StringComparison.Ordinal));
        string val = (li ?? el).Value.Trim();
        return string.IsNullOrEmpty(val) ? null : val;
    }

    private void BuildPageList()
    {
        var visited = new HashSet<int>();
        if (Catalog is not null && Catalog.TryGet("Pages", out PdfObject? rawPages))
        {
            int pagesObjNum = rawPages is PdfIndirectRef pr ? pr.ObjectNumber : 0;
            if (ResolveDict(rawPages) is { } pagesRoot)
            {
                WalkPageTree(pagesRoot, pagesObjNum, new PdfRect(0, 0, 612, 792), null, 0, PdfDict.Empty, visited);
            }
        }

        if (_pages.Count > 0) return;

        // Fallback 1: direct /Type /Page objects in xref/recovered objects
        foreach (int objId in _xref.KnownObjectNumbers.OrderBy(x => x))
        {
            if (ResolveObject(objId) is PdfDict d && string.Equals(d.GetName("Type"), "Page", StringComparison.Ordinal))
            {
                PdfRect media = ReadRect(d, "MediaBox") ?? new PdfRect(0, 0, 612, 792);
                PdfRect crop = ReadRect(d, "CropBox") ?? media;
                PdfDict res = ResolveDict(d.TryGet("Resources", out PdfObject? r) ? r : null) ?? PdfDict.Empty;
                int rot = NormalizeRotation(d.GetInt("Rotate") ?? 0);
                _pageObjectNumbers.Add(objId);
                _pages.Add(new PdfReaderPage(this, _pages.Count + 1, objId, d, media, crop, rot, res));
            }
        }

        if (_pages.Count > 0) return;

        // Fallback 2: minimal synthetic xref-less PDF containing raw content streams (e.g. BT ... ET)
        foreach (int objId in _xref.KnownObjectNumbers.OrderBy(x => x))
        {
            if (ResolveObject(objId) is PdfStream stm)
            {
                string? sub = stm.Dict.GetName("Subtype");
                if (string.Equals(sub, "Image", StringComparison.Ordinal)) continue;
                byte[] decoded = GetStreamBytes(stm);
                if (decoded.Length > 0 && PdfTokenizer.IndexOfBytes(decoded, "BT"u8, 0) >= 0)
                {
                    var box = new PdfRect(0, 0, 612, 792);
                    _pageObjectNumbers.Add(objId);
                    _pages.Add(new PdfReaderPage(this, _pages.Count + 1, objId, PdfDict.Empty, box, box, 0, PdfDict.Empty, decoded));
                }
            }
        }
    }

    private void WalkPageTree(
        PdfDict node,
        int nodeObjNum,
        PdfRect inheritedMediaBox,
        PdfRect? inheritedCropBox,
        int inheritedRotate,
        PdfDict inheritedResources,
        HashSet<int> visited)
    {
        if (nodeObjNum > 0 && !visited.Add(nodeObjNum)) return;

        PdfRect mediaBox = ReadRect(node, "MediaBox") ?? inheritedMediaBox;
        PdfRect? cropBox = ReadRect(node, "CropBox") ?? inheritedCropBox;
        int rotate = node.GetInt("Rotate") is { } r ? NormalizeRotation(r) : inheritedRotate;
        PdfDict resources = MergeResources(inheritedResources, ResolveDict(node.TryGet("Resources", out PdfObject? res) ? res : null));

        string? typeName = node.GetName("Type");
        if (string.Equals(typeName, "Page", StringComparison.Ordinal))
        {
            _pageObjectNumbers.Add(nodeObjNum);
            _pages.Add(new PdfReaderPage(this, _pages.Count + 1, nodeObjNum, node, mediaBox, cropBox ?? mediaBox, rotate, resources));
            return;
        }

        if (node.TryGet("Kids", out PdfObject? rawKids) && ResolveArray(rawKids) is { } kids)
        {
            foreach (PdfObject kid in kids.Items)
            {
                int kidNum = kid is PdfIndirectRef kr ? kr.ObjectNumber : 0;
                if (ResolveDict(kid) is { } kidDict)
                    WalkPageTree(kidDict, kidNum, mediaBox, cropBox, rotate, resources, visited);
            }
        }
    }

    private PdfRect? ReadRect(PdfDict dict, string key) =>
        dict.TryGet(key, out PdfObject? raw) && ResolveArray(raw) is { } arr && arr.TryToRect(out PdfRect r) ? r : null;

    private static PdfDict MergeResources(PdfDict parent, PdfDict? child)
    {
        if (child is null || child.Entries.Count == 0) return parent;
        if (parent.Entries.Count == 0) return child;
        var merged = new Dictionary<string, PdfObject>(parent.Entries, StringComparer.Ordinal);
        foreach (KeyValuePair<string, PdfObject> kvp in child.Entries)
            merged[kvp.Key] = kvp.Value;
        return new PdfDict(merged);
    }

    private static int NormalizeRotation(int deg) => ((deg % 360) + 360) % 360;
}
