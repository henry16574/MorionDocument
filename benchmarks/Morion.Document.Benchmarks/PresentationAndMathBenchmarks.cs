using System;
using System.Collections.Generic;
using System.IO;
using System.Xml.Linq;
using BenchmarkDotNet.Attributes;
using BenchmarkDotNet.Configs;
using DocumentFormat.OpenXml;
using DocumentFormat.OpenXml.Packaging;
using DocumentFormat.OpenXml.Presentation;
using Morion.Document.Equations;
using Morion.Document.Pdf;
using Morion.Document.Presentation;
using A = DocumentFormat.OpenXml.Drawing;
using M = DocumentFormat.OpenXml.Math;
using P = DocumentFormat.OpenXml.Presentation;

namespace Morion.Document.Benchmarks;

[MemoryDiagnoser]
[ThreadingDiagnoser]
[RankColumn]
[GroupBenchmarksBy(BenchmarkLogicalGroupRule.ByCategory)]
[CategoriesColumn]
public class PresentationAndMathBenchmarks
{
    private SlideContentData[] _slides9 = [];
    private SlideContentData[] _slides29 = [];

    private byte[] _pptx10Bytes = [];
    private byte[] _pptx30Bytes = [];

    private IReadOnlyList<MathEquationPreset> _mathPresets = [];
    private XElement[] _ommlElements = [];
    private string[] _ommlXmlStrings = [];

    private byte[] _equationBasePdfBytes = [];
    private IReadOnlyList<PdfEquationAnnotation> _pdfEquations = [];
    private PdfAnnotationOptions _equationOptions = new();

    [GlobalSetup]
    public void GlobalSetup()
    {
        _slides9 = BenchmarkDataFactory.CreateSlides(9);
        _slides29 = BenchmarkDataFactory.CreateSlides(29);

        _pptx10Bytes = PowerPoint_Create_10Slides_Morion();
        _pptx30Bytes = PowerPoint_Create_30Slides_Morion();

        _mathPresets = MorionDocument.GetMathPresets();
        _ommlElements = new XElement[_mathPresets.Count];
        _ommlXmlStrings = new string[_mathPresets.Count];
        for (int i = 0; i < _mathPresets.Count; i++)
        {
            XElement el = MorionDocument.LatexToOmml(_mathPresets[i].Latex, MathDisplayMode.Display);
            _ommlElements[i] = el;
            _ommlXmlStrings[i] = el.ToString(SaveOptions.DisableFormatting);
        }

        _equationBasePdfBytes = MorionDocument.CreatePdf()
            .WithPageSize(PdfPageSize.A4Portrait)
            .WithMargins(36)
            .AddHeading("Mathematical Vector Overlay Worksheet", level: 1)
            .AddParagraph("Pure managed 2D mathematical vector equation Form XObject rendering benchmark.")
            .ToBytes();

        _pdfEquations =
        [
            new PdfEquationAnnotation(1, 0.10, 0.22, 0.80, 0.08, _mathPresets[0].Latex, FontSizePt: 14.0),
            new PdfEquationAnnotation(1, 0.10, 0.34, 0.80, 0.08, _mathPresets[4].Latex, FontSizePt: 13.0),
            new PdfEquationAnnotation(1, 0.10, 0.48, 0.80, 0.08, _mathPresets[7].Latex, FontSizePt: 14.0),
            new PdfEquationAnnotation(1, 0.10, 0.62, 0.80, 0.10, _mathPresets[10].Latex, FontSizePt: 13.0)
        ];
        _equationOptions = new PdfAnnotationOptions { AutoDiscoverSystemCjkFont = false };
    }

    // -------------------------------------------------------------------------
    // 1. PowerPoint Create Medium (10 slides: 1 title + 9 bullet slides)
    // -------------------------------------------------------------------------
    [BenchmarkCategory("PowerPoint_Create_10Slides")]
    [Benchmark(Baseline = true)]
    public byte[] PowerPoint_Create_10Slides_OpenXmlSdk() => BuildPresentationOpenXmlSdk(_slides9, 32 * 1024);

    [BenchmarkCategory("PowerPoint_Create_10Slides")]
    [Benchmark]
    public byte[] PowerPoint_Create_10Slides_Morion() => BuildPresentationMorion(_slides9);

    // -------------------------------------------------------------------------
    // 2. PowerPoint Create Large (30 slides: 1 title + 29 bullet slides)
    // -------------------------------------------------------------------------
    [BenchmarkCategory("PowerPoint_Create_30Slides")]
    [Benchmark(Baseline = true)]
    public byte[] PowerPoint_Create_30Slides_OpenXmlSdk() => BuildPresentationOpenXmlSdk(_slides29, 96 * 1024);

