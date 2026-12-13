using System.ComponentModel;
using static CoduoStudio.Ui.Theme;

namespace CoduoStudio.Ui;

internal enum ButtonLook { Primary, Secondary, Ghost, Danger }

/// <summary>A rounded button in the Studio's colours. Still a real <see cref="Button"/>, so Enter, AcceptButton and Click work as before.</summary>
internal sealed class PillButton : Button
{
    private bool _hover, _down;
    private ButtonLook _look;
    private string? _glyph;
    private bool _compact;

    public PillButton(string text, ButtonLook look = ButtonLook.Secondary, string? glyph = null)
    {
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
        FlatStyle = FlatStyle.Flat;
        FlatAppearance.BorderSize = 0;
        Cursor = Cursors.Hand;
        Font = BodyStrong;
        Text = text;
        _look = look;
        _glyph = glyph;
        AutoSize = true;
        AutoSizeMode = AutoSizeMode.GrowAndShrink;
        Margin = S(0, 0, 8, 0);
    }

    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public ButtonLook Look { get => _look; set { _look = value; Invalidate(); } }

    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public string? Glyph { get => _glyph; set { _glyph = value; PerformLayout(); Invalidate(); } }

    /// <summary>A small chip-sized button (quick picks such as "30 days" or the next version numbers).</summary>
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public bool Compact { get => _compact; set { _compact = value; Font = value ? SmallStrong : BodyStrong; PerformLayout(); Invalidate(); } }

    public override Size GetPreferredSize(Size proposedSize)
    {
        var text = string.IsNullOrEmpty(Text) ? 0 : TextRenderer.MeasureText(Text, Font).Width;
        var glyph = _glyph is null ? 0 : S(16) + (text > 0 ? S(8) : 0);
        var height = _compact ? S(30) : S(38);
        return new Size(Math.Max(height, text + glyph + S(text > 0 ? (_compact ? 20 : 30) : 22)), height);
    }

    protected override void OnMouseEnter(EventArgs e) { _hover = true; Invalidate(); base.OnMouseEnter(e); }
    protected override void OnMouseLeave(EventArgs e) { _hover = _down = false; Invalidate(); base.OnMouseLeave(e); }
    protected override void OnMouseDown(MouseEventArgs e) { _down = e.Button == MouseButtons.Left; Invalidate(); base.OnMouseDown(e); }
    protected override void OnMouseUp(MouseEventArgs e) { _down = false; Invalidate(); base.OnMouseUp(e); }
    protected override void OnEnabledChanged(EventArgs e) { Invalidate(); base.OnEnabledChanged(e); }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        var back = BackOf(Parent);
        g.Clear(back);
        Smooth(g);

        var (fill, border, ink) = _look switch
        {
            ButtonLook.Primary => (_down ? PrimaryPressed : _hover ? PrimaryHover : Primary, Color.Empty, Color.White),
            ButtonLook.Danger => (_hover ? BadSoft : Color.White, _hover ? Bad : Mix(Bad, Color.White, 0.55f), Bad),
            ButtonLook.Ghost => (_down ? Mix(PrimarySoft, Primary, 0.12f) : _hover ? PrimarySoft : back, Color.Empty, Primary),
            _ => (_down ? PrimarySoft : _hover ? Faint : Color.White, _hover ? Mix(LineStrong, Primary, 0.6f) : LineStrong, Ink),
        };
        if (!Enabled)
        {
            fill = _look == ButtonLook.Primary ? Mix(Primary, back, 0.55f) : fill == back ? back : Color.FromArgb(250, 251, 253);
            border = border.IsEmpty ? border : Line;
            ink = _look == ButtonLook.Primary ? Color.FromArgb(235, 239, 255) : Mix(Muted, back, 0.35f);
        }

        var r = new RectangleF(0.5f, 0.5f, Width - 1.5f, Height - 1.5f);
        using (var path = Round(r, _compact ? r.Height / 2 : Sf(9)))
        {
            using var brush = new SolidBrush(fill);
            g.FillPath(brush, path);
            if (!border.IsEmpty)
            {
                using var pen = new Pen(border, Sf(1));
                g.DrawPath(pen, path);
            }
        }
        if (Focused && ShowFocusCues)
        {
            using var ring = Round(RectangleF.Inflate(r, -Sf(2.5f), -Sf(2.5f)), Sf(7));
            using var pen = new Pen(_look == ButtonLook.Primary ? Color.FromArgb(170, Color.White) : Color.FromArgb(150, Primary), Sf(1.5f));
            g.DrawPath(pen, ring);
        }

