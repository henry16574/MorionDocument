using System;

namespace Morion.Document.Word;

/// <summary>
/// Configures Word document page size, orientation, and margins.
/// </summary>
public sealed class WordPageSetup
{
    /// <summary>Gets or sets the width inches.</summary>
    public double WidthInches { get; private set; } = 8.27;
    /// <summary>Gets or sets the height inches.</summary>
    public double HeightInches { get; private set; } = 11.69;
    /// <summary>Gets or sets the orientation.</summary>
    public PageOrientation Orientation { get; private set; } = PageOrientation.Portrait;
    /// <summary>Gets or sets the margin top inches.</summary>
    public double MarginTopInches { get; private set; } = 0.85;
    /// <summary>Gets or sets the margin right inches.</summary>
    public double MarginRightInches { get; private set; } = 0.85;
    /// <summary>Gets or sets the margin bottom inches.</summary>
    public double MarginBottomInches { get; private set; } = 0.85;
    /// <summary>Gets or sets the margin left inches.</summary>
    public double MarginLeftInches { get; private set; } = 0.85;
    /// <summary>Gets the header distance from the top edge of the page in inches (default <c>0.5</c> in = <c>720</c> twips).</summary>
    public double HeaderMarginInches { get; private set; } = 0.5;
    /// <summary>Gets the footer distance from the bottom edge of the page in inches (default <c>0.5</c> in = <c>720</c> twips).</summary>
    public double FooterMarginInches { get; private set; } = 0.5;
    /// <summary>Gets the page gutter margin in inches (default <c>0.0</c> in).</summary>
    public double GutterMarginInches { get; private set; }
    /// <summary>Gets or sets the writing direction.</summary>
    public WordWritingDirection WritingDirection { get; set; } = WordWritingDirection.HorizontalLeftToRight;
    /// <summary>Gets the multi-column layout configuration (<c>w:cols</c>), if configured.</summary>
    public WordColumnsOptions? ColumnsOptions { get; internal set; }
    /// <summary>Gets the page borders configuration (<c>w:pgBorders</c>), if configured.</summary>
    public WordPageBordersOptions? PageBordersOptions { get; internal set; }
    /// <summary>Gets the page numbering configuration (<c>w:pgNumType</c>), if configured.</summary>
    public WordPageNumberingOptions? PageNumberingOptions { get; internal set; }
    /// <summary>Gets the section vertical alignment (<c>w:vAlign</c>), if configured.</summary>
    public WordSectionVerticalAlignment? VerticalAlignment { get; internal set; }
    /// <summary>Gets or sets whether this section uses a different first-page header/footer (<c>w:titlePg</c>).</summary>
    public bool DifferentFirstPage { get; set; }
    /// <summary>Gets the section-level footnote properties (<c>w:sectPr/w:footnotePr</c>), if configured.</summary>
    public WordNotePropertiesOptions? FootnotePropertiesOptions { get; internal set; }
    /// <summary>Gets the section-level endnote properties (<c>w:sectPr/w:endnotePr</c>), if configured.</summary>
    public WordNotePropertiesOptions? EndnotePropertiesOptions { get; internal set; }
    /// <summary>Gets the section line numbering configuration (<c>w:sectPr/w:lnNumType</c>), if configured.</summary>
    public WordLineNumberingOptions? LineNumberingOptions { get; internal set; }
    /// <summary>Gets the section printer paper tray configuration (<c>w:sectPr/w:paperSrc</c>), if configured.</summary>
    public WordPaperSourceOptions? PaperSourceOptions { get; internal set; }
    /// <summary>Gets whether form-field protection is enabled for this section (<c>w:sectPr/w:formProt</c>), if specified.</summary>
    public bool? FormProtectionEnabled { get; internal set; }
    /// <summary>Gets the optional binary printer settings payload (<c>word/printerSettings/printerSettingsN.bin</c>).</summary>
    public byte[]? PrinterSettingsBytes { get; internal set; }

