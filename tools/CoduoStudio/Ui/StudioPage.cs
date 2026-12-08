namespace CoduoStudio.Ui;

/// <summary>One page of the Studio: what the rail and the header show for it, and its main button (the Enter key while it is open).</summary>
internal abstract class StudioPage : UserControl
{
    protected StudioPage()
    {
        Dock = DockStyle.Fill;
        BackColor = Theme.Page;
        Font = Theme.Body;
        ForeColor = Theme.Ink;
        Padding = Theme.S(32, 0, 32, 16);
    }

    public abstract string Glyph { get; }
    public abstract string Title { get; }
    public abstract string Note { get; }
    public abstract string Subtitle { get; }
    public virtual IButtonControl? DefaultButton => null;

    /// <summary>Asked before the window closes; false keeps it open.</summary>
    public virtual bool CanClose(IWin32Window owner) => true;
}