        var textWidth = string.IsNullOrEmpty(Text) ? 0 : TextRenderer.MeasureText(g, Text, Font, Size.Empty, TextFormatFlags.NoPadding).Width;
        var glyphWidth = _glyph is null ? 0 : S(16);
        var gap = _glyph is not null && textWidth > 0 ? S(8) : 0;
        var x = (Width - (textWidth + glyphWidth + gap)) / 2;
        if (_glyph is not null)
            TextRenderer.DrawText(g, _glyph, Icon(10.5f), new Rectangle(x, 0, glyphWidth, Height), ink, fill,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
        if (textWidth > 0)
            TextRenderer.DrawText(g, Text, Font, new Rectangle(x + glyphWidth + gap, 0, textWidth + S(2), Height), ink, fill,
                TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding | TextFormatFlags.SingleLine);
    }
}

/// <summary>A white, rounded card with an optional title and line under it.</summary>
internal class Card : Panel
{
    private string? _title;
    private string? _subtitle;
    private bool _dark;

    public Card(string? title = null, string? subtitle = null)
    {
        DoubleBuffered = true;
        ResizeRedraw = true;
        BackColor = Theme.Card;
        Margin = S(0, 0, 0, 16);
        _title = title;
        _subtitle = subtitle;
        UpdatePadding();
    }

    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public string? Title { get => _title; set { _title = value; UpdatePadding(); Invalidate(); } }

    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public string? Subtitle { get => _subtitle; set { _subtitle = value; UpdatePadding(); Invalidate(); } }

    /// <summary>Room kept free at the right of the title, for buttons placed there.</summary>
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public int HeaderReserve { get; set; }

    /// <summary>A navy card (the build log).</summary>
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public bool Dark { get => _dark; set { _dark = value; BackColor = value ? Theme.Console : Theme.Card; Invalidate(); } }

    private void UpdatePadding() =>
        Padding = new Padding(S(20), _title is null ? S(18) : _subtitle is null ? S(54) : S(74), S(20), S(18));

    protected override void OnPaintBackground(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.Clear(BackOf(Parent));
        Smooth(g);
        using (var path = Round(new RectangleF(0.5f, 0.5f, Width - 1.5f, Height - 1.5f), Sf(14)))
        {
            using var brush = new SolidBrush(BackColor);
            g.FillPath(brush, path);
            if (!_dark)
            {
                using var pen = new Pen(Line, Sf(1));
                g.DrawPath(pen, path);
            }
        }
        if (_title is null) return;
        var flags = TextFormatFlags.Left | TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPadding;
        TextRenderer.DrawText(g, _title, CardTitle, new Rectangle(S(20), S(18), Width - S(40) - HeaderReserve, S(26)), _dark ? Color.White : Ink, BackColor, flags);
        if (_subtitle is not null)
            TextRenderer.DrawText(g, _subtitle, Small, new Rectangle(S(20), S(44), Width - S(40) - HeaderReserve, S(20)), _dark ? RailText : Muted, BackColor, flags);
    }
}

/// <summary>A rounded input box around a TextBox or NumericUpDown, with a blue ring while it has the focus.</summary>
internal sealed class Field : Panel
{
    private readonly StepArrows? _arrows;
    private bool _focused;

    public Field(Control input, int width = 0)
    {
        DoubleBuffered = true;
        ResizeRedraw = true;
        BackColor = Color.White;
        Cursor = Cursors.IBeam;
        Input = input;
        Height = S(40);
        if (width > 0) Width = S(width);
        Margin = S(0, 4, 0, 4);

        input.Font = input.Font == DefaultFont ? Body : input.Font;
        input.ForeColor = Ink;
        input.BackColor = Color.White;
        switch (input)
        {
            case TextBox box: box.BorderStyle = BorderStyle.None; break;
            case NumericUpDown number:
                number.BorderStyle = BorderStyle.None;
                number.Controls[0].Visible = false; // Windows' own arrows
                Controls.Add(_arrows = new StepArrows(number));
                break;
        }
        Controls.Add(input);
        input.GotFocus += (_, _) => { _focused = true; Invalidate(); };
        input.LostFocus += (_, _) => { _focused = false; Invalidate(); };
        input.EnabledChanged += (_, _) => { input.BackColor = input.Enabled ? Color.White : Faint; BackColor = input.BackColor; Invalidate(); };
        Click += (_, _) => input.Focus();
    }

    public Control Input { get; }

    private bool Multiline => Input is TextBox { Multiline: true };

