using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using Morion.Document.Pdf.Fonts;

namespace Morion.Document.Pdf;

/// <summary>
/// Fills interactive PDF AcroForm documents in either lossless editable incremental-update mode
/// (matching classic xref or /Type /XRef stream format) or static flattened PDF 1.7 / 2.0 mode.
/// </summary>
public static partial class PdfAcroFormFiller
{
    /// <summary>Performs the fill operation.</summary>
    public static byte[] Fill(
        byte[] sourcePdfBytes,
        IReadOnlyDictionary<string, string?> fieldValues,
        PdfFormFillOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(sourcePdfBytes);
        ArgumentNullException.ThrowIfNull(fieldValues);
        PdfFormFillOptions opts = options ?? new PdfFormFillOptions();

        using PdfReaderDocument doc = PdfReaderDocument.Open(sourcePdfBytes, new PdfReadOptions(opts.Password));
        IReadOnlyList<PdfFormFieldDefinition> fields = PdfAcroFormParser.Parse(doc);

        if (opts.Flatten)
        {
            return FillFlattened(doc, fields, fieldValues, opts);
        }

        if (doc.IsEncrypted)
        {
            throw new NotSupportedException(
                "Incremental editable AcroForm updates cannot be appended to an encrypted PDF without re-encrypting. Set Flatten = true to output a decrypted static PDF.");
        }

        return FillIncremental(doc, fields, fieldValues, opts);
    }

    /// <summary>Performs the fill operation.</summary>
    public static byte[] Fill(
        string inputPath,
        IReadOnlyDictionary<string, string?> fieldValues,
        PdfFormFillOptions? options = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(inputPath);
        return Fill(File.ReadAllBytes(inputPath), fieldValues, options);
    }

    /// <summary>Performs the fill operation.</summary>
    public static byte[] Fill(
        Stream stream,
        IReadOnlyDictionary<string, string?> fieldValues,
        PdfFormFillOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(stream);
        using var ms = new MemoryStream();
        stream.CopyTo(ms);
        return Fill(ms.ToArray(), fieldValues, options);
    }

    /// <summary>Performs the fill to file operation.</summary>
    public static void FillToFile(
        string inputPath,
        string outputPath,
        IReadOnlyDictionary<string, string?> fieldValues,
        PdfFormFillOptions? options = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(inputPath);
        ArgumentException.ThrowIfNullOrWhiteSpace(outputPath);
        byte[] filled = Fill(inputPath, fieldValues, options);
        string full = Path.GetFullPath(outputPath);
        string? dir = Path.GetDirectoryName(full);
        if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
        File.WriteAllBytes(full, filled);
    }