    [BenchmarkCategory("PowerPoint_Create_30Slides")]
    [Benchmark]
    public byte[] PowerPoint_Create_30Slides_Morion() => BuildPresentationMorion(_slides29);

    // -------------------------------------------------------------------------
    // 3. PowerPoint Read Medium (Inspect 10 slides & sum text length)
    // -------------------------------------------------------------------------
    [BenchmarkCategory("PowerPoint_Read_10Slides")]
    [Benchmark(Baseline = true)]
    public int PowerPoint_Read_10Slides_OpenXmlSdk() => ReadPresentationCharsOpenXmlSdk(_pptx10Bytes);

    [BenchmarkCategory("PowerPoint_Read_10Slides")]
    [Benchmark]
    public int PowerPoint_Read_10Slides_Morion() => ReadPresentationCharsMorion(_pptx10Bytes);

    // -------------------------------------------------------------------------
    // 4. PowerPoint Read Large (Inspect 30 slides & sum text length)
    // -------------------------------------------------------------------------
    [BenchmarkCategory("PowerPoint_Read_30Slides")]
    [Benchmark(Baseline = true)]
    public int PowerPoint_Read_30Slides_OpenXmlSdk() => ReadPresentationCharsOpenXmlSdk(_pptx30Bytes);

    [BenchmarkCategory("PowerPoint_Read_30Slides")]
    [Benchmark]
    public int PowerPoint_Read_30Slides_Morion() => ReadPresentationCharsMorion(_pptx30Bytes);

    // -------------------------------------------------------------------------
    // 5. Math / OMML Encode (12 Classic Office Equations -> ECMA-376 <m:oMathPara>)
    // -------------------------------------------------------------------------
    [BenchmarkCategory("Math_Omml_Encode_12Presets")]
    [Benchmark(Baseline = true)]
    public int Math_Omml_ParseDom_OpenXmlSdk()
    {
        int totalXmlLen = 0;
        for (int i = 0; i < _ommlXmlStrings.Length; i++)
        {
            var ommlPara = new M.Paragraph(_ommlXmlStrings[i]);
            totalXmlLen += ommlPara.OuterXml.Length;
        }
        return totalXmlLen;
    }

    [BenchmarkCategory("Math_Omml_Encode_12Presets")]
    [Benchmark]
    public int Math_LatexToOmml_12Presets_Morion()
    {
        int nodeCount = 0;
        for (int i = 0; i < _mathPresets.Count; i++)
        {
            XElement el = MorionDocument.LatexToOmml(_mathPresets[i].Latex, MathDisplayMode.Display);
            if (el.HasElements) nodeCount++;
        }
        return nodeCount;
    }

    // -------------------------------------------------------------------------
    // 6. Math / OMML Decode (12 ECMA-376 <m:oMathPara> -> Canonical LaTeX / Runs)
    // -------------------------------------------------------------------------
    [BenchmarkCategory("Math_Omml_Decode_12Presets")]
    [Benchmark(Baseline = true)]
    public int Math_Omml_ExtractRuns_OpenXmlSdk()
    {
        int chars = 0;
        for (int i = 0; i < _ommlXmlStrings.Length; i++)
        {
            var ommlPara = new M.Paragraph(_ommlXmlStrings[i]);
            foreach (M.Text t in ommlPara.Descendants<M.Text>())
            {
                chars += t.Text.Length;
            }
        }
        return chars;
    }

    [BenchmarkCategory("Math_Omml_Decode_12Presets")]
    [Benchmark]
    public int Math_OmmlToLatex_12Presets_Morion()
    {
        int chars = 0;
        for (int i = 0; i < _ommlElements.Length; i++)
        {
            chars += MorionDocument.OmmlToLatex(_ommlElements[i]).Length;
        }
        return chars;
    }

    // -------------------------------------------------------------------------
    // 7. Math 2D Vector Equations Rendered onto PDF Form XObject
    // -------------------------------------------------------------------------
    [BenchmarkCategory("Math_PdfVectorEquations_4Presets")]
    [Benchmark]
    public byte[] Math_ApplyPdfEquations_Morion() =>
        MorionDocument.ApplyPdfEquations(_equationBasePdfBytes, _pdfEquations, _equationOptions);

