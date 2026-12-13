namespace Core.Printing;

/// <summary>Din is the even, engineered face of road signs; DinNarrow is its condensed cut, for more on a line.</summary>
public enum PrintFont { Sans, Serif, Heavy, Mono, Din, DinNarrow }

/// <summary>Oxford is the book printer's rule: a thick line with a thin one under it.</summary>
public enum PrintRule { Solid, Dashed, Oxford }

/// <summary>
/// How a line is drawn when it is not one of the plain kinds: sizes and distances are in printer dots (576 across 80 mm paper, 8 per mm).
/// A document with any such line always goes to the printer as a picture, because the printer's own letters cannot do this.
/// </summary>
public sealed record PrintLook
{
    /// <summary>Letter size of the line (the plain lines use 26).</summary>
    public float Size { get; init; } = 26f;

    public PrintFont Font { get; init; } = PrintFont.Sans;

    public bool Bold { get; init; }

    public bool Italic { get; init; }

    /// <summary>The right column of a two-column row, when it differs from the left one.</summary>
    public float? RightSize { get; init; }

    public bool? RightBold { get; init; }

    /// <summary>White letters on a black band across the paper.</summary>
    public bool Inverse { get; init; }

    /// <summary>
    /// Sets a one-column line as big as the paper allows: <see cref="Size"/> becomes the most it may grow to, and a text too long for one
    /// line is broken into even lines of one size. For a store name or a total that should carry the slip.
    /// </summary>
    public bool Fit { get; init; }

    /// <summary>White space above the line.</summary>
    public float Before { get; init; }

    /// <summary>White space below the line.</summary>
    public float After { get; init; }

    /// <summary>Space inside the band above the letters. Bands that follow each other without white space join into one.</summary>
    public float PadTop { get; init; }

    /// <summary>Space inside the band below the letters.</summary>
    public float PadBottom { get; init; }

    /// <summary>Line height as a share of <see cref="Size"/>.</summary>
    public float Spacing { get; init; } = 1.35f;

    /// <summary>Dots filling the gap of a two-column row, as on a menu.</summary>
    public bool Leader { get; init; }

    /// <summary>For a separator: the kind of line and how thick.</summary>
    public PrintRule Rule { get; init; } = PrintRule.Solid;

    public float Thickness { get; init; } = 2f;
}

/// <summary>One column of a table row. <paramref name="Width"/> is its share of the paper; the shares of a row add up to 1. A null <paramref name="Bold"/> follows the line.</summary>
public sealed record PrintCell(string Text, float Width, PrintAlign Align = PrintAlign.Left, bool? Bold = null);
