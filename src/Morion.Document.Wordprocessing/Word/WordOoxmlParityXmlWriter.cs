using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Xml.Linq;

namespace Morion.Document.Word;

internal static partial class WordOoxmlParityXmlWriter
{
    private static readonly XNamespace W = WordStylesWriter.W;
    private static readonly XNamespace R = "http://schemas.openxmlformats.org/officeDocument/2006/relationships";
    private static readonly XNamespace W14 = "http://schemas.microsoft.com/office/word/2010/wordml";
    private static readonly XNamespace W15 = "http://schemas.microsoft.com/office/word/2012/wordml";
    private static readonly XNamespace Ds = "http://schemas.openxmlformats.org/officeDocument/2006/customXml";

    private const string RelImage = "http://schemas.openxmlformats.org/officeDocument/2006/relationships/image";
    private const string RelCustomXml = "http://schemas.openxmlformats.org/officeDocument/2006/relationships/customXml";
    private const string RelCustomXmlProps = "http://schemas.openxmlformats.org/officeDocument/2006/relationships/customXmlProps";
    private const string CustomXmlPropsContentType = "application/vnd.openxmlformats-officedocument.customXmlProperties+xml";
    private const string RelEndnotes = "http://schemas.openxmlformats.org/officeDocument/2006/relationships/endnotes";
    private const string EndnotesContentType = "application/vnd.openxmlformats-officedocument.wordprocessingml.endnotes+xml";

    public static bool DocumentUsesWord2010PlusExtensions(WordDocumentBuilder doc)
    {
        List<WordBlock> blocks = doc.Blocks;
        for (int i = 0; i < blocks.Count; i++)
        {
            if (blocks[i] is WordContentControlBlock cb &&
                cb.Control.Kind is WordContentControlKind.CheckBox or WordContentControlKind.RepeatingSection)
            {
                return true;
            }
        }

        return false;
    }