    /// <summary>Performs the with writing direction operation.</summary>
    public WordPageSetup WithWritingDirection(WordWritingDirection direction)
    {
        WritingDirection = direction;
        return this;
    }

    /// <summary>Performs the horizontal left to right operation.</summary>
    public WordPageSetup HorizontalLeftToRight() => WithWritingDirection(WordWritingDirection.HorizontalLeftToRight);
    /// <summary>Performs the horizontal right to left operation.</summary>
    public WordPageSetup HorizontalRightToLeft() => WithWritingDirection(WordWritingDirection.HorizontalRightToLeft);
    /// <summary>Performs the vertical right to left operation.</summary>
    public WordPageSetup VerticalRightToLeft() => WithWritingDirection(WordWritingDirection.VerticalRightToLeft);
    /// <summary>Performs the vertical left to right operation.</summary>
    public WordPageSetup VerticalLeftToRight() => WithWritingDirection(WordWritingDirection.VerticalLeftToRight);

    /// <summary>Performs the a4 operation.</summary>
    public WordPageSetup A4()
    {
        WidthInches = 8.2677;
        HeightInches = 11.6929;
        return this;
    }

    /// <summary>Performs the letter operation.</summary>
    public WordPageSetup Letter()
    {
        WidthInches = 8.5;
        HeightInches = 11.0;
        return this;
    }

    /// <summary>Performs the size inches operation.</summary>
    public WordPageSetup SizeInches(double widthInches, double heightInches)
    {
        if (!double.IsFinite(widthInches) || widthInches <= 0.0)
        {
            throw new ArgumentOutOfRangeException(nameof(widthInches), "Page width must be a positive finite number.");
        }

        if (!double.IsFinite(heightInches) || heightInches <= 0.0)
        {
            throw new ArgumentOutOfRangeException(nameof(heightInches), "Page height must be a positive finite number.");
        }

        WidthInches = widthInches;
        HeightInches = heightInches;
        return this;
    }

    /// <summary>Performs the portrait operation.</summary>
    public WordPageSetup Portrait()
    {
        Orientation = PageOrientation.Portrait;
        return this;
    }

    /// <summary>Performs the landscape operation.</summary>
    public WordPageSetup Landscape()
    {
        Orientation = PageOrientation.Landscape;
        return this;
    }

    /// <summary>Performs the margins inches operation.</summary>
    public WordPageSetup MarginsInches(double all) => MarginsInches(all, all, all, all);

    /// <summary>Performs the margins inches operation.</summary>
    public WordPageSetup MarginsInches(double top, double right, double bottom, double left)
    {
        ValidateMargin(top, nameof(top));
        ValidateMargin(right, nameof(right));
        ValidateMargin(bottom, nameof(bottom));
        ValidateMargin(left, nameof(left));
        MarginTopInches = top;
        MarginRightInches = right;
        MarginBottomInches = bottom;
        MarginLeftInches = left;
        return this;
    }

    /// <summary>Performs the margins cm operation.</summary>
    public WordPageSetup MarginsCm(double all) => MarginsCm(all, all, all, all);

    /// <summary>Performs the margins cm operation.</summary>
    public WordPageSetup MarginsCm(double top, double right, double bottom, double left)
    {
        ValidateMargin(top, nameof(top));
        ValidateMargin(right, nameof(right));
        ValidateMargin(bottom, nameof(bottom));
        ValidateMargin(left, nameof(left));
        const double cmPerInch = 2.54;
        MarginTopInches = top / cmPerInch;
        MarginRightInches = right / cmPerInch;
        MarginBottomInches = bottom / cmPerInch;
        MarginLeftInches = left / cmPerInch;
        return this;
    }

    /// <summary>Sets custom header, footer, and gutter margin distances in inches (<c>w:pgMar</c>).</summary>
    public WordPageSetup HeaderFooterMarginsInches(double headerInches, double footerInches, double gutterInches = 0.0)
    {
        ValidateMargin(headerInches, nameof(headerInches));
        ValidateMargin(footerInches, nameof(footerInches));
        ValidateMargin(gutterInches, nameof(gutterInches));
        HeaderMarginInches = headerInches;
        FooterMarginInches = footerInches;
        GutterMarginInches = gutterInches;
        return this;
    }

