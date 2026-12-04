// SPDX-License-Identifier: GPL-3.0-or-later

using WinAirReceiver.Http;

namespace WinAirReceiver.Windows.FileExchange;

internal sealed class FileExchangeForm : Form
{
    internal const string AllowUploadsText = "Allow uploads back to this PC";
    internal const string JoinCodeLabelText = "Join code";

    private readonly FileExchangeCoordinator coordinator;
    private readonly ReceiverHost receiverHost;
    private readonly Func<WindowsReceiverSettings> getSettings;
    private readonly Func<Task<bool>> ensureRuntimeAsync;
    private readonly Action openReceiveFolder;
    private readonly SynchronizationContext uiContext;
    private readonly List<string> selectedPaths = [];
    private readonly ListView fileList;
    private readonly CheckBox allowUploadsCheckBox;
    private readonly TextBox addressTextBox;
    private readonly TextBox joinCodeTextBox;
    private readonly Label statusLabel;
    private readonly Label receivedFileLabel;
    private readonly TextBox receiveFolderTextBox;
    private readonly Button startButton;
    private readonly Button stopButton;
    private readonly Button copyUrlButton;
    private readonly Button copyJoinCodeButton;
    private readonly System.Windows.Forms.Timer refreshTimer;
    private bool allowClose;
    private bool operationInProgress;
    private int refreshPending;
    private string directUrl = string.Empty;
    private string? customJoinCode;

