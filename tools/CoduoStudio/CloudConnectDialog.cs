using Coduo.Tools;
using CoduoStudio.Ui;
using static CoduoStudio.Ui.Theme;

namespace CoduoStudio;

/// <summary>Signs the Studio in to the cloud admin portal, so the keys it signs are recorded there. Only a token is kept.</summary>
internal sealed class CloudConnectDialog : Form
{
    private readonly TextBox _url = new() { PlaceholderText = "https://coduos.com" };
    private readonly TextBox _user = new();
    private readonly TextBox _password = new() { UseSystemPasswordChar = true };
    private readonly Label _message = Kit.Hint();
    private readonly PillButton _connect = new("Connect", ButtonLook.Primary, GlyphCloud) { Margin = S(8, 0, 0, 0) };

    public CloudConnectDialog()
    {
        Text = "Connect to the cloud";
        Font = Body;
        BackColor = Color.White;
        AutoScaleMode = AutoScaleMode.None;
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = MinimizeBox = false;
        ShowInTaskbar = false;
        StartPosition = FormStartPosition.CenterParent;
        ClientSize = new Size(S(440), S(430));
        Padding = S(28, 22, 28, 22);

        var help = Kit.Hint("The same sign-in as the admin portal. The password is not saved: this PC keeps a token, which you can sign out from the portal's API sessions.");
        help.Margin = S(0, 4, 0, 6);
        var stack = Kit.Stack(
            Kit.Text("Record keys in the cloud", CardTitle, Ink), help,
            Kit.Caption("Cloud address"), new Field(_url),
            Kit.Caption("Admin name"), new Field(_user),
            Kit.Caption("Password"), new Field(_password),
            _message);
        _message.Margin = S(2, 10, 0, 0);

        var cancel = new PillButton("Cancel", ButtonLook.Secondary) { DialogResult = DialogResult.Cancel, Margin = Padding.Empty };
        var buttons = new FlowLayoutPanel
        {
            AutoSize = true, FlowDirection = FlowDirection.RightToLeft, Dock = DockStyle.Bottom, BackColor = Color.Transparent,
            Padding = Padding.Empty, Margin = Padding.Empty,
        };
        buttons.Controls.AddRange([_connect, cancel]);

        Controls.Add(stack);
        Controls.Add(buttons);
        AcceptButton = _connect;
        CancelButton = cancel;
        _connect.Click += async (_, _) => await ConnectAsync();
    }

    private async Task ConnectAsync()
    {
        _connect.Enabled = false;
        _message.Say(Muted, "Connecting...");
        var (link, message) = await CloudLicenseLog.SignInAsync(_url.Text, _user.Text.Trim(), _password.Text);
        _connect.Enabled = true;
        if (link is null)
        {
            _message.Say(Bad, message);
            return;
        }
        _password.Clear();
        DialogResult = DialogResult.OK;
        Close();
    }
}
