using System.Drawing.Drawing2D;
using System.Drawing.Text;

namespace CoduoStudio.Ui;

/// <summary>
/// The Studio's look, in one place: Coduo's navy and blue with the teal of the mark, a light work area of white cards, and Segoe UI
/// Variable where Windows has it. Sizes go through <see cref="S"/> so the window is as crisp at 150 % as at 100 %.
/// </summary>
internal static class Theme
{
    // Rail (the dark column on the left).
    public static readonly Color Rail = Color.FromArgb(11, 19, 43);
    public static readonly Color RailHover = Color.FromArgb(22, 33, 68);
    public static readonly Color RailSelected = Color.FromArgb(30, 44, 92);
    public static readonly Color RailText = Color.FromArgb(160, 172, 208);
    public static readonly Color RailMuted = Color.FromArgb(98, 110, 150);

    // Brand.
    public static readonly Color Brand = Color.FromArgb(109, 141, 240);   // the mark's blue
    public static readonly Color Teal = Color.FromArgb(61, 219, 203);     // the mark's dots
    public static readonly Color Navy = Color.FromArgb(30, 58, 138);

    // Work area.
    public static readonly Color Page = Color.FromArgb(243, 245, 250);
    public static readonly Color Card = Color.White;
    public static readonly Color Line = Color.FromArgb(226, 230, 239);
    public static readonly Color LineStrong = Color.FromArgb(203, 210, 225);
    public static readonly Color Ink = Color.FromArgb(18, 24, 43);
    public static readonly Color Muted = Color.FromArgb(104, 113, 140);
    public static readonly Color Faint = Color.FromArgb(246, 248, 252);

    public static readonly Color Primary = Color.FromArgb(76, 104, 236);
    public static readonly Color PrimaryHover = Color.FromArgb(62, 89, 222);
    public static readonly Color PrimaryPressed = Color.FromArgb(50, 74, 200);
    public static readonly Color PrimarySoft = Color.FromArgb(236, 240, 255);

    public static readonly Color Good = Color.FromArgb(16, 140, 100);
    public static readonly Color GoodSoft = Color.FromArgb(226, 246, 238);
    public static readonly Color Warn = Color.FromArgb(180, 96, 8);
    public static readonly Color WarnSoft = Color.FromArgb(253, 242, 224);
    public static readonly Color Bad = Color.FromArgb(206, 52, 52);
    public static readonly Color BadSoft = Color.FromArgb(253, 233, 233);

    public static readonly Color Console = Color.FromArgb(14, 20, 38);
    public static readonly Color ConsoleText = Color.FromArgb(206, 214, 236);

    private static float _scale = 1f;

    /// <summary>Called once with the window's DPI, before anything is built.</summary>
    public static void UseDpi(int dpi) => _scale = dpi / 96f;

    /// <summary>A size in 96-DPI pixels, scaled to the screen.</summary>
    public static int S(int px) => (int)Math.Round(px * _scale);

    public static float Sf(float px) => px * _scale;

    public static Padding S(int left, int top, int right, int bottom) => new(S(left), S(top), S(right), S(bottom));

    // ---- type -------------------------------------------------------------------------------

    private static readonly HashSet<string> Installed =
        new(new InstalledFontCollection().Families.Select(f => f.Name), StringComparer.OrdinalIgnoreCase);

    private static string Pick(params string[] names) => names.FirstOrDefault(Installed.Contains) ?? "Segoe UI";

    private static readonly string TextFamily = Pick("Segoe UI Variable Text", "Segoe UI");
    private static readonly string DisplayFamily = Pick("Segoe UI Variable Display Semib", "Segoe UI Semibold");
    private static readonly string TextSemiFamily = Pick("Segoe UI Variable Text Semibold", "Segoe UI Semibold");
    private static readonly string MonoFamily = Pick("Cascadia Mono", "Consolas");

    /// <summary>The icon font: Segoe Fluent Icons on Windows 11, Segoe MDL2 Assets on 10 (same code points for what is used here).</summary>
    public static readonly string IconFamily = Pick("Segoe Fluent Icons", "Segoe MDL2 Assets");

    private static readonly Dictionary<(string, float, FontStyle), Font> Fonts = [];

    private static Font Get(string family, float size, FontStyle style)
    {
        if (!Fonts.TryGetValue((family, size, style), out var font))
            Fonts[(family, size, style)] = font = new Font(family, size, style, GraphicsUnit.Point);
        return font;
    }

    public static Font Body => Get(TextFamily, 9.75f, FontStyle.Regular);
    public static Font BodyStrong => Get(TextSemiFamily, 9.75f, FontStyle.Regular);
    public static Font Small => Get(TextFamily, 8.75f, FontStyle.Regular);
    public static Font SmallStrong => Get(TextSemiFamily, 8.75f, FontStyle.Regular);
    public static Font Label => Get(TextSemiFamily, 9f, FontStyle.Regular);
    public static Font CardTitle => Get(DisplayFamily, 12f, FontStyle.Regular);
    public static Font PageTitle => Get(DisplayFamily, 20f, FontStyle.Regular);
    public static Font Brandmark => Get(DisplayFamily, 13.5f, FontStyle.Regular);
    public static Font Mono => Get(MonoFamily, 10.5f, FontStyle.Regular);
    public static Font MonoLarge => Get(MonoFamily, 12.5f, FontStyle.Regular);
    public static Font MonoSmall => Get(MonoFamily, 9f, FontStyle.Regular);
    public static Font Icon(float size) => Get(IconFamily, size, FontStyle.Regular);