    /// <summary>Configures a multi-column section layout (<c>w:cols</c>).</summary>
    public WordPageSetup Columns(
        int count,
        double spaceInches = 0.5,
        bool separator = false,
        bool equalWidth = true,
        double[]? columnWidthsInches = null)
    {
        if (count < 1 || count > 45)
        {
            throw new ArgumentOutOfRangeException(nameof(count), count, "Column count must be between 1 and 45.");
        }

        ValidateMargin(spaceInches, nameof(spaceInches));
        if (columnWidthsInches is not null)
        {
            for (int i = 0; i < columnWidthsInches.Length; i++)
            {
                if (!double.IsFinite(columnWidthsInches[i]) || columnWidthsInches[i] <= 0.0)
                {
                    throw new ArgumentOutOfRangeException(nameof(columnWidthsInches), columnWidthsInches[i], "Column width must be a positive finite number.");
                }
            }
        }

        ColumnsOptions = new WordColumnsOptions
        {
            Count = count,
            SpaceInches = spaceInches,
            Separator = separator,
            EqualWidth = equalWidth,
            ColumnWidthsInches = columnWidthsInches is null ? null : (double[])columnWidthsInches.Clone()
        };
        return this;
    }

    /// <summary>Configures section page borders (<c>w:pgBorders</c>).</summary>
    public WordPageSetup PageBorders(Action<WordPageBordersOptions> configure)
    {
        ArgumentNullException.ThrowIfNull(configure);
        PageBordersOptions ??= new WordPageBordersOptions();
        configure(PageBordersOptions);
        return this;
    }

    /// <summary>Configures section page numbering start value and format (<c>w:pgNumType</c>).</summary>
    public WordPageSetup PageNumbering(int? start = null, WordPageNumberingFormat format = WordPageNumberingFormat.Decimal)
    {
        if (start.HasValue && start.Value < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(start), start, "Page number start must be non-negative.");
        }

        if (!Enum.IsDefined(format))
        {
            throw new ArgumentOutOfRangeException(nameof(format), format, "Unsupported page number format.");
        }

