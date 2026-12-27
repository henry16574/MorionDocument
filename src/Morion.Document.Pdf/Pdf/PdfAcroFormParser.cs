using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text.RegularExpressions;
using Morion.Document.Styling;

namespace Morion.Document.Pdf;

/// <summary>
/// Pure managed AcroForm field tree parser supporting inheritable field attributes,
/// dotted hierarchical field names, page-index mapping, checkbox on-state detection, and RadioGroup kids.
/// </summary>
public static partial class PdfAcroFormParser
{
    [GeneratedRegex(@"/\S+\s+(\d+(?:\.\d+)?)\s+Tf", RegexOptions.CultureInvariant)]
    private static partial Regex DaFontSizeRegex();

    [GeneratedRegex(@"(\d+(?:\.\d+)?)\s+(\d+(?:\.\d+)?)\s+(\d+(?:\.\d+)?)\s+rg", RegexOptions.CultureInvariant)]
    private static partial Regex DaRgbRegex();

    private readonly record struct InheritedFieldState(
        string? FieldType,
        int Flags,
        PdfObject? Value,
        PdfObject? DefaultValue,
        PdfArray? Options,
        string? DefaultAppearance,
        int? MaxLength,
        string? Tooltip);

    /// <summary>Performs the parse operation.</summary>
    public static IReadOnlyList<PdfFormFieldDefinition> Parse(byte[] pdfBytes, PdfReadOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(pdfBytes);
        using PdfReaderDocument doc = PdfReaderDocument.Open(pdfBytes, options);
        return Parse(doc);
    }

    /// <summary>Performs the parse operation.</summary>
    public static IReadOnlyList<PdfFormFieldDefinition> Parse(PdfReaderDocument document)
    {
        ArgumentNullException.ThrowIfNull(document);
        PdfDict? catalog = document.Catalog;
        if (catalog is null) return [];

        PdfDict? acroForm = document.ResolveDict(catalog.TryGet("AcroForm", out PdfObject? afObj) ? afObj : null);
        if (acroForm is null) return [];

        PdfArray? fieldsArray = document.ResolveArray(acroForm.TryGet("Fields", out PdfObject? fObj) ? fObj : null);
        if (fieldsArray is null || fieldsArray.Count == 0) return [];

        Dictionary<int, int> pageObjToIndex = BuildPageObjectMap(document);
        Dictionary<int, int> annotObjToPageIndex = BuildAnnotToPageMap(document);
        string? formDefaultDa = acroForm.GetString("DA");

        var results = new List<PdfFormFieldDefinition>();
        var visited = new HashSet<int>();
        var rootState = new InheritedFieldState(null, 0, null, null, null, formDefaultDa, null, null);

        foreach (PdfObject item in fieldsArray.Items)
        {
            WalkFieldNode(document, item, string.Empty, rootState, pageObjToIndex, annotObjToPageIndex, visited, results);
        }

        return results;
    }