    private static byte[] FillIncremental(
        PdfReaderDocument doc,
        IReadOnlyList<PdfFormFieldDefinition> fields,
        IReadOnlyDictionary<string, string?> fieldValues,
        PdfFormFillOptions opts)
    {
        if (fields.Count == 0 || fieldValues.Count == 0 || !doc.HasValidXref || doc.LastXrefOffset <= 0)
            return (byte[])doc.SourceBytes.Clone();

        PdfEmbeddedFontManager fontMgr = PdfEmbeddedFontManager.Create(opts.EmbeddedFontBytes, opts.AutoDiscoverSystemFont);
        var matched = new List<(PdfFormFieldDefinition Field, string? NewValue)>();
        foreach (PdfFormFieldDefinition field in fields)
        {
            if (TryResolveValue(field, fieldValues, out string? val))
                matched.Add((field, val));
        }

        if (matched.Count == 0)
            return (byte[])doc.SourceBytes.Clone();

        // Pre-render appearance streams per widget rect to register any CJK/Unicode glyphs in fontMgr
        var renderedSingle = new Dictionary<int, List<(int WidgetObjNum, PdfRect Rect, string Content)>>();
        var renderedCheck = new Dictionary<int, List<(int WidgetObjNum, PdfRect Rect, string OnAp, string OffAp)>>();
        var renderedRadio = new Dictionary<int, List<(string Value, int WidgetObjNum, PdfRect Rect, string OnAp, string OffAp)>>();

        using (PdfWriterEngine.UseActiveFontManager(fontMgr))
        {
            foreach ((PdfFormFieldDefinition field, string? newVal) in matched)
            {
                if (field.Kind == PdfFormFieldKind.Checkbox)
                {
                    var widgets = new List<(int, PdfRect, string, string)>();
                    IReadOnlyList<(int WidgetObjectNumber, PdfRect Rect, int PageIndex)> targets = field.WidgetRefs.Count > 0
                        ? field.WidgetRefs
                        : [(field.FieldObjectNumber, field.Rect, field.PageIndex)];
                    foreach ((int wObj, PdfRect wRect, _) in targets)
                    {
                        PdfFormFieldDefinition sized = field with { Rect = wRect };
                        widgets.Add((wObj, wRect,
                            PdfAcroFormWriter.BuildCheckboxAppearance(sized, true),
                            PdfAcroFormWriter.BuildCheckboxAppearance(sized, false)));
                    }
                    renderedCheck[field.FieldObjectNumber] = widgets;
                }
                else if (field.Kind == PdfFormFieldKind.RadioGroup)
                {
                    var kids = new List<(string, int, PdfRect, string, string)>();
                    foreach ((string optVal, int wObj, PdfRect rect, _) in field.RadioWidgetRefs)
                    {
                        kids.Add((optVal, wObj, rect,
                            PdfAcroFormWriter.BuildRadioAppearance(field, rect, true),
                            PdfAcroFormWriter.BuildRadioAppearance(field, rect, false)));
                    }
                    renderedRadio[field.FieldObjectNumber] = kids;
                }
                else
                {
                    var widgets = new List<(int, PdfRect, string)>();
                    IReadOnlyList<(int WidgetObjectNumber, PdfRect Rect, int PageIndex)> targets = field.WidgetRefs.Count > 0
                        ? field.WidgetRefs
                        : [(field.FieldObjectNumber, field.Rect, field.PageIndex)];
                    foreach ((int wObj, PdfRect wRect, _) in targets)
                    {
                        widgets.Add((wObj, wRect, PdfAcroFormWriter.BuildFieldAppearanceContent(field with { Rect = wRect }, newVal)));
                    }
                    renderedSingle[field.FieldObjectNumber] = widgets;
                }
            }
        }

        var updates = new SortedDictionary<int, byte[]>();
        int nextId = doc.MaxObjectId + 1;
        string fontResDict = EmitUpdateFontResources(fontMgr, updates, ref nextId);

        foreach ((PdfFormFieldDefinition field, string? newVal) in matched)
        {
            if (field.FieldObjectNumber <= 0) continue;

            if (field.Kind == PdfFormFieldKind.Checkbox)
            {
                bool isChecked = PdfAcroFormWriter.IsCheckboxTruthy(newVal, field.OnStateName);
                string stateName = isChecked ? field.OnStateName : "Off";
                List<(int WidgetObjNum, PdfRect Rect, string OnAp, string OffAp)> checkWidgets = renderedCheck[field.FieldObjectNumber];

                bool parentIsWidget = false;
                foreach ((int wObj, PdfRect wRect, string onAp, string offAp) in checkWidgets)
                {
                    int onId = PdfAcroFormWriter.EmitFormXObject(wRect, onAp, fontResDict, updates, ref nextId);
                    int offId = PdfAcroFormWriter.EmitFormXObject(wRect, offAp, fontResDict, updates, ref nextId);
                    var apDict = new PdfDict(new Dictionary<string, PdfObject>(StringComparer.Ordinal)
                    {
                        ["N"] = new PdfDict(new Dictionary<string, PdfObject>(StringComparer.Ordinal)
                        {
                            [field.OnStateName] = new PdfIndirectRef(onId),
                            ["Off"] = new PdfIndirectRef(offId)
                        })
                    });

                    if (wObj == field.FieldObjectNumber)
                    {
                        parentIsWidget = true;
                        UpdateDictObject(doc, field.FieldObjectNumber, updates, dict =>
                        {
                            dict["V"] = new PdfName(stateName);
                            dict["AS"] = new PdfName(stateName);
                            dict["AP"] = apDict;
                        });
                    }
                    else if (wObj > 0)
                    {
                        UpdateDictObject(doc, wObj, updates, dict =>
                        {
                            dict["AS"] = new PdfName(stateName);
                            dict["AP"] = apDict;
                        });
                    }
                }

                if (!parentIsWidget)
                {
                    UpdateDictObject(doc, field.FieldObjectNumber, updates, dict =>
                    {
                        dict["V"] = new PdfName(stateName);
                        dict["AS"] = new PdfName(stateName);
                    });
                }
            }
            else if (field.Kind == PdfFormFieldKind.RadioGroup)
            {
                string selected = string.IsNullOrWhiteSpace(newVal) ? "Off" : newVal.Trim();
                UpdateDictObject(doc, field.FieldObjectNumber, updates, dict => dict["V"] = new PdfName(selected));

                foreach ((string optVal, int wObj, PdfRect rect, string onAp, string offAp) in renderedRadio[field.FieldObjectNumber])
                {
                    if (wObj <= 0) continue;
                    bool isSel = string.Equals(optVal, selected, StringComparison.Ordinal);
                    int onId = PdfAcroFormWriter.EmitFormXObject(rect, onAp, fontResDict, updates, ref nextId);
                    int offId = PdfAcroFormWriter.EmitFormXObject(rect, offAp, fontResDict, updates, ref nextId);
                    var apDict = new PdfDict(new Dictionary<string, PdfObject>(StringComparer.Ordinal)
                    {
                        ["N"] = new PdfDict(new Dictionary<string, PdfObject>(StringComparer.Ordinal)
                        {
                            [optVal] = new PdfIndirectRef(onId),
                            ["Off"] = new PdfIndirectRef(offId)
                        })
                    });
                    UpdateDictObject(doc, wObj, updates, dict =>
                    {
                        dict["AS"] = new PdfName(isSel ? optVal : "Off");
                        dict["AP"] = apDict;
                    });
                }
            }
            else
            {
                List<(int WidgetObjNum, PdfRect Rect, string Content)> singleWidgets = renderedSingle[field.FieldObjectNumber];
                bool parentIsWidget = false;
                foreach ((int wObj, PdfRect wRect, string content) in singleWidgets)
                {
                    int apId = PdfAcroFormWriter.EmitFormXObject(wRect, content, fontResDict, updates, ref nextId);
                    var apDict = new PdfDict(new Dictionary<string, PdfObject>(StringComparer.Ordinal)
                    {
                        ["N"] = new PdfIndirectRef(apId)
                    });

                    if (wObj == field.FieldObjectNumber)
                    {
                        parentIsWidget = true;
                        UpdateDictObject(doc, field.FieldObjectNumber, updates, dict =>
                        {
                            if (newVal is null) dict.Remove("V");
                            else dict["V"] = CreatePdfString(newVal);
                            dict["AP"] = apDict;
                        });
                    }
                    else if (wObj > 0)
                    {
                        UpdateDictObject(doc, wObj, updates, dict => dict["AP"] = apDict);
                    }
                }

                if (!parentIsWidget)
                {
                    UpdateDictObject(doc, field.FieldObjectNumber, updates, dict =>
                    {
                        if (newVal is null) dict.Remove("V");
                        else dict["V"] = CreatePdfString(newVal);
                    });
                }
            }
        }

        // Ensure /AcroForm removes deprecated /NeedAppearances if present as an indirect object
        if (doc.Catalog?.GetRef("AcroForm") is { } afRef && doc.ResolveObject(afRef.ObjectNumber) is PdfDict afDict && afDict.ContainsKey("NeedAppearances"))
        {
            UpdateDictObject(doc, afRef.ObjectNumber, updates, dict => dict.Remove("NeedAppearances"));
        }

        return PdfOverlaySupport.AppendIncrementalSection(doc, updates, nextId);
    }