    public static XElement BuildContentControlElement(
        WordContentControlModel model,
        WordDocumentBuilder doc,
        WordBuildContext ctx,
        ref int imageIndex)
    {
        int sdtId = model.Id ?? ctx.NextSdtId++;
        var sdtPr = new XElement(W + "sdtPr");

        if (!string.IsNullOrEmpty(model.Alias))
        {
            sdtPr.Add(new XElement(W + "alias", new XAttribute(W + "val", OoxmlXmlSecurity.StripInvalidXmlChars(model.Alias))));
        }

        if (!string.IsNullOrEmpty(model.Tag))
        {
            sdtPr.Add(new XElement(W + "tag", new XAttribute(W + "val", OoxmlXmlSecurity.StripInvalidXmlChars(model.Tag))));
        }

        sdtPr.Add(new XElement(W + "id", new XAttribute(W + "val", sdtId.ToString(CultureInfo.InvariantCulture))));

        if (model.Lock != WordContentControlLock.Unlocked)
        {
            string lockVal = model.Lock switch
            {
                WordContentControlLock.SdtLocked => "sdtLocked",
                WordContentControlLock.ContentLocked => "contentLocked",
                WordContentControlLock.SdtContentLocked => "sdtContentLocked",
                _ => "unlocked"
            };
            sdtPr.Add(new XElement(W + "lock", new XAttribute(W + "val", lockVal)));
        }

        if (!string.IsNullOrWhiteSpace(model.DataBindingXPath) && !string.IsNullOrWhiteSpace(model.DataBindingStoreItemId))
        {
            var binding = new XElement(W + "dataBinding");
            if (!string.IsNullOrWhiteSpace(model.DataBindingPrefixMappings))
            {
                binding.Add(new XAttribute(W + "prefixMappings", OoxmlXmlSecurity.StripInvalidXmlChars(model.DataBindingPrefixMappings)));
            }

            binding.Add(
                new XAttribute(W + "xpath", OoxmlXmlSecurity.StripInvalidXmlChars(model.DataBindingXPath)),
                new XAttribute(W + "storeItemID", WordContentControlModel.NormalizeStoreItemId(model.DataBindingStoreItemId)));
            sdtPr.Add(binding);
        }

        var sdtContent = new XElement(W + "sdtContent");

        switch (model.Kind)
        {
            case WordContentControlKind.PlainText:
            {
                var textEl = new XElement(W + "text");
                if (model.AllowMultiLine)
                {
                    textEl.Add(new XAttribute(W + "multiLine", "1"));
                }

                sdtPr.Add(textEl);
                sdtContent.Add(BuildPlainContentParagraph(model.TextValue, model.AllowMultiLine));
                break;
            }

            case WordContentControlKind.RichText:
            {
                sdtPr.Add(new XElement(W + "richText"));
                if (model.RichParagraphs.Count > 0)
                {
                    for (int i = 0; i < model.RichParagraphs.Count; i++)
                    {
                        sdtContent.Add(WordXmlWriter.BuildParagraphElement(model.RichParagraphs[i], doc, ctx: ctx));
                    }
                }
                else
                {
                    sdtContent.Add(BuildPlainContentParagraph(model.TextValue, allowMultiLine: true));
                }

                break;
            }

            case WordContentControlKind.DropDownList:
            case WordContentControlKind.ComboBox:
            {
                XName listName = model.Kind == WordContentControlKind.DropDownList ? W + "dropDownList" : W + "comboBox";
                var listEl = new XElement(listName);
                if (!string.IsNullOrEmpty(model.TextValue))
                {
                    listEl.Add(new XAttribute(W + "lastValue", OoxmlXmlSecurity.StripInvalidXmlChars(model.TextValue)));
                }

                string displayText = model.TextValue;
                bool matchedDisplay = false;
                for (int i = 0; i < model.ListItems.Count; i++)
                {
                    WordContentControlListItem item = model.ListItems[i];
                    listEl.Add(new XElement(W + "listItem",
                        new XAttribute(W + "displayText", OoxmlXmlSecurity.StripInvalidXmlChars(item.DisplayText)),
                        new XAttribute(W + "value", OoxmlXmlSecurity.StripInvalidXmlChars(item.Value))));
                    if (!matchedDisplay && !string.IsNullOrEmpty(model.TextValue) &&
                        (string.Equals(item.Value, model.TextValue, StringComparison.Ordinal) ||
                         string.Equals(item.DisplayText, model.TextValue, StringComparison.Ordinal)))
                    {
                        displayText = item.DisplayText;
                        matchedDisplay = true;
                    }
                }

                if (string.IsNullOrEmpty(displayText) && model.ListItems.Count > 0)
                {
                    displayText = model.ListItems[0].DisplayText;
                }

                sdtPr.Add(listEl);
                sdtContent.Add(BuildPlainContentParagraph(displayText, allowMultiLine: false));
                break;
            }

            case WordContentControlKind.DatePicker:
            {
                var dateEl = new XElement(W + "date");
                if (model.DateValue.HasValue)
                {
                    DateTime utc = model.DateValue.Value.Kind == DateTimeKind.Utc
                        ? model.DateValue.Value
                        : model.DateValue.Value.ToUniversalTime();
                    dateEl.Add(new XAttribute(W + "fullDate", utc.ToString("yyyy-MM-ddTHH:mm:ssZ", CultureInfo.InvariantCulture)));
                }

                string fmt = string.IsNullOrWhiteSpace(model.DateFormat) ? "yyyy-MM-dd" : OoxmlXmlSecurity.StripInvalidXmlChars(model.DateFormat);
                string lid = string.IsNullOrWhiteSpace(model.DateLocale) ? "en-US" : OoxmlXmlSecurity.StripInvalidXmlChars(model.DateLocale);
                dateEl.Add(
                    new XElement(W + "dateFormat", new XAttribute(W + "val", fmt)),
                    new XElement(W + "lid", new XAttribute(W + "val", lid)),
                    new XElement(W + "storeMappedDataAs", new XAttribute(W + "val", "dateTime")),
                    new XElement(W + "calendar", new XAttribute(W + "val", "gregorian")));
                sdtPr.Add(dateEl);

                string visible = !string.IsNullOrEmpty(model.TextValue)
                    ? model.TextValue
                    : (model.DateValue.HasValue ? model.DateValue.Value.ToString(fmt, CultureInfo.InvariantCulture) : string.Empty);
                sdtContent.Add(BuildPlainContentParagraph(visible, allowMultiLine: false));
                break;
            }

            case WordContentControlKind.CheckBox:
            {
                string checkedHex = NormalizeHex4(model.CheckedSymbolHex, "2612");
                string uncheckedHex = NormalizeHex4(model.UncheckedSymbolHex, "2610");
                string font = string.IsNullOrWhiteSpace(model.CheckBoxFont) ? "MS Gothic" : OoxmlXmlSecurity.StripInvalidXmlChars(model.CheckBoxFont);

                sdtPr.Add(new XElement(W14 + "checkbox",
                    new XAttribute(XNamespace.Xmlns + "w14", W14.NamespaceName),
                    new XElement(W14 + "checked", new XAttribute(W14 + "val", model.Checked ? "1" : "0")),
                    new XElement(W14 + "checkedState", new XAttribute(W14 + "font", font), new XAttribute(W14 + "val", checkedHex)),
                    new XElement(W14 + "uncheckedState", new XAttribute(W14 + "font", font), new XAttribute(W14 + "val", uncheckedHex))));

                string glyph = HexCodePointToString(model.Checked ? checkedHex : uncheckedHex);
                var p = new XElement(W + "p",
                    new XElement(W + "r",
                        new XElement(W + "rPr",
                            new XElement(W + "rFonts",
                                new XAttribute(W + "ascii", font),
                                new XAttribute(W + "hAnsi", font),
                                new XAttribute(W + "eastAsia", font),
                                new XAttribute(W + "cs", font))),
                        new XElement(W + "t", glyph)));

                if (!string.IsNullOrEmpty(model.TextValue))
                {
                    string cleanLabel = OoxmlXmlSecurity.StripInvalidXmlChars(model.TextValue);
                    var labelT = new XElement(W + "t", " " + cleanLabel);
                    labelT.Add(new XAttribute(XNamespace.Xml + "space", "preserve"));
                    p.Add(new XElement(W + "r", labelT));
                }

                sdtContent.Add(p);
                break;
            }

            case WordContentControlKind.Picture:
            {
                sdtPr.Add(new XElement(W + "picture"));
                if (model.PictureBytes is { Length: > 0 })
                {
                    OoxmlImageInfo imgInfo = OoxmlImageHelper.Inspect(model.PictureBytes);
                    imageIndex++;
                    string imgRid;
                    string? svgRid = null;
                    if (imgInfo.Format == OoxmlImageFormat.Svg)
                    {
                        byte[] fallbackPng = Media.DrawingMlBlipHelper.BuildSvgFallbackPng(model.PictureBytes, imgInfo.WidthPx, imgInfo.HeightPx);
                        ctx.Package.AddBinaryPart($"word/media/image{imageIndex}.png", fallbackPng, "png", "image/png");
                        imgRid = ctx.Package.AddRelationship("word/document.xml", RelImage, $"media/image{imageIndex}.png");

                        ctx.Package.AddBinaryPart($"word/media/image{imageIndex}.svg", model.PictureBytes, "svg", "image/svg+xml");
                        svgRid = ctx.Package.AddRelationship("word/document.xml", RelImage, $"media/image{imageIndex}.svg");
                    }
                    else
                    {
                        ctx.Package.AddBinaryPart($"word/media/image{imageIndex}.{imgInfo.Extension}", model.PictureBytes, imgInfo.Extension, imgInfo.ContentType);
                        imgRid = ctx.Package.AddRelationship("word/document.xml", RelImage, $"media/image{imageIndex}.{imgInfo.Extension}");
                    }

                    var imgOpts = new WordImageBuilder();
                    if (model.PictureWidthInches.HasValue) imgOpts.WidthInches(model.PictureWidthInches.Value);
                    if (model.PictureHeightInches.HasValue) imgOpts.HeightInches(model.PictureHeightInches.Value);
                    if (!string.IsNullOrEmpty(model.Alias)) imgOpts.AltText(model.Alias);
                    sdtContent.Add(WordXmlWriter.BuildImageParagraph(imgInfo, imgOpts, imgRid, ctx.DocPrId++, doc, eff: null, rasterProcessed: false, svgRid));
                }
                else
                {
                    sdtContent.Add(BuildPlainContentParagraph(model.TextValue, allowMultiLine: false));
                }

                break;
            }

            case WordContentControlKind.RepeatingSection:
            {
                var rep = new XElement(W15 + "repeatingSection",
                    new XAttribute(XNamespace.Xmlns + "w15", W15.NamespaceName));
                if (!string.IsNullOrWhiteSpace(model.RepeatingSectionTitle))
                {
                    rep.Add(new XElement(W15 + "sectionTitle",
                        new XAttribute(W + "val", OoxmlXmlSecurity.StripInvalidXmlChars(model.RepeatingSectionTitle))));
                }

                if (model.DoNotAllowInsertDeleteSection)
                {
                    rep.Add(new XElement(W15 + "doNotAllowInsertDeleteSection", new XAttribute(W + "val", "1")));
                }

                sdtPr.Add(rep);

                if (model.RepeatingItemParagraphs.Count > 0)
                {
                    for (int i = 0; i < model.RepeatingItemParagraphs.Count; i++)
                    {
                        int itemId = ctx.NextSdtId++;
                        sdtContent.Add(new XElement(W + "sdt",
                            new XElement(W + "sdtPr",
                                new XElement(W + "id", new XAttribute(W + "val", itemId.ToString(CultureInfo.InvariantCulture))),
                                new XElement(W15 + "repeatingSectionItem",
                                    new XAttribute(XNamespace.Xmlns + "w15", W15.NamespaceName))),
                            new XElement(W + "sdtContent",
                                WordXmlWriter.BuildParagraphElement(model.RepeatingItemParagraphs[i], doc, ctx: ctx))));
                    }
                }
                else
                {
                    int itemId = ctx.NextSdtId++;
                    sdtContent.Add(new XElement(W + "sdt",
                        new XElement(W + "sdtPr",
                            new XElement(W + "id", new XAttribute(W + "val", itemId.ToString(CultureInfo.InvariantCulture))),
                            new XElement(W15 + "repeatingSectionItem",
                                new XAttribute(XNamespace.Xmlns + "w15", W15.NamespaceName))),
                        new XElement(W + "sdtContent",
                            BuildPlainContentParagraph(model.TextValue, allowMultiLine: false))));
                }

                break;
            }
        }

        return new XElement(W + "sdt", sdtPr, sdtContent);
    }