    private static void WalkFieldNode(
        PdfReaderDocument doc,
        PdfObject nodeRefOrDict,
        string parentFullName,
        InheritedFieldState inherited,
        Dictionary<int, int> pageObjToIndex,
        Dictionary<int, int> annotObjToPageIndex,
        HashSet<int> visited,
        List<PdfFormFieldDefinition> results)
    {
        int objNum = nodeRefOrDict is PdfIndirectRef r ? r.ObjectNumber : 0;
        if (objNum > 0 && !visited.Add(objNum)) return;

        PdfDict? dict = doc.ResolveDict(nodeRefOrDict);
        if (dict is null) return;

        string? partialName = dict.GetString("T");
        string fullName = string.IsNullOrEmpty(partialName)
            ? parentFullName
            : (string.IsNullOrEmpty(parentFullName) ? partialName : $"{parentFullName}.{partialName}");

        string? ft = dict.GetName("FT") ?? inherited.FieldType;
        int flags = dict.GetInt("Ff") ?? inherited.Flags;
        PdfObject? valObj = dict.TryGet("V", out PdfObject? v) ? doc.Resolve(v) : inherited.Value;
        PdfObject? dvObj = dict.TryGet("DV", out PdfObject? dv) ? doc.Resolve(dv) : inherited.DefaultValue;
        PdfArray? optArr = dict.TryGet("Opt", out PdfObject? opt) ? doc.ResolveArray(opt) : inherited.Options;
        string? da = dict.GetString("DA") ?? inherited.DefaultAppearance;
        int? maxLen = dict.GetInt("MaxLen") ?? inherited.MaxLength;
        string? tooltip = dict.GetString("TU") ?? inherited.Tooltip;

        var current = new InheritedFieldState(ft, flags, valObj, dvObj, optArr, da, maxLen, tooltip);
        PdfArray? kids = dict.TryGet("Kids", out PdfObject? kidsObj) ? doc.ResolveArray(kidsObj) : null;

        if (kids is { Count: > 0 })
        {
            bool hasChildNamedFields = false;
            var widgetKids = new List<(int ObjNum, PdfDict Dict)>();
            foreach (PdfObject kidItem in kids.Items)
            {
                int kidObjNum = kidItem is PdfIndirectRef kr ? kr.ObjectNumber : 0;
                PdfDict? kidDict = doc.ResolveDict(kidItem);
                if (kidDict is null) continue;
                if (!string.IsNullOrEmpty(kidDict.GetString("T")))
                    hasChildNamedFields = true;
                else
                    widgetKids.Add((kidObjNum, kidDict));
            }

            if (hasChildNamedFields && widgetKids.Count == 0)
            {
                foreach (PdfObject kidItem in kids.Items)
                    WalkFieldNode(doc, kidItem, fullName, current, pageObjToIndex, annotObjToPageIndex, visited, results);
                return;
            }

            if (widgetKids.Count > 0)
            {
                PdfFormFieldDefinition? built = BuildFieldFromWidgets(
                    doc, objNum, dict, partialName ?? fullName, fullName, current,
                    widgetKids, pageObjToIndex, annotObjToPageIndex);
                if (built is not null) results.Add(built);
            }

            if (hasChildNamedFields)
            {
                foreach (PdfObject kidItem in kids.Items)
                {
                    PdfDict? kidDict = doc.ResolveDict(kidItem);
                    if (kidDict is not null && !string.IsNullOrEmpty(kidDict.GetString("T")))
                        WalkFieldNode(doc, kidItem, fullName, current, pageObjToIndex, annotObjToPageIndex, visited, results);
                }
            }

            return;
        }

        // Terminal field + merged widget annotation
        if (!string.IsNullOrEmpty(fullName) || ft is not null)
        {
            PdfFormFieldDefinition? single = BuildFieldFromWidgets(
                doc, objNum, dict, partialName ?? fullName, fullName, current,
                [(objNum, dict)], pageObjToIndex, annotObjToPageIndex);
            if (single is not null) results.Add(single);
        }
    }

