using System.Drawing.Drawing2D;
using CoduoStudio.Ui;
using static CoduoStudio.Ui.Theme;

namespace CoduoStudio.Cutout;

/// <summary>
/// The preview: the original on the left of a handle, the cut-out on the right, on the background it will be saved with (a checkerboard for
/// transparent). Drag anywhere to move the handle. While a photo is being cut, a light sweeps across it.
/// </summary>
internal sealed class CompareView : Control
{
    private readonly System.Windows.Forms.Timer _tick = new() { Interval = 16 };
    private Bitmap? _before;
    private Bitmap? _after;
    private Color? _backdrop;
    private float _split = 0.5f;
    private bool _busy;
    private float _phase;
    private TextureBrush? _checker;

    public CompareView()
    {
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
        BackColor = Theme.Card;
        _tick.Tick += (_, _) => { _phase = (_phase + 0.012f) % 1.4f; Invalidate(); };
    }

    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    public string EmptyTitle { get; set; } = "Your cut-outs appear here";
    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    public string EmptyText { get; set; } = "Add product photos on the left, then press Remove backgrounds.";

    /// <summary>Shows a photo; the view owns the bitmaps from now on and disposes them when replaced.</summary>
    public void Show(Bitmap? before, Bitmap? after)
    {
        if (!ReferenceEquals(before, _before)) _before?.Dispose();
        if (!ReferenceEquals(after, _after)) _after?.Dispose();
        _before = before;
        _after = after;
        Cursor = after is null ? Cursors.Default : Cursors.SizeWE;
        Invalidate();
    }

    /// <summary>Null for a checkerboard (transparent).</summary>
    public void SetBackdrop(Color? colour)
    {
        _backdrop = colour;
        Invalidate();
    }

    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    public bool Busy
    {
        get => _busy;
        set
        {
            if (_busy == value) return;
            _busy = value;
            _phase = 0;
            _tick.Enabled = value;
            Invalidate();
        }
    }