    public static void EmitCustomXmlParts(WordBuildContext ctx)
    {
        var allParts = new List<WordCustomXmlPartModel>(ctx.Document.CustomXmlParts.Count + 2);
        allParts.AddRange(ctx.Document.CustomXmlParts);
        if (ctx.Document.BibliographySources.Count > 0)
        {
            allParts.Add(WordExtendedParityXmlWriter.BuildBibliographyCustomXmlPart(ctx.Document));
        }

        if (ctx.Document.CoverPagePropertiesValue is { HasAnyValue: true } coverProps)
        {
            allParts.Add(WordCompanionPartsXmlWriter.BuildCoverPagePropertiesCustomXmlPart(coverProps));
        }

        for (int i = 0; i < allParts.Count; i++)
        {
            WordCustomXmlPartModel model = allParts[i];
            int idx = i + 1;
            string itemPath = string.Create(CultureInfo.InvariantCulture, $"customXml/item{idx}.xml");
            string propsPath = string.Create(CultureInfo.InvariantCulture, $"customXml/itemProps{idx}.xml");
            string propsTarget = string.Create(CultureInfo.InvariantCulture, $"itemProps{idx}.xml");

            using var xmlStream = new MemoryStream(Encoding.UTF8.GetBytes(model.XmlContent), writable: false);
            XDocument itemDoc = OoxmlXmlSecurity.LoadSecureXDocument(xmlStream);
            ctx.Package.AddXmlPart(itemPath, itemDoc);

            var schemaRefs = new XElement(Ds + "schemaRefs");
            if (model.SchemaUris is not null)
            {
                for (int s = 0; s < model.SchemaUris.Count; s++)
                {
                    string uri = model.SchemaUris[s];
                    if (!string.IsNullOrWhiteSpace(uri))
                    {
                        schemaRefs.Add(new XElement(Ds + "schemaRef", new XAttribute(Ds + "uri", uri.Trim())));
                    }
                }
            }

            var propsDoc = new XDocument(
                new XDeclaration("1.0", "utf-8", "yes"),
                new XElement(Ds + "datastoreItem",
                    new XAttribute(XNamespace.Xmlns + "ds", Ds.NamespaceName),
                    new XAttribute(Ds + "itemID", WordContentControlModel.NormalizeStoreItemId(model.ItemId)),
                    schemaRefs));

            ctx.Package.AddXmlPart(propsPath, propsDoc, CustomXmlPropsContentType);
            ctx.Package.AddRelationship(itemPath, RelCustomXmlProps, propsTarget);
            ctx.Package.AddRelationship("word/document.xml", RelCustomXml, $"../{itemPath}");
        }
    }

