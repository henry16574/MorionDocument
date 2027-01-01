using System;
using System.Collections.Generic;
using System.Globalization;
using System.Xml.Linq;

namespace Morion.Document.Word;

internal static partial class WordCompanionPartsXmlWriter
{
    public static bool NeedsSettingsPart(WordBuildContext ctx)
    {
        WordDocumentBuilder doc = ctx.Document;
        return ctx.NeedsUpdateFields ||
               doc.HasBackground ||
               doc.DocumentProtection is not null ||
               ctx.HasEvenAndOddHeaders ||
               doc.EvenAndOddHeadersEnabled ||
               doc.MailMergeOptions is not null ||
               doc.MailMergeRecipients.Count > 0 ||
               doc.EmbeddedFonts.Count > 0 ||
               doc.DocumentFootnoteProperties is not null ||
               doc.DocumentEndnoteProperties is not null ||
               doc.DocumentSettingsOptions is { HasAnySetting: true };
    }

    public static XDocument BuildFullSettingsXml(WordBuildContext ctx)
    {
        WordDocumentBuilder doc = ctx.Document;
        WordDocumentSettingsOptions? settings = doc.DocumentSettingsOptions;
        bool hasBackground = doc.HasBackground;
        bool hasEvenAndOdd = ctx.HasEvenAndOddHeaders || doc.EvenAndOddHeadersEnabled;
        bool hasRecipients = doc.MailMergeRecipients.Count > 0;
        bool hasMailMerge = doc.MailMergeOptions is not null || hasRecipients;
        bool needsRelNs = (doc.MailMergeOptions is not null && !string.IsNullOrWhiteSpace(doc.MailMergeOptions.DataSourceUri)) || hasRecipients;

        var root = new XElement(W + "settings", new XAttribute(XNamespace.Xmlns + "w", W.NamespaceName));
        if (needsRelNs)
        {
            root.Add(new XAttribute(XNamespace.Xmlns + "r", R.NamespaceName));
        }

        // Exact ECMA-376 / Open XML SDK 3.5.1 CT_Settings child sequence:
        if (settings?.WriteProtection is { } wp)
        {
            root.Add(BuildWriteProtectionElement(wp));
        }

        if (settings?.View is { } view)
        {
            root.Add(new XElement(W + "view", new XAttribute(W + "val", FormatDocumentView(view))));
        }

        if (settings is not null && (settings.ZoomPercent.HasValue || settings.ZoomPreset.HasValue))
        {
            var zoomEl = new XElement(W + "zoom");
            if (settings.ZoomPreset.HasValue && settings.ZoomPreset.Value != WordZoomPreset.None)
            {
                zoomEl.Add(new XAttribute(W + "val", FormatZoomPreset(settings.ZoomPreset.Value)));
            }

            int pct = Math.Clamp(settings.ZoomPercent ?? 100, 10, 500);
            zoomEl.Add(new XAttribute(W + "percent", pct.ToString(CultureInfo.InvariantCulture)));
            root.Add(zoomEl);
        }

        if (hasBackground)
        {
            root.Add(new XElement(W + "displayBackgroundShape"));
        }

        bool embedTtf = settings?.EmbedTrueTypeFonts == true || doc.EmbeddedFonts.Count > 0;
        if (embedTtf)
        {
            root.Add(new XElement(W + "embedTrueTypeFonts"));
        }

        bool saveSubsets = settings?.SaveSubsetFonts == true;
        if (!saveSubsets)
        {
            for (int i = 0; i < doc.EmbeddedFonts.Count; i++)
            {
                if (doc.EmbeddedFonts[i].Subsetted)
                {
                    saveSubsets = true;
                    break;
                }
            }
        }

        if (saveSubsets)
        {
            root.Add(new XElement(W + "saveSubsetFonts"));
        }

        if (settings?.MirrorMargins == true)
        {
            root.Add(new XElement(W + "mirrorMargins"));
        }

        if (settings is not null && (settings.SpellingProofState.HasValue || settings.GrammarProofState.HasValue))
        {
            var proofEl = new XElement(W + "proofState");
            if (settings.SpellingProofState.HasValue)
            {
                proofEl.Add(new XAttribute(W + "spelling", FormatProofState(settings.SpellingProofState.Value)));
            }

            if (settings.GrammarProofState.HasValue)
            {
                proofEl.Add(new XAttribute(W + "grammar", FormatProofState(settings.GrammarProofState.Value)));
            }

            root.Add(proofEl);
        }

        if (hasMailMerge)
        {
            WordMailMergeOptions mmOpts = doc.MailMergeOptions ?? new WordMailMergeOptions();
            XElement mmEl = WordExtendedParityXmlWriter.BuildMailMergeElement(mmOpts, ctx);
            if (hasRecipients)
            {
                string recipRid = EmitMailMergeRecipientDataPart(ctx);
                mmEl.Add(new XElement(W + "odso",
                    new XElement(W + "recipientData", new XAttribute(R + "id", recipRid))));
            }

            root.Add(mmEl);
        }

        if (settings?.TrackRevisions == true)
        {
            root.Add(new XElement(W + "trackRevisions"));
        }

        if (doc.DocumentProtection is { } protection)
        {
            root.Add(WordOoxmlParityXmlWriter.BuildDocumentProtectionElement(protection));
        }

        if (settings?.DefaultTabStopPt is { } tabStopPt && double.IsFinite(tabStopPt) && tabStopPt > 0.0)
        {
            root.Add(new XElement(W + "defaultTabStop",
                new XAttribute(W + "val", OoxmlUnits.PointsToTwips(Math.Min(tabStopPt, 100_000_000.0)).ToString(CultureInfo.InvariantCulture))));
        }

        if (settings?.HyphenationZonePt is { } hyphPt && double.IsFinite(hyphPt) && hyphPt >= 0.0)
        {
            root.Add(new XElement(W + "hyphenationZone",
                new XAttribute(W + "val", OoxmlUnits.PointsToTwips(Math.Min(hyphPt, 100_000_000.0)).ToString(CultureInfo.InvariantCulture))));
        }

        if (hasEvenAndOdd)
        {
            root.Add(new XElement(W + "evenAndOddHeaders"));
        }

        if (settings?.BookFoldPrinting == true)
        {
            root.Add(new XElement(W + "bookFoldPrinting"));
        }

        if (settings?.CharacterSpacingControl is { } csc)
        {
            root.Add(new XElement(W + "characterSpacingControl",
                new XAttribute(W + "val", FormatCharacterSpacingControl(csc))));
        }

        if (ctx.NeedsUpdateFields || settings?.UpdateFields.HasValue == true)
        {
            bool update = settings?.UpdateFields ?? ctx.NeedsUpdateFields;
            root.Add(new XElement(W + "updateFields", new XAttribute(W + "val", update ? "true" : "false")));
        }

        if (doc.DocumentFootnoteProperties is { } fnPr)
        {
            root.Add(WordExtendedParityXmlWriter.BuildNotePropertiesElement(fnPr, isEndnote: false, forSettings: true));
        }

        if (doc.DocumentEndnoteProperties is { } enPr)
        {
            root.Add(WordExtendedParityXmlWriter.BuildNotePropertiesElement(enPr, isEndnote: true, forSettings: true));
        }

        if (settings is { CompatibilitySettings.Count: > 0 })
        {
            var compatEl = new XElement(W + "compat");
            for (int i = 0; i < settings.CompatibilitySettings.Count; i++)
            {
                WordCompatibilitySetting cs = settings.CompatibilitySettings[i];
                compatEl.Add(new XElement(W + "compatSetting",
                    new XAttribute(W + "name", OoxmlXmlSecurity.StripInvalidXmlChars(cs.Name)),
                    new XAttribute(W + "uri", OoxmlXmlSecurity.StripInvalidXmlChars(cs.Uri)),
                    new XAttribute(W + "val", OoxmlXmlSecurity.StripInvalidXmlChars(cs.Value))));
            }

            root.Add(compatEl);
        }

        if (settings is { DocumentVariables.Count: > 0 })
        {
            var docVarsEl = new XElement(W + "docVars");
            foreach (KeyValuePair<string, string> kvp in settings.DocumentVariables)
            {
                docVarsEl.Add(new XElement(W + "docVar",
                    new XAttribute(W + "name", OoxmlXmlSecurity.StripInvalidXmlChars(kvp.Key)),
                    new XAttribute(W + "val", OoxmlXmlSecurity.StripInvalidXmlChars(kvp.Value))));
            }

            root.Add(docVarsEl);
        }

        if (!string.IsNullOrEmpty(settings?.DecimalSymbol))
        {
            root.Add(new XElement(W + "decimalSymbol",
                new XAttribute(W + "val", OoxmlXmlSecurity.StripInvalidXmlChars(settings.DecimalSymbol))));
        }

        if (!string.IsNullOrEmpty(settings?.ListSeparator))
        {
            root.Add(new XElement(W + "listSeparator",
                new XAttribute(W + "val", OoxmlXmlSecurity.StripInvalidXmlChars(settings.ListSeparator))));
        }

        return new XDocument(new XDeclaration("1.0", "utf-8", "yes"), root);
    }