    protected override void OnLayout(LayoutEventArgs e)
    {
        base.OnLayout(e);
        var pad = S(12);
        if (Multiline) Input.SetBounds(pad, S(10), Width - pad * 2 + S(4), Height - S(20));
        else Input.SetBounds(pad, (Height - (_arrows is null ? Input.Height : Input.Font.Height)) / 2, // a number box is taller than its text
            Width - pad * 2 - (_arrows is null ? 0 : S(20)), Input.Height);
        _arrows?.SetBounds(Width - S(36), S(4), S(30), Height - S(8));
    }

    protected override void OnPaintBackground(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.Clear(BackOf(Parent));
        Smooth(g);
        var r = new RectangleF(Sf(1), Sf(1), Width - Sf(2.5f), Height - Sf(2.5f));
        using var path = Round(r, Sf(9));
        using (var brush = new SolidBrush(BackColor)) g.FillPath(brush, path);
        if (_focused)
        {
            using var glow = new Pen(Color.FromArgb(70, Primary), Sf(3));
            g.DrawPath(glow, path);
        }
        using var pen = new Pen(_focused ? Primary : LineStrong, Sf(1));
        g.DrawPath(pen, path);
    }
}

/// <summary>The up and down arrows of a number field, drawn in the Studio's colours. Holding one keeps counting.</summary>
internal sealed class StepArrows : Control
{
    private readonly NumericUpDown _number;
    private readonly System.Windows.Forms.Timer _repeat = new();
    private int _hover; // 1 up, -1 down, 0 neither
    private int _down;

    public StepArrows(NumericUpDown number)
    {
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
        SetStyle(ControlStyles.Selectable, false); // the number keeps the focus; its own Up and Down keys do the same
        TabStop = false;
        Cursor = Cursors.Hand;
        _number = number;
        Enabled = number.Enabled;
        number.ValueChanged += (_, _) => Invalidate();
        number.EnabledChanged += (_, _) => { Enabled = number.Enabled; Release(); };
        _repeat.Tick += (_, _) => { _repeat.Interval = 70; Step(); };
    }

    private Rectangle Half(int direction) => direction > 0 ? new(0, 0, Width, Height / 2) : new(0, Height / 2, Width, Height - Height / 2);
    private int Hit(Point p) => !ClientRectangle.Contains(p) ? 0 : p.Y < Height / 2 ? 1 : -1;
    private bool Can(int direction) => Enabled && (direction > 0 ? _number.Value < _number.Maximum : _number.Value > _number.Minimum);

    private void Step()
    {
        if (_down > 0) _number.UpButton();
        else if (_down < 0) _number.DownButton();
        if (!Can(_down)) _repeat.Stop();
    }

    private void Release()
    {
        _repeat.Stop();
        _down = 0;
        Invalidate();
    }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        if (e.Button != MouseButtons.Left) return;
        _number.Focus();
        _down = Hit(e.Location);
        _repeat.Interval = 400;
        _repeat.Start();
        Step();
        Invalidate();
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        var hit = Hit(e.Location);
        if (hit == _hover) return;
        _hover = hit;
        Invalidate();
    }

    protected override void OnMouseUp(MouseEventArgs e) { Release(); base.OnMouseUp(e); }
    protected override void OnMouseCaptureChanged(EventArgs e) { if (!Capture) Release(); base.OnMouseCaptureChanged(e); }
    protected override void OnMouseLeave(EventArgs e) { _hover = 0; Invalidate(); base.OnMouseLeave(e); }
    protected override void OnEnabledChanged(EventArgs e) { Invalidate(); base.OnEnabledChanged(e); }

    protected override void Dispose(bool disposing)
    {
        if (disposing) _repeat.Dispose();
        base.Dispose(disposing);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        var back = BackOf(Parent);
        g.Clear(back);
        Smooth(g);
        foreach (var direction in new[] { 1, -1 })
        {
            var box = Half(direction);
            var can = Can(direction);
            var hover = can && _hover == direction;
            var fill = hover ? _down == direction ? Mix(PrimarySoft, Primary, 0.15f) : PrimarySoft : back;
            if (hover)
            {
                using var path = Round(RectangleF.Inflate(box, -Sf(1), -Sf(0.5f)), Sf(5));
                using var brush = new SolidBrush(fill);
                g.FillPath(brush, path);
            }
            Chevron(g, box, 0, -direction, 4, !can ? LineStrong : hover ? Primary : Muted);
        }
    }
}

