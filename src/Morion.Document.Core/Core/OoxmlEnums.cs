namespace Morion.Document
{

/// <summary>
/// Supported Open XML package document kinds.
/// </summary>
public enum OoxmlDocumentKind
{
    /// <summary>Represents the unknown member.</summary>
    Unknown = 0,
    /// <summary>Represents the word member.</summary>
    Word = 1,
    /// <summary>Represents the presentation member.</summary>
    Presentation = 2,
    /// <summary>Represents the spreadsheet member.</summary>
    Spreadsheet = 3,
    /// <summary>Represents the theme member.</summary>
    Theme = 4,
    /// <summary>Represents the presentation slide member.</summary>
    PresentationSlide = 5
}

/// <summary>
/// Supported non-macro Microsoft Open XML package and Flat OPC formats.
/// </summary>
public enum OoxmlPackageFormat
{
    /// <summary>Represents the unknown member.</summary>
    Unknown = 0,
    /// <summary>Represents the docx member.</summary>
    Docx = 1,
    /// <summary>Represents the dotx member.</summary>
    Dotx = 2,
    /// <summary>Represents the word flat opc xml member.</summary>
    WordFlatOpcXml = 3,
    /// <summary>Represents the xlsx member.</summary>
    Xlsx = 4,
    /// <summary>Represents the xltx member.</summary>
    Xltx = 5,
    /// <summary>Represents the pptx member.</summary>
    Pptx = 6,
    /// <summary>Represents the potx member.</summary>
    Potx = 7,
    /// <summary>Represents the ppsx member.</summary>
    Ppsx = 8,
    /// <summary>Represents the sldx member.</summary>
    Sldx = 9,
    /// <summary>Represents the thmx member.</summary>
    Thmx = 10
}

/// <summary>
/// Horizontal text alignment options across Word, PowerPoint, and Excel.
/// </summary>
public enum TextAlignment
{
    /// <summary>Represents the left member.</summary>
    Left = 0,
    /// <summary>Represents the center member.</summary>
    Center = 1,
    /// <summary>Represents the right member.</summary>
    Right = 2,
    /// <summary>Represents the justify member.</summary>
    Justify = 3
}

/// <summary>
/// Vertical alignment options for table cells and shapes.
/// </summary>
public enum VerticalAlignment
{
    /// <summary>Represents the top member.</summary>
    Top = 0,
    /// <summary>Represents the middle member.</summary>
    Middle = 1,
    /// <summary>Represents the bottom member.</summary>
    Bottom = 2
}

/// <summary>
/// Page orientation for Word and Excel page setup.
/// </summary>
public enum PageOrientation
{
    /// <summary>Represents the portrait member.</summary>
    Portrait = 0,
    /// <summary>Represents the landscape member.</summary>
    Landscape = 1
}

/// <summary>
/// Built-in visual table presets for Word documents.
/// </summary>
public enum WordTablePreset
{
    /// <summary>Represents the plain member.</summary>
    Plain = 0,
    /// <summary>Represents the grid member.</summary>
    Grid = 1,
    /// <summary>Represents the fluent card member.</summary>
    FluentCard = 2,
    /// <summary>Represents the striped member.</summary>
    Striped = 3,
    /// <summary>Represents the header accent member.</summary>
    HeaderAccent = 4
}

/// <summary>
/// Standard Word highlight color names mapped to <c>w:highlight</c>.
/// </summary>
public enum WordHighlightColor
{
    /// <summary>Represents the none member.</summary>
    None = 0,
    /// <summary>Represents the yellow member.</summary>
    Yellow = 1,
    /// <summary>Represents the green member.</summary>
    Green = 2,
    /// <summary>Represents the cyan member.</summary>
    Cyan = 3,
    /// <summary>Represents the magenta member.</summary>
    Magenta = 4,
    /// <summary>Represents the blue member.</summary>
    Blue = 5,
    /// <summary>Represents the red member.</summary>
    Red = 6,
    /// <summary>Represents the dark blue member.</summary>
    DarkBlue = 7,
    /// <summary>Represents the dark cyan member.</summary>
    DarkCyan = 8,
    /// <summary>Represents the dark green member.</summary>
    DarkGreen = 9,
    /// <summary>Represents the dark magenta member.</summary>
    DarkMagenta = 10,
    /// <summary>Represents the dark red member.</summary>
    DarkRed = 11,
    /// <summary>Represents the dark yellow member.</summary>
    DarkYellow = 12,
    /// <summary>Represents the dark gray member.</summary>
    DarkGray = 13,
    /// <summary>Represents the light gray member.</summary>
    LightGray = 14,
    /// <summary>Represents the black member.</summary>
    Black = 15
}

/// <summary>
/// Standard presentation slide aspect ratio presets.
/// </summary>
public enum SlideSizePreset
{
    /// <summary>Represents the widescreen16x9 member.</summary>
    Widescreen16x9 = 0,
    /// <summary>Represents the standard4x3 member.</summary>
    Standard4x3 = 1
}

/// <summary>
/// DrawingML preset geometry shape kinds for PresentationML slides.
/// </summary>
public enum ShapeKind
{
    /// <summary>Represents the rectangle member.</summary>
    Rectangle = 0,
    /// <summary>Represents the rounded rectangle member.</summary>
    RoundedRectangle = 1,
    /// <summary>Represents the ellipse member.</summary>
    Ellipse = 2,
    /// <summary>Represents the triangle member.</summary>
    Triangle = 3,
    /// <summary>Represents the right arrow member.</summary>
    RightArrow = 4,
    /// <summary>Represents the diamond member.</summary>
    Diamond = 5,
    /// <summary>Represents the star5 member.</summary>
    Star5 = 6,
    /// <summary>Represents the line member.</summary>
    Line = 7
}

/// <summary>
/// Cell border line styles for SpreadsheetML.
/// </summary>
public enum SpreadsheetBorderStyle
{
    /// <summary>Represents the none member.</summary>
    None = 0,
    /// <summary>Represents the thin member.</summary>
    Thin = 1,
    /// <summary>Represents the medium member.</summary>
    Medium = 2,
    /// <summary>Represents the thick member.</summary>
    Thick = 3,
    /// <summary>Represents the dashed member.</summary>
    Dashed = 4,
    /// <summary>Represents the double member.</summary>
    Double = 5
}

/// <summary>
/// Supported raster and vector image formats detected from binary headers or XML markup.
/// </summary>
public enum OoxmlImageFormat
{
    /// <summary>Portable Network Graphics (<c>image/png</c>).</summary>
    Png = 0,
    /// <summary>JPEG raster image (<c>image/jpeg</c>).</summary>
    Jpeg = 1,
    /// <summary>Windows Bitmap (<c>image/bmp</c>).</summary>
    Bmp = 2,
    /// <summary>Graphics Interchange Format (<c>image/gif</c>).</summary>
    Gif = 3,
    /// <summary>WebP image container supporting VP8, VP8L, and VP8X (<c>image/webp</c>).</summary>
    WebP = 4,
    /// <summary>Scalable Vector Graphics XML (<c>image/svg+xml</c>).</summary>
    Svg = 5
}
}