    private static XElement BuildWriteProtectionElement(WordWriteProtectionOptions wp)
    {
        var el = new XElement(W + "writeProtection");
        if (wp.Recommended)
        {
            el.Add(new XAttribute(W + "recommended", "1"));
        }

        if (!string.IsNullOrEmpty(wp.Password))
        {
            OoxmlProtectionHash hash = OoxmlProtectionCrypto.ComputePasswordHash(
                wp.Password,
                wp.SpinCount,
                wp.Salt is { Length: > 0 } ? wp.Salt : default,
                string.IsNullOrWhiteSpace(wp.AlgorithmName) ? OoxmlProtectionCrypto.DefaultAlgorithmName : wp.AlgorithmName);
            el.Add(
                new XAttribute(W + "algorithmName", hash.AlgorithmName),
                new XAttribute(W + "hashValue", hash.HashValue),
                new XAttribute(W + "saltValue", hash.SaltValue),
                new XAttribute(W + "spinCount", hash.SpinCount.ToString(CultureInfo.InvariantCulture)));
        }

        return el;
    }

    internal static string FormatLineNumberRestart(WordLineNumberRestart restart) => restart switch
    {
        WordLineNumberRestart.NewSection => "newSection",
        WordLineNumberRestart.Continuous => "continuous",
        _ => "newPage"
    };