/// <summary>
/// A row of choices, one of which is picked: a clearer stand-in for a drop-down when there are two or three options. Each option has a
/// title and an optional note under it. <see cref="SelectedIndex"/> may be -1 (nothing picked yet).
/// </summary>
internal sealed class Segmented : Control
{
    private readonly List<(string Title, string? Note)> _options;
    private int _selected = -1;
    private int _hover = -1;

    public Segmented(params (string Title, string? Note)[] options)
    {
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer
                 | ControlStyles.ResizeRedraw | ControlStyles.Selectable, true);
        _options = [.. options];
        TabStop = true;
        Cursor = Cursors.Hand;
        Height = options.Any(o => o.Note is not null) ? S(58) : S(40);
        Margin = S(0, 4, 0, 4);
    }

    public event EventHandler? SelectedIndexChanged;

    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public int SelectedIndex
    {
        get => _selected;
        set
        {
            if (value == _selected) return;
            _selected = value;
            Invalidate();
            SelectedIndexChanged?.Invoke(this, EventArgs.Empty);
        }
    }

    public string SelectedTitle => _selected >= 0 ? _options[_selected].Title : "";

    public void SetTitle(int index, string title)
    {
        _options[index] = (title, _options[index].Note);
        Invalidate();
    }

    private Rectangle Box(int i)
    {
        var gap = S(8);
        var width = (Width - gap * (_options.Count - 1)) / (float)_options.Count;
        var x = (int)Math.Round(i * (width + gap));
        return new Rectangle(x, 0, (int)Math.Round(width), Height - 1);
    }

    private int Hit(Point p)
    {
        for (var i = 0; i < _options.Count; i++)
            if (Box(i).Contains(p)) return i;
        return -1;
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        var hit = Hit(e.Location);
        if (hit != _hover) { _hover = hit; Invalidate(); }
        base.OnMouseMove(e);
    }

    protected override void OnMouseLeave(EventArgs e) { _hover = -1; Invalidate(); base.OnMouseLeave(e); }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        Focus();
        var hit = Hit(e.Location);
        if (hit >= 0 && Enabled) SelectedIndex = hit;
        base.OnMouseDown(e);
    }

    protected override bool IsInputKey(Keys keyData) => keyData is Keys.Left or Keys.Right || base.IsInputKey(keyData);

    protected override void OnKeyDown(KeyEventArgs e)
    {
        if (e.KeyCode == Keys.Left) SelectedIndex = Math.Max(0, _selected - 1);
        else if (e.KeyCode == Keys.Right) SelectedIndex = Math.Min(_options.Count - 1, _selected + 1);
        base.OnKeyDown(e);
    }

    protected override void OnGotFocus(EventArgs e) { Invalidate(); base.OnGotFocus(e); }
    protected override void OnLostFocus(EventArgs e) { Invalidate(); base.OnLostFocus(e); }
    protected override void OnEnabledChanged(EventArgs e) { Invalidate(); base.OnEnabledChanged(e); }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        var back = BackOf(Parent);
        g.Clear(back);
        Smooth(g);
        for (var i = 0; i < _options.Count; i++)
        {
            var box = Box(i);
            var on = i == _selected;
            var hover = i == _hover && Enabled;
            var fill = on ? PrimarySoft : hover ? Faint : Color.White;
            var border = on ? Primary : hover ? Mix(LineStrong, Primary, 0.5f) : LineStrong;
            var title = on ? Navy : Ink;
            var note = on ? Mix(Navy, PrimarySoft, 0.35f) : Muted;
            if (!Enabled)
            {
                fill = on ? Mix(PrimarySoft, Color.White, 0.4f) : Faint;
                border = on ? Mix(Primary, Color.White, 0.5f) : Line;
                title = Mix(title, Color.White, 0.45f);
                note = Mix(note, Color.White, 0.45f);
            }

            var r = new RectangleF(box.X + 0.5f, box.Y + 0.5f, box.Width - 1.5f, box.Height - 1.5f);
            using (var path = Round(r, Sf(10)))
            {
                using var brush = new SolidBrush(fill);
                g.FillPath(brush, path);
                using var pen = new Pen(border, on ? Sf(1.5f) : Sf(1));
                g.DrawPath(pen, path);
            }

            // The radio dot.
            var d = Sf(14);
            var dot = new RectangleF(box.X + S(12), box.Y + (box.Height - d) / 2, d, d);
            using (var ring = new Pen(on ? Primary : LineStrong, Sf(1.5f))) g.DrawEllipse(ring, dot);
            if (on)
            {
                using var brush = new SolidBrush(Enabled ? Primary : Mix(Primary, Color.White, 0.5f));
                g.FillEllipse(brush, RectangleF.Inflate(dot, -Sf(3.5f), -Sf(3.5f)));
            }

            var textLeft = box.X + S(34);
            var textWidth = box.Right - textLeft - S(8);
            var flags = TextFormatFlags.Left | TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPadding;
            var (t, n) = _options[i];
            if (n is null)
            {
                TextRenderer.DrawText(g, t, BodyStrong, new Rectangle(textLeft, box.Y, textWidth, box.Height), title, fill, flags | TextFormatFlags.VerticalCenter);
            }
            else
            {
                var mid = box.Y + box.Height / 2;
                TextRenderer.DrawText(g, t, BodyStrong, new Rectangle(textLeft, mid - S(19), textWidth, S(20)), title, fill, flags);
                TextRenderer.DrawText(g, n, Small, new Rectangle(textLeft, mid + S(1), textWidth, S(18)), note, fill, flags);
            }
        }
        if (Focused && ShowFocusCues && _selected >= 0)
        {
            var box = Box(_selected);
            using var path = Round(new RectangleF(box.X + Sf(3), box.Y + Sf(3), box.Width - Sf(7), box.Height - Sf(7)), Sf(8));
            using var pen = new Pen(Color.FromArgb(110, Primary), Sf(1)) { DashStyle = System.Drawing.Drawing2D.DashStyle.Dot };
            g.DrawPath(pen, path);
        }
    }
}