    // -------------------------------------------------------------------------
    // Helpers
    // -------------------------------------------------------------------------
    private static byte[] BuildPresentationOpenXmlSdk(SlideContentData[] slides, int initialCap)
    {
        using var ms = new MemoryStream(initialCap);
        using (var doc = PresentationDocument.Create(ms, PresentationDocumentType.Presentation, true))
        {
            var presPart = doc.AddPresentationPart();
            presPart.Presentation = new P.Presentation();
            var slideIdList = presPart.Presentation.AppendChild(new SlideIdList());

            uint nextSlideId = 256U;
            AddOpenXmlSlide(presPart, slideIdList, nextSlideId++, "Morion Document Benchmark", ["Pure .NET 10 NativeAOT Document Engine"]);
            foreach (SlideContentData slide in slides)
            {
                AddOpenXmlSlide(presPart, slideIdList, nextSlideId++, slide.Title, slide.Bullets);
            }

            presPart.Presentation.Save();
        }
        return ms.ToArray();
    }

    private static byte[] BuildPresentationMorion(SlideContentData[] slides)
    {
        PresentationBuilder deck = MorionDocument.CreatePresentation()
            .AddTitleSlide(static s => s
                .Title("Morion Document Benchmark")
                .Subtitle("Pure .NET 10 NativeAOT Document Engine"));

        foreach (SlideContentData slide in slides)
        {
            deck.AddSlide(s => s
                .Title(slide.Title)
                .AddBullets(slide.Bullets));
        }
        return deck.ToBytes();
    }

    private static int ReadPresentationCharsOpenXmlSdk(byte[] pptxBytes)
    {
        using var ms = new MemoryStream(pptxBytes, writable: false);
        using var doc = PresentationDocument.Open(ms, isEditable: false);
        PresentationPart? presPart = doc.PresentationPart;
        if (presPart?.Presentation?.SlideIdList is null) return 0;

        int totalChars = 0;
        foreach (SlideId slideId in presPart.Presentation.SlideIdList.Elements<SlideId>())
        {
            if (slideId.RelationshipId?.Value is null) continue;
            var slidePart = (SlidePart)presPart.GetPartById(slideId.RelationshipId.Value);
            P.Slide? slide = slidePart.Slide;
            if (slide is null) continue;
            foreach (A.Text txt in slide.Descendants<A.Text>())
            {
                totalChars += txt.Text.Length;
            }
        }
        return totalChars;
    }

    private static int ReadPresentationCharsMorion(byte[] pptxBytes)
    {
        PresentationSlidesInspectionReport report = MorionDocument.InspectPresentationSlides(pptxBytes);
        int totalChars = 0;
        foreach (PresentationSlideInfo slide in report.Slides)
        {
            foreach (string line in slide.TextLines)
            {
                totalChars += line.Length;
            }
        }
        return totalChars;
    }

    private static void AddOpenXmlSlide(
        PresentationPart presPart,
        SlideIdList slideIdList,
        uint slideId,
        string title,
        string[] bullets)
    {
        var slidePart = presPart.AddNewPart<SlidePart>();
        var shapeTree = new ShapeTree(
            new P.NonVisualGroupShapeProperties(
                new P.NonVisualDrawingProperties { Id = 1U, Name = "" },
                new P.NonVisualGroupShapeDrawingProperties(),
                new ApplicationNonVisualDrawingProperties()),
            new GroupShapeProperties(new A.TransformGroup()));

        shapeTree.AppendChild(CreateSlideTextShape(2U, "Title", 685800L, 457200L, 10800000L, 914400L, [title], 2800));
        shapeTree.AppendChild(CreateSlideTextShape(3U, "Body", 685800L, 1600200L, 10800000L, 4114800L, bullets, 1800));

        slidePart.Slide = new Slide(new CommonSlideData(shapeTree));
        slidePart.Slide.Save();

        slideIdList.AppendChild(new SlideId
        {
            Id = slideId,
            RelationshipId = presPart.GetIdOfPart(slidePart)
        });
    }

    private static P.Shape CreateSlideTextShape(
        uint id,
        string name,
        long x,
        long y,
        long cx,
        long cy,
        string[] lines,
        int fontSizeHundredthsPt)
    {
        var txBody = new P.TextBody(new A.BodyProperties(), new A.ListStyle());
        foreach (string line in lines)
        {
            txBody.AppendChild(new A.Paragraph(
                new A.Run(
                    new A.RunProperties { FontSize = fontSizeHundredthsPt },
                    new A.Text(line))));
        }

        return new P.Shape(
            new P.NonVisualShapeProperties(
                new P.NonVisualDrawingProperties { Id = id, Name = name },
                new P.NonVisualShapeDrawingProperties(new A.ShapeLocks { NoGrouping = true }),
                new ApplicationNonVisualDrawingProperties()),
            new P.ShapeProperties(
                new A.Transform2D(
                    new A.Offset { X = x, Y = y },
                    new A.Extents { Cx = cx, Cy = cy })),
            txBody);
    }
}