    private static PdfFormFieldDefinition? BuildFieldFromWidgets(
        PdfReaderDocument doc,
        int fieldObjNum,
        PdfDict fieldDict,
        string name,
        string fullName,
        InheritedFieldState state,
        List<(int ObjNum, PdfDict Dict)> widgets,
        Dictionary<int, int> pageObjToIndex,
        Dictionary<int, int> annotObjToPageIndex)
    {
        if (string.IsNullOrEmpty(name) && string.IsNullOrEmpty(fullName)) return null;

        PdfFormFieldKind kind = ClassifyKind(state.FieldType, state.Flags);
        (double fontSizePt, string textColorHex) = ParseDefaultAppearance(state.DefaultAppearance);
        List<PdfFormOption> options = ParseOptions(doc, state.Options);

        string? value = ExtractValueString(state.Value);
        string? defaultValue = ExtractValueString(state.DefaultValue);
        string onStateName = "Yes";

        var widgetObjNums = new List<int>(widgets.Count);
        foreach ((int wNum, _) in widgets)
        {
            if (wNum > 0) widgetObjNums.Add(wNum);
        }

        if (kind == PdfFormFieldKind.RadioGroup)
        {
            var radioOptions = new List<PdfRadioOption>(widgets.Count);
            var radioRefs = new List<(string Value, int WidgetObjectNumber, PdfRect Rect, int PageIndex)>(widgets.Count);
            int firstPage = 0;

            for (int i = 0; i < widgets.Count; i++)
            {
                (int wNum, PdfDict wDict) = widgets[i];
                int pIdx = ResolveWidgetPageIndex(wNum, wDict, pageObjToIndex, annotObjToPageIndex);
                if (i == 0) firstPage = pIdx;
                PdfRect rect = ReadRect(doc, wDict);
                string optVal = DetectOnStateName(doc, wDict) ?? string.Create(CultureInfo.InvariantCulture, $"Option{i + 1}");
                string displayLabel = i < options.Count ? options[i].DisplayLabel : optVal;

                radioOptions.Add(new PdfRadioOption(optVal, displayLabel, rect, pIdx));
                radioRefs.Add((optVal, wNum, rect, pIdx));

                if (string.IsNullOrEmpty(value))
                {
                    string? asName = wDict.GetName("AS");
                    if (!string.IsNullOrEmpty(asName) && !string.Equals(asName, "Off", StringComparison.OrdinalIgnoreCase))
                        value = asName;
                }
            }

            if (string.Equals(value, "Off", StringComparison.OrdinalIgnoreCase)) value = null;
            PdfRect bounds = ComputeUnionRect(radioOptions);
            (string bgHex, string borderHex) = ReadMkColors(doc, fieldDict);
            return new PdfFormFieldDefinition
            {
                Name = name,
                FullName = fullName,
                Kind = kind,
                PageIndex = firstPage,
                Rect = bounds,
                Value = value,
                DefaultValue = defaultValue,
                Options = options,
                RadioOptions = radioOptions,
                IsRequired = (state.Flags & PdfAcroFormWriter.FlagRequired) != 0,
                IsReadOnly = (state.Flags & PdfAcroFormWriter.FlagReadOnly) != 0,
                FontSizePt = fontSizePt,
                Tooltip = state.Tooltip,
                TextColorHex = textColorHex,
                BackgroundHex = bgHex,
                BorderHex = borderHex,
                FieldObjectNumber = fieldObjNum,
                WidgetObjectNumbers = widgetObjNums,
                RadioWidgetRefs = radioRefs
            };
        }

        (int primaryObjNum, PdfDict primaryWidget) = widgets[0];
        int pageIndex = ResolveWidgetPageIndex(primaryObjNum, primaryWidget, pageObjToIndex, annotObjToPageIndex);
        PdfRect primaryRect = ReadRect(doc, primaryWidget);

        var widgetRefs = new List<(int WidgetObjectNumber, PdfRect Rect, int PageIndex)>(widgets.Count);
        for (int i = 0; i < widgets.Count; i++)
        {
            (int wNum, PdfDict wDict) = widgets[i];
            int wPage = ResolveWidgetPageIndex(wNum, wDict, pageObjToIndex, annotObjToPageIndex);
            PdfRect wRect = ReadRect(doc, wDict);
            widgetRefs.Add((wNum, wRect, wPage));
        }

        if (kind == PdfFormFieldKind.Checkbox)
        {
            onStateName = DetectOnStateName(doc, primaryWidget) ?? "Yes";
            if (string.IsNullOrEmpty(value))
                value = primaryWidget.GetName("AS");
        }
        else if (kind == PdfFormFieldKind.PushButton && string.IsNullOrEmpty(value))
        {
            PdfDict? mk = doc.ResolveDict(primaryWidget.TryGet("MK", out PdfObject? mkObj) ? mkObj : null);
            value = mk?.GetString("CA");
        }

        (string wBgHex, string wBorderHex) = ReadMkColors(doc, primaryWidget);
        return new PdfFormFieldDefinition
        {
            Name = name,
            FullName = fullName,
            Kind = kind,
            PageIndex = pageIndex,
            Rect = primaryRect,
            Value = value,
            DefaultValue = defaultValue,
            Options = options,
            IsRequired = (state.Flags & PdfAcroFormWriter.FlagRequired) != 0,
            IsReadOnly = (state.Flags & PdfAcroFormWriter.FlagReadOnly) != 0,
            MaxLength = state.MaxLength,
            FontSizePt = fontSizePt,
            Tooltip = state.Tooltip,
            OnStateName = onStateName,
            TextColorHex = textColorHex,
            BackgroundHex = wBgHex,
            BorderHex = wBorderHex,
            FieldObjectNumber = fieldObjNum > 0 ? fieldObjNum : primaryObjNum,
            WidgetObjectNumbers = widgetObjNums,
            WidgetRefs = widgetRefs
        };
    }