    protected override void OnMouseDown(MouseEventArgs e) { MoveSplit(e.X); base.OnMouseDown(e); }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        if (e.Button == MouseButtons.Left) MoveSplit(e.X);
        base.OnMouseMove(e);
    }

    private void MoveSplit(int x)
    {
        if (_after is null || _before is null) return;
        var box = ImageBox(_before);
        _split = Math.Clamp((x - box.X) / box.Width, 0f, 1f);
        Invalidate();
    }

    private RectangleF ImageBox(Image image)
    {
        var pad = Sf(4);
        var area = new RectangleF(pad, pad, Width - pad * 2, Height - pad * 2);
        var scale = Math.Min(area.Width / image.Width, area.Height / image.Height);
        scale = Math.Min(scale, 2f);
        var w = image.Width * scale;
        var h = image.Height * scale;
        return new RectangleF(area.X + (area.Width - w) / 2, area.Y + (area.Height - h) / 2, w, h);
    }

    private TextureBrush Checker()
    {
        if (_checker is not null) return _checker;
        var cell = S(9);
        using var tile = new Bitmap(cell * 2, cell * 2);
        using (var g = Graphics.FromImage(tile))
        {
            g.Clear(Color.White);
            using var dark = new SolidBrush(Color.FromArgb(234, 237, 244));
            g.FillRectangle(dark, 0, 0, cell, cell);
            g.FillRectangle(dark, cell, cell, cell, cell);
        }
        return _checker = new TextureBrush(tile);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.Clear(BackColor);
        Smooth(g);
        g.InterpolationMode = InterpolationMode.HighQualityBicubic;

        if (_before is null)
        {
            PaintEmpty(g);
            return;
        }

        var box = ImageBox(_before);
        using var clip = Round(box, Sf(12));
        var state = g.Save();
        g.SetClip(clip);

        if (_after is null)
        {
            g.DrawImage(_before, box);
        }
        else
        {
            var cut = box.X + box.Width * _split;
            // Right: the result on its backdrop.
            g.SetClip(new RectangleF(cut, box.Y, box.Right - cut, box.Height), CombineMode.Intersect);
            if (_backdrop is { } colour)
            {
                using var brush = new SolidBrush(colour);
                g.FillRectangle(brush, box);
            }
            else
            {
                var checker = Checker();
                checker.ResetTransform();
                checker.TranslateTransform(box.X, box.Y);
                g.FillRectangle(checker, box);
            }
            g.DrawImage(_after, box);
            // Left: the photo as it was.
            g.Restore(state);
            state = g.Save();
            g.SetClip(clip);
            g.SetClip(new RectangleF(box.X, box.Y, cut - box.X, box.Height), CombineMode.Intersect);
            g.DrawImage(_before, box);
        }

        if (_busy)
        {
            using var veil = new SolidBrush(Color.FromArgb(90, 255, 255, 255));
            g.FillRectangle(veil, box);
            var x = box.X + box.Width * (_phase - 0.2f);
            var band = Math.Max(box.Width * 0.22f, 1f);
            using var sweep = new LinearGradientBrush(new RectangleF(x - band, box.Y, band * 2, box.Height), Color.Transparent, Color.Transparent, 0f)
            {
                InterpolationColors = new ColorBlend
                {
                    Colors = [Color.FromArgb(0, Teal), Color.FromArgb(110, Teal), Color.FromArgb(150, Brand), Color.FromArgb(0, Brand)],
                    Positions = [0f, 0.45f, 0.55f, 1f],
                },
            };
            g.FillRectangle(sweep, x - band, box.Y, band * 2, box.Height);
        }
        g.Restore(state);

        using (var pen = new Pen(Line, Sf(1))) g.DrawPath(pen, clip);

        if (_after is not null)
        {
            var cut = box.X + box.Width * _split;
            using (var shadow = new Pen(Color.FromArgb(60, 0, 0, 0), Sf(3))) g.DrawLine(shadow, cut, box.Y, cut, box.Bottom);
            using (var line = new Pen(Color.White, Sf(2))) g.DrawLine(line, cut, box.Y, cut, box.Bottom);
            var knob = new RectangleF(cut - Sf(17), box.Y + box.Height / 2 - Sf(17), Sf(34), Sf(34));
            using (var shadow = new SolidBrush(Color.FromArgb(50, 0, 0, 0))) g.FillEllipse(shadow, RectangleF.Inflate(knob, Sf(2), Sf(2)));
            g.FillEllipse(Brushes.White, knob);
            using (var ring = new Pen(Primary, Sf(2))) g.DrawEllipse(ring, knob);
            TextRenderer.DrawText(g, "", Icon(8f), Rectangle.Round(knob), Primary, Color.White,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);

            DrawTag(g, "Original", new PointF(box.X + Sf(12), box.Y + Sf(12)), left: true);
            DrawTag(g, "Cut out", new PointF(box.Right - Sf(12), box.Y + Sf(12)), left: false);
        }
        else if (_busy)
        {
            var text = "Removing the background...";
            var size = TextRenderer.MeasureText(text, BodyStrong);
            var pill = new RectangleF(box.X + (box.Width - size.Width - Sf(36)) / 2, box.Bottom - Sf(56), size.Width + Sf(36), Sf(36));
            using var path = Round(pill, pill.Height / 2);
            using var brush = new SolidBrush(Color.FromArgb(235, Theme.Rail));
            g.FillPath(brush, path);
            TextRenderer.DrawText(g, text, BodyStrong, Rectangle.Round(pill), Color.White,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
        }
    }

    private static void DrawTag(Graphics g, string text, PointF at, bool left)
    {
        var size = TextRenderer.MeasureText(text, SmallStrong);
        var w = size.Width + Sf(18);
        var r = new RectangleF(left ? at.X : at.X - w, at.Y, w, Sf(24));
        using var path = Round(r, r.Height / 2);
        using var brush = new SolidBrush(Color.FromArgb(200, Theme.Rail));
        g.FillPath(brush, path);
        TextRenderer.DrawText(g, text, SmallStrong, Rectangle.Round(r), Color.White,
            TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
    }

    private void PaintEmpty(Graphics g)
    {
        var cx = Width / 2f;
        var cy = Height / 2f - Sf(30);
        var circle = new RectangleF(cx - Sf(44), cy - Sf(44), Sf(88), Sf(88));
        using (var soft = new SolidBrush(PrimarySoft)) g.FillEllipse(soft, circle);
        using (var ring = new Pen(Color.FromArgb(60, Primary), Sf(1)) { DashStyle = DashStyle.Dash })
            g.DrawEllipse(ring, RectangleF.Inflate(circle, Sf(10), Sf(10)));
        TextRenderer.DrawText(g, GlyphPhoto, Icon(24f), Rectangle.Round(circle), Primary, PrimarySoft,
            TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
        var flags = TextFormatFlags.HorizontalCenter | TextFormatFlags.NoPadding | TextFormatFlags.WordBreak;
        TextRenderer.DrawText(g, EmptyTitle, CardTitle, new Rectangle(0, (int)(cy + Sf(66)), Width, S(28)), Ink, BackColor, flags);
        TextRenderer.DrawText(g, EmptyText, Body, new Rectangle(S(40), (int)(cy + Sf(96)), Width - S(80), S(44)), Muted, BackColor, flags);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _tick.Dispose();
            _before?.Dispose();
            _after?.Dispose();
            _checker?.Dispose();
        }
        base.Dispose(disposing);
    }
}

/// <summary>Where photos are dropped (or clicked to choose). Files and whole folders are both fine.</summary>
internal sealed class DropZone : Control
{
    private bool _hover;
    private bool _dragging;

    public DropZone()
    {
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer
                 | ControlStyles.ResizeRedraw | ControlStyles.Selectable, true);
        AllowDrop = true;
        Cursor = Cursors.Hand;
        TabStop = true;
    }

    public event EventHandler<string[]>? Dropped;

    /// <summary>Small once photos are in: one line instead of the big invitation.</summary>
    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    public bool Compact { get; set; }

    protected override void OnMouseEnter(EventArgs e) { _hover = true; Invalidate(); base.OnMouseEnter(e); }
    protected override void OnMouseLeave(EventArgs e) { _hover = false; Invalidate(); base.OnMouseLeave(e); }

    protected override void OnClick(EventArgs e)
    {
        base.OnClick(e);
        Browse();
    }

    protected override bool IsInputKey(Keys keyData) => keyData is Keys.Enter or Keys.Space || base.IsInputKey(keyData);

    protected override void OnKeyDown(KeyEventArgs e)
    {
        if (e.KeyCode is Keys.Enter or Keys.Space) Browse();
        base.OnKeyDown(e);
    }

    private void Browse()
    {
        using var dialog = new OpenFileDialog
        {
            Title = "Choose product photos",
            Filter = "Photos (*.jpg;*.jpeg;*.png;*.webp)|*.jpg;*.jpeg;*.png;*.webp",
            Multiselect = true,
        };
        if (dialog.ShowDialog(FindForm()) == DialogResult.OK) Dropped?.Invoke(this, dialog.FileNames);
    }

    protected override void OnDragEnter(DragEventArgs e)
    {
        e.Effect = e.Data?.GetDataPresent(DataFormats.FileDrop) == true ? DragDropEffects.Copy : DragDropEffects.None;
        _dragging = e.Effect == DragDropEffects.Copy;
        Invalidate();
        base.OnDragEnter(e);
    }

    protected override void OnDragLeave(EventArgs e) { _dragging = false; Invalidate(); base.OnDragLeave(e); }

    protected override void OnDragDrop(DragEventArgs e)
    {
        _dragging = false;
        Invalidate();
        if (e.Data?.GetData(DataFormats.FileDrop) is string[] paths) Dropped?.Invoke(this, paths);
        base.OnDragDrop(e);
    }

    protected override void OnGotFocus(EventArgs e) { Invalidate(); base.OnGotFocus(e); }
    protected override void OnLostFocus(EventArgs e) { Invalidate(); base.OnLostFocus(e); }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        var back = BackOf(Parent);
        g.Clear(back);
        Smooth(g);
        var active = _dragging || _hover;
        var fill = _dragging ? PrimarySoft : _hover ? Mix(Faint, PrimarySoft, 0.5f) : Faint;
        var r = new RectangleF(Sf(1), Sf(1), Width - Sf(2.5f), Height - Sf(2.5f));
        using (var path = Round(r, Sf(12)))
        {
            using var brush = new SolidBrush(fill);
            g.FillPath(brush, path);
            using var pen = new Pen(active || Focused ? Primary : LineStrong, Sf(_dragging ? 2f : 1.3f)) { DashStyle = DashStyle.Dash, DashPattern = [4f, 3f] };
            g.DrawPath(pen, path);
        }

        var title = _dragging ? "Let go to add them" : Compact ? "Add more photos" : "Drop product photos here";
        var note = Compact ? "Drop here, or click to choose" : "Or a whole folder. JPG, PNG or WebP. Or click to choose.";
        if (Compact)
        {
            var icon = new Rectangle(S(16), (Height - S(36)) / 2, S(36), S(36));
            using (var circle = new SolidBrush(Color.White)) g.FillEllipse(circle, icon);
            TextRenderer.DrawText(g, GlyphUpload, Icon(12f), icon, Primary, Color.White,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
            var flags = TextFormatFlags.Left | TextFormatFlags.NoPadding | TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis;
            TextRenderer.DrawText(g, title, BodyStrong, new Rectangle(icon.Right + S(12), Height / 2 - S(19), Width - icon.Right - S(24), S(20)), Ink, fill, flags);
            TextRenderer.DrawText(g, note, Small, new Rectangle(icon.Right + S(12), Height / 2 + S(1), Width - icon.Right - S(24), S(18)), Muted, fill, flags);
        }
        else
        {
            var cy = Height / 2 - S(40);
            var icon = new Rectangle(Width / 2 - S(30), cy - S(30), S(60), S(60));
            using (var circle = new SolidBrush(Color.White)) g.FillEllipse(circle, icon);
            using (var ring = new Pen(Color.FromArgb(50, Primary), Sf(1))) g.DrawEllipse(ring, icon);
            TextRenderer.DrawText(g, GlyphUpload, Icon(18f), icon, Primary, Color.White,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
            var flags = TextFormatFlags.HorizontalCenter | TextFormatFlags.NoPadding | TextFormatFlags.WordBreak;
            TextRenderer.DrawText(g, title, CardTitle, new Rectangle(S(16), cy + S(46), Width - S(32), S(26)), Ink, fill, flags);
            TextRenderer.DrawText(g, note, Small, new Rectangle(S(24), cy + S(74), Width - S(48), S(40)), Muted, fill, flags);
        }
    }
}

/// <summary>The photo list: thumbnail, name, and where it stands.</summary>
internal sealed class PhotoList : ListBox
{
    public PhotoList()
    {
        DrawMode = DrawMode.OwnerDrawFixed;
        ItemHeight = S(62);
        BorderStyle = BorderStyle.None;
        IntegralHeight = false;
        BackColor = Theme.Card;
        DoubleBuffered = true;
        SetStyle(ControlStyles.OptimizedDoubleBuffer | ControlStyles.AllPaintingInWmPaint, true);
    }

    public void Refresh(CutItem item)
    {
        var index = Items.IndexOf(item);
        if (index >= 0) Invalidate(GetItemRectangle(index));
    }

    protected override void OnDrawItem(DrawItemEventArgs e)
    {
        if (e.Index < 0 || e.Index >= Items.Count) return;
        var item = (CutItem)Items[e.Index];
        var g = e.Graphics;
        var b = e.Bounds;
        using (var back = new SolidBrush(BackColor)) g.FillRectangle(back, b);
        Smooth(g);

        var selected = (e.State & DrawItemState.Selected) != 0;
        var row = new RectangleF(b.X + Sf(2), b.Y + Sf(3), b.Width - Sf(4), b.Height - Sf(6));
        var fill = selected ? PrimarySoft : BackColor;
        if (selected)
        {
            using var path = Round(row, Sf(10));
            using var brush = new SolidBrush(fill);
            g.FillPath(brush, path);
        }

        // Thumbnail.
        var thumb = new RectangleF(row.X + Sf(8), row.Y + (row.Height - Sf(44)) / 2, Sf(44), Sf(44));
        using (var path = Round(thumb, Sf(8)))
        {
            using var brush = new SolidBrush(Faint);
            g.FillPath(brush, path);
            if (item.Thumb is { } image)
            {
                var state = g.Save();
                g.SetClip(path);
                var scale = Math.Max(thumb.Width / image.Width, thumb.Height / image.Height);
                var w = image.Width * scale;
                var h = image.Height * scale;
                g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                g.DrawImage(image, thumb.X + (thumb.Width - w) / 2, thumb.Y + (thumb.Height - h) / 2, w, h);
                g.Restore(state);
            }
            using var pen = new Pen(Line, Sf(1));
            g.DrawPath(pen, path);
        }

        var (dot, status) = item.State switch
        {
            CutState.Working => (Primary, "Removing the background..."),
            CutState.Done => (Good, "Saved as " + Path.GetFileName(item.Output)),
            CutState.Warning => (Warn, item.Message ?? "Check this one"),
            CutState.Failed => (Bad, item.Message ?? "Failed"),
            _ => (LineStrong, item.Pixels.IsEmpty ? "Waiting" : $"Waiting  ·  {item.Pixels.Width} x {item.Pixels.Height}"),
        };

        var textLeft = (int)(thumb.Right + Sf(12));
        var textWidth = (int)row.Right - textLeft - S(10);
        var flags = TextFormatFlags.Left | TextFormatFlags.NoPadding | TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis;
        var mid = (int)(row.Y + row.Height / 2);
        TextRenderer.DrawText(g, item.Name, BodyStrong, new Rectangle(textLeft, mid - S(19), textWidth, S(20)), selected ? Navy : Ink, fill, flags);
        using (var brush = new SolidBrush(dot)) g.FillEllipse(brush, textLeft, mid + S(7), Sf(7), Sf(7));
        TextRenderer.DrawText(g, status, Small, new Rectangle(textLeft + S(13), mid + S(2), textWidth - S(13), S(18)),
            item.State is CutState.Waiting ? Muted : dot, fill, flags);
    }
}

/// <summary>A thin rounded progress bar.</summary>
internal sealed class ProgressLine : Control
{
    private float _value;

    public ProgressLine()
    {
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
        Height = S(8);
        Margin = S(0, 8, 0, 4);
    }

    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    public float Value
    {
        get => _value;
        set { _value = Math.Clamp(value, 0, 1); Invalidate(); }
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.Clear(BackOf(Parent));
        Smooth(g);
        var r = new RectangleF(0, 0, Width - 1, Height - 1);
        using (var track = Round(r, r.Height / 2))
        using (var brush = new SolidBrush(Line))
            g.FillPath(brush, track);
        if (_value <= 0) return;
        var done = new RectangleF(0, 0, Math.Max(r.Height, r.Width * _value), r.Height);
        using var bar = Round(done, r.Height / 2);
        using var fill = new LinearGradientBrush(done, Brand, Teal, 0f);
        g.FillPath(fill, bar);
    }
}