    // ---- glyphs (Segoe Fluent Icons / MDL2 code points) -----------------------------------------

    public const string GlyphKey = "";
    public const string GlyphPackage = "";
    public const string GlyphPhoto = "";
    public const string GlyphUpload = "";
    public const string GlyphFolder = "";
    public const string GlyphCheck = "";
    public const string GlyphError = "";
    public const string GlyphWarning = "";
    public const string GlyphCopy = "";
    public const string GlyphSave = "";
    public const string GlyphCloud = "";
    public const string GlyphPlay = "";
    public const string GlyphStop = "";
    public const string GlyphDownload = "";
    public const string GlyphClear = "";
    public const string GlyphRefresh = "";
    public const string GlyphShield = "";
    public const string GlyphColor = "";
    public const string GlyphCalendar = "\uE787";
    public const string GlyphSparkle = "";

    [System.Runtime.InteropServices.DllImport("uxtheme.dll", CharSet = System.Runtime.InteropServices.CharSet.Unicode)]
    private static extern int SetWindowTheme(IntPtr hwnd, string? appName, string? idList);

    /// <summary>Gives a box on a dark card dark scroll bars (Windows 10 1809 and later; older Windows keeps the light ones).</summary>
    public static void DarkScrollbars(Control control)
    {
        void Apply() { try { SetWindowTheme(control.Handle, "DarkMode_Explorer", null); } catch (EntryPointNotFoundException) { } }
        if (control.IsHandleCreated) Apply();
        control.HandleCreated += (_, _) => Apply();
    }

    // ---- drawing helpers --------------------------------------------------------------------------

    public static GraphicsPath Round(RectangleF r, float radius)
    {
        var path = new GraphicsPath();
        var d = Math.Min(radius * 2, Math.Min(r.Width, r.Height));
        if (d <= 0.5f)
        {
            path.AddRectangle(r);
            return path;
        }
        path.AddArc(r.X, r.Y, d, d, 180, 90);
        path.AddArc(r.Right - d, r.Y, d, d, 270, 90);
        path.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
        path.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
        path.CloseFigure();
        return path;
    }

    public static void Smooth(Graphics g)
    {
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.PixelOffsetMode = PixelOffsetMode.HighQuality;
        g.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;
    }

    /// <summary>A small arrow in the middle of <paramref name="box"/>, pointing to (<paramref name="dx"/>, <paramref name="dy"/>). A line, not
    /// a glyph: ClearType leaves coloured edges on an icon this thin.</summary>
    public static void Chevron(Graphics g, RectangleF box, int dx, int dy, float size, Color color)
    {
        var (x, y, half, depth) = (box.X + box.Width / 2, box.Y + box.Height / 2, Sf(size), Sf(size) / 2);
        using var pen = new Pen(color, Sf(1.5f)) { LineJoin = LineJoin.Round, StartCap = LineCap.Round, EndCap = LineCap.Round };
        g.DrawLines(pen, dx != 0
            ? [new PointF(x - dx * depth, y - half), new PointF(x + dx * depth, y), new PointF(x - dx * depth, y + half)]
            : [new PointF(x - half, y - dy * depth), new PointF(x, y + dy * depth), new PointF(x + half, y - dy * depth)]);
    }

    /// <summary>The nearest ancestor background that is actually painted (what rounded corners must blend into).</summary>
    public static Color BackOf(Control? c)
    {
        for (; c is not null; c = c.Parent)
            if (c.BackColor.A == 255) return c.BackColor;
        return Page;
    }

    public static Color Mix(Color a, Color b, float t) => Color.FromArgb(
        (int)(a.A + (b.A - a.A) * t), (int)(a.R + (b.R - a.R) * t), (int)(a.G + (b.G - a.G) * t), (int)(a.B + (b.B - a.B) * t));

    /// <summary>
    /// The Coduo Studio mark (an easel with the family's two eyes on its canvas, from coduo-studio-brand-kit) drawn at <paramref name="box"/>.
    /// Kit geometry, in mark units: canvas 58 x 40 (r 10) at (-29, -33), legs from (+-12, 7) to (+-22, 32) and (0, 7) to (0, 26),
    /// eyes r 5.5 at (+-9.5, -13), lines 8 with round caps; about 66 x 73 overall, centred half a unit high.
    /// </summary>
    public static void DrawMark(Graphics g, RectangleF box, Color outline, Color eyes)
    {
        var unit = Math.Min(box.Width / 74f, box.Height / 74f);
        float X(float v) => box.X + box.Width / 2 + v * unit;
        float Y(float v) => box.Y + box.Height / 2 + (v + 0.5f) * unit;
        using var pen = new Pen(outline, 8 * unit) { LineJoin = LineJoin.Round, StartCap = LineCap.Round, EndCap = LineCap.Round };
        using (var canvas = Round(new RectangleF(X(-29), Y(-33), 58 * unit, 40 * unit), 10 * unit)) g.DrawPath(pen, canvas);
        g.DrawLine(pen, X(-12), Y(7), X(-22), Y(32));
        g.DrawLine(pen, X(12), Y(7), X(22), Y(32));
        g.DrawLine(pen, X(0), Y(7), X(0), Y(26));
        using var eye = new SolidBrush(eyes);
        g.FillEllipse(eye, X(-15f), Y(-18.5f), 11 * unit, 11 * unit);
        g.FillEllipse(eye, X(4f), Y(-18.5f), 11 * unit, 11 * unit);
    }
}