    public static XDocument BuildEndnotesXml(List<(int Id, string Text)> endnotes)
    {
        var root = new XElement(W + "endnotes",
            new XAttribute(XNamespace.Xmlns + "w", W.NamespaceName),
            new XAttribute(XNamespace.Xmlns + "r", R.NamespaceName),
            new XElement(W + "endnote",
                new XAttribute(W + "type", "separator"),
                new XAttribute(W + "id", "-1"),
                new XElement(W + "p",
                    new XElement(W + "pPr",
                        new XElement(W + "spacing",
                            new XAttribute(W + "after", "0"),
                            new XAttribute(W + "line", "240"),
                            new XAttribute(W + "lineRule", "auto"))),
                    new XElement(W + "r", new XElement(W + "separator")))),
            new XElement(W + "endnote",
                new XAttribute(W + "type", "continuationSeparator"),
                new XAttribute(W + "id", "0"),
                new XElement(W + "p",
                    new XElement(W + "pPr",
                        new XElement(W + "spacing",
                            new XAttribute(W + "after", "0"),
                            new XAttribute(W + "line", "240"),
                            new XAttribute(W + "lineRule", "auto"))),
                    new XElement(W + "r", new XElement(W + "continuationSeparator")))));

        foreach ((int id, string text) in endnotes)
        {
            string clean = OoxmlXmlSecurity.StripInvalidXmlChars(text);
            root.Add(new XElement(W + "endnote",
                new XAttribute(W + "id", id.ToString(CultureInfo.InvariantCulture)),
                new XElement(W + "p",
                    new XElement(W + "pPr",
                        new XElement(W + "pStyle", new XAttribute(W + "val", "EndnoteText"))),
                    new XElement(W + "r",
                        new XElement(W + "rPr",
                            new XElement(W + "rStyle", new XAttribute(W + "val", "EndnoteReference"))),
                        new XElement(W + "endnoteRef")),
                    new XElement(W + "r",
                        new XElement(W + "t", new XAttribute(XNamespace.Xml + "space", "preserve"), " " + clean)))));
        }

        return new XDocument(new XDeclaration("1.0", "utf-8", "yes"), root);
    }

