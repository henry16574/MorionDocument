using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Xml.Linq;
using Morion.Document.Word;

namespace Morion.Document.Templates;

public sealed partial class WordTemplateEditor
{
    private static readonly XNamespace W14 = "http://schemas.microsoft.com/office/word/2010/wordml";

    /// <summary>
    /// Updates the value of every Word Structured Document Tag content control (<c>w:sdt</c>) whose
    /// <c>w:tag</c> or <c>w:alias</c> matches <paramref name="tagOrAlias"/>, synchronizing checkbox,
    /// date picker, drop-down/combo box metadata, and any bound <c>CustomXmlPart</c> node.
    /// </summary>
    public WordTemplateEditor SetContentControlValue(string tagOrAlias, string value)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(tagOrAlias);
        ArgumentNullException.ThrowIfNull(value);

        string target = tagOrAlias.Trim();
        int updated = 0;

        foreach (XDocument doc in GetTextTargetDocuments())
        {
            foreach (XElement sdt in doc.Descendants(W_sdt))
            {
                XElement? sdtPr = sdt.Element(W + "sdtPr");
                if (sdtPr is null) continue;

                string? tag = (string?)sdtPr.Element(W + "tag")?.Attribute(W + "val");
                string? alias = (string?)sdtPr.Element(W + "alias")?.Attribute(W + "val");
                if (!string.Equals(tag, target, StringComparison.OrdinalIgnoreCase) &&
                    !string.Equals(alias, target, StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                UpdateSingleContentControl(sdt, sdtPr, value);
                updated++;
            }
        }

        if (updated == 0)
        {
            throw new InvalidOperationException($"No content control matching tag or alias '{tagOrAlias}' was found.");
        }

        return this;
    }

    /// <summary>
    /// Sets the checked state of a <c>w14:checkbox</c> content control matching <paramref name="tagOrAlias"/>.
    /// </summary>
    public WordTemplateEditor SetContentControlChecked(string tagOrAlias, bool isChecked) =>
        SetContentControlValue(tagOrAlias, isChecked ? "true" : "false");

    private void UpdateSingleContentControl(XElement sdt, XElement sdtPr, string value)
    {
        sdtPr.Element(W + "showingPlcHdr")?.Remove();
        XElement? sdtContent = sdt.Element(W_sdtContent);
        if (sdtContent is null)
        {
            sdtContent = new XElement(W_sdtContent);
            sdt.Add(sdtContent);
        }

        XElement? checkboxEl = sdtPr.Elements().FirstOrDefault(e => e.Name.LocalName == "checkbox");
        if (checkboxEl is not null)
        {
            bool isChecked = ParseBoolToken(value);
            XElement? checkedEl = checkboxEl.Elements().FirstOrDefault(e => e.Name.LocalName == "checked");
            if (checkedEl is not null)
            {
                checkedEl.SetAttributeValue(W14 + "val", isChecked ? "1" : "0");
            }
            else
            {
                checkboxEl.AddFirst(new XElement(W14 + "checked", new XAttribute(W14 + "val", isChecked ? "1" : "0")));
            }

            string checkedHex = ReadLocalAttrValue(checkboxEl.Elements().FirstOrDefault(e => e.Name.LocalName == "checkedState"), "val") ?? "2612";
            string uncheckedHex = ReadLocalAttrValue(checkboxEl.Elements().FirstOrDefault(e => e.Name.LocalName == "uncheckedState"), "val") ?? "2610";
            string glyph = WordOoxmlParityXmlWriter.HexCodePointToString(isChecked ? checkedHex : uncheckedHex);
            ReplaceFirstTextInSdtContent(sdtContent, glyph);
            TryUpdateBoundCustomXml(sdtPr, isChecked ? "true" : "false");
            return;
        }

        string displayValue = value;
        XElement? dateEl = sdtPr.Element(W + "date");
        if (dateEl is not null &&
            DateTimeOffset.TryParse(value, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out DateTimeOffset dto))
        {
            dateEl.SetAttributeValue(W + "fullDate", dto.UtcDateTime.ToString("yyyy-MM-ddTHH:mm:ssZ", CultureInfo.InvariantCulture));
            string? fmt = (string?)dateEl.Element(W + "dateFormat")?.Attribute(W + "val");
            if (!string.IsNullOrWhiteSpace(fmt) && !value.Contains('/', StringComparison.Ordinal) && value.Contains('T', StringComparison.Ordinal))
            {
                displayValue = dto.UtcDateTime.ToString(fmt, CultureInfo.InvariantCulture);
            }
        }

        XElement? listEl = sdtPr.Element(W + "dropDownList") ?? sdtPr.Element(W + "comboBox");
        if (listEl is not null)
        {
            string safeVal = OoxmlXmlSecurity.StripInvalidXmlChars(value);
            listEl.SetAttributeValue(W + "lastValue", safeVal);
            foreach (XElement item in listEl.Elements(W + "listItem"))
            {
                if (string.Equals((string?)item.Attribute(W + "value"), value, StringComparison.Ordinal))
                {
                    displayValue = (string?)item.Attribute(W + "displayText") ?? value;
                    break;
                }
            }
        }

        ReplaceSdtContentText(sdtContent, displayValue);
        TryUpdateBoundCustomXml(sdtPr, value);
    }

    private static void ReplaceFirstTextInSdtContent(XElement sdtContent, string glyph)
    {
        XElement? firstT = sdtContent.Descendants(W_t).FirstOrDefault();
        if (firstT is not null)
        {
            TemplateXmlHelpers.SetTextPreservingWhitespace(firstT, glyph);
            return;
        }

        ReplaceSdtContentText(sdtContent, glyph);
    }

    private static void ReplaceSdtContentText(XElement sdtContent, string text)
    {
        string safe = OoxmlXmlSecurity.StripInvalidXmlChars(text);
        XElement? firstP = sdtContent.Element(W_p) ?? sdtContent.Element(W_tc)?.Element(W_p);
        if (firstP is not null)
        {
            XElement? parent = firstP.Parent;
            if (parent is not null)
            {
                foreach (XElement extraP in parent.Elements(W_p).Skip(1).ToList())
                {
                    extraP.Remove();
                }
            }

            XElement? firstRun = firstP.Element(W_r);
            XElement? templateRPr = firstRun?.Element(W_rPr);
            foreach (XElement child in firstP.Elements().Where(e => e.Name != W_pPr).ToList())
            {
                child.Remove();
            }

            var newRun = new XElement(W_r);
            if (templateRPr is not null) newRun.Add(new XElement(templateRPr));
            var t = new XElement(W_t);
            TemplateXmlHelpers.SetTextPreservingWhitespace(t, safe);
            newRun.Add(t);
            firstP.Add(newRun);
            return;
        }

        // Inline SDT containing direct <w:r> elements
        XElement? inlineRun = sdtContent.Element(W_r);
        XElement? inlineRPr = inlineRun?.Element(W_rPr);
        sdtContent.RemoveNodes();
        var r = new XElement(W_r);
        if (inlineRPr is not null) r.Add(new XElement(inlineRPr));
        var inlineT = new XElement(W_t);
        TemplateXmlHelpers.SetTextPreservingWhitespace(inlineT, safe);
        r.Add(inlineT);
        sdtContent.Add(r);
    }

    private void TryUpdateBoundCustomXml(XElement sdtPr, string value)
    {
        XElement? binding = sdtPr.Element(W + "dataBinding");
        if (binding is null) return;

        string? storeItemId = (string?)binding.Attribute(W + "storeItemID");
        string? xpath = (string?)binding.Attribute(W + "xpath");
        if (string.IsNullOrWhiteSpace(storeItemId) || string.IsNullOrWhiteSpace(xpath)) return;

        string targetId = WordContentControlModel.NormalizeStoreItemId(storeItemId);
        string? matchingItemPath = FindCustomXmlPartByStoreItemId(targetId);
        if (matchingItemPath is null || !_package.XmlParts.TryGetValue(matchingItemPath, out XDocument? itemDoc) || itemDoc.Root is null)
        {
            return;
        }

        string[] segments = xpath.Split('/', StringSplitOptions.RemoveEmptyEntries);
        if (segments.Length == 0) return;

        XElement? current = itemDoc.Root;
        int startIdx = 0;
        if (MatchesXPathSegment(current.Name.LocalName, segments[0]))
        {
            startIdx = 1;
        }

        for (int i = startIdx; i < segments.Length; i++)
        {
            string seg = segments[i];
            if (seg.StartsWith('@'))
            {
                string attrLocal = StripPrefixAndPredicate(seg[1..]);
                XAttribute? attr = current.Attributes().FirstOrDefault(a => string.Equals(a.Name.LocalName, attrLocal, StringComparison.Ordinal));
                if (attr is not null)
                {
                    attr.Value = OoxmlXmlSecurity.StripInvalidXmlChars(value);
                }

                return;
            }

            (string localName, int oneBasedIdx) = ParseXPathSegment(seg);
            XElement? next = current.Elements()
                .Where(e => string.Equals(e.Name.LocalName, localName, StringComparison.Ordinal))
                .Skip(Math.Max(0, oneBasedIdx - 1))
                .FirstOrDefault();
            if (next is null) return;
            current = next;
        }

        current.Value = OoxmlXmlSecurity.StripInvalidXmlChars(value);
    }

    private string? FindCustomXmlPartByStoreItemId(string normalizedStoreItemId)
    {
        foreach (KeyValuePair<string, XDocument> kvp in _package.XmlParts)
        {
            if (!kvp.Key.StartsWith("customXml/", StringComparison.OrdinalIgnoreCase) ||
                kvp.Key.Contains("/_rels/", StringComparison.OrdinalIgnoreCase) ||
                kvp.Value.Root is null)
            {
                continue;
            }

            string relsPath = TemplatePackage.BuildRelsPath(kvp.Key);
            if (!_package.XmlParts.TryGetValue(relsPath, out XDocument? itemRels) || itemRels.Root is null)
            {
                continue;
            }

            string dir = OoxmlPackageValidator.ResolveSourceDirectoryForRels(relsPath);
            foreach (XElement rel in itemRels.Root.Elements())
            {
                if (rel.Name.LocalName != "Relationship") continue;
                string? relType = (string?)rel.Attribute("Type");
                string? target = (string?)rel.Attribute("Target");
                if (relType is null || target is null || !relType.EndsWith("/customXmlProps", StringComparison.OrdinalIgnoreCase)) continue;

                string propsPath = OoxmlPackageValidator.ResolveTargetPath(dir, target);
                if (_package.XmlParts.TryGetValue(propsPath, out XDocument? propsDoc) && propsDoc.Root is not null)
                {
                    string? itemId = ReadLocalAttrValue(propsDoc.Root, "itemID");
                    if (!string.IsNullOrWhiteSpace(itemId) &&
                        string.Equals(WordContentControlModel.NormalizeStoreItemId(itemId), normalizedStoreItemId, StringComparison.OrdinalIgnoreCase))
                    {
                        return kvp.Key;
                    }
                }
            }
        }

        return null;
    }

    private WordTemplateEditor SetSectionBannerCore(
        bool isHeader,
        int? sectionIndex,
        WordHeaderFooterType type,
        Func<WordParagraphBuilder> buildParagraph)
    {
        if (!Enum.IsDefined(type))
        {
            throw new ArgumentOutOfRangeException(nameof(type), type, "Unsupported header/footer type.");
        }

        List<XElement> allSections = GetAllSectionsInOrder();
        if (allSections.Count == 0)
        {
            XElement body = GetBodyElement();
            var createdSectPr = new XElement(W_sectPr);
            body.Add(createdSectPr);
            allSections.Add(createdSectPr);
        }

        List<XElement> targetSections;
        if (sectionIndex.HasValue)
        {
            if ((uint)sectionIndex.Value >= (uint)allSections.Count)
            {
                throw new ArgumentOutOfRangeException(
                    nameof(sectionIndex),
                    sectionIndex.Value,
                    string.Create(CultureInfo.InvariantCulture, $"Section index {sectionIndex.Value} is out of range (section count: {allSections.Count})."));
            }

            targetSections = [allSections[sectionIndex.Value]];
        }
        else
        {
            targetSections = allSections;
        }

        string xmlTypeVal = type switch
        {
            WordHeaderFooterType.First => "first",
            WordHeaderFooterType.Even => "even",
            _ => "default"
        };
        XName refName = isHeader ? (W + "headerReference") : (W + "footerReference");
        XName rootName = isHeader ? (W + "hdr") : (W + "ftr");
        string contentType = isHeader ? HeaderContentType : FooterContentType;
        string relType = isHeader ? RelHeader : RelFooter;
        string partPrefix = isHeader ? "word/header" : "word/footer";

        string targetPartPath = ResolveOrAllocateBannerPartPath(
            allSections, targetSections, sectionIndex.HasValue, refName, xmlTypeVal, partPrefix);

        if (!_package.XmlParts.TryGetValue(targetPartPath, out XDocument? bannerDoc) || bannerDoc.Root is null)
        {
            bannerDoc = new XDocument(
                new XDeclaration("1.0", "utf-8", "yes"),
                new XElement(rootName,
                    new XAttribute(XNamespace.Xmlns + "w", W.NamespaceName),
                    new XAttribute(XNamespace.Xmlns + "r", R.NamespaceName)));
            _package.XmlParts[targetPartPath] = bannerDoc;
        }

        EnsureNamespaceAttr(bannerDoc.Root!, "r", R.NamespaceName);
        _package.SetOverrideContentType(targetPartPath, contentType);
        string relTarget = TemplatePackage.BuildRelativeTarget("word", targetPartPath);
        string rid = EnsureDocumentRelationship(relType, relTarget);

        // Remove all non-visual content elements (including orphan tables, SDTs, and stale paragraphs).
        foreach (XElement child in bannerDoc.Root!.Elements().ToList())
        {
            if (isHeader && child.Name == W_p && IsHeaderVisualParagraph(child))
            {
                continue;
            }

            child.Remove();
        }

        var tempDoc = new WordDocumentBuilder();
        WordParagraphBuilder para = buildParagraph();
        WordBuildContext ctx = CreateTemplateBuildContext(targetPartPath, tempDoc);
        XElement newPara = WordXmlWriter.BuildParagraphElement(para, tempDoc, ctx: ctx);
        bannerDoc.Root!.Add(newPara);
        WordAdvancedXmlWriter.FlushToTemplatePackage(ctx);

        foreach (XElement sectPr in targetSections)
        {
            UpsertSectionBannerReference(sectPr, refName, xmlTypeVal, rid);
            if (type == WordHeaderFooterType.First && sectPr.Element(W + "titlePg") is null)
            {
                TemplateXmlHelpers.InsertElementInSchemaOrder(sectPr, new XElement(W + "titlePg"), SectPrChildOrder);
            }
        }

        if (type == WordHeaderFooterType.Even)
        {
            EnsureEvenAndOddHeadersInSettings();
        }

        return this;
    }

    private List<XElement> GetAllSectionsInOrder()
    {
        var sections = new List<XElement>();
        XElement body = GetBodyElement();
        foreach (XElement child in body.Elements())
        {
            if (child.Name == W_p)
            {
                XElement? pSectPr = child.Element(W_pPr)?.Element(W_sectPr);
                if (pSectPr is not null) sections.Add(pSectPr);
            }
            else if (child.Name == W_sectPr)
            {
                sections.Add(child);
            }
        }

        return sections;
    }

    private string ResolveOrAllocateBannerPartPath(
        List<XElement> allSections,
        List<XElement> targetSections,
        bool isSpecificSection,
        XName refName,
        string xmlTypeVal,
        string partPrefix)
    {
        string? existingOnTarget = ResolveBannerPartOnSection(targetSections[0], refName, xmlTypeVal);
        if (!string.IsNullOrEmpty(existingOnTarget))
        {
            if (!isSpecificSection)
            {
                return existingOnTarget;
            }

            bool sharedWithOtherSection = false;
            foreach (XElement other in allSections)
            {
                if (ReferenceEquals(other, targetSections[0])) continue;
                foreach (XElement otherRef in other.Elements(refName))
                {
                    string? otherPath = ResolvePartFromRid((string?)otherRef.Attribute(R + "id"));
                    if (string.Equals(otherPath, existingOnTarget, StringComparison.OrdinalIgnoreCase))
                    {
                        sharedWithOtherSection = true;
                        break;
                    }
                }

                if (sharedWithOtherSection) break;
            }

            if (!sharedWithOtherSection)
            {
                return existingOnTarget;
            }
        }

        int nextNum = FindNextBannerPartNumber(partPrefix);
        return string.Create(CultureInfo.InvariantCulture, $"{partPrefix}{nextNum}.xml");
    }

    private string? ResolveBannerPartOnSection(XElement sectPr, XName refName, string xmlTypeVal)
    {
        foreach (XElement refEl in sectPr.Elements(refName))
        {
            string typeAttr = (string?)refEl.Attribute(W_type) ?? "default";
            if (!string.Equals(typeAttr, xmlTypeVal, StringComparison.OrdinalIgnoreCase)) continue;
            string? path = ResolvePartFromRid((string?)refEl.Attribute(R + "id"));
            if (!string.IsNullOrEmpty(path)) return path;
        }

        return null;
    }

    private string? ResolvePartFromRid(string? rid)
    {
        if (string.IsNullOrEmpty(rid)) return null;
        if (!_package.XmlParts.TryGetValue(TemplatePackage.BuildRelsPath(MainPartPath), out XDocument? rels) || rels.Root is null)
        {
            return null;
        }

        string? target = (string?)rels.Root.Elements()
            .FirstOrDefault(e => e.Name.LocalName == "Relationship" &&
                                 string.Equals((string?)e.Attribute("Id"), rid, StringComparison.Ordinal))
            ?.Attribute("Target");
        return string.IsNullOrEmpty(target) ? null : OoxmlPackageValidator.ResolveTargetPath("word", target);
    }

    private int FindNextBannerPartNumber(string partPrefix)
    {
        int max = 0;
        foreach (string key in _package.XmlParts.Keys)
        {
            if (key.StartsWith(partPrefix, StringComparison.OrdinalIgnoreCase) &&
                key.EndsWith(".xml", StringComparison.OrdinalIgnoreCase))
            {
                ReadOnlySpan<char> mid = key.AsSpan(partPrefix.Length, key.Length - partPrefix.Length - 4);
                if (int.TryParse(mid, NumberStyles.Integer, CultureInfo.InvariantCulture, out int num) && num > max)
                {
                    max = num;
                }
            }
        }

        return max + 1;
    }

    private static void UpsertSectionBannerReference(XElement sectPr, XName refName, string xmlTypeVal, string rid)
    {
        XElement? existing = sectPr.Elements(refName).FirstOrDefault(e =>
        {
            string t = (string?)e.Attribute(W_type) ?? "default";
            return string.Equals(t, xmlTypeVal, StringComparison.OrdinalIgnoreCase);
        });

        if (existing is not null)
        {
            existing.SetAttributeValue(W_type, xmlTypeVal);
            existing.SetAttributeValue(R + "id", rid);
        }
        else
        {
            TemplateXmlHelpers.InsertElementInSchemaOrder(
                sectPr,
                new XElement(refName, new XAttribute(W_type, xmlTypeVal), new XAttribute(R + "id", rid)),
                SectPrChildOrder);
        }
    }

    private void EnsureEvenAndOddHeadersInSettings()
    {
        const string settingsPart = "word/settings.xml";
        if (_package.XmlParts.TryGetValue(settingsPart, out XDocument? settingsDoc) && settingsDoc.Root is not null)
        {
            if (settingsDoc.Root.Element(W + "evenAndOddHeaders") is null)
            {
                TemplateXmlHelpers.InsertElementInSchemaOrder(settingsDoc.Root, new XElement(W + "evenAndOddHeaders"), SettingsChildOrder);
            }
        }
        else
        {
            _package.XmlParts[settingsPart] = new XDocument(new XDeclaration("1.0", "utf-8", "yes"),
                new XElement(W + "settings", new XAttribute(XNamespace.Xmlns + "w", W.NamespaceName), new XElement(W + "evenAndOddHeaders")));
        }

        _package.SetOverrideContentType(settingsPart, SettingsContentType);
        EnsureDocumentRelationship(RelSettings, "settings.xml");
    }

    private static bool ParseBoolToken(string value)
    {
        string trimmed = value.Trim();
        return string.Equals(trimmed, "1", StringComparison.Ordinal) ||
               string.Equals(trimmed, "true", StringComparison.OrdinalIgnoreCase) ||
               string.Equals(trimmed, "yes", StringComparison.OrdinalIgnoreCase) ||
               string.Equals(trimmed, "checked", StringComparison.OrdinalIgnoreCase);
    }

    private static string? ReadLocalAttrValue(XElement? el, string localName)
    {
        if (el is null) return null;
        foreach (XAttribute attr in el.Attributes())
        {
            if (attr.Name.LocalName == localName) return attr.Value;
        }

        return null;
    }

    private static bool MatchesXPathSegment(string localName, string segment) =>
        string.Equals(localName, StripPrefixAndPredicate(segment), StringComparison.Ordinal);

    private static string StripPrefixAndPredicate(string segment)
    {
        int bracket = segment.IndexOf('[');
        string noPred = bracket >= 0 ? segment[..bracket] : segment;
        int colon = noPred.IndexOf(':');
        return colon >= 0 ? noPred[(colon + 1)..] : noPred;
    }

    private static (string LocalName, int OneBasedIndex) ParseXPathSegment(string segment)
    {
        int idx = 1;
        int bracket = segment.IndexOf('[');
        if (bracket >= 0)
        {
            int close = segment.IndexOf(']', bracket + 1);
            if (close > bracket + 1 &&
                int.TryParse(segment.AsSpan(bracket + 1, close - bracket - 1), NumberStyles.Integer, CultureInfo.InvariantCulture, out int parsed) &&
                parsed >= 1)
            {
                idx = parsed;
            }
        }

        return (StripPrefixAndPredicate(segment), idx);
    }
}
