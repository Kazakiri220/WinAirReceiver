// SPDX-License-Identifier: GPL-3.0-or-later

namespace WinAirReceiver.Windows;

internal sealed class MqttSettingsDialog : Form
{
    private readonly CheckBox enabledCheckBox;
    private readonly TextBox hostTextBox;
    private readonly NumericUpDown portInput;
    private readonly TextBox usernameTextBox;
    private readonly TextBox passwordTextBox;
    private readonly TextBox topicPrefixTextBox;

    public MqttSettingsDialog(WindowsReceiverSettings settings)
    {
        Text = "MQTT events";
        StartPosition = FormStartPosition.CenterParent;
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MinimizeBox = false;
        MaximizeBox = false;
        ShowInTaskbar = false;
        ClientSize = new Size(460, 265);

        enabledCheckBox = new CheckBox
        {
            Text = "Enable MQTT publishing",
            Checked = settings.MqttEnabled,
            AutoSize = true
        };
        hostTextBox = new TextBox { Text = settings.MqttBrokerHost ?? string.Empty, Dock = DockStyle.Fill };
        portInput = new NumericUpDown
        {
            Minimum = 1,
            Maximum = 65_535,
            Value = Math.Clamp(settings.MqttBrokerPort, 1, 65_535),
            Width = 120
        };
        usernameTextBox = new TextBox { Text = settings.MqttUsername ?? string.Empty, Dock = DockStyle.Fill };
        passwordTextBox = new TextBox
        {
            Text = settings.MqttPassword ?? string.Empty,
            UseSystemPasswordChar = true,
            Dock = DockStyle.Fill
        };
        topicPrefixTextBox = new TextBox { Text = settings.MqttTopicPrefix, Dock = DockStyle.Fill };

        var layout = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            Padding = new Padding(12),
            ColumnCount = 2,
            RowCount = 7
        };
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 120));
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        for (var row = 0; row < 6; row++)
        {
            layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 32));
        }

        layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        layout.Controls.Add(enabledCheckBox, 0, 0);
        layout.SetColumnSpan(enabledCheckBox, 2);
        AddRow(layout, 1, "Broker host", hostTextBox);
        AddRow(layout, 2, "Broker port", portInput);
        AddRow(layout, 3, "Username", usernameTextBox);
        AddRow(layout, 4, "Password", passwordTextBox);
        AddRow(layout, 5, "Topic prefix", topicPrefixTextBox);

        var buttons = new FlowLayoutPanel
        {
            Dock = DockStyle.Fill,
            FlowDirection = FlowDirection.RightToLeft,
            WrapContents = false
        };
        var cancelButton = new Button { Text = "Cancel", DialogResult = DialogResult.Cancel, AutoSize = true };
        var okButton = new Button { Text = "Save", AutoSize = true };
        okButton.Click += (_, _) => SaveAndClose();
        buttons.Controls.Add(cancelButton);
        buttons.Controls.Add(okButton);
        layout.Controls.Add(buttons, 0, 6);
        layout.SetColumnSpan(buttons, 2);

        AcceptButton = okButton;
        CancelButton = cancelButton;
        Controls.Add(layout);
    }

    public WindowsReceiverSettings ApplyTo(WindowsReceiverSettings settings)
    {
        return settings with
        {
            MqttEnabled = enabledCheckBox.Checked,
            MqttBrokerHost = EmptyToNull(hostTextBox.Text),
            MqttBrokerPort = decimal.ToInt32(portInput.Value),
            MqttUsername = EmptyToNull(usernameTextBox.Text),
            MqttPassword = string.IsNullOrEmpty(passwordTextBox.Text) ? null : passwordTextBox.Text,
            MqttTopicPrefix = topicPrefixTextBox.Text.Trim()
        };
    }

    private void SaveAndClose()
    {
        if (enabledCheckBox.Checked && string.IsNullOrWhiteSpace(hostTextBox.Text))
        {
            MessageBox.Show(this, "Enter a broker host before enabling MQTT.", Text, MessageBoxButtons.OK, MessageBoxIcon.Warning);
            hostTextBox.Focus();
            return;
        }

        if (!string.IsNullOrEmpty(passwordTextBox.Text) && string.IsNullOrWhiteSpace(usernameTextBox.Text))
        {
            MessageBox.Show(this, "Enter a username when a broker password is set.", Text, MessageBoxButtons.OK, MessageBoxIcon.Warning);
            usernameTextBox.Focus();
            return;
        }

        DialogResult = DialogResult.OK;
        Close();
    }

    private static void AddRow(TableLayoutPanel layout, int row, string label, System.Windows.Forms.Control control)
    {
        layout.Controls.Add(new Label
        {
            Text = label,
            TextAlign = ContentAlignment.MiddleLeft,
            Dock = DockStyle.Fill
        }, 0, row);
        layout.Controls.Add(control, 1, row);
    }

    private static string? EmptyToNull(string value)
    {
        var trimmed = value.Trim();
        return trimmed.Length == 0 ? null : trimmed;
    }
}