    public static void EmitEndnotesPart(WordBuildContext ctx)
    {
        if (!ctx.HasEndnotes)
        {
            return;
        }

        XDocument endnotesDoc = ctx.RichEndnotes.Count > 0
            ? WordExtendedParityXmlWriter.BuildCombinedNotesXml(ctx, isEndnote: true)
            : BuildEndnotesXml(ctx.Endnotes);
        ctx.Package.AddXmlPart("word/endnotes.xml", endnotesDoc, EndnotesContentType);
        ctx.Package.AddRelationship("word/document.xml", RelEndnotes, "endnotes.xml");
    }

    public static XElement BuildDocumentProtectionElement(WordDocumentProtectionOptions options)
    {
        var el = new XElement(W + "documentProtection");
        if (options.EditMode != WordDocumentProtectionEditMode.None)
        {
            string editVal = options.EditMode switch
            {
                WordDocumentProtectionEditMode.ReadOnly => "readOnly",
                WordDocumentProtectionEditMode.Comments => "comments",
                WordDocumentProtectionEditMode.TrackedChanges => "trackedChanges",
                WordDocumentProtectionEditMode.Forms => "forms",
                _ => "none"
            };
            el.Add(new XAttribute(W + "edit", editVal));
        }

        if (options.FormattingOnly)
        {
            el.Add(new XAttribute(W + "formatting", "1"));
        }

        if (options.Enforce)
        {
            el.Add(new XAttribute(W + "enforcement", "1"));
        }

        if (!string.IsNullOrEmpty(options.Password))
        {
            (string hashB64, string saltB64, int spinCount) = ComputeSha512SpinHash(
                options.Password,
                options.SpinCount,
                options.Salt);
            el.Add(
                new XAttribute(W + "algorithmName", "SHA-512"),
                new XAttribute(W + "hashValue", hashB64),
                new XAttribute(W + "saltValue", saltB64),
                new XAttribute(W + "spinCount", spinCount.ToString(CultureInfo.InvariantCulture)));
        }

        return el;
    }

