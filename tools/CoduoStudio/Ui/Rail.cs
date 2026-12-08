using static CoduoStudio.Ui.Theme;

namespace CoduoStudio.Ui;

/// <summary>The dark column on the left: the Coduo mark, the Studio's name and one entry per page.</summary>
internal sealed class Rail : Control
{
    private readonly List<(string Glyph, string Title, string Note)> _items = [];
    private int _selected;
    private int _hover = -1;

    public Rail()
    {
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer
                 | ControlStyles.ResizeRedraw | ControlStyles.Selectable, true);
        BackColor = Theme.Rail;
        Width = S(248);
        Dock = DockStyle.Left;
        TabStop = true;
    }

    public event EventHandler? SelectedChanged;

    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    public int Selected
    {
        get => _selected;
        set
        {
            value = Math.Clamp(value, 0, _items.Count - 1);
            if (value == _selected) return;
            _selected = value;
            Invalidate();
            SelectedChanged?.Invoke(this, EventArgs.Empty);
        }
    }

    public void Add(string glyph, string title, string note) => _items.Add((glyph, title, note));

    private const int ListTop = 118;
    private const int ItemHeight = 58;

    private Rectangle Item(int i) => new(S(14), S(ListTop) + i * S(ItemHeight + 4), Width - S(28), S(ItemHeight));

    private int Hit(Point p)
    {
        for (var i = 0; i < _items.Count; i++)
            if (Item(i).Contains(p)) return i;
        return -1;
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        var hit = Hit(e.Location);
        Cursor = hit >= 0 ? Cursors.Hand : Cursors.Default;
        if (hit != _hover) { _hover = hit; Invalidate(); }
        base.OnMouseMove(e);
    }

    protected override void OnMouseLeave(EventArgs e) { _hover = -1; Invalidate(); base.OnMouseLeave(e); }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        var hit = Hit(e.Location);
        if (hit >= 0) Selected = hit;
        base.OnMouseDown(e);
    }

    protected override bool IsInputKey(Keys keyData) => keyData is Keys.Up or Keys.Down || base.IsInputKey(keyData);

    protected override void OnKeyDown(KeyEventArgs e)
    {
        if (e.KeyCode == Keys.Up) Selected--;
        else if (e.KeyCode == Keys.Down) Selected++;
        base.OnKeyDown(e);
    }

    protected override void OnGotFocus(EventArgs e) { Invalidate(); base.OnGotFocus(e); }
    protected override void OnLostFocus(EventArgs e) { Invalidate(); base.OnLostFocus(e); }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.Clear(Theme.Rail);
        Smooth(g);

        // A soft glow of the brand blue behind the mark.
        using (var glow = new System.Drawing.Drawing2D.GraphicsPath())
        {
            glow.AddEllipse(-S(90), -S(120), S(320), S(260));
            using var brush = new System.Drawing.Drawing2D.PathGradientBrush(glow)
            {
                CenterColor = Color.FromArgb(46, Brand),
                SurroundColors = [Color.FromArgb(0, Brand)],
            };
            g.FillPath(brush, glow);
        }

        // Mark and name.
        var mark = new RectangleF(S(20), S(28), S(42), S(42));
        using (var tile = Round(mark, Sf(10)))
        using (var tileBrush = new SolidBrush(Color.FromArgb(28, 40, 82)))
            g.FillPath(tileBrush, tile);
        DrawMark(g, RectangleF.Inflate(mark, -Sf(5), -Sf(5)), Brand, Teal);
        var flags = TextFormatFlags.Left | TextFormatFlags.NoPadding | TextFormatFlags.SingleLine;
        var nameWidth = TextRenderer.MeasureText(g, "Coduo", Brandmark, Size.Empty, flags).Width;
        TextRenderer.DrawText(g, "Coduo", Brandmark, new Point(S(72), S(30)), Color.White, flags);
        TextRenderer.DrawText(g, "Studio", Brandmark, new Point(S(72) + nameWidth + S(5), S(30)), Teal, flags);
        TextRenderer.DrawText(g, "Owner tools on this PC", Small, new Point(S(72), S(54)), RailMuted, flags);

        TextRenderer.DrawText(g, "TOOLS", SmallStrong, new Point(S(26), S(ListTop - 24)), RailMuted, flags);

        for (var i = 0; i < _items.Count; i++)
        {
            var box = Item(i);
            var on = i == _selected;
            if (on || i == _hover)
            {
                using var path = Round(box, Sf(12));
                using var brush = new SolidBrush(on ? RailSelected : RailHover);
                g.FillPath(brush, path);
            }
            if (on)
            {
                using var bar = Round(new RectangleF(box.X + Sf(1), box.Y + Sf(16), Sf(3.5f), box.Height - Sf(32)), Sf(2));
                using var brush = new SolidBrush(Teal);
                g.FillPath(brush, bar);
            }

            // Icon tile.
            var tileBox = new Rectangle(box.X + S(14), box.Y + (box.Height - S(32)) / 2, S(32), S(32));
            using (var tile = Round(tileBox, Sf(9)))
            using (var brush = new SolidBrush(on ? Color.FromArgb(44, 62, 124) : Color.FromArgb(20, 30, 62)))
                g.FillPath(brush, tile);
            TextRenderer.DrawText(g, _items[i].Glyph, Icon(11f), tileBox, on ? Teal : RailText,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);

            var textLeft = tileBox.Right + S(12);
            var textWidth = box.Right - textLeft - S(8);
            TextRenderer.DrawText(g, _items[i].Title, BodyStrong, new Rectangle(textLeft, box.Y + S(10), textWidth, S(20)),
                on ? Color.White : Color.FromArgb(214, 221, 240), flags | TextFormatFlags.EndEllipsis);
            TextRenderer.DrawText(g, _items[i].Note, Small, new Rectangle(textLeft, box.Y + S(30), textWidth, S(18)),
                on ? RailText : RailMuted, flags | TextFormatFlags.EndEllipsis);

            if (on && Focused && ShowFocusCues)
            {
                using var path = Round(RectangleF.Inflate(box, -Sf(2), -Sf(2)), Sf(10));
                using var pen = new Pen(Color.FromArgb(120, Teal), Sf(1));
                g.DrawPath(pen, path);
            }
        }

        // Footer: which PC, which build.
        var version = typeof(Rail).Assembly.GetName().Version;
        using (var pen = new Pen(Color.FromArgb(28, 40, 76), Sf(1)))
            g.DrawLine(pen, S(22), Height - S(70), Width - S(22), Height - S(70));
        TextRenderer.DrawText(g, GlyphShield, Icon(10f), new Rectangle(S(22), Height - S(56), S(18), S(18)), Teal,
            TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
        TextRenderer.DrawText(g, "Never give this app to a customer", Small, new Point(S(46), Height - S(55)), RailText, flags);
        TextRenderer.DrawText(g, $"{Environment.MachineName}  ·  v{version?.ToString(3)}", Small, new Point(S(46), Height - S(35)), RailMuted, flags);
    }
}