        PageNumberingOptions = new WordPageNumberingOptions { Start = start, Format = format };
        return this;
    }

    /// <summary>Sets section vertical text alignment (<c>w:vAlign</c>).</summary>
    public WordPageSetup VerticalAlign(WordSectionVerticalAlignment alignment)
    {
        if (!Enum.IsDefined(alignment))
        {
            throw new ArgumentOutOfRangeException(nameof(alignment), alignment, "Unsupported section vertical alignment.");
        }

        VerticalAlignment = alignment;
        return this;
    }

    /// <summary>Enables or disables the different first-page header/footer flag (<c>w:titlePg</c>).</summary>
    public WordPageSetup WithDifferentFirstPage(bool enabled = true)
    {
        DifferentFirstPage = enabled;
        return this;
    }

    /// <summary>Configures section-level footnote placement and numbering (<c>w:sectPr/w:footnotePr</c>).</summary>
    public WordPageSetup FootnoteProperties(Action<WordNotePropertiesOptions> configure)
    {
        ArgumentNullException.ThrowIfNull(configure);
        FootnotePropertiesOptions ??= new WordNotePropertiesOptions();
        configure(FootnotePropertiesOptions);
        return this;
    }

    /// <summary>Configures section-level endnote placement and numbering (<c>w:sectPr/w:endnotePr</c>).</summary>
    public WordPageSetup EndnoteProperties(Action<WordNotePropertiesOptions> configure)
    {
        ArgumentNullException.ThrowIfNull(configure);
        EndnotePropertiesOptions ??= new WordNotePropertiesOptions();
        configure(EndnotePropertiesOptions);
        return this;
    }

    /// <summary>Configures section line numbering (<c>w:sectPr/w:lnNumType</c>).</summary>
    public WordPageSetup LineNumbering(
        int countBy = 1,
        int start = 1,
        int? distanceTwips = null,
        WordLineNumberRestart restart = WordLineNumberRestart.NewPage)
    {
        if (countBy <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(countBy), countBy, "Line numbering countBy must be positive.");
        }

        if (start < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(start), start, "Line numbering start must be non-negative.");
        }

        if (distanceTwips.HasValue && distanceTwips.Value < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(distanceTwips), distanceTwips, "Line numbering distance must be non-negative.");
        }

        if (!Enum.IsDefined(restart))
        {
            throw new ArgumentOutOfRangeException(nameof(restart), restart, "Unsupported line numbering restart mode.");
        }

        LineNumberingOptions = new WordLineNumberingOptions
        {
            CountBy = countBy,
            Start = start,
            DistanceTwips = distanceTwips,
            Restart = restart
        };
        return this;
    }

    /// <summary>Configures printer paper source trays for the section (<c>w:sectPr/w:paperSrc</c>).</summary>
    public WordPageSetup PaperSource(int? firstPageTray, int? otherPagesTray = null)
    {
        if (firstPageTray.HasValue && firstPageTray.Value < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(firstPageTray), firstPageTray, "Tray code must be non-negative.");
        }

        if (otherPagesTray.HasValue && otherPagesTray.Value < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(otherPagesTray), otherPagesTray, "Tray code must be non-negative.");
        }

        PaperSourceOptions = new WordPaperSourceOptions
        {
            FirstPageTray = firstPageTray,
            OtherPagesTray = otherPagesTray
        };
        return this;
    }

    /// <summary>Enables or disables section form protection (<c>w:sectPr/w:formProt</c>).</summary>
    public WordPageSetup FormProtection(bool enabled = true)
    {
        FormProtectionEnabled = enabled;
        return this;
    }

    /// <summary>Attaches binary printer settings (<c>WordprocessingPrinterSettingsPart</c>) to this section.</summary>
    public WordPageSetup PrinterSettings(byte[] printerSettingsBytes)
    {
        ArgumentNullException.ThrowIfNull(printerSettingsBytes);
        if (printerSettingsBytes.Length == 0)
        {
            throw new ArgumentException("Printer settings payload cannot be empty.", nameof(printerSettingsBytes));
        }

        PrinterSettingsBytes = (byte[])printerSettingsBytes.Clone();
        return this;
    }

    private static void ValidateMargin(double value, string paramName)
    {
        if (!double.IsFinite(value) || value < 0.0)
        {
            throw new ArgumentOutOfRangeException(paramName, "Page margin must be a non-negative finite number.");
        }
    }

    internal int EffectiveWidthTwips => OoxmlUnits.InchesToTwips(
        Orientation == PageOrientation.Landscape ? System.Math.Max(WidthInches, HeightInches) : System.Math.Min(WidthInches, HeightInches));

    internal int EffectiveHeightTwips => OoxmlUnits.InchesToTwips(
        Orientation == PageOrientation.Landscape ? System.Math.Min(WidthInches, HeightInches) : System.Math.Max(WidthInches, HeightInches));

    internal int MarginTopTwips => OoxmlUnits.InchesToTwips(MarginTopInches);
    internal int MarginRightTwips => OoxmlUnits.InchesToTwips(MarginRightInches);
    internal int MarginBottomTwips => OoxmlUnits.InchesToTwips(MarginBottomInches);
    internal int MarginLeftTwips => OoxmlUnits.InchesToTwips(MarginLeftInches);
    internal int HeaderMarginTwips => OoxmlUnits.InchesToTwips(HeaderMarginInches);
    internal int FooterMarginTwips => OoxmlUnits.InchesToTwips(FooterMarginInches);
    internal int GutterMarginTwips => OoxmlUnits.InchesToTwips(GutterMarginInches);

    internal int ContentWidthTwips => System.Math.Max(1440, EffectiveWidthTwips - MarginLeftTwips - MarginRightTwips);
    internal long ContentWidthEmu => (long)ContentWidthTwips * 635L;
}
