using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;

namespace Morion.Document.Pdf;

/// <summary>
/// Pure-managed ISO 32000 §8.11 Optional Content Groups (OCG layers) reader, visibility updater,
/// and catalog <c>/OCProperties</c> emitter.
/// </summary>
internal static class PdfOptionalContentOperations
{
    public static IReadOnlyList<PdfOptionalLayerInfo> ReadLayers(byte[] pdfBytes, PdfReadOptions? readOptions = null)
    {
        ArgumentNullException.ThrowIfNull(pdfBytes);
        using PdfReaderDocument doc = PdfReaderDocument.Open(pdfBytes, readOptions);
        return ReadLayers(doc);
    }

    internal static IReadOnlyList<PdfOptionalLayerInfo> ReadLayers(PdfReaderDocument doc)
    {
        ArgumentNullException.ThrowIfNull(doc);
        if (doc.Catalog is null) return [];

        if (!doc.Catalog.TryGet("OCProperties", out PdfObject? rawOcProps) ||
            doc.ResolveDict(rawOcProps) is not { } ocProps)
        {
            return [];
        }

        var onIds = new HashSet<int>();
        var offIds = new HashSet<int>();
        var lockedIds = new HashSet<int>();
        string baseState = "ON";

        if (ocProps.TryGet("D", out PdfObject? rawDef) && doc.ResolveDict(rawDef) is { } defDict)
        {
            baseState = defDict.GetName("BaseState") ?? "ON";
            CollectRefIds(doc, defDict, "ON", onIds);
            CollectRefIds(doc, defDict, "OFF", offIds);
            CollectRefIds(doc, defDict, "Locked", lockedIds);
        }

        var result = new List<PdfOptionalLayerInfo>();
        if (ocProps.TryGet("OCGs", out PdfObject? rawOcgs) && doc.ResolveArray(rawOcgs) is { } ocgArr)
        {
            foreach (PdfObject item in ocgArr.Items)
            {
                if (item is not PdfIndirectRef rf || doc.ResolveObject(rf.ObjectNumber) is not PdfDict ocg)
                    continue;
                string name = ocg.TryGet("Name", out PdfObject? rawName) && doc.Resolve(rawName) is PdfString ns
                    ? ns.ToDecodedText()
                    : $"Layer {rf.ObjectNumber}";
                string intent = ReadIntent(doc, ocg);
                bool visible = baseState.Equals("OFF", StringComparison.OrdinalIgnoreCase)
                    ? onIds.Contains(rf.ObjectNumber)
                    : !offIds.Contains(rf.ObjectNumber);
                if (onIds.Contains(rf.ObjectNumber)) visible = true;
                if (offIds.Contains(rf.ObjectNumber)) visible = false;
                result.Add(new PdfOptionalLayerInfo(name, rf.ObjectNumber, visible, intent, lockedIds.Contains(rf.ObjectNumber)));
            }
        }

        return result;
    }

    public static byte[] SetLayerVisibility(byte[] pdfBytes, IReadOnlyDictionary<string, bool> visibilityByLayerName)
    {
        ArgumentNullException.ThrowIfNull(pdfBytes);
        ArgumentNullException.ThrowIfNull(visibilityByLayerName);

        using PdfReaderDocument doc = PdfReaderDocument.Open(pdfBytes);
        if (doc.IsEncrypted)
            throw new NotSupportedException("Cannot modify optional layers in an encrypted PDF.");
        if (doc.Catalog is null || !doc.Catalog.TryGet("OCProperties", out PdfObject? rawOcProps) ||
            doc.ResolveDict(rawOcProps) is not { } ocProps)
        {
            throw new InvalidDataException("PDF document does not define /Catalog /OCProperties layers.");
        }

        IReadOnlyList<PdfOptionalLayerInfo> current = ReadLayers(pdfBytes);
        if (current.Count == 0)
            return pdfBytes;

        var onRefs = new List<PdfObject>();
        var offRefs = new List<PdfObject>();
        foreach (PdfOptionalLayerInfo layer in current)
        {
            bool visible = layer.IsVisibleByDefault;
            if (visibilityByLayerName.TryGetValue(layer.Name, out bool requested))
                visible = requested;

            var rf = new PdfIndirectRef(layer.ObjectNumber);
            if (visible) onRefs.Add(rf);
            else offRefs.Add(rf);
        }

        var dEntries = ocProps.TryGet("D", out PdfObject? rawD) && doc.ResolveDict(rawD) is { } existingD
            ? new Dictionary<string, PdfObject>(existingD.Entries, StringComparer.Ordinal)
            : new Dictionary<string, PdfObject>(StringComparer.Ordinal);
        dEntries["BaseState"] = new PdfName("ON");
        dEntries["ON"] = new PdfArray(onRefs);
        dEntries["OFF"] = new PdfArray(offRefs);

        var ocPropsEntries = new Dictionary<string, PdfObject>(ocProps.Entries, StringComparer.Ordinal)
        {
            ["D"] = new PdfDict(dEntries)
        };

        var updates = new SortedDictionary<int, byte[]>();
        int nextId = Math.Max(doc.MaxObjectId + 1, doc.Trailer.GetInt("Size") ?? 1);
        if (doc.Catalog.TryGet("OCProperties", out PdfObject? ocPropsObj) && ocPropsObj is PdfIndirectRef ocPropsRef)
        {
            updates[ocPropsRef.ObjectNumber] = PdfObjectSerializer.SerializeObjectBytes(new PdfDict(ocPropsEntries));
        }
        else
        {
            int rootId = doc.CatalogObjectNumber > 0 ? doc.CatalogObjectNumber : (doc.Trailer.GetRef("Root")?.ObjectNumber ?? 1);
            var catEntries = new Dictionary<string, PdfObject>(doc.Catalog.Entries, StringComparer.Ordinal)
            {
                ["OCProperties"] = new PdfDict(ocPropsEntries)
            };
            updates[rootId] = PdfObjectSerializer.SerializeObjectBytes(new PdfDict(catEntries));
        }

        return PdfOverlaySupport.AppendIncrementalSection(doc, updates, nextId);
    }

