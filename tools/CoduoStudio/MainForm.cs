using CoduoStudio.Ui;
using static CoduoStudio.Ui.Theme;

namespace CoduoStudio;

/// <summary>
/// Coduo Studio: the owner's tools that stay on YOUR machine and are never shipped to clients.
/// Licence keys (sign a key for a customer's PC), Installer (set the version and build a new setup file) and Background remover
/// (cut product photos out with the same model the POS uses).
/// </summary>
internal sealed class MainForm : Form
{
    public const string AppName = "Coduo Studio";

    /// <summary>
    /// Where the Studio remembers its choices (key file, repository folder). Still the keygen's old folder, so nothing chosen before the
    /// rename is lost.
    /// </summary>
    public static readonly string SettingsFolder =
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "NexPOS-Keygen");

    private readonly Rail _rail = new();
    private readonly Panel _host = new() { Dock = DockStyle.Fill, BackColor = Theme.Page };
    private readonly Header _header = new();
    private readonly StudioPage[] _pages;

    public MainForm()
    {
        Text = AppName;
        Font = Body;
        BackColor = Theme.Page;
        AutoScaleMode = AutoScaleMode.None;
        StartPosition = FormStartPosition.CenterScreen;
        ClientSize = new Size(S(1240), S(760));
        MinimumSize = new Size(S(1060), S(700));
        using (var stream = typeof(MainForm).Assembly.GetManifestResourceStream("CoduoStudio.coduo-studio.ico"))
            if (stream is not null) Icon = new Icon(stream);

        _pages = [new KeysPage(), new InstallerPage(), new CutoutPage()];
        foreach (var page in _pages)
        {
            _rail.Add(page.Glyph, page.Title, page.Note);
            page.Visible = false;
            _host.Controls.Add(page);
        }

        Controls.Add(_host);
        Controls.Add(_header);
        Controls.Add(_rail);
        _rail.SelectedChanged += (_, _) => Show(_rail.Selected);
        Show(0);

        FormClosing += (_, e) =>
        {
            foreach (var page in _pages)
                if (!page.CanClose(this)) { e.Cancel = true; return; }
        };
    }

    internal StudioPage[] Pages => _pages;

    internal void ShowPage(int index) => _rail.Selected = index;

    private void Show(int index)
    {
        var page = _pages[index];
        SuspendLayout();
        foreach (var other in _pages) other.Visible = other == page;
        _header.Set(page.Title, page.Subtitle);
        AcceptButton = page.DefaultButton;
        ResumeLayout(true);
    }

    /// <summary>The page's title and one line about it, over the work area.</summary>
    private sealed class Header : Control
    {
        private string _title = "";
        private string _subtitle = "";

        public Header()
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            Dock = DockStyle.Top;
            Height = S(104);
            BackColor = Theme.Page;
        }

        public void Set(string title, string subtitle)
        {
            _title = title;
            _subtitle = subtitle;
            Invalidate();
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.Clear(Theme.Page);
            var flags = TextFormatFlags.Left | TextFormatFlags.NoPadding | TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis;
            TextRenderer.DrawText(g, _title, PageTitle, new Rectangle(S(32), S(28), Width - S(64), S(40)), Ink, Theme.Page, flags);
            TextRenderer.DrawText(g, _subtitle, Body, new Rectangle(S(33), S(68), Width - S(64), S(22)), Muted, Theme.Page, flags);
        }
    }
}