    private static PdfFormFieldKind ClassifyKind(string? ft, int flags) => ft switch
    {
        "Btn" => (flags & PdfAcroFormWriter.FlagPushButton) != 0
            ? PdfFormFieldKind.PushButton
            : ((flags & PdfAcroFormWriter.FlagRadio) != 0 ? PdfFormFieldKind.RadioGroup : PdfFormFieldKind.Checkbox),
        "Ch" => (flags & PdfAcroFormWriter.FlagCombo) != 0 ? PdfFormFieldKind.ComboBox : PdfFormFieldKind.ListBox,
        "Sig" => PdfFormFieldKind.Signature,
        _ => (flags & PdfAcroFormWriter.FlagMultiline) != 0 ? PdfFormFieldKind.MultilineText : PdfFormFieldKind.Text
    };

    private static string? DetectOnStateName(PdfReaderDocument doc, PdfDict widget)
    {
        PdfDict? ap = doc.ResolveDict(widget.TryGet("AP", out PdfObject? apObj) ? apObj : null);
        PdfDict? nDict = ap is not null && ap.TryGet("N", out PdfObject? nObj) ? doc.ResolveDict(nObj) : null;
        if (nDict is null) return null;
        foreach (string key in nDict.Entries.Keys)
        {
            if (!string.Equals(key, "Off", StringComparison.OrdinalIgnoreCase))
                return key;
        }
        return null;
    }

    private static List<PdfFormOption> ParseOptions(PdfReaderDocument doc, PdfArray? optArr)
    {
        var result = new List<PdfFormOption>();
        if (optArr is null) return result;
        foreach (PdfObject item in optArr.Items)
        {
            PdfObject? resolved = doc.Resolve(item);
            if (resolved is PdfString s)
            {
                string txt = s.ToDecodedText();
                result.Add(new PdfFormOption(txt, txt));
            }
            else if (resolved is PdfArray pair && pair.Count >= 2)
            {
                string v = doc.Resolve(pair[0]) is PdfString sv ? sv.ToDecodedText() : string.Empty;
                string lbl = doc.Resolve(pair[1]) is PdfString sl ? sl.ToDecodedText() : v;
                result.Add(new PdfFormOption(v, lbl));
            }
        }
        return result;
    }

    private static string? ExtractValueString(PdfObject? obj) => obj switch
    {
        PdfString s => s.ToDecodedText(),
        PdfName n => n.Name,
        PdfArray a when a.Count > 0 => ExtractValueString(a[0]),
        _ => null
    };

    private static (double FontSizePt, string TextColorHex) ParseDefaultAppearance(string? da)
    {
        double fontSize = 10.5;
        string colorHex = DocumentFluentPalette.TextPrimary;
        if (string.IsNullOrWhiteSpace(da)) return (fontSize, colorHex);

        Match fsMatch = DaFontSizeRegex().Match(da);
        if (fsMatch.Success &&
            double.TryParse(fsMatch.Groups[1].Value, NumberStyles.Float, CultureInfo.InvariantCulture, out double parsedFs) &&
            parsedFs > 0.5)
        {
            fontSize = parsedFs;
        }

        Match rgbMatch = DaRgbRegex().Match(da);
        if (rgbMatch.Success &&
            double.TryParse(rgbMatch.Groups[1].Value, NumberStyles.Float, CultureInfo.InvariantCulture, out double r) &&
            double.TryParse(rgbMatch.Groups[2].Value, NumberStyles.Float, CultureInfo.InvariantCulture, out double g) &&
            double.TryParse(rgbMatch.Groups[3].Value, NumberStyles.Float, CultureInfo.InvariantCulture, out double b))
        {
            int ri = Math.Clamp((int)Math.Round(r * 255.0), 0, 255);
            int gi = Math.Clamp((int)Math.Round(g * 255.0), 0, 255);
            int bi = Math.Clamp((int)Math.Round(b * 255.0), 0, 255);
            colorHex = string.Create(CultureInfo.InvariantCulture, $"{ri:X2}{gi:X2}{bi:X2}");
        }

        return (fontSize, colorHex);
    }