    public static (int? OcPropertiesDictObjId, Dictionary<string, (string ResourceName, int OcgObjId)> LayerResources)
        EmitOcProperties(
            IReadOnlyList<PdfOptionalLayerDefinition> layers,
            SortedDictionary<int, byte[]> objects,
            ref int nextId)
    {
        var layerResources = new Dictionary<string, (string ResourceName, int OcgObjId)>(StringComparer.Ordinal);
        if (layers.Count == 0)
            return (null, layerResources);

        var allRefs = new List<string>(layers.Count);
        var onRefs = new List<string>(layers.Count);
        var offRefs = new List<string>(layers.Count);

        for (int i = 0; i < layers.Count; i++)
        {
            PdfOptionalLayerDefinition def = layers[i];
            int ocgId = nextId++;
            string resName = string.Create(CultureInfo.InvariantCulture, $"/OC{i + 1}");
            string intentName = string.IsNullOrWhiteSpace(def.Intent) ? "View" : def.Intent.Trim().TrimStart('/');
            string formattedIntent = PdfAcroFormWriter.FormatPdfName(intentName);
            string printState = def.Printable ? "ON" : "OFF";
            string exportState = def.Exportable ? "ON" : "OFF";

            objects[ocgId] = PdfWriterEngine.AsciiBytes(string.Create(
                CultureInfo.InvariantCulture,
                $"<< /Type /OCG /Name {PdfWriterEngine.FormatPdfLiteralString(def.Name)} /Intent {formattedIntent} /Usage << /Print << /PrintState /{printState} >> /Export << /ExportState /{exportState} >> >> >>"));

            string objRef = string.Create(CultureInfo.InvariantCulture, $"{ocgId} 0 R");
            allRefs.Add(objRef);
            if (def.VisibleByDefault) onRefs.Add(objRef);
            else offRefs.Add(objRef);

            layerResources[def.Id] = (resName, ocgId);
        }

        int ocPropsId = nextId++;
        var sb = new StringBuilder(256);
        sb.Append("<< /OCGs [ ").Append(string.Join(' ', allRefs)).Append(" ] /D << /Name (Default) /BaseState /ON /Order [ ")
          .Append(string.Join(' ', allRefs)).Append(" ]");
        if (onRefs.Count > 0) sb.Append(" /ON [ ").Append(string.Join(' ', onRefs)).Append(" ]");
        if (offRefs.Count > 0) sb.Append(" /OFF [ ").Append(string.Join(' ', offRefs)).Append(" ]");
        sb.Append(" >> >>");
        objects[ocPropsId] = PdfWriterEngine.AsciiBytes(sb.ToString());

        return (ocPropsId, layerResources);
    }

    private static void CollectRefIds(PdfReaderDocument doc, PdfDict dict, string key, HashSet<int> target)
    {
        if (!dict.TryGet(key, out PdfObject? raw) || doc.ResolveArray(raw) is not { } arr) return;
        foreach (PdfObject item in arr.Items)
            if (item is PdfIndirectRef rf) target.Add(rf.ObjectNumber);
    }

    private static string ReadIntent(PdfReaderDocument doc, PdfDict ocg)
    {
        if (!ocg.TryGet("Intent", out PdfObject? raw)) return "View";
        PdfObject? resolved = doc.Resolve(raw);
        if (resolved is PdfName n) return n.Name;
        if (resolved is PdfArray a && a.Count > 0 && doc.Resolve(a[0]) is PdfName first) return first.Name;
        return "View";
    }
}