namespace Morion.Document.Word
{
    /// <summary>
    /// Controls whether a Word Table of Contents operates as an index-only field block or
    /// carries manually editable static entries and optional section summaries.
    /// </summary>
    public enum WordTocDisplayMode
    {
        /// <summary>Index-only mode driven by document headings and page numbers.</summary>
        IndexOnly = 0,

        /// <summary>Materialized static TOC entries with editable titles, page numbers, and optional section summaries.</summary>
        StaticContent = 1
    }
}

namespace Morion.Document.Presentation
{
    /// <summary>
    /// Slide transition effect kinds for PresentationML (<c>p:transition</c>),
    /// covering all 21 ECMA-376 transitions, Office 2010 <c>p14:*</c> transitions,
    /// Office 2013 <c>p15:prstTrans</c> transitions, and Office 2019+ <see cref="Morph"/> (<c>p159:morph</c>).
    /// </summary>
    public enum SlideTransitionKind
    {
        /// <summary>No transition effect.</summary>
        None = 0,
        /// <summary>Fade transition (<c>p:fade</c>).</summary>
        Fade = 1,
        /// <summary>Push transition (<c>p:push</c>).</summary>
        Push = 2,
        /// <summary>Wipe transition (<c>p:wipe</c>).</summary>
        Wipe = 3,
        /// <summary>Split transition (<c>p:split</c>).</summary>
        Split = 4,
        /// <summary>Cut transition (<c>p:cut</c>).</summary>
        Cut = 5,
        /// <summary>Dissolve transition (<c>p:dissolve</c>).</summary>
        Dissolve = 6,
        /// <summary>Cover transition (<c>p:cover</c>).</summary>
        Cover = 7,
        /// <summary>Blinds transition (<c>p:blinds</c>).</summary>
        Blinds = 8,
        /// <summary>Checkerboard transition (<c>p:checker</c>).</summary>
        Checker = 9,
        /// <summary>Circle transition (<c>p:circle</c>).</summary>
        Circle = 10,
        /// <summary>Comb transition (<c>p:comb</c>).</summary>
        Comb = 11,
        /// <summary>Diamond transition (<c>p:diamond</c>).</summary>
        Diamond = 12,
        /// <summary>Newsflash transition (<c>p:newsflash</c>).</summary>
        Newsflash = 13,
        /// <summary>Plus transition (<c>p:plus</c>).</summary>
        Plus = 14,
        /// <summary>Pull / uncover transition (<c>p:pull</c>).</summary>
        Pull = 15,
        /// <summary>Random transition (<c>p:random</c>).</summary>
        Random = 16,
        /// <summary>Random bar transition (<c>p:randomBar</c>).</summary>
        RandomBar = 17,
        /// <summary>Strips transition (<c>p:strips</c>).</summary>
        Strips = 18,
        /// <summary>Wedge transition (<c>p:wedge</c>).</summary>
        Wedge = 19,
        /// <summary>Wheel transition (<c>p:wheel</c>).</summary>
        Wheel = 20,
        /// <summary>Zoom transition (<c>p:zoom</c>).</summary>
        Zoom = 21,
        /// <summary>Office 2019+ Morph transition (<c>p159:morph</c> wrapped in <c>mc:AlternateContent</c> with fade fallback).</summary>
        Morph = 22,
        /// <summary>Office 2010 Vortex transition (<c>p14:vortex</c>).</summary>
        Vortex = 23,
        /// <summary>Office 2010 Switch transition (<c>p14:switch</c>).</summary>
        Switch = 24,
        /// <summary>Office 2010 Flip transition (<c>p14:flip</c>).</summary>
        Flip = 25,
        /// <summary>Office 2010 Ripple transition (<c>p14:ripple</c>).</summary>
        Ripple = 26,
        /// <summary>Office 2010 Honeycomb transition (<c>p14:honeycomb</c>).</summary>
        Honeycomb = 27,
        /// <summary>Office 2010 Prism / Cube transition (<c>p14:prism</c>).</summary>
        Prism = 28,
        /// <summary>Office 2010 Doors transition (<c>p14:doors</c>).</summary>
        Doors = 29,
        /// <summary>Office 2010 Window transition (<c>p14:window</c>).</summary>
        Window = 30,
        /// <summary>Office 2010 Ferris wheel transition (<c>p14:ferris</c>).</summary>
        Ferris = 31,
        /// <summary>Office 2010 Conveyor transition (<c>p14:conveyor</c>).</summary>
        Conveyor = 32,
        /// <summary>Office 2010 Rotate transition (<c>p14:prism isContent="1"</c>).</summary>
        Rotate = 33,
        /// <summary>Office 2010 Glitter transition (<c>p14:glitter</c>).</summary>
        Glitter = 34,
        /// <summary>Office 2010 Warp transition (<c>p14:warp</c>).</summary>
        Warp = 35,
        /// <summary>Office 2010 Flythrough transition (<c>p14:flythrough</c>).</summary>
        Flythrough = 36,
        /// <summary>Office 2010 Flash transition (<c>p14:flash</c>).</summary>
        Flash = 37,
        /// <summary>Office 2010 Shred transition (<c>p14:shred</c>).</summary>
        Shred = 38,
        /// <summary>Office 2010 Reveal transition (<c>p14:reveal</c>).</summary>
        Reveal = 39,
        /// <summary>Office 2010 Reverse wheel transition (<c>p14:wheelReverse</c>).</summary>
        WheelReverse = 40,
        /// <summary>Office 2010 Gallery transition (<c>p14:gallery</c>).</summary>
        Gallery = 41,
        /// <summary>Office 2010 Pan transition (<c>p14:pan</c>).</summary>
        Pan = 42,
        /// <summary>Office 2013 Fall Over transition (<c>p15:prstTrans prst="fallOver"</c>).</summary>
        FallOver = 43,
        /// <summary>Office 2013 Drape transition (<c>p15:prstTrans prst="drape"</c>).</summary>
        Drape = 44,
        /// <summary>Office 2013 Curtains transition (<c>p15:prstTrans prst="curtains"</c>).</summary>
        Curtains = 45,
        /// <summary>Office 2013 Wind transition (<c>p15:prstTrans prst="wind"</c>).</summary>
        Wind = 46,
        /// <summary>Office 2013 Prestige transition (<c>p15:prstTrans prst="prestige"</c>).</summary>
        Prestige = 47,
        /// <summary>Office 2013 Fracture transition (<c>p15:prstTrans prst="fracture"</c>).</summary>
        Fracture = 48,
        /// <summary>Office 2013 Crush transition (<c>p15:prstTrans prst="crush"</c>).</summary>
        Crush = 49,
        /// <summary>Office 2013 Peel Off transition (<c>p15:prstTrans prst="peelOff"</c>).</summary>
        PeelOff = 50,
        /// <summary>Office 2013 Double Page Curl transition (<c>p15:prstTrans prst="pageCurlDouble"</c>).</summary>
        PageCurlDouble = 51,
        /// <summary>Office 2013 Single Page Curl transition (<c>p15:prstTrans prst="pageCurlSingle"</c>).</summary>
        PageCurlSingle = 52,
        /// <summary>Office 2013 Airplane transition (<c>p15:prstTrans prst="airplane"</c>).</summary>
        Airplane = 53,
        /// <summary>Office 2013 Origami transition (<c>p15:prstTrans prst="origami"</c>).</summary>
        Origami = 54
    }
}
