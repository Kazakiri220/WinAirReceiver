// SPDX-License-Identifier: GPL-3.0-or-later

namespace WinAirReceiver.Windows;

internal sealed class TextInputDialog : Form
{
    private readonly TextBox textBox;
    private readonly bool trimValue;

    public TextInputDialog(string title, string labelText, string initialValue, bool useSystemPasswordChar = false, bool trimValue = true)
    {
        this.trimValue = trimValue;
        Text = title;
        FormBorderStyle = FormBorderStyle.FixedDialog;
        StartPosition = FormStartPosition.CenterScreen;
        MinimizeBox = false;
        MaximizeBox = false;
        ShowInTaskbar = false;
        ClientSize = new Size(420, 124);

        var label = new Label
        {
            AutoSize = true,
            Location = new Point(12, 14),
            Text = labelText
        };

        textBox = new TextBox
        {
            Location = new Point(12, 38),
            Size = new Size(396, 23),
            Text = initialValue,
            UseSystemPasswordChar = useSystemPasswordChar
        };

        var okButton = new Button
        {
            DialogResult = DialogResult.OK,
            Location = new Point(252, 84),
            Size = new Size(75, 27),
            Text = "OK"
        };

        var cancelButton = new Button
        {
            DialogResult = DialogResult.Cancel,
            Location = new Point(333, 84),
            Size = new Size(75, 27),
            Text = "Cancel"
        };

        Controls.Add(label);
        Controls.Add(textBox);
        Controls.Add(okButton);
        Controls.Add(cancelButton);
        AcceptButton = okButton;
        CancelButton = cancelButton;
    }

    public string Value => trimValue ? textBox.Text.Trim() : textBox.Text;

    protected override void OnShown(EventArgs e)
    {
        base.OnShown(e);
        textBox.SelectAll();
        textBox.Focus();
    }
}