    internal static string FormatDocumentView(WordDocumentViewKind view) => view switch
    {
        WordDocumentViewKind.Print => "print",
        WordDocumentViewKind.Outline => "outline",
        WordDocumentViewKind.MasterPages => "masterPages",
        WordDocumentViewKind.Normal => "normal",
        WordDocumentViewKind.Web => "web",
        _ => "none"
    };

    internal static string FormatZoomPreset(WordZoomPreset preset) => preset switch
    {
        WordZoomPreset.FullPage => "fullPage",
        WordZoomPreset.BestFit => "bestFit",
        WordZoomPreset.TextFit => "textFit",
        _ => "none"
    };

    internal static string FormatProofState(WordProofingState state) =>
        state == WordProofingState.Dirty ? "dirty" : "clean";

    internal static string FormatCharacterSpacingControl(WordCharacterSpacingControl control) => control switch
    {
        WordCharacterSpacingControl.CompressPunctuation => "compressPunctuation",
        WordCharacterSpacingControl.CompressPunctuationAndJapaneseKana => "compressPunctuationAndJapaneseKana",
        _ => "doNotCompress"
    };

    internal static string FormatVerticalTextAlignment(WordParagraphVerticalTextAlignment align) => align switch
    {
        WordParagraphVerticalTextAlignment.Top => "top",
        WordParagraphVerticalTextAlignment.Center => "center",
        WordParagraphVerticalTextAlignment.Baseline => "baseline",
        WordParagraphVerticalTextAlignment.Bottom => "bottom",
        _ => "auto"
    };

    internal static string FormatEmphasisMark(WordEmphasisMark mark) => mark switch
    {
        WordEmphasisMark.Dot => "dot",
        WordEmphasisMark.Comma => "comma",
        WordEmphasisMark.Circle => "circle",
        WordEmphasisMark.UnderDot => "underDot",
        _ => "none"
    };

    internal static string FormatCellTextDirection(WordTableCellTextDirection dir) => dir switch
    {
        WordTableCellTextDirection.TopToBottomRightToLeft => "tbRl",
        WordTableCellTextDirection.BottomToTopLeftToRight => "btLr",
        WordTableCellTextDirection.LeftToRightTopToBottomRotated => "lrTbV",
        WordTableCellTextDirection.TopToBottomRightToLeftRotated => "tbRlV",
        WordTableCellTextDirection.TopToBottomLeftToRightRotated => "tbLrV",
        _ => "lrTb"
    };

    internal static void AddToggleElement(XElement parent, XName name, bool? value)
    {
        if (!value.HasValue) return;
        parent.Add(value.Value ? new XElement(name) : new XElement(name, new XAttribute(W + "val", "0")));
    }

    internal static void WriteToggleElementUtf8(ref PooledUtf8XmlWriter w, ReadOnlySpan<byte> localName, bool? value)
    {
        if (!value.HasValue) return;
        w.WriteRaw("<w:"u8);
        w.WriteRaw(localName);
        w.WriteRaw(value.Value ? "/>"u8 : " w:val=\"0\"/>"u8);
    }
}