    private readonly record struct FlattenedWidgetOverlay(
        PdfRect Rect,
        string? GeneratedAppearanceContent,
        int ExistingApFormObjId,
        PdfRect ExistingApBBox);

    private static byte[] FillFlattened(
        PdfReaderDocument doc,
        IReadOnlyList<PdfFormFieldDefinition> fields,
        IReadOnlyDictionary<string, string?> fieldValues,
        PdfFormFillOptions opts)
    {
        PdfEmbeddedFontManager fontMgr = PdfEmbeddedFontManager.Create(opts.EmbeddedFontBytes, opts.AutoDiscoverSystemFont);
        var widgetObjNums = new HashSet<int>();
        foreach (PdfFormFieldDefinition field in fields)
        {
            if (field.FieldObjectNumber > 0) widgetObjNums.Add(field.FieldObjectNumber);
            foreach (int wId in field.WidgetObjectNumbers) if (wId > 0) widgetObjNums.Add(wId);
        }

        var pageOverlays = new Dictionary<int, List<FlattenedWidgetOverlay>>();

        static void AddFlatOverlay(Dictionary<int, List<FlattenedWidgetOverlay>> map, int pageIdx, FlattenedWidgetOverlay item)
        {
            if (!map.TryGetValue(pageIdx, out List<FlattenedWidgetOverlay>? list))
            {
                list = [];
                map[pageIdx] = list;
            }
            list.Add(item);
        }

        using (PdfWriterEngine.UseActiveFontManager(fontMgr))
        {
            foreach (PdfFormFieldDefinition field in fields)
            {
                bool wasModified = TryResolveValue(field, fieldValues, out string? supplied);
                string? effValue = wasModified ? supplied : field.Value;

                if (field.Kind == PdfFormFieldKind.RadioGroup)
                {
                    if (field.RadioWidgetRefs.Count > 0)
                    {
                        foreach ((string optVal, int wObj, PdfRect rect, int pIdx) in field.RadioWidgetRefs)
                        {
                            bool sel = !string.IsNullOrWhiteSpace(effValue) && string.Equals(optVal, effValue.Trim(), StringComparison.Ordinal);
                            if (!wasModified && TryResolveExistingAppearanceForm(
                                    doc, wObj, field.Kind, sel ? optVal : "Off", optVal, widgetObjNums,
                                    out int existingApId, out PdfRect existingBBox))
                            {
                                AddFlatOverlay(pageOverlays, pIdx, new FlattenedWidgetOverlay(rect, null, existingApId, existingBBox));
                            }
                            else
                            {
                                AddFlatOverlay(pageOverlays, pIdx, new FlattenedWidgetOverlay(
                                    rect, PdfAcroFormWriter.BuildRadioAppearance(field, rect, sel), 0, default));
                            }
                        }
                    }
                    else
                    {
                        foreach (PdfRadioOption opt in field.RadioOptions)
                        {
                            bool sel = !string.IsNullOrWhiteSpace(effValue) && string.Equals(opt.Value, effValue.Trim(), StringComparison.Ordinal);
                            AddFlatOverlay(pageOverlays, opt.PageIndex, new FlattenedWidgetOverlay(
                                opt.Rect, PdfAcroFormWriter.BuildRadioAppearance(field, opt.Rect, sel), 0, default));
                        }
                    }
                }
                else
                {
                    IReadOnlyList<(int WidgetObjectNumber, PdfRect Rect, int PageIndex)> targets = field.WidgetRefs.Count > 0
                        ? field.WidgetRefs
                        : [(field.FieldObjectNumber, field.Rect, field.PageIndex)];
                    foreach ((int wObj, PdfRect wRect, int wPage) in targets)
                    {
                        if (!wasModified && TryResolveExistingAppearanceForm(
                                doc, wObj, field.Kind, effValue, field.OnStateName, widgetObjNums,
                                out int existingApId, out PdfRect existingBBox))
                        {
                            AddFlatOverlay(pageOverlays, wPage, new FlattenedWidgetOverlay(wRect, null, existingApId, existingBBox));
                        }
                        else
                        {
                            string apContent = PdfAcroFormWriter.BuildFieldAppearanceContent(field with { Rect = wRect }, effValue);
                            AddFlatOverlay(pageOverlays, wPage, new FlattenedWidgetOverlay(wRect, apContent, 0, default));
                        }
                    }
                }
            }
        }

        int encryptObjNum = doc.Trailer.GetRef("Encrypt")?.ObjectNumber ?? -1;
        int acroFormObjNum = doc.Catalog?.GetRef("AcroForm")?.ObjectNumber ?? -1;
        var objects = new SortedDictionary<int, byte[]>();
        int nextId = doc.MaxObjectId + 1;

        foreach (int objId in doc.KnownObjectNumbers)
        {
            if (objId <= 0 || objId == encryptObjNum || objId == acroFormObjNum || widgetObjNums.Contains(objId))
                continue;
            PdfObject? obj = doc.ResolveObject(objId);
            if (obj is null) continue;
            if (obj is PdfStream stm)
            {
                string? type = stm.Dict.GetName("Type");
                if (string.Equals(type, "XRef", StringComparison.Ordinal) || string.Equals(type, "ObjStm", StringComparison.Ordinal))
                    continue;
                objects[objId] = SerializeStream(doc, stm);
            }
            else
            {
                objects[objId] = SerializeObjectBytes(obj);
            }
        }

        string fontResDict = EmitUpdateFontResources(fontMgr, objects, ref nextId);
        int qPushStreamId = nextId++;
        byte[] qPushCompressed = PdfWriterEngine.CompressZlib(PdfWriterEngine.AsciiBytes("q\n"));
        objects[qPushStreamId] = PdfWriterEngine.BuildStreamObject(
            string.Create(CultureInfo.InvariantCulture, $"<< /Filter /FlateDecode /Length {qPushCompressed.Length} >>"), qPushCompressed);

        for (int pIdx = 0; pIdx < doc.Pages.Count; pIdx++)
        {
            PdfReaderPage page = doc.Pages[pIdx];
            if (page.ObjectNumber <= 0) continue;
            var pageEntries = new Dictionary<string, PdfObject>(page.PageDict.Entries, StringComparer.Ordinal);

            // Strip removed form widget annotations (both indirect and inline /Subtype /Widget) from /Annots
            if (pageEntries.TryGetValue("Annots", out PdfObject? rawAnnots) && doc.ResolveArray(rawAnnots) is { } annotArr)
            {
                var kept = new List<PdfObject>();
                foreach (PdfObject aItem in annotArr.Items)
                {
                    if (aItem is PdfIndirectRef ar && widgetObjNums.Contains(ar.ObjectNumber)) continue;
                    if (doc.ResolveDict(aItem) is { } ad && string.Equals(ad.GetName("Subtype"), "Widget", StringComparison.Ordinal)) continue;
                    kept.Add(aItem);
                }
                if (kept.Count > 0) pageEntries["Annots"] = new PdfArray(kept);
                else pageEntries.Remove("Annots");
            }

            if (pageOverlays.TryGetValue(pIdx, out List<FlattenedWidgetOverlay>? overlays) && overlays.Count > 0)
            {
                PdfDict resDict = page.EffectiveResources;
                var resEntries = new Dictionary<string, PdfObject>(resDict.Entries, StringComparer.Ordinal);
                var xobjDict = doc.ResolveDict(resEntries.TryGetValue("XObject", out PdfObject? xObj) ? xObj : null) ?? PdfDict.Empty;
                var xobjEntries = new Dictionary<string, PdfObject>(xobjDict.Entries, StringComparer.Ordinal);

                var overlaySb = new StringBuilder("Q\n");
                for (int i = 0; i < overlays.Count; i++)
                {
                    FlattenedWidgetOverlay item = overlays[i];
                    PdfRect rect = item.Rect;
                    string resName = string.Create(CultureInfo.InvariantCulture, $"MorionFlat{i}");
                    if (item.ExistingApFormObjId > 0 && objects.ContainsKey(item.ExistingApFormObjId))
                    {
                        xobjEntries[resName] = new PdfIndirectRef(item.ExistingApFormObjId);
                        double bw = Math.Max(0.001, item.ExistingApBBox.Width);
                        double bh = Math.Max(0.001, item.ExistingApBBox.Height);
                        double sx = rect.Width / bw;
                        double sy = rect.Height / bh;
                        double tx = rect.Left - item.ExistingApBBox.Left * sx;
                        double ty = rect.Bottom - item.ExistingApBBox.Bottom * sy;
                        overlaySb.Append(CultureInfo.InvariantCulture,
                            $"q {PdfWriterEngine.FormatNum(sx)} 0 0 {PdfWriterEngine.FormatNum(sy)} {PdfWriterEngine.FormatNum(tx)} {PdfWriterEngine.FormatNum(ty)} cm /{resName} Do Q\n");
                    }
                    else
                    {
                        int fmId = PdfAcroFormWriter.EmitFormXObject(rect, item.GeneratedAppearanceContent ?? string.Empty, fontResDict, objects, ref nextId);
                        xobjEntries[resName] = new PdfIndirectRef(fmId);
                        overlaySb.Append(CultureInfo.InvariantCulture,
                            $"q 1 0 0 1 {PdfWriterEngine.FormatNum(rect.Left)} {PdfWriterEngine.FormatNum(rect.Bottom)} cm /{resName} Do Q\n");
                    }
                }

                resEntries["XObject"] = new PdfDict(xobjEntries);
                pageEntries["Resources"] = new PdfDict(resEntries);

                byte[] overlayCompressed = PdfWriterEngine.CompressZlib(Encoding.Latin1.GetBytes(overlaySb.ToString()));
                int overlayStreamId = nextId++;
                objects[overlayStreamId] = PdfWriterEngine.BuildStreamObject(
                    string.Create(CultureInfo.InvariantCulture, $"<< /Filter /FlateDecode /Length {overlayCompressed.Length} >>"), overlayCompressed);

                var contentList = new List<PdfObject> { new PdfIndirectRef(qPushStreamId) };
                if (pageEntries.TryGetValue("Contents", out PdfObject? origContents) && origContents is not PdfNull)
                {
                    if (origContents is PdfIndirectRef cr)
                    {
                        if (doc.ResolveObject(cr.ObjectNumber) is PdfArray indirectArr)
                            contentList.AddRange(indirectArr.Items);
                        else
                            contentList.Add(cr);
                    }
                    else if (doc.ResolveArray(origContents) is { } ca)
                    {
                        contentList.AddRange(ca.Items);
                    }
                }
                contentList.Add(new PdfIndirectRef(overlayStreamId));
                pageEntries["Contents"] = new PdfArray(contentList);
            }

            objects[page.ObjectNumber] = SerializeObjectBytes(new PdfDict(pageEntries));
        }

        int catalogId = doc.CatalogObjectNumber > 0 ? doc.CatalogObjectNumber : 1;
        if (doc.Catalog is not null)
        {
            var catEntries = new Dictionary<string, PdfObject>(doc.Catalog.Entries, StringComparer.Ordinal);
            catEntries.Remove("AcroForm");
            objects[catalogId] = SerializeObjectBytes(new PdfDict(catEntries));
        }

        int infoId = doc.Trailer.GetRef("Info")?.ObjectNumber ?? 0;
        if (infoId <= 0 || !objects.ContainsKey(infoId))
        {
            infoId = nextId++;
            objects[infoId] = PdfWriterEngine.AsciiBytes("<< /Producer (Morion.Document 1.1.0) /Creator (Morion.Document) >>");
        }

        PdfVersion targetVersion = opts.TargetVersion ?? (doc.PdfVersion == "2.0" ? PdfVersion.Pdf20 : PdfVersion.Pdf17);
        return PdfWriterEngine.AssemblePdfBinary(objects, catalogId, infoId, targetVersion, useXrefStream: true, useObjectStreams: true, ref nextId);
    }