    internal static (string HashBase64, string SaltBase64, int SpinCount) ComputeSha512SpinHash(
        string password,
        int spinCount,
        byte[]? explicitSalt = null)
    {
        int effectiveSpin = Math.Max(1, spinCount);
        byte[] salt = explicitSalt is { Length: > 0 }
            ? (byte[])explicitSalt.Clone()
            : RandomNumberGenerator.GetBytes(16);

        byte[] pwdBytes = Encoding.Unicode.GetBytes(password);
        byte[] initial = new byte[salt.Length + pwdBytes.Length];
        salt.CopyTo(initial, 0);
        pwdBytes.CopyTo(initial, salt.Length);

        byte[] hash = SHA512.HashData(initial);
        Span<byte> iterBuf = stackalloc byte[hash.Length + 4];
        for (int i = 0; i < effectiveSpin; i++)
        {
            hash.CopyTo(iterBuf);
            BinaryPrimitives.WriteInt32LittleEndian(iterBuf.Slice(hash.Length, 4), i);
            SHA512.HashData(iterBuf, hash);
        }

        return (Convert.ToBase64String(hash), Convert.ToBase64String(salt), effectiveSpin);
    }

    internal static bool VerifySha512SpinHash(string password, string hashBase64, string saltBase64, int spinCount)
    {
        byte[] salt = Convert.FromBase64String(saltBase64);
        byte[] expectedHash = Convert.FromBase64String(hashBase64);
        (string actualHashB64, _, _) = ComputeSha512SpinHash(password, spinCount, salt);
        byte[] actualHash = Convert.FromBase64String(actualHashB64);
        return CryptographicOperations.FixedTimeEquals(expectedHash, actualHash);
    }

    public static XElement BuildPermStartElement(int id, WordRangePermissionGroup editorGroup, string? editor)
    {
        var el = new XElement(W + "permStart", new XAttribute(W + "id", id.ToString(CultureInfo.InvariantCulture)));
        if (!string.IsNullOrWhiteSpace(editor))
        {
            el.Add(new XAttribute(W + "ed", OoxmlXmlSecurity.StripInvalidXmlChars(editor.Trim())));
        }
        else if (editorGroup != WordRangePermissionGroup.None)
        {
            el.Add(new XAttribute(W + "edGrp", FormatRangePermissionGroup(editorGroup)));
        }

        return el;
    }

    public static XElement BuildPermEndElement(int id) =>
        new(W + "permEnd", new XAttribute(W + "id", id.ToString(CultureInfo.InvariantCulture)));

    private static XElement BuildPlainContentParagraph(string text, bool allowMultiLine)
    {
        string clean = OoxmlXmlSecurity.StripInvalidXmlChars(text ?? string.Empty);
        var p = new XElement(W + "p");
        if (allowMultiLine && clean.Contains('\n'))
        {
            string[] lines = clean.Replace("\r\n", "\n", StringComparison.Ordinal).Replace('\r', '\n').Split('\n');
            for (int i = 0; i < lines.Length; i++)
            {
                if (i > 0) p.Add(new XElement(W + "r", new XElement(W + "br")));
                var t = new XElement(W + "t", lines[i]);
                if (lines[i].Length > 0 && (char.IsWhiteSpace(lines[i][0]) || char.IsWhiteSpace(lines[i][^1])))
                {
                    t.Add(new XAttribute(XNamespace.Xml + "space", "preserve"));
                }

                p.Add(new XElement(W + "r", t));
            }
        }
        else
        {
            var t = new XElement(W + "t", clean);
            if (clean.Length > 0 && (char.IsWhiteSpace(clean[0]) || char.IsWhiteSpace(clean[^1])))
            {
                t.Add(new XAttribute(XNamespace.Xml + "space", "preserve"));
            }

            p.Add(new XElement(W + "r", t));
        }

        return p;
    }

    internal static string NormalizeHex4(string? raw, string fallback)
    {
        if (string.IsNullOrWhiteSpace(raw)) return fallback;
        string trimmed = raw.Trim();
        if (uint.TryParse(trimmed, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out uint code) && code <= 0xFFFF)
        {
            return code.ToString("X4", CultureInfo.InvariantCulture);
        }

        return fallback;
    }

    internal static string HexCodePointToString(string hex)
    {
        if (int.TryParse(hex, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out int cp) && cp is > 0 and <= 0xFFFF)
        {
            return ((char)cp).ToString();
        }

        return "\u2610";
    }
}