    public FileExchangeForm(
        FileExchangeCoordinator coordinator,
        ReceiverHost receiverHost,
        Func<WindowsReceiverSettings> getSettings,
        Func<Task<bool>> ensureRuntimeAsync,
        Action openReceiveFolder,
        Func<Task> changeReceiveFolderAsync,
        SynchronizationContext? uiContext = null)
    {
        this.coordinator = coordinator;
        this.receiverHost = receiverHost;
        this.getSettings = getSettings;
        this.ensureRuntimeAsync = ensureRuntimeAsync;
        this.openReceiveFolder = openReceiveFolder;
        this.uiContext = uiContext ?? SynchronizationContext.Current ?? new WindowsFormsSynchronizationContext();

        Text = "WinAirReceiver — File exchange";
        StartPosition = FormStartPosition.CenterScreen;
        MinimumSize = new Size(680, 580);
        Size = new Size(760, 650);
        ShowInTaskbar = true;

        addressTextBox = CreateReadOnlyTextBox();
        joinCodeTextBox = new TextBox
        {
            Dock = DockStyle.Fill,
            MaxLength = FileExchangeSecrets.MaxJoinCodeLength,
            PlaceholderText = "Auto (6 digits), or enter 4–12 letters/digits"
        };
        copyUrlButton = CreateButton("Copy link", CopyDirectUrl);
        copyJoinCodeButton = CreateButton("Copy code", CopyJoinCode);
        statusLabel = CreateValueLabel();
        statusLabel.ForeColor = SystemColors.GrayText;
        allowUploadsCheckBox = new CheckBox
        {
            AutoSize = true,
            Checked = true,
            Text = AllowUploadsText,
            Margin = new Padding(12, 7, 0, 0)
        };
        startButton = CreateButton("Start sharing", async () => await StartOrReplaceAsync().ConfigureAwait(true));
        stopButton = CreateButton("Stop", StopSharing);

        var connection = new TableLayoutPanel
        {
            AutoSize = true,
            ColumnCount = 3,
            RowCount = 5,
            Dock = DockStyle.Top
        };
        connection.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 110));
        connection.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        connection.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 100));
        AddRow(connection, 0, "Address", addressTextBox, copyUrlButton);
        AddRow(connection, 1, JoinCodeLabelText, joinCodeTextBox, copyJoinCodeButton);
        var joinCodeHint = CreateValueLabel();
        joinCodeHint.Text = "Blank = 6 random digits; custom: 4–12 letters/digits.";
        joinCodeHint.ForeColor = SystemColors.GrayText;
        connection.Controls.Add(joinCodeHint, 1, 2);
        connection.SetColumnSpan(joinCodeHint, 2);
        connection.RowStyles.Add(new RowStyle(SizeType.Absolute, 24));
        var actions = new FlowLayoutPanel
        {
            AutoSize = true,
            Dock = DockStyle.Fill,
            Margin = new Padding(0, 8, 0, 6)
        };
        actions.Controls.Add(startButton);
        actions.Controls.Add(stopButton);
        actions.Controls.Add(allowUploadsCheckBox);
        connection.Controls.Add(actions, 0, 3);
        connection.SetColumnSpan(actions, 3);
        connection.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        connection.Controls.Add(statusLabel, 0, 4);
        connection.SetColumnSpan(statusLabel, 3);
        connection.RowStyles.Add(new RowStyle(SizeType.Absolute, 28));

        var connectSection = new GroupBox
        {
            Text = "1. Connect — open the address on your phone, then enter the code",
            AutoSize = true,
            Dock = DockStyle.Fill,
            Padding = new Padding(12, 12, 12, 10),
            Margin = new Padding(0, 0, 0, 12)
        };
        connectSection.Controls.Add(connection);

        fileList = new ListView
        {
            Dock = DockStyle.Fill,
            FullRowSelect = true,
            HideSelection = false,
            MultiSelect = true,
            View = View.Details
        };
        fileList.Columns.Add("File", 460);
        fileList.Columns.Add("Size", 100);
        var fileActions = new FlowLayoutPanel { AutoSize = true, Dock = DockStyle.Fill };
        fileActions.Controls.Add(CreateButton("Add files...", AddFiles));
        fileActions.Controls.Add(CreateButton("Remove selected", RemoveSelected));
        var files = new TableLayoutPanel { ColumnCount = 1, RowCount = 2, Dock = DockStyle.Fill };
        files.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        files.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        files.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        files.Controls.Add(fileActions, 0, 0);
        files.Controls.Add(fileList, 0, 1);
        var sendSection = new GroupBox
        {
            Text = "2. Files to send — optional when only receiving",
            Dock = DockStyle.Fill,
            Padding = new Padding(12, 12, 12, 10),
            Margin = new Padding(0, 0, 0, 12)
        };
        sendSection.Controls.Add(files);

        receivedFileLabel = CreateValueLabel();
        receivedFileLabel.AutoEllipsis = true;
        receiveFolderTextBox = CreateReadOnlyTextBox();
        var received = new TableLayoutPanel
        {
            AutoSize = true,
            ColumnCount = 3,
            RowCount = 2,
            Dock = DockStyle.Top
        };
        received.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        received.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 120));
        received.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 90));
        received.RowStyles.Add(new RowStyle(SizeType.Absolute, 34));
        received.RowStyles.Add(new RowStyle(SizeType.Absolute, 34));
        received.Controls.Add(receivedFileLabel, 0, 0);
        received.SetColumnSpan(receivedFileLabel, 3);
        received.Controls.Add(receiveFolderTextBox, 0, 1);
        received.Controls.Add(CreateButton("Open folder", () => openReceiveFolder()), 1, 1);
        received.Controls.Add(CreateButton("Change...", async () =>
        {
            await changeReceiveFolderAsync().ConfigureAwait(true);
            RefreshView();
        }), 2, 1);
        var receiveSection = new GroupBox
        {
            Text = "3. Received on this PC",
            AutoSize = true,
            Dock = DockStyle.Fill,
            Padding = new Padding(12, 12, 12, 10),
            Margin = Padding.Empty
        };
        receiveSection.Controls.Add(received);

        var layout = new TableLayoutPanel
        {
            ColumnCount = 1,
            RowCount = 3,
            Dock = DockStyle.Fill,
            Padding = new Padding(16)
        };
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        layout.Controls.Add(connectSection, 0, 0);
        layout.Controls.Add(sendSection, 0, 1);
        layout.Controls.Add(receiveSection, 0, 2);
        Controls.Add(layout);

        refreshTimer = new System.Windows.Forms.Timer { Interval = 1000 };
        refreshTimer.Tick += (_, _) => RefreshView();
        coordinator.StateChanged += CoordinatorStateChanged;
        receiverHost.StateChanged += ReceiverHostStateChanged;
        receiverHost.FileReceived += ReceiverHostStateChanged;
        FormClosed += FormClosedHandler;
        RefreshView();
    }
    public void CloseForExit()
    {
        allowClose = true;
        Close();
    }

    public void RefreshState()
    {
        RefreshView();
    }

    protected override void OnShown(EventArgs e)
    {
        base.OnShown(e);
        refreshTimer.Start();
        RefreshView();
    }

    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        if (!allowClose && e.CloseReason == CloseReason.UserClosing)
        {
            e.Cancel = true;
            Hide();
            return;
        }

        base.OnFormClosing(e);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            refreshTimer.Stop();
            refreshTimer.Dispose();
            coordinator.StateChanged -= CoordinatorStateChanged;
            receiverHost.StateChanged -= ReceiverHostStateChanged;
            receiverHost.FileReceived -= ReceiverHostStateChanged;
        }

        base.Dispose(disposing);
    }

    private void AddFiles()
    {
        using var dialog = new OpenFileDialog
        {
            CheckFileExists = true,
            Multiselect = true,
            RestoreDirectory = true,
            Title = "Select files to share"
        };
        if (dialog.ShowDialog(this) != DialogResult.OK)
        {
            return;
        }

        var combinedPaths = selectedPaths.Concat(dialog.FileNames).ToArray();
        var validation = SharedFileSelectionValidator.Validate(combinedPaths);
        if (!validation.Succeeded)
        {
            ShowError(validation.Error ?? "The selected files could not be added.");
            return;
        }

        selectedPaths.Clear();
        selectedPaths.AddRange(validation.Files.Select(static file => file.FullPath));
        RefreshFileList(validation.Files);
    }

    private void RemoveSelected()
    {
        var indexes = fileList.SelectedIndices.Cast<int>().OrderByDescending(static index => index).ToArray();
        foreach (var index in indexes)
        {
            if (index >= 0 && index < selectedPaths.Count)
            {
                selectedPaths.RemoveAt(index);
            }
        }

        RefreshSelectedFileList();
    }

    private void ClearSelectedFiles()
    {
        selectedPaths.Clear();
        RefreshSelectedFileList();
    }

    private async Task StartOrReplaceAsync()
    {
        if (operationInProgress)
        {
            return;
        }

        operationInProgress = true;
        RefreshView();
        try
        {
            if (!coordinator.GetUiState(DateTimeOffset.UtcNow).IsActive)
            {
                customJoinCode = string.IsNullOrWhiteSpace(joinCodeTextBox.Text) ? null : joinCodeTextBox.Text;
            }

            var result = coordinator.TryStart(
                selectedPaths.ToArray(),
                allowUploadsCheckBox.Checked,
                DateTimeOffset.UtcNow,
                customJoinCode: customJoinCode);
            if (!result.Succeeded)
            {
                ShowError(result.Error ?? "The exchange could not be started.");
                return;
            }

            RefreshView();
            var ready = await ensureRuntimeAsync().ConfigureAwait(true);
            RefreshView();
            if (!ready)
            {
                statusLabel.Text = "Started, but the local web listener is not reachable yet.";
            }
        }
        catch (Exception ex) when (ex is IOException
            or UnauthorizedAccessException
            or InvalidOperationException
            or ArgumentException
            or System.ComponentModel.Win32Exception)
        {
            ShowError("The exchange could not be started. Check the local web service and Diagnostics.");
        }
        finally
        {
            operationInProgress = false;
            RefreshView();
        }
    }

    private void StopSharing()
    {
        coordinator.Stop();
        RefreshView();
    }

    private void CopyDirectUrl()
    {
        if (string.IsNullOrWhiteSpace(directUrl))
        {
            return;
        }

        try
        {
            Clipboard.SetText(directUrl);
            statusLabel.Text = "Link copied. Open it on the other device to join directly.";
        }
        catch (Exception ex) when (ex is System.Runtime.InteropServices.ExternalException or InvalidOperationException)
        {
            statusLabel.Text = "The link could not be copied. Use the address and join code instead.";
        }
    }

    private void CopyJoinCode()
    {
        if (string.IsNullOrWhiteSpace(joinCodeTextBox.Text) || !copyJoinCodeButton.Enabled)
        {
            return;
        }

        try
        {
            Clipboard.SetText(joinCodeTextBox.Text);
        }
        catch (Exception ex) when (ex is System.Runtime.InteropServices.ExternalException or InvalidOperationException)
        {
            statusLabel.Text = "The join code could not be copied.";
        }
    }

    private void RefreshView()
    {
        if (IsDisposed || Disposing)
        {
            return;
        }

        var now = DateTimeOffset.UtcNow;
        var state = coordinator.GetUiState(now);
        var settings = getSettings();
        var baseUrl = string.Empty;
        directUrl = string.Empty;
        var ready = state.IsActive
            && receiverHost.State == ReceiverHostState.Running
            && FileExchangeUrlBuilder.TryBuild(
                receiverHost.LocalAddress,
                settings.HttpPort,
                state.DirectToken,
                out baseUrl,
                out directUrl);

        addressTextBox.Text = ready ? baseUrl : "Start sharing to get the address";
        if (state.IsActive && state.JoinCode is not null)
        {
            joinCodeTextBox.Text = FileExchangeSecrets.FormatJoinCode(state.JoinCode);
        }
        else if (joinCodeTextBox.ReadOnly)
        {
            joinCodeTextBox.Text = customJoinCode ?? string.Empty;
        }

        joinCodeTextBox.ReadOnly = state.IsActive;
        joinCodeTextBox.Enabled = !operationInProgress;
        copyUrlButton.Enabled = ready && !operationInProgress;
        copyJoinCodeButton.Enabled = IsJoinCodeCopyReady(
            state.IsActive,
            state.JoinCode,
            ready,
            operationInProgress);
        receiveFolderTextBox.Text = settings.ReceiveFolder;
        var received = receiverHost.LastReceivedFile;
        receivedFileLabel.Text = received is null
            ? "New uploads will appear here. Files are saved in the folder below."
            : $"Received: {received.DisplayName}  ·  {FormatBytes(received.Length)}  ·  {received.ReceivedAt.ToLocalTime():HH:mm}";
        startButton.Text = state.IsActive ? "Update sharing" : "Start sharing";
        startButton.Enabled = !operationInProgress;
        stopButton.Enabled = state.IsActive && !operationInProgress;
        allowUploadsCheckBox.Enabled = !state.IsActive && !operationInProgress;
        statusLabel.Text = state.Lifecycle switch
        {
            FileExchangeLifecycle.Active when ready => $"Ready  ·  {FormatRemaining(state.ExpiresAt!.Value - now)}  ·  {state.ActiveDownloads} downloading",
            FileExchangeLifecycle.Active => "Waiting for a reachable local web listener.",
            FileExchangeLifecycle.Expired => "Expired. Start sharing again.",
            FileExchangeLifecycle.Stopped => "Stopped.",
            _ => "No temporary exchange is active."
        };
    }

    internal static bool IsJoinCodeCopyReady(
        bool isActive,
        string? joinCode,
        bool listenerAndUrlReady,
        bool operationInProgress)
    {
        return isActive
            && !string.IsNullOrWhiteSpace(joinCode)
            && listenerAndUrlReady
            && !operationInProgress;
    }

    private void RefreshSelectedFileList()
    {
        var validation = SharedFileSelectionValidator.Validate(selectedPaths.ToArray());
        if (validation.Succeeded)
        {
            selectedPaths.Clear();
            selectedPaths.AddRange(validation.Files.Select(static file => file.FullPath));
            RefreshFileList(validation.Files);
            return;
        }

        fileList.Items.Clear();
    }

    private void RefreshFileList(IReadOnlyList<SharedFileSelection> files)
    {
        fileList.Items.Clear();
        foreach (var file in files)
        {
            var item = new ListViewItem(file.DisplayName);
            item.SubItems.Add(FormatBytes(file.Length));
            fileList.Items.Add(item);
        }
    }

    private void CoordinatorStateChanged(object? sender, EventArgs e) => QueueRefresh();

    private void ReceiverHostStateChanged(object? sender, EventArgs e) => QueueRefresh();

    private void QueueRefresh()
    {
        if (Interlocked.Exchange(ref refreshPending, 1) != 0)
        {
            return;
        }

        uiContext.Post(_ =>
        {
            Interlocked.Exchange(ref refreshPending, 0);
            RefreshView();
        }, null);
    }

    private void FormClosedHandler(object? sender, FormClosedEventArgs e)
    {
        refreshTimer.Stop();
    }

    private static void AddRow(
        TableLayoutPanel table,
        int row,
        string label,
        System.Windows.Forms.Control value,
        System.Windows.Forms.Control? action)
    {
        table.RowStyles.Add(new RowStyle(SizeType.Absolute, 32));
        table.Controls.Add(new Label
        {
            AutoSize = true,
            Dock = DockStyle.Fill,
            Text = label,
            TextAlign = ContentAlignment.MiddleLeft
        }, 0, row);
        table.Controls.Add(value, 1, row);
        if (action is not null)
        {
            table.Controls.Add(action, 2, row);
        }
    }

    private static Button CreateButton(string text, Action action)
    {
        var button = new Button
        {
            AutoSize = true,
            Height = 30,
            Text = text,
            UseVisualStyleBackColor = true
        };
        button.Click += (_, _) => action();
        return button;
    }

    private static Button CreateButton(string text, Func<Task> action)
    {
        var button = new Button
        {
            AutoSize = true,
            Height = 30,
            Text = text,
            UseVisualStyleBackColor = true
        };
        button.Click += async (_, _) => await action().ConfigureAwait(true);
        return button;
    }

    private static TextBox CreateReadOnlyTextBox()
    {
        return new TextBox
        {
            Dock = DockStyle.Fill,
            ReadOnly = true
        };
    }

    private static Label CreateValueLabel()
    {
        return new Label
        {
            AutoEllipsis = true,
            Dock = DockStyle.Fill,
            TextAlign = ContentAlignment.MiddleLeft
        };
    }

    private static string FormatRemaining(TimeSpan remaining)
    {
        if (remaining <= TimeSpan.Zero)
        {
            return "Expired";
        }

        return remaining.TotalHours >= 1
            ? string.Create(System.Globalization.CultureInfo.InvariantCulture, $"{(int)remaining.TotalHours}h {remaining.Minutes:00}m remaining")
            : string.Create(System.Globalization.CultureInfo.InvariantCulture, $"{remaining.Minutes}m {remaining.Seconds:00}s remaining");
    }

    private static string FormatBytes(long bytes)
    {
        string[] units = ["B", "KB", "MB", "GB", "TB"];
        var value = (double)bytes;
        var unitIndex = 0;
        while (value >= 1024 && unitIndex < units.Length - 1)
        {
            value /= 1024;
            unitIndex++;
        }

        return string.Create(System.Globalization.CultureInfo.InvariantCulture, $"{value:0.##} {units[unitIndex]}");
    }

    private static void ShowError(string message)
    {
        MessageBox.Show(message, "WinAirReceiver File Exchange", MessageBoxButtons.OK, MessageBoxIcon.Error);
    }
}