    private static (string BackgroundHex, string BorderHex) ReadMkColors(PdfReaderDocument doc, PdfDict dict)
    {
        string bg = "FFFFFF", bc = "8A8886";
        PdfDict? mk = doc.ResolveDict(dict.TryGet("MK", out PdfObject? mkObj) ? mkObj : null);
        if (mk is null) return (bg, bc);
        if (TryReadColorArray(doc.ResolveArray(mk.TryGet("BG", out PdfObject? bgObj) ? bgObj : null), out string parsedBg)) bg = parsedBg;
        if (TryReadColorArray(doc.ResolveArray(mk.TryGet("BC", out PdfObject? bcObj) ? bcObj : null), out string parsedBc)) bc = parsedBc;
        return (bg, bc);
    }

    private static bool TryReadColorArray(PdfArray? arr, out string hex)
    {
        hex = string.Empty;
        if (arr is null) return false;
        if (arr.Count == 3 && arr[0] is PdfNumber r && arr[1] is PdfNumber g && arr[2] is PdfNumber b)
        {
            hex = string.Create(CultureInfo.InvariantCulture,
                $"{Math.Clamp((int)Math.Round(r.Value * 255.0), 0, 255):X2}{Math.Clamp((int)Math.Round(g.Value * 255.0), 0, 255):X2}{Math.Clamp((int)Math.Round(b.Value * 255.0), 0, 255):X2}");
            return true;
        }
        if (arr.Count == 1 && arr[0] is PdfNumber gray)
        {
            int v = Math.Clamp((int)Math.Round(gray.Value * 255.0), 0, 255);
            hex = string.Create(CultureInfo.InvariantCulture, $"{v:X2}{v:X2}{v:X2}");
            return true;
        }
        return false;
    }

    private static PdfRect ReadRect(PdfReaderDocument doc, PdfDict dict)
    {
        PdfArray? arr = doc.ResolveArray(dict.TryGet("Rect", out PdfObject? rObj) ? rObj : null);
        return arr is not null && arr.TryToRect(out PdfRect rect) ? rect : default;
    }

    private static int ResolveWidgetPageIndex(
        int widgetObjNum, PdfDict widgetDict,
        Dictionary<int, int> pageObjToIndex, Dictionary<int, int> annotObjToPageIndex)
    {
        if (widgetDict.GetRef("P") is { } pRef && pageObjToIndex.TryGetValue(pRef.ObjectNumber, out int pIdx))
            return pIdx;
        if (widgetObjNum > 0 && annotObjToPageIndex.TryGetValue(widgetObjNum, out int aIdx))
            return aIdx;
        return 0;
    }

    private static Dictionary<int, int> BuildPageObjectMap(PdfReaderDocument doc)
    {
        var map = new Dictionary<int, int>();
        IReadOnlyList<int> pageNums = doc.PageObjectNumbers;
        for (int i = 0; i < pageNums.Count; i++) map[pageNums[i]] = i;
        return map;
    }

    private static Dictionary<int, int> BuildAnnotToPageMap(PdfReaderDocument doc)
    {
        var map = new Dictionary<int, int>();
        for (int pIdx = 0; pIdx < doc.Pages.Count; pIdx++)
        {
            PdfArray? annots = doc.ResolveArray(doc.Pages[pIdx].PageDict.TryGet("Annots", out PdfObject? aObj) ? aObj : null);
            if (annots is null) continue;
            foreach (PdfObject item in annots.Items)
            {
                if (item is PdfIndirectRef r) map[r.ObjectNumber] = pIdx;
            }
        }
        return map;
    }

    private static PdfRect ComputeUnionRect(List<PdfRadioOption> options)
    {
        if (options.Count == 0) return default;
        double l = double.MaxValue, b = double.MaxValue, r = double.MinValue, t = double.MinValue;
        foreach (PdfRadioOption opt in options)
        {
            l = Math.Min(l, opt.Rect.Left); b = Math.Min(b, opt.Rect.Bottom);
            r = Math.Max(r, opt.Rect.Right); t = Math.Max(t, opt.Rect.Top);
        }
        return new PdfRect(l, b, r, t);
    }
}