    private static bool TryResolveExistingAppearanceForm(
        PdfReaderDocument doc,
        int widgetObjNum,
        PdfFormFieldKind kind,
        string? effectiveValue,
        string onStateName,
        HashSet<int> excludedWidgetObjNums,
        out int formObjId,
        out PdfRect bbox)
    {
        formObjId = 0;
        bbox = default;
        if (widgetObjNum <= 0 || doc.ResolveObject(widgetObjNum) is not PdfDict widgetDict)
            return false;

        if (!widgetDict.TryGet("AP", out PdfObject? rawAp) || doc.ResolveDict(rawAp) is not { } apDict)
            return false;
        if (!apDict.TryGet("N", out PdfObject? rawN))
            return false;

        PdfIndirectRef? formRef = null;
        if (rawN is PdfIndirectRef directRef && doc.ResolveObject(directRef.ObjectNumber) is PdfStream)
        {
            formRef = directRef;
        }
        else if (doc.ResolveDict(rawN) is { } stateDict)
        {
            string? desiredState = widgetDict.GetName("AS");
            if (string.IsNullOrEmpty(desiredState))
            {
                desiredState = kind == PdfFormFieldKind.Checkbox
                    ? (PdfAcroFormWriter.IsCheckboxTruthy(effectiveValue, onStateName) ? onStateName : "Off")
                    : (string.IsNullOrWhiteSpace(effectiveValue) ? "Off" : effectiveValue.Trim());
            }

            if (stateDict.TryGet(desiredState, out PdfObject? stateObj) && stateObj is PdfIndirectRef sRef)
                formRef = sRef;
            else if (stateDict.TryGet("Off", out PdfObject? offObj) && offObj is PdfIndirectRef offRef)
                formRef = offRef;
        }

        if (formRef is null || formRef.ObjectNumber <= 0 || excludedWidgetObjNums.Contains(formRef.ObjectNumber))
            return false;
        if (doc.ResolveObject(formRef.ObjectNumber) is not PdfStream apStream)
            return false;

        formObjId = formRef.ObjectNumber;
        if (apStream.Dict.GetArray("BBox") is { } bboxArr && bboxArr.TryToRect(out PdfRect parsedBBox) &&
            parsedBBox.Width > 0.001 && parsedBBox.Height > 0.001)
        {
            bbox = parsedBBox.Normalized();
        }
        else
        {
            bbox = new PdfRect(0, 0, 100, 20);
        }

        return true;
    }
}
