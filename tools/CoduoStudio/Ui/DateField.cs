using System.ComponentModel;
using System.Globalization;
using System.Runtime.InteropServices;
using static CoduoStudio.Ui.Theme;

namespace CoduoStudio.Ui;

/// <summary>
/// A day, shown like the other fields, with a calendar that opens under it. Used instead of Windows' date box, whose own border and
/// button do not fit inside a <see cref="Field"/>. Keys: Up/Down a day, Page Up/Page Down a month, Space or F4 opens the calendar.
/// </summary>
internal sealed class DateField : Control
{
    private readonly DateTime _min, _max;
    private DateTime _value;
    private bool _hover;
    private ToolStripDropDown? _popup;
    private long _closedAt;

    public DateField(DateTime min, DateTime max, DateTime value)
    {
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer
                 | ControlStyles.ResizeRedraw | ControlStyles.Selectable, true);
        (_min, _max) = (min.Date, max.Date);
        _value = Clamp(value);
        TabStop = true;
        Cursor = Cursors.Hand;
        Font = Body;
        Height = S(40);
        Margin = S(0, 4, 0, 4);
        AccessibleRole = AccessibleRole.DropList;
    }

    /// <summary>The day changed, or was picked in the calendar (even when it is the day already shown).</summary>
    public event EventHandler? ValueChanged;

    /// <summary>Always a day between the first and the last allowed; anything outside becomes the nearest of them.</summary>
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public DateTime Value
    {
        get => _value;
        set
        {
            var day = Clamp(value);
            if (day == _value) return;
            _value = day;
            Invalidate();
            ValueChanged?.Invoke(this, EventArgs.Empty);
        }
    }

    private bool IsOpen => _popup is { Visible: true };

    private DateTime Clamp(DateTime day) => day.Date < _min ? _min : day.Date > _max ? _max : day.Date;

    /// <summary>Opens the calendar under the field.</summary>
    internal CalendarView Open()
    {
        var calendar = new CalendarView(_min, _max, _value);
        var host = new ToolStripControlHost(calendar) { AutoSize = false, Size = calendar.Size, Margin = Padding.Empty, Padding = Padding.Empty };
        var popup = new CalendarPopup { AutoSize = false, Size = calendar.Size, Padding = Padding.Empty, Margin = Padding.Empty, BackColor = Color.White };
        popup.Items.Add(host);
        calendar.Picked += (_, day) =>
        {
            popup.Close(ToolStripDropDownCloseReason.ItemClicked);
            Focus();
            if (day == _value) ValueChanged?.Invoke(this, EventArgs.Empty);
            else Value = day;
        };
        popup.Closed += (_, _) =>
        {
            _closedAt = Environment.TickCount64;
            Invalidate();
            if (IsHandleCreated) BeginInvoke(popup.Dispose); // not while it is still closing
        };
        _popup = popup;
        popup.Show(this, new Point(0, Height + S(4)));
        calendar.Focus();
        Invalidate();
        return calendar;
    }

    protected override void OnMouseEnter(EventArgs e) { _hover = true; Invalidate(); base.OnMouseEnter(e); }
    protected override void OnMouseLeave(EventArgs e) { _hover = false; Invalidate(); base.OnMouseLeave(e); }
    protected override void OnGotFocus(EventArgs e) { Invalidate(); base.OnGotFocus(e); }
    protected override void OnLostFocus(EventArgs e) { Invalidate(); base.OnLostFocus(e); }
    protected override void OnEnabledChanged(EventArgs e) { Invalidate(); base.OnEnabledChanged(e); }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        if (e.Button != MouseButtons.Left) return;
        Focus();
        // The click that closes an open calendar lands here too; it must not open it again.
        if (!IsOpen && Environment.TickCount64 - _closedAt > 200) Open();
    }

    protected override bool IsInputKey(Keys keyData) => keyData is Keys.Up or Keys.Down || base.IsInputKey(keyData);

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        switch (e.KeyCode)
        {
            case Keys.F4 or Keys.Space: Open(); break;
            case Keys.Down when e.Alt: Open(); break;
            case Keys.Up: Value = _value.AddDays(1); break;
            case Keys.Down: Value = _value.AddDays(-1); break;
            case Keys.PageUp: Value = _value.AddMonths(1); break;
            case Keys.PageDown: Value = _value.AddMonths(-1); break;
            default: return;
        }
        e.Handled = e.SuppressKeyPress = true;
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.Clear(BackOf(Parent));
        Smooth(g);
        var on = Focused || IsOpen;
        var fill = Enabled ? Color.White : Faint;
        using (var path = Round(new RectangleF(Sf(1), Sf(1), Width - Sf(2.5f), Height - Sf(2.5f)), Sf(9)))
        {
            using (var brush = new SolidBrush(fill)) g.FillPath(brush, path);
            if (on)
            {
                using var glow = new Pen(Color.FromArgb(70, Primary), Sf(3));
                g.DrawPath(glow, path);
            }
            using var pen = new Pen(on ? Primary : _hover && Enabled ? Mix(LineStrong, Primary, 0.5f) : LineStrong, Sf(1));
            g.DrawPath(pen, path);
        }
        var flags = TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.NoPadding;
        var icon = S(40);
        TextRenderer.DrawText(g, _value.ToString("d MMM yyyy", CultureInfo.InvariantCulture), Font,
            new Rectangle(S(13), 0, Width - S(13) - icon, Height), Enabled ? Ink : Muted, fill, flags | TextFormatFlags.Left | TextFormatFlags.EndEllipsis);
        TextRenderer.DrawText(g, GlyphCalendar, Icon(11.5f), new Rectangle(Width - icon, 0, icon - S(4), Height),
            on || _hover ? Primary : Muted, fill, flags | TextFormatFlags.HorizontalCenter);
    }

    /// <summary>The calendar's window: no grey strip or border of its own, and rounded like the fields on Windows 11.</summary>
    private sealed class CalendarPopup : ToolStripDropDown
    {
        public CalendarPopup()
        {
            Renderer = new PlainRenderer();
            DropShadowEnabled = true;
        }

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            var round = 2; // DWMWCP_ROUND
            try { _ = DwmSetWindowAttribute(Handle, 33, ref round, sizeof(int)); } // Windows 10 returns an error and keeps square corners
            catch (DllNotFoundException) { }
        }

        [DllImport("dwmapi.dll")]
        private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attribute, ref int value, int size);

        private sealed class PlainRenderer : ToolStripRenderer
        {
            protected override void OnRenderToolStripBackground(ToolStripRenderEventArgs e) => e.Graphics.Clear(Color.White);
        }
    }
}