/// <summary>Small building blocks for the pages' layouts.</summary>
internal static class Kit
{
    public static Label Text(string text, Font font, Color color) => new()
    {
        Text = text, Font = font, ForeColor = color, AutoSize = true, BackColor = Color.Transparent, Margin = Padding.Empty,
    };

    /// <summary>The caption above an input.</summary>
    public static Label Caption(string text) => new()
    {
        Text = text, Font = Theme.Label, ForeColor = Ink, AutoSize = true, BackColor = Color.Transparent, Margin = S(0, 12, 0, 2),
    };

    /// <summary>The small grey line under an input; it wraps to the column's width.</summary>
    public static Label Hint(string text = "") => new()
    {
        Text = text, Font = Small, ForeColor = Muted, AutoSize = true, BackColor = Color.Transparent, Margin = S(2, 2, 0, 0),
    };

    /// <summary>One column of controls, each as wide as the column, stacked from the top.</summary>
    public static TableLayoutPanel Stack(params Control[] controls)
    {
        var stack = new TableLayoutPanel
        {
            ColumnCount = 1, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, Dock = DockStyle.Top,
            BackColor = Color.Transparent, Margin = Padding.Empty, Padding = Padding.Empty,
        };
        stack.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        foreach (var c in controls) Add(stack, c);
        return stack;
    }

    public static T Add<T>(TableLayoutPanel stack, T control) where T : Control
    {
        var row = stack.RowCount++;
        stack.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        if (control is not FlowLayoutPanel) control.Anchor = AnchorStyles.Left | AnchorStyles.Right | AnchorStyles.Top;
        stack.Controls.Add(control, 0, row);
        return control;
    }

    /// <summary>Controls side by side, left to right, at their own sizes.</summary>
    public static FlowLayoutPanel Line(params Control[] controls)
    {
        var line = new FlowLayoutPanel
        {
            AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, WrapContents = false, BackColor = Color.Transparent,
            Margin = S(0, 4, 0, 4), Padding = Padding.Empty,
        };
        line.Controls.AddRange(controls);
        return line;
    }

    /// <summary>Columns sharing the width equally (or as given), each holding one control that fills it.</summary>
    public static TableLayoutPanel Columns(int gap, params (Control Control, float Percent)[] columns)
    {
        var grid = new TableLayoutPanel
        {
            ColumnCount = columns.Length, RowCount = 1, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink,
            BackColor = Color.Transparent, Margin = Padding.Empty, Padding = Padding.Empty,
        };
        grid.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        for (var i = 0; i < columns.Length; i++)
        {
            grid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, columns[i].Percent));
            var c = columns[i].Control;
            c.Dock = DockStyle.Fill;
            c.Margin = new Padding(i == 0 ? 0 : S(gap) / 2, 0, i == columns.Length - 1 ? 0 : S(gap) / 2, 0);
            grid.Controls.Add(c, i, 0);
        }
        return grid;
    }

    /// <summary>Sets a hint's text and colour in one go.</summary>
    public static void Say(this Label label, Color color, string text)
    {
        label.ForeColor = color;
        label.Text = text;
    }
}
