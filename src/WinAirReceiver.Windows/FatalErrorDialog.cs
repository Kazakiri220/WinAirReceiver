// SPDX-License-Identifier: GPL-3.0-or-later

using WinAirReceiver.Diagnostics;

namespace WinAirReceiver.Windows;

internal sealed class FatalErrorDialog : Form
{
    private readonly Func<string?>? diagnosticsExporter;

    private FatalErrorDialog(Exception exception, string fatalPath, Func<string?>? diagnosticsExporter)
    {
        this.diagnosticsExporter = diagnosticsExporter;
        Text = "WinAirReceiver";
        StartPosition = FormStartPosition.CenterScreen;
        MinimizeBox = false;
        MaximizeBox = false;
        FormBorderStyle = FormBorderStyle.FixedDialog;
        ClientSize = new Size(560, 220);

        var message = SensitiveLogRedactor.RedactText(exception.Message);
        var label = new Label
        {
            AutoSize = false,
            Left = 16,
            Top = 16,
            Width = 528,
            Height = 96,
            Text = "WinAirReceiver encountered a fatal error."
                + Environment.NewLine
                + $"{exception.GetType().Name}: {message}"
                + Environment.NewLine
                + $"Details: {fatalPath}"
        };

        var exportButton = new Button
        {
            Left = 256,
            Top = 168,
            Width = 140,
            Height = 32,
            Text = "Export diagnostics...",
            Enabled = diagnosticsExporter is not null
        };
        exportButton.Click += (_, _) => ExportDiagnostics();

        var okButton = new Button
        {
            Left = 408,
            Top = 168,
            Width = 136,
            Height = 32,
            Text = "OK",
            DialogResult = DialogResult.OK
        };

        Controls.Add(label);
        Controls.Add(exportButton);
        Controls.Add(okButton);
        AcceptButton = okButton;
        CancelButton = okButton;
    }

    public static void ShowFatalError(Exception exception, string fatalPath, Func<string?>? diagnosticsExporter)
    {
        using var dialog = new FatalErrorDialog(exception, fatalPath, diagnosticsExporter);
        dialog.ShowDialog();
    }

    private void ExportDiagnostics()
    {
        if (diagnosticsExporter is null)
        {
            return;
        }

        try
        {
            var exportPath = diagnosticsExporter();
            if (!string.IsNullOrWhiteSpace(exportPath))
            {
                MessageBox.Show(this, $"Diagnostics exported to:{Environment.NewLine}{exportPath}", "WinAirReceiver", MessageBoxButtons.OK, MessageBoxIcon.Information);
            }
        }
        catch (Exception ex) when (ex is IOException
            or UnauthorizedAccessException
            or InvalidOperationException
            or ArgumentException
            or System.ComponentModel.Win32Exception)
        {
            MessageBox.Show(this, SensitiveLogRedactor.RedactText(ex.Message), "WinAirReceiver", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }
}