/// <summary>
/// One month of days. The arrows move a month; clicking the month's name shows the twelve months of its year, where they move a year.
/// Keys: arrows a day or a week, Page Up/Page Down a month, Enter picks, Esc closes.
/// </summary>
internal sealed class CalendarView : Control
{
    private static readonly CultureInfo English = CultureInfo.InvariantCulture;
    private static readonly DayOfWeek FirstDay = CultureInfo.CurrentCulture.DateTimeFormat.FirstDayOfWeek;

    private readonly DateTime _min, _max, _picked;
    private DateTime _month;  // its first day
    private DateTime _cursor; // the day the keyboard is on
    private bool _months;
    private bool _keys;       // the cursor is drawn only once the keyboard is used
    private Point _mouse = new(-1, -1);

    public CalendarView(DateTime min, DateTime max, DateTime picked)
    {
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.Selectable, true);
        (_min, _max, _picked, _cursor) = (min, max, picked, picked);
        _month = FirstOf(picked);
        BackColor = Color.White;
        Size = new Size(Pad * 2 + CellWidth * 7, DaysTop + CellHeight * 6 + Pad);
    }

    /// <summary>A day was chosen.</summary>
    public event EventHandler<DateTime>? Picked;

    private static int Pad => S(12);
    private static int CellWidth => S(38);
    private static int CellHeight => S(34);
    private static int HeaderHeight => S(34);
    private static int DaysTop => Pad + HeaderHeight + S(28);

    private static DateTime FirstOf(DateTime day) => new(day.Year, day.Month, 1);

    // ---- where things are ---------------------------------------------------------------------

    private Rectangle Previous => new(Width - Pad - HeaderHeight * 2, Pad, HeaderHeight, HeaderHeight);
    private Rectangle Next => new(Width - Pad - HeaderHeight, Pad, HeaderHeight, HeaderHeight);
    private Rectangle Heading => new(Pad, Pad, Previous.Left - Pad - S(4), HeaderHeight);

    private static Rectangle DayBox(int i) => new(Pad + i % 7 * CellWidth, DaysTop + i / 7 * CellHeight, CellWidth, CellHeight);

    private Rectangle MonthBox(int i)
    {
        var top = Pad + HeaderHeight + S(10);
        int width = (Width - Pad * 2) / 3, height = (Height - Pad - top) / 4;
        return new Rectangle(Pad + i % 3 * width, top + i / 3 * height, width, height);
    }

    /// <summary>The day in the top left corner: usually one of the month before.</summary>
    private DateTime FirstShown => _month.AddDays(-(((int)_month.DayOfWeek - (int)FirstDay + 7) % 7));

    private bool Allowed(DateTime day) => day >= _min && day <= _max;
    private bool MonthAllowed(DateTime first) => first >= FirstOf(_min) && first <= _max;
    private bool CanGoBack => _months ? _month.Year > _min.Year : _month > FirstOf(_min);
    private bool CanGoOn => _months ? _month.Year < _max.Year : _month < FirstOf(_max);

    // ---- moving -------------------------------------------------------------------------------

    internal void ShowMonths(bool months) { _months = months; Invalidate(); }

    private void Go(int direction)
    {
        if (direction < 0 ? !CanGoBack : !CanGoOn) return;
        var target = _month.AddMonths(_months ? direction * 12 : direction);
        _month = target < FirstOf(_min) ? FirstOf(_min) : target > FirstOf(_max) ? FirstOf(_max) : target;
        if (!_months) _cursor = Clamp(_month.AddDays(Math.Min(_cursor.Day, DateTime.DaysInMonth(_month.Year, _month.Month)) - 1));
        Invalidate();
    }

    private void MoveTo(DateTime day)
    {
        _cursor = Clamp(day);
        _month = FirstOf(_cursor);
        Invalidate();
    }

    private DateTime Clamp(DateTime day) => day < _min ? _min : day > _max ? _max : day;

    protected override bool IsInputKey(Keys keyData) =>
        keyData is Keys.Left or Keys.Right or Keys.Up or Keys.Down or Keys.Enter || base.IsInputKey(keyData);

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        _keys = true;
        var across = e.KeyCode switch { Keys.Left => -1, Keys.Right => 1, Keys.Up => _months ? -3 : -7, Keys.Down => _months ? 3 : 7, _ => 0 };
        if (across != 0) MoveTo(_months ? _cursor.AddMonths(across) : _cursor.AddDays(across));
        else if (e.KeyCode == Keys.PageUp) Go(-1);
        else if (e.KeyCode == Keys.PageDown) Go(1);
        else if (e.KeyCode == Keys.Enter && _months) ShowMonths(false);
        else if (e.KeyCode == Keys.Enter) Picked?.Invoke(this, _cursor);
        else return;
        e.Handled = e.SuppressKeyPress = true;
    }

    protected override void OnMouseWheel(MouseEventArgs e) { Go(e.Delta > 0 ? -1 : 1); base.OnMouseWheel(e); }
    protected override void OnMouseMove(MouseEventArgs e) { _mouse = e.Location; Invalidate(); base.OnMouseMove(e); }
    protected override void OnMouseLeave(EventArgs e) { _mouse = new Point(-1, -1); Invalidate(); base.OnMouseLeave(e); }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        if (e.Button != MouseButtons.Left) return;
        _keys = false;
        if (Previous.Contains(e.Location)) Go(-1);
        else if (Next.Contains(e.Location)) Go(1);
        else if (Heading.Contains(e.Location)) ShowMonths(!_months);
        else if (_months)
        {
            for (var i = 0; i < 12; i++)
            {
                var first = new DateTime(_month.Year, i + 1, 1);
                if (!MonthBox(i).Contains(e.Location) || !MonthAllowed(first)) continue;
                MoveTo(first.AddDays(Math.Min(_cursor.Day, DateTime.DaysInMonth(first.Year, first.Month)) - 1));
                ShowMonths(false);
                return;
            }
        }
        else
        {
            for (var i = 0; i < 42; i++)
            {
                var day = FirstShown.AddDays(i);
                if (!DayBox(i).Contains(e.Location) || !Allowed(day)) continue;
                Picked?.Invoke(this, day);
                return;
            }
        }
    }

    // ---- drawing --------------------------------------------------------------------------------

    private const TextFormatFlags Centered = TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.NoPadding;

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.Clear(Color.White);
        Smooth(g);

        var heading = _months ? _month.ToString("yyyy", English) : _month.ToString("MMMM yyyy", English);
        var overHeading = Heading.Contains(_mouse);
        TextRenderer.DrawText(g, heading, CardTitle, new Rectangle(Heading.X + S(8), Heading.Y, Heading.Width - S(8), Heading.Height),
            overHeading ? Primary : Ink, Color.White, TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.NoPadding);
        Arrow(g, Previous, -1, CanGoBack);
        Arrow(g, Next, 1, CanGoOn);

        if (_months) PaintMonths(g);
        else PaintDays(g);
    }

    private void Arrow(Graphics g, Rectangle box, int direction, bool enabled)
    {
        var hover = enabled && box.Contains(_mouse);
        if (hover) Fill(g, box, S(2), PrimarySoft);
        Chevron(g, box, direction, 0, 5, !enabled ? LineStrong : hover ? Primary : Ink);
    }

    private static void Fill(Graphics g, Rectangle box, int inset, Color color)
    {
        using var path = Round(RectangleF.Inflate(box, -inset, -inset), Sf(8));
        using var brush = new SolidBrush(color);
        g.FillPath(brush, path);
    }

    /// <summary>One day or month: filled when picked, outlined when it is today, pale when it cannot be picked.</summary>
    private void Cell(Graphics g, Rectangle box, string text, bool allowed, bool picked, bool today, bool cursor, bool faded)
    {
        var hover = allowed && box.Contains(_mouse);
        var fill = picked ? Primary : hover ? PrimarySoft : Color.White;
        if (picked || hover) Fill(g, box, S(2), fill);
        if ((today || cursor) && !picked)
        {
            using var path = Round(RectangleF.Inflate(box, -Sf(2.5f), -Sf(2.5f)), Sf(8));
            using var pen = new Pen(cursor ? Primary : Mix(LineStrong, Primary, 0.35f), Sf(cursor ? 1.5f : 1));
            g.DrawPath(pen, path);
        }
        var ink = picked ? Color.White : !allowed ? LineStrong : hover ? Navy : faded ? Muted : Ink;
        TextRenderer.DrawText(g, text, picked || today ? BodyStrong : Body, box, ink, fill, Centered);
    }

    private void PaintDays(Graphics g)
    {
        for (var i = 0; i < 7; i++)
        {
            var name = English.DateTimeFormat.GetShortestDayName((DayOfWeek)(((int)FirstDay + i) % 7));
            TextRenderer.DrawText(g, name, Small, new Rectangle(Pad + i * CellWidth, DaysTop - S(24), CellWidth, S(22)), Muted, Color.White, Centered);
        }
        for (var i = 0; i < 42; i++)
        {
            var day = FirstShown.AddDays(i);
            Cell(g, DayBox(i), day.Day.ToString(English), Allowed(day), day == _picked, day == DateTime.Today, _keys && day == _cursor, day.Month != _month.Month);
        }
    }

    private void PaintMonths(Graphics g)
    {
        for (var i = 0; i < 12; i++)
        {
            var first = new DateTime(_month.Year, i + 1, 1);
            Cell(g, MonthBox(i), first.ToString("MMM", English), MonthAllowed(first), first == FirstOf(_picked), first == FirstOf(DateTime.Today),
                _keys && first == FirstOf(_cursor), false);
        }
    }
}
