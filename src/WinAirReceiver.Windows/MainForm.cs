// SPDX-License-Identifier: GPL-3.0-or-later

using System.Drawing.Drawing2D;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using WinAirReceiver.Audio;
using WinAirReceiver.Control;
using WinAirReceiver.Http;
using WinAirReceiver.Network;
using WinAirReceiver.Playback;
using WinAirReceiver.Sender;
using WinAirReceiver.Windows.FileExchange;

namespace WinAirReceiver.Windows;

internal enum MainTab
{
    Exchange,
    NowPlaying,
    Settings
}

internal sealed class MainForm : Form
{
    private readonly FileExchangeCoordinator coordinator;
    private readonly ReceiverHost receiverHost;
    private readonly SenderCoordinator senderCoordinator;
    private readonly RaopSenderTargetBrowser senderTargetBrowser;
    private readonly Func<WindowsReceiverSettings> getSettings;
    private readonly Func<NotificationRegistrationState> getNotificationState;
    private readonly Func<Task<bool>> ensureExchangeRuntimeAsync;
    private readonly Func<Task> toggleReceiverAsync;
    private readonly Func<DacpRemoteCommand, Task> sendRemoteCommandAsync;
    private readonly Func<string, Task> saveReceiverNameAsync;
    private readonly Func<string, Task> setAirPlayPasswordAsync;
    private readonly Func<Task> clearAirPlayPasswordAsync;
    private readonly Func<string?, string?, bool, Task> setAudioOutputAsync;
    private readonly Func<int, bool, Task> saveLocalVolumeAsync;
    private readonly Func<bool, Task> setStartOnLaunchAsync;
    private readonly Func<string, Task> setUiLanguageAsync;
    private readonly Func<string, Task> setUiThemeAsync;
    private readonly Func<bool> isRunAtLoginEnabled;
    private readonly Func<bool, Task> setRunAtLoginAsync;
    private readonly Func<bool, Task> setPersistentUploadAsync;
    private readonly Func<bool, Task> setShortcutPullAsync;
    private readonly Func<Task<string>> ensureShortcutPullKeyAsync;
    private readonly Func<bool, Task> setStatusPageAsync;
    private readonly Func<Task> changeReceiveFolderAsync;
    private readonly Action openReceiveFolder;
    private readonly Action openDataFolder;
    private readonly Action enableNotifications;
    private readonly Func<Task> configureMqttAsync;
    private readonly Func<Task> selectRaopKeyAsync;
    private readonly Func<Task> resetSettingsAsync;
    private readonly Action showDiagnostics;
    private readonly Func<RaopDiscoveredTarget, bool, Task> startCastingAsync;
    private readonly Func<Task> stopCastingAsync;

    private readonly Font uiFont;
    private readonly Font boldFont;
    private readonly Font brandFont;
    private readonly Font titleFont;
    private readonly Font sectionFont;
    private readonly Font smallFont;

    private readonly Panel headerBar;
    private readonly AppLogoBadge appBadge;
    private readonly Label appTitle;
    private readonly ToolTip headerToolTip;
    private readonly StatusBadgePill statePill;
    private readonly ModernButton headerToggleBtn;
    private readonly SegmentedTabBar tabBar;
    private readonly ModernButton headerLangBtn;
    private readonly ModernButton diagBtn;
    private readonly Panel contentHost;
    private readonly Panel exchangePage;
    private readonly Panel playingPage;
    private readonly Panel settingsPage;

    // Exchange tab controls
    private readonly Label connectTitleLabel;
    private readonly QrDisplayCard qrCard;
    private readonly ModernButton primaryShareBtn;
    private readonly ModernButton newLinkBtn;
    private readonly ModernTextBox urlBox;
    private readonly ModernButton copyUrlBtn;
    private readonly ModernTextBox joinCodeBox;
    private readonly ModernButton copyCodeBtn;
    private readonly Label exchangeMetaLabel;
    private readonly ModernToggle allowIncomingToggle;
    private readonly ModernButton addFilesBtn;
    private readonly ModernButton pasteClipboardBtn;
    private readonly ModernButton removeFilesBtn;
    private readonly ModernButton openFolderBtn;
    private readonly ListBox sharedFileListBox;
    private readonly Label filesEmptyLabel;
    private readonly Label receivedNoticeLabel;
    private readonly Label msgTitleLabel;
    private readonly ModernToggle autoCopyToggle;
    private readonly ModernButton copyMsgBtn;
    private readonly ModernButton clearMsgBtn;
    private readonly ListBox messageListBox;
    private readonly Label msgsEmptyLabel;
    private readonly ModernTextBox messageInputBox;
    private readonly ModernButton sendClipboardBtn;
    private readonly ModernButton sendTextBtn;

    // Now Playing tab controls
    private readonly ArtworkDisplayCard artworkCard;
    private readonly Label trackLabel;
    private readonly Label artistLabel;
    private readonly Label albumLabel;
    private readonly ModernProgressBar playbackBar;
    private readonly Label timeLabel;
    private readonly Label volumeLabel;
    private readonly ModernButton prevBtn;
    private readonly ModernButton playPauseBtn;
    private readonly ModernButton nextBtn;
    private readonly Label localVolumeTitleLabel;
    private readonly ModernSlider localVolumeSlider;
    private readonly Label localVolumeValueLabel;
    private readonly ModernButton localMuteBtn;
    private readonly ModernButton recordWavBtn;
    private readonly ModernButton openRecordedFolderBtn;
    private readonly Label recordingStatusLabel;
    private readonly Label quickOutputLabel;
    private readonly ModernSelect quickOutputSelect;
    private readonly ModernButton refreshQuickOutputBtn;

    // Settings tab controls
    private readonly Label leftSettingsTitle;
    private readonly Label uiLanguageLabel;
    private readonly ModernSelect uiLanguageSelect;
    private readonly Label uiThemeLabel;
    private readonly ModernSelect uiThemeSelect;
    private readonly Label nameSettingLabel;
    private readonly ModernTextBox receiverNameBox;
    private readonly ModernButton saveNameBtn;
    private readonly Label passwordSettingLabel;
    private readonly ModernTextBox airPlayPasswordBox;
    private readonly ModernButton setPasswordBtn;
    private readonly ModernButton clearPasswordBtn;
    private readonly Label outputSettingLabel;
    private readonly ModernSelect settingsOutputSelect;
    private readonly ModernButton refreshSettingsOutputBtn;
    private readonly ModernToggle startOnLaunchToggle;
    private readonly ModernToggle runAtLoginToggle;
    private readonly Label notificationSettingLabel;
    private readonly Label notificationStatusLabel;
    private readonly ModernButton enableNotificationBtn;
    private readonly Label rightSettingsTitle;
    private readonly ModernTextBox receiveFolderBox;
    private readonly ModernButton changeFolderBtn;
    private readonly ModernButton openSettingsFolderBtn;
    private readonly ModernToggle persistentUploadToggle;
    private readonly ModernButton copyUploadUrlBtn;
    private readonly ModernToggle shortcutPullToggle;
    private readonly ModernButton copyPullUrlBtn;
    private readonly ModernToggle statusPageToggle;
    private readonly ModernButton castBtn;
    private readonly ModernButton mqttBtn;
    private readonly ModernButton raopKeyBtn;
    private readonly ModernButton dataFolderBtn;
    private readonly ModernButton resetBtn;

    private readonly List<string> selectedPaths = [];
    private readonly List<WasapiAudioDeviceInfo> cachedAudioDevices = [];
    private readonly System.Windows.Forms.Timer refreshTimer;

    private MainTab activeTab = MainTab.Exchange;
    private bool allowClose;
    private bool operationInProgress;
    private bool populatingControls;
    private string directUrl = string.Empty;
    private string? customJoinCode;
    private string? renderedQrUrl;
    private string? previewUrlOverride;
    private ReceiverHostState? previewHostStateOverride;
    private string? lastStateToolTip;
    private string? clipboardStagingDir;
    private Image? currentQrImage;
    private Image? currentArtwork;
    private int artworkDecodeVersion;
    private int lastFileCount = -1;
    private string lastMessageSignature = string.Empty;

    public MainForm(
        FileExchangeCoordinator coordinator,
        ReceiverHost receiverHost,
        SenderCoordinator senderCoordinator,
        RaopSenderTargetBrowser senderTargetBrowser,
        Func<WindowsReceiverSettings> getSettings,
        Func<NotificationRegistrationState> getNotificationState,
        Func<Task<bool>> ensureExchangeRuntimeAsync,
        Func<Task> toggleReceiverAsync,
        Func<DacpRemoteCommand, Task> sendRemoteCommandAsync,
        Func<string, Task> saveReceiverNameAsync,
        Func<string, Task> setAirPlayPasswordAsync,
        Func<Task> clearAirPlayPasswordAsync,
        Func<string?, string?, bool, Task> setAudioOutputAsync,
        Func<int, bool, Task> saveLocalVolumeAsync,
        Func<bool, Task> setStartOnLaunchAsync,
        Func<string, Task> setUiLanguageAsync,
        Func<string, Task> setUiThemeAsync,
        Func<bool> isRunAtLoginEnabled,
        Func<bool, Task> setRunAtLoginAsync,
        Func<bool, Task> setPersistentUploadAsync,
        Func<bool, Task> setShortcutPullAsync,
        Func<Task<string>> ensureShortcutPullKeyAsync,
        Func<bool, Task> setStatusPageAsync,
        Func<Task> changeReceiveFolderAsync,
        Action openReceiveFolder,
        Action openDataFolder,
        Action enableNotifications,
        Func<Task> configureMqttAsync,
        Func<Task> selectRaopKeyAsync,
        Func<Task> resetSettingsAsync,
        Action showDiagnostics,
        Func<RaopDiscoveredTarget, bool, Task> startCastingAsync,
        Func<Task> stopCastingAsync)
    {
        this.coordinator = coordinator;
        this.receiverHost = receiverHost;
        this.senderCoordinator = senderCoordinator;
        this.senderTargetBrowser = senderTargetBrowser;
        this.getSettings = getSettings;
        this.getNotificationState = getNotificationState;
        this.ensureExchangeRuntimeAsync = ensureExchangeRuntimeAsync;
        this.toggleReceiverAsync = toggleReceiverAsync;
        this.sendRemoteCommandAsync = sendRemoteCommandAsync;
        this.saveReceiverNameAsync = saveReceiverNameAsync;
        this.setAirPlayPasswordAsync = setAirPlayPasswordAsync;
        this.clearAirPlayPasswordAsync = clearAirPlayPasswordAsync;
        this.setAudioOutputAsync = setAudioOutputAsync;
        this.saveLocalVolumeAsync = saveLocalVolumeAsync;
        this.setStartOnLaunchAsync = setStartOnLaunchAsync;
        this.setUiLanguageAsync = setUiLanguageAsync;
        this.setUiThemeAsync = setUiThemeAsync;
        this.isRunAtLoginEnabled = isRunAtLoginEnabled;
        this.setRunAtLoginAsync = setRunAtLoginAsync;
        this.setPersistentUploadAsync = setPersistentUploadAsync;
        this.setShortcutPullAsync = setShortcutPullAsync;
        this.ensureShortcutPullKeyAsync = ensureShortcutPullKeyAsync;
        this.setStatusPageAsync = setStatusPageAsync;
        this.changeReceiveFolderAsync = changeReceiveFolderAsync;
        this.openReceiveFolder = openReceiveFolder;
        this.openDataFolder = openDataFolder;
        this.enableNotifications = enableNotifications;
        this.configureMqttAsync = configureMqttAsync;
        this.selectRaopKeyAsync = selectRaopKeyAsync;
        this.resetSettingsAsync = resetSettingsAsync;
        this.showDiagnostics = showDiagnostics;
        this.startCastingAsync = startCastingAsync;
        this.stopCastingAsync = stopCastingAsync;

        var baseFamily = SelectUiFontFamily();
        uiFont = new Font(baseFamily, 9.5f, FontStyle.Regular);
        boldFont = new Font(baseFamily, 9.5f, FontStyle.Bold);
        brandFont = new Font(baseFamily, 12f, FontStyle.Bold);
        titleFont = new Font(baseFamily, 15f, FontStyle.Bold);
        sectionFont = new Font(baseFamily, 10.5f, FontStyle.Bold);
        smallFont = new Font(baseFamily, 8.5f, FontStyle.Regular);

        Text = "WinAirReceiver";
        StartPosition = FormStartPosition.CenterScreen;
        AutoScaleMode = AutoScaleMode.None;
        MinimumSize = SS(960, 610);
        ClientSize = SS(1024, 640);
        BackColor = ModernPalette.WindowBg;
        ForeColor = ModernPalette.Ink;
        Font = uiFont;
        DoubleBuffered = true;
        KeyPreview = true;
        AllowDrop = true;
        DragEnter += OnFilesDragEnter;
        DragDrop += OnFilesDragDrop;
        headerToolTip = new ToolTip();

        // Top header bar
        headerBar = new Panel
        {
            Dock = DockStyle.Top,
            Height = S(62),
            BackColor = ModernPalette.CardBg
        };
        headerBar.Paint += (_, e) =>
        {
            using var pen = new Pen(ModernPalette.CardBorder);
            e.Graphics.DrawLine(pen, 0, headerBar.Height - 1, headerBar.Width, headerBar.Height - 1);
        };
        headerBar.Resize += (_, _) => LayoutHeader();

        appBadge = new AppLogoBadge();
        appTitle = new Label
        {
            Text = "WinAirReceiver",
            Font = brandFont,
            ForeColor = ModernPalette.Ink,
            AutoSize = true
        };
        statePill = new StatusBadgePill { Font = smallFont };
        headerToggleBtn = CreateButton(ModernButtonKind.Secondary, string.Empty, async () => await toggleReceiverAsync().ConfigureAwait(true));
        headerToggleBtn.Height = S(28);

        tabBar = new SegmentedTabBar { Font = uiFont };
        tabBar.SelectedIndexChanged += (_, _) => SwitchTab((MainTab)tabBar.SelectedIndex);

        headerLangBtn = CreateButton(ModernButtonKind.Ghost, string.Empty, async () => await ToggleHeaderLanguageAsync().ConfigureAwait(true));
        headerLangBtn.Height = S(32);
        headerLangBtn.MinimumSize = SS(56, 32);

        diagBtn = CreateButton(ModernButtonKind.Secondary, string.Empty, () => showDiagnostics());
        diagBtn.Height = S(32);

        headerBar.Controls.AddRange([appBadge, appTitle, statePill, headerToggleBtn, tabBar, headerLangBtn, diagBtn]);

        contentHost = new Panel
        {
            Dock = DockStyle.Fill,
            BackColor = ModernPalette.WindowBg,
            Padding = SP(18)
        };

        // Exchange controls
        connectTitleLabel = new Label { Font = sectionFont, ForeColor = ModernPalette.Ink, AutoSize = true, UseMnemonic = false, Margin = SP(0, 0, 0, 10) };
        qrCard = new QrDisplayCard { Font = smallFont };
        primaryShareBtn = CreateButton(ModernButtonKind.Primary, string.Empty, async () => await ToggleSharingAsync().ConfigureAwait(true));
        primaryShareBtn.AutoSize = false;
        primaryShareBtn.Size = SS(168, 34);
        newLinkBtn = CreateButton(ModernButtonKind.Secondary, string.Empty, async () => await RestartSharingAsync().ConfigureAwait(true));
        newLinkBtn.Height = S(34);
        newLinkBtn.Margin = SP(8, 0, 0, 0);

        urlBox = new ModernTextBox(readOnly: true) { Dock = DockStyle.Fill, Font = uiFont };
        copyUrlBtn = CreateButton(ModernButtonKind.Secondary, string.Empty, CopyDirectUrl);
        copyUrlBtn.MinimumSize = SS(64, 32);
        copyUrlBtn.Margin = SP(6, 0, 0, 0);

        joinCodeBox = new ModernTextBox(readOnly: false) { Dock = DockStyle.Fill, Font = uiFont, MaxLength = FileExchangeSecrets.MaxJoinCodeLength };
        copyCodeBtn = CreateButton(ModernButtonKind.Secondary, string.Empty, CopyJoinCode);
        copyCodeBtn.MinimumSize = SS(64, 32);
        copyCodeBtn.Margin = SP(6, 0, 0, 0);

        exchangeMetaLabel = new Label { AutoSize = true, ForeColor = ModernPalette.InkMuted, Font = smallFont, Margin = SP(0, 6, 0, 4) };
        allowIncomingToggle = new ModernToggle { AutoSize = true, Checked = true, Font = uiFont, Margin = SP(0, 4, 0, 0) };
        allowIncomingToggle.CheckedChanged += async (_, _) => await OnAllowIncomingChangedAsync().ConfigureAwait(true);

        addFilesBtn = CreateButton(ModernButtonKind.Secondary, string.Empty, async () => await AddFilesAsync().ConfigureAwait(true));
        addFilesBtn.Height = S(30);
        addFilesBtn.Anchor = AnchorStyles.Left;
        addFilesBtn.Margin = SP(0, 0, 6, 0);
        pasteClipboardBtn = CreateButton(ModernButtonKind.Secondary, string.Empty, async () => await PasteFromClipboardAsync(allowTextFallback: false, showEmptyHint: true).ConfigureAwait(true));
        pasteClipboardBtn.Height = S(30);
        pasteClipboardBtn.Anchor = AnchorStyles.Left;
        pasteClipboardBtn.Margin = SP(0, 0, 6, 0);
        removeFilesBtn = CreateButton(ModernButtonKind.Ghost, string.Empty, async () => await RemoveSelectedFilesAsync().ConfigureAwait(true));
        removeFilesBtn.Height = S(30);
        removeFilesBtn.Anchor = AnchorStyles.Left;
        removeFilesBtn.Margin = SP(0, 0, 6, 0);
        openFolderBtn = CreateButton(ModernButtonKind.Ghost, string.Empty, () => openReceiveFolder());
        openFolderBtn.Height = S(30);
        openFolderBtn.Anchor = AnchorStyles.Left;
        openFolderBtn.Margin = Padding.Empty;
        receivedNoticeLabel = new Label
        {
            AutoEllipsis = true,
            Dock = DockStyle.Fill,
            ForeColor = ModernPalette.OkInk,
            Font = smallFont,
            TextAlign = ContentAlignment.MiddleRight
        };

        sharedFileListBox = new ListBox
        {
            Dock = DockStyle.Fill,
            BorderStyle = BorderStyle.None,
            BackColor = ModernPalette.CardBg,
            DrawMode = DrawMode.OwnerDrawFixed,
            ItemHeight = S(36),
            SelectionMode = SelectionMode.MultiExtended,
            IntegralHeight = false
        };
        sharedFileListBox.DrawItem += DrawSharedFileItem;
        sharedFileListBox.Resize += (_, _) => sharedFileListBox.Invalidate();

        filesEmptyLabel = new Label
        {
            Dock = DockStyle.Fill,
            BackColor = ModernPalette.SecondaryBg,
            ForeColor = ModernPalette.InkMuted,
            TextAlign = ContentAlignment.MiddleCenter,
            Font = uiFont
        };
        filesEmptyLabel.Paint += (_, e) =>
        {
            ModernGraphics.ConfigureHighQuality(e.Graphics);
            var r = new RectangleF(1f, 1f, filesEmptyLabel.Width - 3f, filesEmptyLabel.Height - 3f);
            using var path = ModernGraphics.CreateRoundedPath(r, S(10));
            using var pen = new Pen(ModernPalette.InputBorder, 1.5f) { DashStyle = DashStyle.Dash };
            e.Graphics.DrawPath(pen, path);
        };

        msgTitleLabel = new Label { Font = sectionFont, ForeColor = ModernPalette.Ink, AutoSize = true, UseMnemonic = false, Anchor = AnchorStyles.Left, Margin = Padding.Empty };
        autoCopyToggle = new ModernToggle { AutoSize = true, Font = smallFont, Anchor = AnchorStyles.Right, Margin = SP(0, 0, 8, 0) };
        copyMsgBtn = CreateButton(ModernButtonKind.Ghost, string.Empty, CopySelectedMessage);
        copyMsgBtn.Height = S(28);
        copyMsgBtn.Anchor = AnchorStyles.Right;
        copyMsgBtn.Margin = SP(0, 0, 6, 0);
        clearMsgBtn = CreateButton(ModernButtonKind.Ghost, string.Empty, () => coordinator.ClearMessages());
        clearMsgBtn.Height = S(28);
        clearMsgBtn.Anchor = AnchorStyles.Right;
        clearMsgBtn.Margin = Padding.Empty;

        messageListBox = new ListBox
        {
            Dock = DockStyle.Fill,
            BorderStyle = BorderStyle.None,
            BackColor = ModernPalette.CardBg,
            DrawMode = DrawMode.OwnerDrawFixed,
            ItemHeight = S(46),
            IntegralHeight = false
        };
        messageListBox.DrawItem += DrawMessageItem;
        messageListBox.DoubleClick += (_, _) => CopySelectedMessage();
        messageListBox.Resize += (_, _) => messageListBox.Invalidate();

        msgsEmptyLabel = new Label
        {
            Dock = DockStyle.Fill,
            BackColor = ModernPalette.CardBg,
            ForeColor = ModernPalette.InkMuted,
            TextAlign = ContentAlignment.MiddleCenter,
            Font = smallFont
        };

        messageInputBox = new ModernTextBox(readOnly: false) { Dock = DockStyle.Fill, Font = uiFont };
        messageInputBox.InputKeyDown += async (_, e) =>
        {
            if (e.KeyCode == Keys.Enter && !e.Shift)
            {
                e.SuppressKeyPress = true;
                await SendTextMessageAsync(messageInputBox.Text).ConfigureAwait(true);
            }
        };
        sendClipboardBtn = CreateButton(ModernButtonKind.Secondary, string.Empty, async () => await SendClipboardTextAsync().ConfigureAwait(true));
        sendClipboardBtn.Margin = SP(6, 0, 0, 0);
        sendTextBtn = CreateButton(ModernButtonKind.Primary, string.Empty, async () => await SendTextMessageAsync(messageInputBox.Text).ConfigureAwait(true));
        sendTextBtn.Margin = SP(6, 0, 0, 0);

        exchangePage = BuildExchangePage();

        // Now Playing controls
        artworkCard = new ArtworkDisplayCard { Size = SS(228, 228), Location = new Point(0, S(12)) };
        trackLabel = new Label { Font = new Font(baseFamily, 17f, FontStyle.Bold), ForeColor = ModernPalette.Ink, AutoEllipsis = true, Dock = DockStyle.Fill, TextAlign = ContentAlignment.BottomLeft };
        artistLabel = new Label { Font = new Font(baseFamily, 11f, FontStyle.Regular), ForeColor = ModernPalette.InkSecondary, AutoEllipsis = true, Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleLeft };
        albumLabel = new Label { Font = uiFont, ForeColor = ModernPalette.InkMuted, AutoEllipsis = true, Dock = DockStyle.Fill, TextAlign = ContentAlignment.TopLeft };
        playbackBar = new ModernProgressBar { Dock = DockStyle.Top, Height = S(8) };
        timeLabel = new Label { Font = smallFont, ForeColor = ModernPalette.InkMuted, AutoSize = true };
        volumeLabel = new Label { Font = smallFont, ForeColor = ModernPalette.InkMuted, AutoSize = true, Margin = SP(14, 0, 0, 0) };
        prevBtn = CreateButton(ModernButtonKind.Secondary, string.Empty, async () => await sendRemoteCommandAsync(DacpRemoteCommand.Previous).ConfigureAwait(true));
        prevBtn.Height = S(36);
        playPauseBtn = CreateButton(ModernButtonKind.Primary, string.Empty, async () => await sendRemoteCommandAsync(DacpRemoteCommand.PlayPause).ConfigureAwait(true));
        playPauseBtn.Height = S(36);
        playPauseBtn.Margin = SP(8, 0, 8, 0);
        nextBtn = CreateButton(ModernButtonKind.Secondary, string.Empty, async () => await sendRemoteCommandAsync(DacpRemoteCommand.Next).ConfigureAwait(true));
        nextBtn.Height = S(36);
        localVolumeTitleLabel = new Label { AutoSize = true, ForeColor = ModernPalette.InkMuted, Margin = SP(0, 6, 8, 0) };
        localVolumeSlider = new ModernSlider { Width = S(180), Minimum = 0, Maximum = 100, Value = 100, Margin = SP(0, 1, 8, 0) };
        localVolumeSlider.ValueChanged += (_, _) => OnLocalVolumeSliderChanged();
        localVolumeSlider.ValueCommitted += async (_, _) => await OnLocalVolumeSliderCommittedAsync().ConfigureAwait(true);
        localVolumeValueLabel = new Label { AutoSize = false, Size = SS(54, 24), ForeColor = ModernPalette.InkMuted, TextAlign = ContentAlignment.MiddleLeft, Margin = SP(0, 3, 6, 0) };
        localMuteBtn = CreateButton(ModernButtonKind.Secondary, string.Empty, async () => await ToggleLocalMuteAsync().ConfigureAwait(true));
        localMuteBtn.Height = S(28);
        localMuteBtn.Margin = SP(0, 1, 0, 0);

        recordWavBtn = CreateButton(ModernButtonKind.Secondary, string.Empty, ToggleWavRecording);
        recordWavBtn.Height = S(30);
        recordWavBtn.Anchor = AnchorStyles.Left;
        recordWavBtn.Margin = SP(0, 0, 8, 0);
        openRecordedFolderBtn = CreateButton(ModernButtonKind.Ghost, string.Empty, () => openReceiveFolder());
        openRecordedFolderBtn.Height = S(30);
        openRecordedFolderBtn.Anchor = AnchorStyles.Left;
        openRecordedFolderBtn.Margin = SP(0, 0, 10, 0);
        recordingStatusLabel = new Label
        {
            AutoEllipsis = true,
            Dock = DockStyle.Fill,
            Font = smallFont,
            ForeColor = ModernPalette.InkMuted,
            TextAlign = ContentAlignment.MiddleLeft
        };

        quickOutputLabel = new Label { AutoSize = true, ForeColor = ModernPalette.InkMuted, Anchor = AnchorStyles.Left, Margin = SP(0, 0, 8, 0) };
        quickOutputSelect = new ModernSelect { Dock = DockStyle.Fill, Font = uiFont };
        quickOutputSelect.Combo.SelectedIndexChanged += async (_, _) => await OnAudioComboChangedAsync(quickOutputSelect.Combo).ConfigureAwait(true);
        refreshQuickOutputBtn = CreateButton(ModernButtonKind.Ghost, string.Empty, () => RefreshAudioDevicesFromUi());
        refreshQuickOutputBtn.Height = S(32);
        refreshQuickOutputBtn.Margin = SP(6, 0, 0, 0);

        playingPage = BuildNowPlayingPage();

        // Settings controls
        leftSettingsTitle = new Label { Font = sectionFont, ForeColor = ModernPalette.Ink, AutoSize = true, UseMnemonic = false, Margin = SP(0, 0, 0, 12) };
        uiLanguageLabel = new Label { ForeColor = ModernPalette.InkMuted, Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleLeft };
        uiLanguageSelect = new ModernSelect { Dock = DockStyle.Fill, Font = uiFont };
        uiLanguageSelect.Combo.SelectedIndexChanged += async (_, _) => await OnLanguageComboChangedAsync().ConfigureAwait(true);

        uiThemeLabel = new Label { ForeColor = ModernPalette.InkMuted, Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleLeft };
        uiThemeSelect = new ModernSelect { Dock = DockStyle.Fill, Font = uiFont };
        uiThemeSelect.Combo.SelectedIndexChanged += async (_, _) => await OnThemeComboChangedAsync().ConfigureAwait(true);

        nameSettingLabel = new Label { ForeColor = ModernPalette.InkMuted, Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleLeft };
        receiverNameBox = new ModernTextBox(readOnly: false) { Dock = DockStyle.Fill, Font = uiFont };
        saveNameBtn = CreateButton(ModernButtonKind.Secondary, string.Empty, async () => await saveReceiverNameAsync(receiverNameBox.Text).ConfigureAwait(true));
        saveNameBtn.Margin = SP(6, 0, 0, 0);

        passwordSettingLabel = new Label { ForeColor = ModernPalette.InkMuted, Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleLeft };
        airPlayPasswordBox = new ModernTextBox(readOnly: false) { Dock = DockStyle.Fill, Font = uiFont, UseSystemPasswordChar = true };
        setPasswordBtn = CreateButton(ModernButtonKind.Secondary, string.Empty, async () =>
        {
            await setAirPlayPasswordAsync(airPlayPasswordBox.Text).ConfigureAwait(true);
            airPlayPasswordBox.Clear();
        });
        setPasswordBtn.Margin = SP(6, 0, 0, 0);
        clearPasswordBtn = CreateButton(ModernButtonKind.Ghost, string.Empty, async () => await clearAirPlayPasswordAsync().ConfigureAwait(true));
        clearPasswordBtn.Margin = SP(4, 0, 0, 0);

        outputSettingLabel = new Label { ForeColor = ModernPalette.InkMuted, Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleLeft };
        settingsOutputSelect = new ModernSelect { Dock = DockStyle.Fill, Font = uiFont };
        settingsOutputSelect.Combo.SelectedIndexChanged += async (_, _) => await OnAudioComboChangedAsync(settingsOutputSelect.Combo).ConfigureAwait(true);
        refreshSettingsOutputBtn = CreateButton(ModernButtonKind.Ghost, string.Empty, () => RefreshAudioDevicesFromUi());
        refreshSettingsOutputBtn.Height = S(32);
        refreshSettingsOutputBtn.Margin = SP(6, 0, 0, 0);

        startOnLaunchToggle = new ModernToggle { AutoSize = true, Font = uiFont, Margin = SP(0, 6, 0, 0) };
        startOnLaunchToggle.CheckedChanged += async (_, _) =>
        {
            if (!populatingControls)
            {
                await setStartOnLaunchAsync(startOnLaunchToggle.Checked).ConfigureAwait(true);
            }
        };

        runAtLoginToggle = new ModernToggle { AutoSize = true, Font = uiFont, Margin = SP(0, 4, 0, 0) };
        runAtLoginToggle.CheckedChanged += async (_, _) =>
        {
            if (!populatingControls)
            {
                await setRunAtLoginAsync(runAtLoginToggle.Checked).ConfigureAwait(true);
            }
        };

        notificationSettingLabel = new Label { ForeColor = ModernPalette.InkMuted, Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleLeft };
        notificationStatusLabel = new Label { AutoSize = true, ForeColor = ModernPalette.InkMuted, Anchor = AnchorStyles.Left, Margin = SP(0, 6, 10, 0) };
        enableNotificationBtn = CreateButton(ModernButtonKind.Secondary, string.Empty, () =>
        {
            enableNotifications();
            RefreshView();
        });
        enableNotificationBtn.Height = S(28);

        rightSettingsTitle = new Label { Font = sectionFont, ForeColor = ModernPalette.Ink, AutoSize = true, UseMnemonic = false, Margin = SP(0, 0, 0, 12) };
        receiveFolderBox = new ModernTextBox(readOnly: true) { Dock = DockStyle.Fill, Font = uiFont };
        changeFolderBtn = CreateButton(ModernButtonKind.Secondary, string.Empty, async () => await changeReceiveFolderAsync().ConfigureAwait(true));
        changeFolderBtn.Margin = SP(6, 0, 0, 0);
        openSettingsFolderBtn = CreateButton(ModernButtonKind.Ghost, string.Empty, () => openReceiveFolder());
        openSettingsFolderBtn.Margin = SP(4, 0, 0, 0);

        persistentUploadToggle = new ModernToggle { AutoSize = true, Font = uiFont, Margin = SP(0, 6, 0, 4) };
        persistentUploadToggle.CheckedChanged += async (_, _) =>
        {
            if (!populatingControls)
            {
                await setPersistentUploadAsync(persistentUploadToggle.Checked).ConfigureAwait(true);
            }
        };
        copyUploadUrlBtn = CreateButton(ModernButtonKind.Secondary, string.Empty, async () => await CopyShortcutUploadUrlAsync().ConfigureAwait(true));
        copyUploadUrlBtn.Height = S(28);
        copyUploadUrlBtn.Anchor = AnchorStyles.Right;
        copyUploadUrlBtn.Margin = SP(6, 0, 0, 0);
        shortcutPullToggle = new ModernToggle { AutoSize = true, Font = uiFont, Margin = SP(0, 6, 0, 4) };
        shortcutPullToggle.CheckedChanged += async (_, _) =>
        {
            if (!populatingControls)
            {
                await setShortcutPullAsync(shortcutPullToggle.Checked).ConfigureAwait(true);
            }
        };
        copyPullUrlBtn = CreateButton(ModernButtonKind.Secondary, string.Empty, async () => await CopyShortcutPullUrlAsync().ConfigureAwait(true));
        copyPullUrlBtn.Height = S(28);
        copyPullUrlBtn.Anchor = AnchorStyles.Right;
        copyPullUrlBtn.Margin = SP(6, 0, 0, 0);
        statusPageToggle = new ModernToggle { AutoSize = true, Font = uiFont, Margin = SP(0, 4, 0, 4) };
        statusPageToggle.CheckedChanged += async (_, _) =>
        {
            if (!populatingControls)
            {
                await setStatusPageAsync(statusPageToggle.Checked).ConfigureAwait(true);
            }
        };

        castBtn = CreateButton(ModernButtonKind.Secondary, string.Empty, async () => await ShowCastMenuAsync().ConfigureAwait(true));
        castBtn.Margin = SP(0, 0, 8, 8);
        mqttBtn = CreateButton(ModernButtonKind.Secondary, string.Empty, async () => await configureMqttAsync().ConfigureAwait(true));
        mqttBtn.Margin = SP(0, 0, 8, 8);
        raopKeyBtn = CreateButton(ModernButtonKind.Secondary, string.Empty, async () => await selectRaopKeyAsync().ConfigureAwait(true));
        raopKeyBtn.Margin = SP(0, 0, 8, 8);
        dataFolderBtn = CreateButton(ModernButtonKind.Secondary, string.Empty, () => openDataFolder());
        dataFolderBtn.Margin = SP(0, 0, 8, 8);
        resetBtn = CreateButton(ModernButtonKind.Danger, string.Empty, async () => await resetSettingsAsync().ConfigureAwait(true));
        resetBtn.Margin = SP(0, 0, 0, 8);

        settingsPage = BuildSettingsPage();

        contentHost.Controls.AddRange([exchangePage, playingPage, settingsPage]);
        Controls.Add(contentHost);
        Controls.Add(headerBar);

        refreshTimer = new System.Windows.Forms.Timer { Interval = 1000 };
        refreshTimer.Tick += (_, _) => RefreshCountdownAndLists();
        coordinator.StateChanged += (_, _) => SafeUi(RefreshView);
        coordinator.MessageReceived += OnCoordinatorMessageReceived;
        receiverHost.StateChanged += (_, _) => SafeUi(RefreshView);
        receiverHost.FileReceived += (_, _) => SafeUi(RefreshView);
        receiverHost.NowPlayingChanged += (_, _) => SafeUi(RefreshNowPlayingOnly);
        receiverHost.RemoteControlChanged += (_, _) => SafeUi(RefreshNowPlayingOnly);
        receiverHost.RecordingStatusChanged += (_, _) => SafeUi(RefreshRecordingControls);
        senderCoordinator.StatusChanged += (_, _) => SafeUi(RefreshView);
        UiStrings.LanguageChanged += OnUiLanguageChanged;
        ModernPalette.ThemeChanged += OnModernPaletteThemeChanged;
        Microsoft.Win32.SystemEvents.UserPreferenceChanged += OnSystemUserPreferenceChanged;

        ApplyLanguage();
        ApplyTheme();
        SwitchTab(MainTab.Exchange);
        RefreshAudioDevices();
        RefreshView();
    }

    public void ShowTab(MainTab tab)
    {
        SwitchTab(tab);
        RefreshAudioDevices();
        RefreshView();
        if (!Visible)
        {
            Show();
        }

        if (WindowState == FormWindowState.Minimized)
        {
            WindowState = FormWindowState.Normal;
        }

        Activate();
    }

    public void RefreshState() => SafeUi(RefreshView);

    public void RefreshNowPlayingState() => SafeUi(RefreshNowPlayingOnly);

    public void CloseForExit()
    {
        allowClose = true;
        Close();
    }

    internal void SetPreviewStateForSmoke(string qrUrl, string displayUrl, string? sampleFilePath, ReceiverHostState? hostStateOverride = null)
    {
        previewHostStateOverride = hostStateOverride;
        previewUrlOverride = displayUrl;
        if (!string.IsNullOrWhiteSpace(sampleFilePath)
            && File.Exists(sampleFilePath)
            && !selectedPaths.Contains(sampleFilePath, StringComparer.OrdinalIgnoreCase))
        {
            selectedPaths.Add(sampleFilePath);
            RenderSelectedFiles();
        }

        UpdateQrPreview(qrUrl);
        urlBox.Text = displayUrl;
        RefreshView();
    }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        TryApplyRoundedWindowCorners();
        TryApplyImmersiveDarkTitleBar();
    }

    protected override void OnShown(EventArgs e)
    {
        base.OnShown(e);
        refreshTimer.Start();
        RefreshView();
        LayoutHeader();
        Activate();
    }

    protected override void OnDpiChanged(DpiChangedEventArgs e)
    {
        base.OnDpiChanged(e);
        LayoutHeader();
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

    protected override void OnKeyDown(KeyEventArgs e)
    {
        if (e.Control && !e.Alt && !e.Shift && e.KeyCode == Keys.V && activeTab == MainTab.Exchange)
        {
            var inputFocused = joinCodeBox.IsInputFocused || messageInputBox.IsInputFocused;
            if (!inputFocused)
            {
                e.SuppressKeyPress = true;
                e.Handled = true;
                _ = PasteFromClipboardAsync(allowTextFallback: true, showEmptyHint: false);
                return;
            }

            try
            {
                if (!Clipboard.ContainsText() && (Clipboard.ContainsImage() || Clipboard.ContainsFileDropList()))
                {
                    e.SuppressKeyPress = true;
                    e.Handled = true;
                    _ = PasteFromClipboardAsync(allowTextFallback: false, showEmptyHint: false);
                    return;
                }
            }
            catch (Exception ex) when (ex is ExternalException or InvalidOperationException)
            {
            }
        }

        base.OnKeyDown(e);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            UiStrings.LanguageChanged -= OnUiLanguageChanged;
            ModernPalette.ThemeChanged -= OnModernPaletteThemeChanged;
            Microsoft.Win32.SystemEvents.UserPreferenceChanged -= OnSystemUserPreferenceChanged;
            refreshTimer.Stop();
            refreshTimer.Dispose();
            headerToolTip.Dispose();
            currentQrImage?.Dispose();
            currentArtwork?.Dispose();
            uiFont.Dispose();
            boldFont.Dispose();
            brandFont.Dispose();
            titleFont.Dispose();
            sectionFont.Dispose();
            smallFont.Dispose();
            TryDeleteClipboardStagingDir();
        }

        base.Dispose(disposing);
    }

    private Panel BuildExchangePage()
    {
        var page = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 1, BackColor = ModernPalette.WindowBg };
        page.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, S(314)));
        page.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        page.RowStyles.Add(new RowStyle(SizeType.Percent, 100));

        // Left Connect Card
        var connectCard = new RoundedCardPanel { Dock = DockStyle.Fill, Margin = SP(0, 0, 14, 0) };
        var leftStack = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 7, BackColor = ModernPalette.CardBg };
        leftStack.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        leftStack.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        leftStack.RowStyles.Add(new RowStyle(SizeType.Absolute, S(206)));
        leftStack.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        leftStack.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        leftStack.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        leftStack.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        leftStack.RowStyles.Add(new RowStyle(SizeType.Percent, 100));

        var qrWrap = new Panel { Dock = DockStyle.Fill, BackColor = ModernPalette.CardBg };
        qrCard.Location = new Point(S(34), S(4));
        qrWrap.Resize += (_, _) =>
        {
            qrCard.Location = new Point(
                Math.Max(0, (qrWrap.ClientSize.Width - qrCard.Width) / 2),
                Math.Max(0, (qrWrap.ClientSize.Height - qrCard.Height) / 2));
        };
        qrWrap.Controls.Add(qrCard);

        var btnRow = new FlowLayoutPanel { AutoSize = true, Dock = DockStyle.Fill, WrapContents = false, Margin = SP(0, 6, 0, 8), BackColor = ModernPalette.CardBg };
        btnRow.Controls.Add(primaryShareBtn);
        btnRow.Controls.Add(newLinkBtn);

        var urlRow = new TableLayoutPanel { ColumnCount = 2, AutoSize = true, Dock = DockStyle.Top, Margin = SP(0, 2, 0, 6), BackColor = ModernPalette.CardBg };
        urlRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        urlRow.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        urlRow.Controls.Add(urlBox, 0, 0);
        urlRow.Controls.Add(copyUrlBtn, 1, 0);

        var codeRow = new TableLayoutPanel { ColumnCount = 2, AutoSize = true, Dock = DockStyle.Top, Margin = SP(0, 2, 0, 4), BackColor = ModernPalette.CardBg };
        codeRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        codeRow.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        codeRow.Controls.Add(joinCodeBox, 0, 0);
        codeRow.Controls.Add(copyCodeBtn, 1, 0);

        leftStack.Controls.Add(connectTitleLabel, 0, 0);
        leftStack.Controls.Add(qrWrap, 0, 1);
        leftStack.Controls.Add(btnRow, 0, 2);
        leftStack.Controls.Add(urlRow, 0, 3);
        leftStack.Controls.Add(codeRow, 0, 4);
        leftStack.Controls.Add(exchangeMetaLabel, 0, 5);
        leftStack.Controls.Add(allowIncomingToggle, 0, 6);
        connectCard.Controls.Add(leftStack);

        // Right Split: Files + Messages
        var rightStack = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 2, BackColor = ModernPalette.WindowBg };
        rightStack.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        rightStack.RowStyles.Add(new RowStyle(SizeType.Percent, 48));
        rightStack.RowStyles.Add(new RowStyle(SizeType.Percent, 52));

        var filesCard = new RoundedCardPanel { Dock = DockStyle.Fill, Margin = SP(0, 0, 0, 14) };
        var filesLayout = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 2, BackColor = ModernPalette.CardBg };
        filesLayout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        filesLayout.RowStyles.Add(new RowStyle(SizeType.Absolute, S(38)));
        filesLayout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));

        var fileBar = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 5, RowCount = 1, BackColor = ModernPalette.CardBg, Margin = Padding.Empty };
        fileBar.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        fileBar.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        fileBar.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        fileBar.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        fileBar.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        fileBar.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        fileBar.Controls.Add(addFilesBtn, 0, 0);
        fileBar.Controls.Add(pasteClipboardBtn, 1, 0);
        fileBar.Controls.Add(removeFilesBtn, 2, 0);
        fileBar.Controls.Add(openFolderBtn, 3, 0);
        fileBar.Controls.Add(receivedNoticeLabel, 4, 0);

        var fileContainer = new Panel { Dock = DockStyle.Fill, BackColor = ModernPalette.CardBg, Margin = SP(0, 4, 0, 0) };
        fileContainer.Controls.Add(sharedFileListBox);
        fileContainer.Controls.Add(filesEmptyLabel);
        filesLayout.Controls.Add(fileBar, 0, 0);
        filesLayout.Controls.Add(fileContainer, 0, 1);
        filesCard.Controls.Add(filesLayout);

        var msgCard = new RoundedCardPanel { Dock = DockStyle.Fill };
        var msgLayout = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 3, BackColor = ModernPalette.CardBg };
        msgLayout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        msgLayout.RowStyles.Add(new RowStyle(SizeType.Absolute, S(34)));
        msgLayout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        msgLayout.RowStyles.Add(new RowStyle(SizeType.Absolute, S(40)));

        var msgHead = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 4, RowCount = 1, BackColor = ModernPalette.CardBg, Margin = Padding.Empty };
        msgHead.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        msgHead.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        msgHead.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        msgHead.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        msgHead.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        msgHead.Controls.Add(msgTitleLabel, 0, 0);
        msgHead.Controls.Add(autoCopyToggle, 1, 0);
        msgHead.Controls.Add(copyMsgBtn, 2, 0);
        msgHead.Controls.Add(clearMsgBtn, 3, 0);

        var msgContainer = new Panel { Dock = DockStyle.Fill, BackColor = ModernPalette.CardBg, Margin = SP(0, 4, 0, 4) };
        msgContainer.Controls.Add(messageListBox);
        msgContainer.Controls.Add(msgsEmptyLabel);

        var composeBar = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 3, RowCount = 1, BackColor = ModernPalette.CardBg, Margin = SP(0, 4, 0, 0) };
        composeBar.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        composeBar.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        composeBar.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        composeBar.Controls.Add(messageInputBox, 0, 0);
        composeBar.Controls.Add(sendClipboardBtn, 1, 0);
        composeBar.Controls.Add(sendTextBtn, 2, 0);

        msgLayout.Controls.Add(msgHead, 0, 0);
        msgLayout.Controls.Add(msgContainer, 0, 1);
        msgLayout.Controls.Add(composeBar, 0, 2);
        msgCard.Controls.Add(msgLayout);

        rightStack.Controls.Add(filesCard, 0, 0);
        rightStack.Controls.Add(msgCard, 0, 1);

        page.Controls.Add(connectCard, 0, 0);
        page.Controls.Add(rightStack, 1, 0);
        return page;
    }

    private Panel BuildNowPlayingPage()
    {
        var card = new RoundedCardPanel { Dock = DockStyle.Fill, Padding = SP(28) };
        var layout = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 1, BackColor = ModernPalette.CardBg };
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, S(252)));
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));

        var artWrap = new Panel { Dock = DockStyle.Fill, Padding = SP(0, 8, 20, 8), BackColor = ModernPalette.CardBg };
        artWrap.Controls.Add(artworkCard);

        var details = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 7, Padding = SP(10, 16, 0, 16), BackColor = ModernPalette.CardBg };
        details.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        details.RowStyles.Add(new RowStyle(SizeType.Absolute, S(52)));
        details.RowStyles.Add(new RowStyle(SizeType.Absolute, S(28)));
        details.RowStyles.Add(new RowStyle(SizeType.Absolute, S(26)));
        details.RowStyles.Add(new RowStyle(SizeType.Absolute, S(16)));
        details.RowStyles.Add(new RowStyle(SizeType.Absolute, S(28)));
        details.RowStyles.Add(new RowStyle(SizeType.Absolute, S(52)));
        details.RowStyles.Add(new RowStyle(SizeType.Percent, 100));

        var metaFlow = new FlowLayoutPanel { Dock = DockStyle.Fill, WrapContents = false, BackColor = ModernPalette.CardBg };
        metaFlow.Controls.Add(timeLabel);
        metaFlow.Controls.Add(volumeLabel);

        var transport = new FlowLayoutPanel { Dock = DockStyle.Fill, WrapContents = false, Padding = SP(0, 6, 0, 0), BackColor = ModernPalette.CardBg };
        transport.Controls.Add(prevBtn);
        transport.Controls.Add(playPauseBtn);
        transport.Controls.Add(nextBtn);

        var volumeRow = new FlowLayoutPanel { Dock = DockStyle.Top, Height = S(38), WrapContents = false, Padding = SP(0, 6, 0, 0), BackColor = ModernPalette.CardBg };
        volumeRow.Controls.AddRange([localVolumeTitleLabel, localVolumeSlider, localVolumeValueLabel, localMuteBtn]);

        var recordRow = new TableLayoutPanel { Dock = DockStyle.Top, Height = S(42), ColumnCount = 3, RowCount = 1, Padding = SP(0, 8, 0, 0), BackColor = ModernPalette.CardBg };
        recordRow.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        recordRow.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        recordRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        recordRow.Controls.Add(recordWavBtn, 0, 0);
        recordRow.Controls.Add(openRecordedFolderBtn, 1, 0);
        recordRow.Controls.Add(recordingStatusLabel, 2, 0);

        var outputRow = new TableLayoutPanel { Dock = DockStyle.Top, Height = S(44), ColumnCount = 3, RowCount = 1, Padding = SP(0, 10, 0, 0), BackColor = ModernPalette.CardBg };
        outputRow.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        outputRow.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, S(280)));
        outputRow.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        outputRow.Controls.Add(quickOutputLabel, 0, 0);
        outputRow.Controls.Add(quickOutputSelect, 1, 0);
        outputRow.Controls.Add(refreshQuickOutputBtn, 2, 0);

        var bottomStack = new Panel { Dock = DockStyle.Fill, BackColor = ModernPalette.CardBg };
        bottomStack.Controls.Add(outputRow);
        bottomStack.Controls.Add(recordRow);
        bottomStack.Controls.Add(volumeRow);

        details.Controls.Add(trackLabel, 0, 0);
        details.Controls.Add(artistLabel, 0, 1);
        details.Controls.Add(albumLabel, 0, 2);
        details.Controls.Add(playbackBar, 0, 3);
        details.Controls.Add(metaFlow, 0, 4);
        details.Controls.Add(transport, 0, 5);
        details.Controls.Add(bottomStack, 0, 6);

        layout.Controls.Add(artWrap, 0, 0);
        layout.Controls.Add(details, 1, 0);
        card.Controls.Add(layout);
        return card;
    }

    private Panel BuildSettingsPage()
    {
        var page = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 1, BackColor = ModernPalette.WindowBg };
        page.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));
        page.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));
        page.RowStyles.Add(new RowStyle(SizeType.Percent, 100));

        // Left card: General & Audio
        var leftCard = new RoundedCardPanel { Dock = DockStyle.Fill, Margin = SP(0, 0, 14, 0) };
        var left = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 10, BackColor = ModernPalette.CardBg };
        left.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, S(128)));
        left.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));

        left.Controls.Add(leftSettingsTitle, 0, 0);
        left.SetColumnSpan(leftSettingsTitle, 2);
        left.RowStyles.Add(new RowStyle(SizeType.AutoSize));

        AddSettingRow(left, 1, uiLanguageLabel, uiLanguageSelect);
        AddSettingRow(left, 2, uiThemeLabel, uiThemeSelect);

        var namePanel = new TableLayoutPanel { ColumnCount = 2, Dock = DockStyle.Fill, AutoSize = true, BackColor = ModernPalette.CardBg };
        namePanel.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        namePanel.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        namePanel.Controls.Add(receiverNameBox, 0, 0);
        namePanel.Controls.Add(saveNameBtn, 1, 0);
        AddSettingRow(left, 3, nameSettingLabel, namePanel);

        var pwPanel = new TableLayoutPanel { ColumnCount = 3, Dock = DockStyle.Fill, AutoSize = true, BackColor = ModernPalette.CardBg };
        pwPanel.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        pwPanel.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        pwPanel.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        pwPanel.Controls.Add(airPlayPasswordBox, 0, 0);
        pwPanel.Controls.Add(setPasswordBtn, 1, 0);
        pwPanel.Controls.Add(clearPasswordBtn, 2, 0);
        AddSettingRow(left, 4, passwordSettingLabel, pwPanel);

        var outputPanel = new TableLayoutPanel { ColumnCount = 2, Dock = DockStyle.Fill, AutoSize = true, BackColor = ModernPalette.CardBg };
        outputPanel.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        outputPanel.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        outputPanel.Controls.Add(settingsOutputSelect, 0, 0);
        outputPanel.Controls.Add(refreshSettingsOutputBtn, 1, 0);
        AddSettingRow(left, 5, outputSettingLabel, outputPanel);

        left.RowStyles.Add(new RowStyle(SizeType.Absolute, S(34)));
        left.Controls.Add(startOnLaunchToggle, 0, 6);
        left.SetColumnSpan(startOnLaunchToggle, 2);

        left.RowStyles.Add(new RowStyle(SizeType.Absolute, S(34)));
        left.Controls.Add(runAtLoginToggle, 0, 7);
        left.SetColumnSpan(runAtLoginToggle, 2);

        var notifPanel = new FlowLayoutPanel { Dock = DockStyle.Fill, AutoSize = true, WrapContents = false, BackColor = ModernPalette.CardBg };
        notifPanel.Controls.Add(notificationStatusLabel);
        notifPanel.Controls.Add(enableNotificationBtn);
        AddSettingRow(left, 8, notificationSettingLabel, notifPanel);
        left.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        leftCard.Controls.Add(left);

        // Right card: Storage & Advanced
        var rightCard = new RoundedCardPanel { Dock = DockStyle.Fill };
        var right = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 7, BackColor = ModernPalette.CardBg };
        right.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        right.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        right.RowStyles.Add(new RowStyle(SizeType.Absolute, S(42)));
        right.RowStyles.Add(new RowStyle(SizeType.Absolute, S(36)));
        right.RowStyles.Add(new RowStyle(SizeType.Absolute, S(36)));
        right.RowStyles.Add(new RowStyle(SizeType.Absolute, S(36)));
        right.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        right.RowStyles.Add(new RowStyle(SizeType.AutoSize));

        var folderBar = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 3, RowCount = 1, BackColor = ModernPalette.CardBg };
        folderBar.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        folderBar.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        folderBar.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        folderBar.Controls.Add(receiveFolderBox, 0, 0);
        folderBar.Controls.Add(changeFolderBtn, 1, 0);
        folderBar.Controls.Add(openSettingsFolderBtn, 2, 0);

        var toolsFlow = new FlowLayoutPanel { Dock = DockStyle.Fill, AutoSize = true, WrapContents = true, BackColor = ModernPalette.CardBg };
        toolsFlow.Controls.AddRange([castBtn, mqttBtn, raopKeyBtn, dataFolderBtn, resetBtn]);

        var uploadRow = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 1, BackColor = ModernPalette.CardBg };
        uploadRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        uploadRow.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        uploadRow.Controls.Add(persistentUploadToggle, 0, 0);
        uploadRow.Controls.Add(copyUploadUrlBtn, 1, 0);

        var pullRow = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 1, BackColor = ModernPalette.CardBg };
        pullRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        pullRow.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        pullRow.Controls.Add(shortcutPullToggle, 0, 0);
        pullRow.Controls.Add(copyPullUrlBtn, 1, 0);

        right.Controls.Add(rightSettingsTitle, 0, 0);
        right.Controls.Add(folderBar, 0, 1);
        right.Controls.Add(uploadRow, 0, 2);
        right.Controls.Add(pullRow, 0, 3);
        right.Controls.Add(statusPageToggle, 0, 4);
        right.Controls.Add(new Panel { BackColor = ModernPalette.CardBg }, 0, 5);
        right.Controls.Add(toolsFlow, 0, 6);
        rightCard.Controls.Add(right);

        page.Controls.Add(leftCard, 0, 0);
        page.Controls.Add(rightCard, 1, 0);
        return page;
    }

    private void OnUiLanguageChanged(object? sender, EventArgs e)
    {
        SafeUi(() =>
        {
            ApplyLanguage();
            RefreshAudioDevices();
            RefreshView();
        });
    }

    private void ApplyLanguage()
    {
        tabBar.SetLabels(
            UiStrings.T("互传", "Exchange"),
            UiStrings.T("正在播放", "Now Playing"),
            UiStrings.T("设置", "Settings"));
        headerLangBtn.Text = UiStrings.IsChinese ? "EN" : "中文";
        diagBtn.Text = UiStrings.T("诊断", "Diagnostics");

        connectTitleLabel.Text = UiStrings.T("扫码或输入加入码连接", "Scan QR or Enter Code");
        qrCard.PlaceholderText = UiStrings.T("点击下方开始互传\n生成扫码二维码", "Click Start Sharing\nto generate QR code");
        newLinkBtn.Text = UiStrings.T("换码", "New");
        copyUrlBtn.Text = UiStrings.T("复制", "Copy");
        joinCodeBox.PlaceholderText = UiStrings.T("自动6位或自定义", "Auto 6-digit / custom");
        copyCodeBtn.Text = UiStrings.T("复制", "Copy");
        allowIncomingToggle.Text = UiStrings.T("允许手机发文件/文本", "Allow incoming files & text");

        addFilesBtn.Text = UiStrings.T("添加文件...", "Add Files...");
        pasteClipboardBtn.Text = UiStrings.T("粘贴", "Paste");
        removeFilesBtn.Text = UiStrings.T("移除", "Remove");
        openFolderBtn.Text = UiStrings.T("接收目录", "Open Folder");
        filesEmptyLabel.Text = UiStrings.T("拖拽文件到这里、Ctrl+V 粘贴截图/文件，或点「添加文件」", "Drag & drop files, press Ctrl+V to paste, or click Add Files");

        msgTitleLabel.Text = UiStrings.T("文本与剪贴板", "Text & Clipboard");
        autoCopyToggle.Text = UiStrings.T("收到自动复制", "Auto-copy");
        copyMsgBtn.Text = UiStrings.T("复制", "Copy");
        clearMsgBtn.Text = UiStrings.T("清空", "Clear");
        msgsEmptyLabel.Text = UiStrings.T("暂无消息，可在下方输入文本或一键发送剪贴板", "No messages yet. Type below or send clipboard.");
        messageInputBox.PlaceholderText = UiStrings.T("输入文本发送到手机...", "Type text to send to phone...");
        sendClipboardBtn.Text = UiStrings.T("发剪贴板", "Clipboard");
        sendTextBtn.Text = UiStrings.T("发送", "Send");

        prevBtn.Text = UiStrings.T("上一曲", "Prev");
        playPauseBtn.Text = UiStrings.T("播放 / 暂停", "Play / Pause");
        nextBtn.Text = UiStrings.T("下一曲", "Next");
        localVolumeTitleLabel.Text = UiStrings.T("本机音量：", "App Volume:");
        openRecordedFolderBtn.Text = UiStrings.T("打开目录", "Open Folder");
        quickOutputLabel.Text = UiStrings.T("输出设备：", "Output:");
        refreshQuickOutputBtn.Text = UiStrings.T("刷新", "Refresh");
        refreshSettingsOutputBtn.Text = UiStrings.T("刷新", "Refresh");

        leftSettingsTitle.Text = UiStrings.T("常规与音频", "General & Audio");
        uiLanguageLabel.Text = UiStrings.T("界面语言", "Language");
        uiThemeLabel.Text = UiStrings.T("外观主题", "Theme");
        nameSettingLabel.Text = UiStrings.T("设备名称", "Name");
        saveNameBtn.Text = UiStrings.T("保存", "Save");
        passwordSettingLabel.Text = UiStrings.T("AirPlay 密码", "Password");
        airPlayPasswordBox.PlaceholderText = UiStrings.T("留空则无需密码", "Optional password");
        setPasswordBtn.Text = UiStrings.T("设置", "Set");
        clearPasswordBtn.Text = UiStrings.T("清除", "Clear");
        outputSettingLabel.Text = UiStrings.T("音频输出", "Output");
        startOnLaunchToggle.Text = UiStrings.T("启动程序时自动开启接收服务", "Start receiver on launch");
        runAtLoginToggle.Text = UiStrings.T("开机自动启动（静默驻留托盘）", "Launch at Windows sign-in (minimized)");
        notificationSettingLabel.Text = UiStrings.T("桌面通知", "Notifications");
        enableNotificationBtn.Text = UiStrings.T("启用通知", "Enable");

        rightSettingsTitle.Text = UiStrings.T("存储与高级功能", "Storage & Advanced");
        changeFolderBtn.Text = UiStrings.T("更改...", "Change...");
        openSettingsFolderBtn.Text = UiStrings.T("打开", "Open");
        persistentUploadToggle.Text = UiStrings.T("启用快捷指令上传到电脑 (/upload)", "Shortcut upload to PC (/upload)");
        copyUploadUrlBtn.Text = UiStrings.T("复制地址", "Copy URL");
        headerToolTip.SetToolTip(
            copyUploadUrlBtn,
            UiStrings.T(
                "复制快捷指令上传地址（http://<IP>:<端口>/upload?filename=）",
                "Copy iOS Shortcut upload URL (http://<IP>:<Port>/upload?filename=)"));
        shortcutPullToggle.Text = UiStrings.T("启用快捷指令从电脑接文件 (/shortcut/pull)", "Shortcut pull from PC (/shortcut/pull)");
        copyPullUrlBtn.Text = UiStrings.T("复制地址", "Copy URL");
        headerToolTip.SetToolTip(
            copyPullUrlBtn,
            UiStrings.T(
                "复制「收电脑文件」快捷指令专用地址（自动带入本地密钥，在电脑互传页添加文件即可一键拉到手机转发）",
                "Copy URL for Pull-from-PC Shortcut (includes local key; pulls active shared files straight to iOS Share Sheet)"));
        statusPageToggle.Text = UiStrings.T("启用局域网播放状态网页", "Enable local web status page");
        mqttBtn.Text = UiStrings.T("MQTT...", "MQTT...");
        raopKeyBtn.Text = UiStrings.T("RAOP 密钥...", "RAOP Key...");
        dataFolderBtn.Text = UiStrings.T("数据目录", "Data Folder");
        resetBtn.Text = UiStrings.T("重置设置", "Reset");

        PopulateLanguageCombo();
        PopulateThemeCombo();
        sharedFileListBox.Invalidate();
        messageListBox.Invalidate();
        LayoutHeader();
    }

    private void OnModernPaletteThemeChanged(object? sender, EventArgs e)
    {
        SafeUi(ApplyTheme);
    }

    private void OnSystemUserPreferenceChanged(object? sender, Microsoft.Win32.UserPreferenceChangedEventArgs e)
    {
        if (e.Category is Microsoft.Win32.UserPreferenceCategory.General or Microsoft.Win32.UserPreferenceCategory.Color)
        {
            SafeUi(() =>
            {
                var pref = getSettings().UiTheme;
                if (string.Equals(pref, ModernPalette.AutoTheme, StringComparison.OrdinalIgnoreCase))
                {
                    ModernPalette.ApplyTheme(pref);
                }
            });
        }
    }

    private void ApplyTheme()
    {
        if (IsDisposed || Disposing)
        {
            return;
        }

        BackColor = ModernPalette.WindowBg;
        ForeColor = ModernPalette.Ink;
        if (IsHandleCreated)
        {
            TryApplyImmersiveDarkTitleBar();
        }

        headerBar.BackColor = ModernPalette.CardBg;
        SetThemeRecursive(headerBar, insideCard: true);
        SetThemeRecursive(contentHost, insideCard: false);
        sharedFileListBox.Invalidate();
        messageListBox.Invalidate();
        RefreshView();
        Invalidate(true);
    }

    private void SetThemeRecursive(System.Windows.Forms.Control control, bool insideCard)
    {
        if (control == filesEmptyLabel)
        {
            control.BackColor = ModernPalette.SecondaryBg;
            control.ForeColor = ModernPalette.InkMuted;
            control.Invalidate();
            return;
        }

        if (control == msgsEmptyLabel)
        {
            control.BackColor = ModernPalette.CardBg;
            control.ForeColor = ModernPalette.InkMuted;
            control.Invalidate();
            return;
        }

        if (control == receivedNoticeLabel)
        {
            control.BackColor = ModernPalette.CardBg;
            control.ForeColor = ModernPalette.OkInk;
            return;
        }

        if (control == recordingStatusLabel || control == localVolumeValueLabel)
        {
            control.BackColor = ModernPalette.CardBg;
            return;
        }

        if (control is ModernSlider slider)
        {
            slider.BackColor = insideCard ? ModernPalette.CardBg : ModernPalette.WindowBg;
            slider.Invalidate();
            return;
        }

        if (control is RoundedCardPanel)
        {
            control.BackColor = ModernPalette.WindowBg;
            control.Invalidate();
            foreach (System.Windows.Forms.Control child in control.Controls)
            {
                SetThemeRecursive(child, insideCard: true);
            }

            return;
        }

        if (control == headerBar)
        {
            control.BackColor = ModernPalette.CardBg;
            control.Invalidate();
            foreach (System.Windows.Forms.Control child in control.Controls)
            {
                SetThemeRecursive(child, insideCard: true);
            }

            return;
        }

        if (control is ModernTextBox textBox)
        {
            textBox.ApplyTheme();
            return;
        }

        if (control is ModernSelect select)
        {
            select.ApplyTheme();
            return;
        }

        if (control is ListBox listBox)
        {
            listBox.BackColor = ModernPalette.CardBg;
            listBox.ForeColor = ModernPalette.Ink;
            listBox.Invalidate();
            return;
        }

        if (control is Label label)
        {
            label.BackColor = insideCard ? ModernPalette.CardBg : ModernPalette.WindowBg;
            label.ForeColor = (label == appTitle
                || label == connectTitleLabel
                || label == msgTitleLabel
                || label == leftSettingsTitle
                || label == rightSettingsTitle
                || label == trackLabel)
                ? ModernPalette.Ink
                : (label == artistLabel ? ModernPalette.InkSecondary : ModernPalette.InkMuted);
            return;
        }

        if (control is Panel or TableLayoutPanel or FlowLayoutPanel)
        {
            control.BackColor = insideCard ? ModernPalette.CardBg : ModernPalette.WindowBg;
            control.Invalidate();
            foreach (System.Windows.Forms.Control child in control.Controls)
            {
                SetThemeRecursive(child, insideCard);
            }

            return;
        }

        control.BackColor = ModernPalette.CardBg;
        control.Invalidate();
    }

    private void PopulateThemeCombo()
    {
        populatingControls = true;
        try
        {
            var currentPref = getSettings().UiTheme;
            uiThemeSelect.Combo.Items.Clear();
            uiThemeSelect.Combo.Items.Add(new ThemeOption(ModernPalette.AutoTheme, UiStrings.T("跟随系统 (自动)", "System Default (Auto)")));
            uiThemeSelect.Combo.Items.Add(new ThemeOption(ModernPalette.LightTheme, UiStrings.T("浅色", "Light")));
            uiThemeSelect.Combo.Items.Add(new ThemeOption(ModernPalette.DarkTheme, UiStrings.T("深色", "Dark")));
            uiThemeSelect.Combo.SelectedIndex = currentPref switch
            {
                ModernPalette.LightTheme => 1,
                ModernPalette.DarkTheme => 2,
                _ => 0
            };
        }
        finally
        {
            populatingControls = false;
        }
    }

    private void PopulateLanguageCombo()
    {
        populatingControls = true;
        try
        {
            var currentPref = getSettings().UiLanguage;
            uiLanguageSelect.Combo.Items.Clear();
            uiLanguageSelect.Combo.Items.Add(new LanguageOption(UiStrings.Auto, UiStrings.T("跟随系统 (自动)", "System Default (Auto)")));
            uiLanguageSelect.Combo.Items.Add(new LanguageOption(UiStrings.Chinese, "简体中文"));
            uiLanguageSelect.Combo.Items.Add(new LanguageOption(UiStrings.English, "English"));
            uiLanguageSelect.Combo.SelectedIndex = currentPref switch
            {
                UiStrings.Chinese => 1,
                UiStrings.English => 2,
                _ => 0
            };
        }
        finally
        {
            populatingControls = false;
        }
    }

    private async Task ToggleHeaderLanguageAsync()
    {
        var next = UiStrings.IsChinese ? UiStrings.English : UiStrings.Chinese;
        await setUiLanguageAsync(next).ConfigureAwait(true);
    }

    private async Task OnLanguageComboChangedAsync()
    {
        if (populatingControls || uiLanguageSelect.Combo.SelectedItem is not LanguageOption opt)
        {
            return;
        }

        await setUiLanguageAsync(opt.Code).ConfigureAwait(true);
    }

    private async Task OnThemeComboChangedAsync()
    {
        if (populatingControls || uiThemeSelect.Combo.SelectedItem is not ThemeOption opt)
        {
            return;
        }

        await setUiThemeAsync(opt.Code).ConfigureAwait(true);
    }

    private void SwitchTab(MainTab tab)
    {
        activeTab = tab;
        exchangePage.Visible = tab == MainTab.Exchange;
        playingPage.Visible = tab == MainTab.NowPlaying;
        settingsPage.Visible = tab == MainTab.Settings;
        if (tabBar.SelectedIndex != (int)tab)
        {
            tabBar.SelectedIndex = (int)tab;
        }
    }

    private void RefreshView()
    {
        if (IsDisposed || Disposing)
        {
            return;
        }

        var settings = getSettings();
        var hostState = previewHostStateOverride ?? receiverHost.State;
        var address = receiverHost.LocalAddress?.ToString();
        switch (hostState)
        {
            case ReceiverHostState.Running:
                statePill.SetStatus(
                    UiStrings.T("运行中", "Running"),
                    ModernPalette.OkSoft,
                    ModernPalette.OkDot,
                    ModernPalette.OkInk);
                break;
            case ReceiverHostState.Starting:
                statePill.SetStatus(UiStrings.T("启动中...", "Starting..."), ModernPalette.NeutralPill, ModernPalette.Accent, ModernPalette.InkMuted);
                break;
            case ReceiverHostState.Stopping:
                statePill.SetStatus(UiStrings.T("停止中...", "Stopping..."), ModernPalette.NeutralPill, ModernPalette.NeutralDot, ModernPalette.InkMuted);
                break;
            case ReceiverHostState.Faulted:
                statePill.SetStatus(UiStrings.T("服务异常", "Faulted"), ModernPalette.DangerSoft, ModernPalette.DangerInk, ModernPalette.DangerInk);
                break;
            default:
                statePill.SetStatus(UiStrings.T("已停止", "Stopped"), ModernPalette.NeutralPill, ModernPalette.NeutralDot, ModernPalette.InkMuted);
                break;
        }

        var tipText = string.IsNullOrWhiteSpace(address) ? string.Empty : $"LAN: {address}";
        if (!string.Equals(lastStateToolTip, tipText, StringComparison.Ordinal))
        {
            lastStateToolTip = tipText;
            headerToolTip.SetToolTip(statePill, tipText);
        }

        headerToggleBtn.Text = hostState is ReceiverHostState.Running or ReceiverHostState.Starting
            ? UiStrings.T("停止", "Stop")
            : UiStrings.T("启动", "Start");
        headerToggleBtn.Enabled = hostState is not (ReceiverHostState.Starting or ReceiverHostState.Stopping);
        LayoutHeader();

        RefreshExchangeSection(settings);
        RefreshNowPlayingOnly();
        RefreshSettingsSection(settings);
    }

    private void RefreshExchangeSection(WindowsReceiverSettings settings)
    {
        var now = DateTimeOffset.UtcNow;
        var state = coordinator.GetUiState(now);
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

        urlBox.Text = !string.IsNullOrEmpty(previewUrlOverride)
            ? previewUrlOverride
            : (ready ? baseUrl : UiStrings.T("开始互传后显示局域网地址", "Start sharing to get URL"));

        if (state.IsActive && state.JoinCode is not null)
        {
            joinCodeBox.Text = FileExchangeSecrets.FormatJoinCode(state.JoinCode);
        }
        else if (joinCodeBox.ReadOnly)
        {
            joinCodeBox.Text = customJoinCode ?? string.Empty;
        }

        joinCodeBox.ReadOnly = state.IsActive;
        joinCodeBox.Enabled = !operationInProgress;
        copyUrlBtn.Enabled = ready && !operationInProgress;
        copyCodeBtn.Enabled = FileExchangeForm.IsJoinCodeCopyReady(state.IsActive, state.JoinCode, ready, operationInProgress);
        primaryShareBtn.Text = state.IsActive ? UiStrings.T("停止互传", "Stop Sharing") : UiStrings.T("开始互传", "Start Sharing");
        primaryShareBtn.Enabled = !operationInProgress;
        newLinkBtn.Visible = state.IsActive;
        newLinkBtn.Enabled = state.IsActive && !operationInProgress;

        populatingControls = true;
        allowIncomingToggle.Checked = state.IsActive ? state.AllowUploads : allowIncomingToggle.Checked;
        populatingControls = false;
        allowIncomingToggle.Enabled = !operationInProgress;

        if (string.IsNullOrEmpty(previewUrlOverride))
        {
            UpdateQrPreview(ready ? directUrl : null);
        }

        var received = receiverHost.LastReceivedFile;
        receivedNoticeLabel.Text = received is null
            ? string.Empty
            : UiStrings.T($"已收：{received.DisplayName}", $"Received: {received.DisplayName}");

        SyncMessageList(state.Messages);
        UpdateExchangeMeta(state, ready, now);
    }

    private void UpdateQrPreview(string? url)
    {
        if (string.Equals(renderedQrUrl, url, StringComparison.Ordinal))
        {
            return;
        }

        renderedQrUrl = url;
        var previous = currentQrImage;
        currentQrImage = null;
        qrCard.QrImage = null;
        previous?.Dispose();

        if (string.IsNullOrWhiteSpace(url))
        {
            return;
        }

        try
        {
            var matrix = QrCodeEncoder.Encode(url);
            currentQrImage = QrCodeBitmapRenderer.Render(matrix, Math.Max(176, S(176)), 2);
            qrCard.QrImage = currentQrImage;
        }
        catch (ArgumentException)
        {
            qrCard.QrImage = null;
        }
    }

    private void RefreshCountdownAndLists()
    {
        if (!Visible)
        {
            return;
        }

        if (activeTab == MainTab.NowPlaying)
        {
            if (receiverHost.RecordingStatus.IsRecording)
            {
                RefreshRecordingControls();
            }

            return;
        }

        if (activeTab != MainTab.Exchange)
        {
            return;
        }

        var now = DateTimeOffset.UtcNow;
        var state = coordinator.GetUiState(now);
        var ready = state.IsActive
            && receiverHost.State == ReceiverHostState.Running
            && !string.IsNullOrEmpty(directUrl);
        UpdateExchangeMeta(state, ready, now);
    }

    private void UpdateExchangeMeta(FileExchangeUiState state, bool ready, DateTimeOffset now)
    {
        var address = receiverHost.LocalAddress?.ToString();
        exchangeMetaLabel.Text = state.Lifecycle switch
        {
            FileExchangeLifecycle.Active when ready => UiStrings.T(
                $"有效剩余 {FormatRemaining(state.ExpiresAt!.Value - now)} · {state.ActiveDownloads} 个下载中",
                $"{FormatRemaining(state.ExpiresAt!.Value - now)} left · {state.ActiveDownloads} downloading"),
            FileExchangeLifecycle.Active => UiStrings.T("正在等待局域网服务就绪...", "Waiting for local network listener..."),
            FileExchangeLifecycle.Expired => UiStrings.T("会话已过期，请重新开始", "Session expired"),
            FileExchangeLifecycle.Stopped => string.IsNullOrWhiteSpace(address)
                ? UiStrings.T("已停止互传", "Stopped")
                : UiStrings.T($"已停止互传 · 局域网 {address}", $"Stopped · LAN {address}"),
            _ => string.IsNullOrWhiteSpace(address)
                ? UiStrings.T("未开启互传", "Not sharing")
                : UiStrings.T($"未开启互传 · 局域网 {address}", $"Not sharing · LAN {address}")
        };
    }

    private void RefreshNowPlayingOnly()
    {
        if (IsDisposed || Disposing)
        {
            return;
        }

        var state = receiverHost.NowPlaying;
        var remoteAvailable = receiverHost.State == ReceiverHostState.Running && receiverHost.RemoteControlStatus.HasSession;
        trackLabel.Text = string.IsNullOrWhiteSpace(state.Title) ? UiStrings.T("等待 AirPlay 播放", "Waiting for playback") : state.Title;
        artistLabel.Text = state.Artist ?? string.Empty;
        albumLabel.Text = state.Album ?? string.Empty;
        timeLabel.Text = state.Progress is null
            ? "0:00 / 0:00"
            : $"{FormatTime(state.Progress.Position)} / {FormatTime(state.Progress.Duration)}";
        volumeLabel.Text = state.Volume is null
            ? string.Empty
            : state.Volume.Decibels is null
                ? (state.Volume.Muted == true ? UiStrings.T("已静音", "Muted") : string.Empty)
                : $"{state.Volume.Decibels.Value:0.#} dB{(state.Volume.Muted == true ? UiStrings.T(" (静音)", " (muted)") : string.Empty)}";

        if (state.Progress is null || state.Progress.Duration <= TimeSpan.Zero)
        {
            playbackBar.Value = 0;
        }
        else
        {
            var ratio = Math.Clamp(state.Progress.Position.TotalSeconds / state.Progress.Duration.TotalSeconds, 0, 1);
            playbackBar.Value = (int)Math.Round(ratio * playbackBar.Maximum);
        }

        prevBtn.Enabled = remoteAvailable;
        playPauseBtn.Enabled = remoteAvailable;
        nextBtn.Enabled = remoteAvailable;
        RefreshLocalVolumeControls();
        RefreshRecordingControls();
        UpdateArtworkAsync(state.ArtworkBytes);
    }

    private void RefreshLocalVolumeControls()
    {
        var settings = getSettings();
        var muted = settings.LocalMuted;
        var percent = Math.Clamp(settings.LocalVolumePercent, 0, 100);
        populatingControls = true;
        try
        {
            localVolumeSlider.Value = percent;
            localVolumeSlider.MutedVisual = muted;
        }
        finally
        {
            populatingControls = false;
        }

        localVolumeValueLabel.Text = muted
            ? UiStrings.T("已静音", "Muted")
            : $"{percent}%";
        localVolumeValueLabel.ForeColor = muted ? ModernPalette.DangerInk : ModernPalette.InkSecondary;
        localMuteBtn.Kind = muted ? ModernButtonKind.Danger : ModernButtonKind.Secondary;
        localMuteBtn.Text = muted ? UiStrings.T("取消静音", "Unmute") : UiStrings.T("静音", "Mute");
    }

    private void RefreshRecordingControls()
    {
        var status = receiverHost.RecordingStatus;
        recordWavBtn.Kind = status.IsRecording ? ModernButtonKind.Danger : ModernButtonKind.Secondary;
        recordWavBtn.Text = status.IsRecording
            ? UiStrings.T("停止录制", "Stop Recording")
            : UiStrings.T("录制 WAV", "Record WAV");

        if (status.IsRecording)
        {
            var fileName = string.IsNullOrWhiteSpace(status.ActiveFilePath)
                ? "recording.wav"
                : Path.GetFileName(status.ActiveFilePath);
            recordingStatusLabel.ForeColor = ModernPalette.DangerInk;
            recordingStatusLabel.Text = status.DataBytesWritten > 0
                ? UiStrings.T(
                    $"录制中 {FormatTime(status.Duration)} · {FormatBytes(status.DataBytesWritten)} ({fileName})",
                    $"REC {FormatTime(status.Duration)} · {FormatBytes(status.DataBytesWritten)} ({fileName})")
                : UiStrings.T("等待音频流...", "Waiting for audio stream...");
        }
        else if (!string.IsNullOrWhiteSpace(status.LastError))
        {
            recordingStatusLabel.ForeColor = ModernPalette.DangerInk;
            recordingStatusLabel.Text = UiStrings.T($"录制失败：{status.LastError}", $"Record failed: {status.LastError}");
        }
        else if (!string.IsNullOrWhiteSpace(status.LastSavedFilePath))
        {
            recordingStatusLabel.ForeColor = ModernPalette.OkInk;
            recordingStatusLabel.Text = UiStrings.T(
                $"已保存：{Path.GetFileName(status.LastSavedFilePath)}",
                $"Saved: {Path.GetFileName(status.LastSavedFilePath)}");
        }
        else
        {
            recordingStatusLabel.ForeColor = ModernPalette.InkMuted;
            recordingStatusLabel.Text = UiStrings.T("无损内录保存为 WAV 到接收目录", "Saves lossless WAV into Receive folder");
        }
    }

    private void OnLocalVolumeSliderChanged()
    {
        if (populatingControls)
        {
            return;
        }

        var percent = Math.Clamp(localVolumeSlider.Value, 0, 100);
        var muted = percent == 0 && getSettings().LocalMuted;
        localVolumeSlider.MutedVisual = muted;
        localVolumeValueLabel.Text = muted
            ? UiStrings.T("已静音", "Muted")
            : $"{percent}%";
        localVolumeValueLabel.ForeColor = muted ? ModernPalette.DangerInk : ModernPalette.InkSecondary;
        receiverHost.SetLocalPlaybackVolume(percent, muted);
    }

    private async Task OnLocalVolumeSliderCommittedAsync()
    {
        if (populatingControls)
        {
            return;
        }

        var percent = Math.Clamp(localVolumeSlider.Value, 0, 100);
        var muted = percent == 0 && getSettings().LocalMuted;
        await saveLocalVolumeAsync(percent, muted).ConfigureAwait(true);
    }

    private async Task ToggleLocalMuteAsync()
    {
        var current = getSettings();
        await saveLocalVolumeAsync(current.LocalVolumePercent, !current.LocalMuted).ConfigureAwait(true);
    }

    private void ToggleWavRecording()
    {
        if (receiverHost.RecordingStatus.IsRecording)
        {
            _ = receiverHost.StopRecording();
            RefreshRecordingControls();
            return;
        }

        try
        {
            _ = receiverHost.StartRecording(getSettings().ReceiveFolder);
            RefreshRecordingControls();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            MessageBox.Show(ex.Message, "WinAirReceiver", MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }
    }

    private void RefreshSettingsSection(WindowsReceiverSettings settings)
    {
        populatingControls = true;
        try
        {
            if (!receiverNameBox.IsInputFocused)
            {
                receiverNameBox.Text = settings.ReceiverName;
            }

            clearPasswordBtn.Enabled = !string.IsNullOrWhiteSpace(settings.AirPlayPassword);
            startOnLaunchToggle.Checked = settings.StartReceiverOnLaunch;
            runAtLoginToggle.Checked = isRunAtLoginEnabled();
            receiveFolderBox.Text = settings.ReceiveFolder;
            persistentUploadToggle.Checked = settings.FileUploadEnabled;
            shortcutPullToggle.Checked = settings.ShortcutPullEnabled;
            statusPageToggle.Checked = settings.StatusPageEnabled;
            SelectAudioComboEntry(quickOutputSelect.Combo, settings);
            SelectAudioComboEntry(settingsOutputSelect.Combo, settings);

            uiLanguageSelect.Combo.SelectedIndex = settings.UiLanguage switch
            {
                UiStrings.Chinese => 1,
                UiStrings.English => 2,
                _ => 0
            };

            uiThemeSelect.Combo.SelectedIndex = settings.UiTheme switch
            {
                ModernPalette.LightTheme => 1,
                ModernPalette.DarkTheme => 2,
                _ => 0
            };

            var notifState = getNotificationState();
            notificationStatusLabel.Text = notifState.NotificationsAvailable
                ? UiStrings.T("已启用", "Enabled")
                : UiStrings.T("未启用", "Disabled");
            enableNotificationBtn.Visible = !notifState.NotificationsAvailable;

            var castStatus = senderCoordinator.Status;
            castBtn.Text = castStatus.State switch
            {
                SenderCoordinatorState.Streaming => UiStrings.T($"停止投送 ({castStatus.TargetName})", $"Stop Cast ({castStatus.TargetName})"),
                SenderCoordinatorState.Connecting => UiStrings.T("正在连接音箱...", "Connecting..."),
                _ => UiStrings.T("投送电脑声音...", "Cast PC Audio...")
            };
        }
        finally
        {
            populatingControls = false;
        }
    }

    private void RefreshAudioDevicesFromUi()
    {
        RefreshAudioDevices();
        RefreshSettingsSection(getSettings());
    }

    private void RefreshAudioDevices()
    {
        cachedAudioDevices.Clear();
        try
        {
            cachedAudioDevices.AddRange(WasapiAudioDeviceEnumerator.GetActiveRenderDevices());
        }
        catch (Exception)
        {
        }

        var currentSettings = getSettings();
        populatingControls = true;
        try
        {
            PopulateAudioCombo(quickOutputSelect.Combo, currentSettings);
            PopulateAudioCombo(settingsOutputSelect.Combo, currentSettings);
        }
        finally
        {
            populatingControls = false;
        }
    }

    private void PopulateAudioCombo(ComboBox combo, WindowsReceiverSettings settings)
    {
        combo.Items.Clear();
        combo.Items.Add(new AudioDeviceOption(null, null, true, UiStrings.T("跟随 Windows 默认输出设备", "System default output")));
        var foundConfigured = false;
        foreach (var device in cachedAudioDevices)
        {
            if (!settings.FollowDefaultAudioOutputDevice
                && !string.IsNullOrWhiteSpace(settings.AudioOutputDeviceId)
                && string.Equals(device.Id, settings.AudioOutputDeviceId, StringComparison.Ordinal))
            {
                foundConfigured = true;
            }

            var label = device.IsDefault
                ? UiStrings.T($"{device.Name} (默认)", $"{device.Name} (default)")
                : device.Name;
            combo.Items.Add(new AudioDeviceOption(device.Id, device.Name, false, label));
        }

        if (!foundConfigured
            && !settings.FollowDefaultAudioOutputDevice
            && !string.IsNullOrWhiteSpace(settings.AudioOutputDeviceId))
        {
            var resolvedName = !string.IsNullOrWhiteSpace(settings.AudioOutputDeviceName)
                ? settings.AudioOutputDeviceName
                : (OperatingSystem.IsWindows() ? WasapiAudioDeviceEnumerator.TryGetDeviceFriendlyName(settings.AudioOutputDeviceId) : null)
                    ?? UiStrings.T("已选音箱", "Selected speaker");
            var offlineLabel = UiStrings.T(
                $"{resolvedName}（离线，暂用默认输出）",
                $"{resolvedName} (offline, using default)");
            combo.Items.Add(new AudioDeviceOption(settings.AudioOutputDeviceId, resolvedName, false, offlineLabel));
        }
    }

    private void SelectAudioComboEntry(ComboBox combo, WindowsReceiverSettings settings)
    {
        if (combo.Items.Count == 0)
        {
            return;
        }

        if (settings.FollowDefaultAudioOutputDevice || string.IsNullOrWhiteSpace(settings.AudioOutputDeviceId))
        {
            combo.SelectedIndex = 0;
            return;
        }

        for (var i = 1; i < combo.Items.Count; i++)
        {
            if (combo.Items[i] is AudioDeviceOption opt
                && string.Equals(opt.DeviceId, settings.AudioOutputDeviceId, StringComparison.Ordinal))
            {
                combo.SelectedIndex = i;
                return;
            }
        }

        combo.SelectedIndex = 0;
    }

    private async Task OnAudioComboChangedAsync(ComboBox combo)
    {
        if (populatingControls || combo.SelectedItem is not AudioDeviceOption option)
        {
            return;
        }

        await setAudioOutputAsync(option.DeviceId, option.RawDeviceName, option.FollowDefault).ConfigureAwait(true);
    }

    private async Task ToggleSharingAsync()
    {
        if (coordinator.GetUiState(DateTimeOffset.UtcNow).IsActive)
        {
            coordinator.Stop();
            RefreshView();
            return;
        }

        await StartNewSessionAsync().ConfigureAwait(true);
    }

    private async Task RestartSharingAsync()
    {
        await StartNewSessionAsync().ConfigureAwait(true);
    }

    private async Task<bool> StartNewSessionAsync()
    {
        if (operationInProgress)
        {
            return false;
        }

        var state = coordinator.GetUiState(DateTimeOffset.UtcNow);
        var requestedCustomCode = state.IsActive
            ? customJoinCode
            : NormalizeOptionalCustomJoinCode(joinCodeBox.Text);
        if (!state.IsActive && !string.IsNullOrWhiteSpace(joinCodeBox.Text) && requestedCustomCode is null)
        {
            MessageBox.Show(
                UiStrings.T("加入码需为 4–12 位英文字母或数字，留空可自动生成 6 位数字。", "Use 4–12 ASCII letters/digits for join code, or leave blank."),
                "WinAirReceiver",
                MessageBoxButtons.OK,
                MessageBoxIcon.Warning);
            return false;
        }

        operationInProgress = true;
        RefreshView();
        try
        {
            if (!await ensureExchangeRuntimeAsync().ConfigureAwait(true))
            {
                MessageBox.Show(
                    receiverHost.LastError ?? UiStrings.T("局域网 HTTP 服务未能启动。", "Could not start the local web listener."),
                    "WinAirReceiver",
                    MessageBoxButtons.OK,
                    MessageBoxIcon.Error);
                return false;
            }

            var result = coordinator.TryStart(
                selectedPaths,
                allowIncomingToggle.Checked,
                DateTimeOffset.UtcNow,
                customJoinCode: requestedCustomCode);
            if (!result.Succeeded)
            {
                MessageBox.Show(result.Error ?? UiStrings.T("无法启动互传。", "Could not start sharing."), "WinAirReceiver", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return false;
            }

            customJoinCode = requestedCustomCode;
            return true;
        }
        finally
        {
            operationInProgress = false;
            RefreshView();
        }
    }

    private async Task EnsureActiveSessionAndSyncFilesAsync()
    {
        var state = coordinator.GetUiState(DateTimeOffset.UtcNow);
        if (!state.IsActive)
        {
            await StartNewSessionAsync().ConfigureAwait(true);
            return;
        }

        var result = coordinator.TryUpdateActiveSession(selectedPaths, allowIncomingToggle.Checked, DateTimeOffset.UtcNow);
        if (!result.Succeeded)
        {
            MessageBox.Show(result.Error ?? UiStrings.T("更新分享列表失败。", "Could not update shared files."), "WinAirReceiver", MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }

        RefreshView();
    }

    private async Task OnAllowIncomingChangedAsync()
    {
        if (populatingControls)
        {
            return;
        }

        var state = coordinator.GetUiState(DateTimeOffset.UtcNow);
        if (!state.IsActive)
        {
            return;
        }

        var result = coordinator.TryUpdateActiveSession(selectedPaths, allowIncomingToggle.Checked, DateTimeOffset.UtcNow);
        if (!result.Succeeded)
        {
            populatingControls = true;
            allowIncomingToggle.Checked = true;
            populatingControls = false;
            MessageBox.Show(result.Error ?? UiStrings.T("无法关闭接收。", "Cannot disable incoming transfers while no files are shared."), "WinAirReceiver", MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }
    }

    private async Task AddFilesAsync()
    {
        using var dialog = new OpenFileDialog
        {
            CheckFileExists = true,
            Multiselect = true,
            Title = UiStrings.T("选择要发送到手机的文件", "Select files to send")
        };
        if (dialog.ShowDialog() != DialogResult.OK || dialog.FileNames.Length == 0)
        {
            return;
        }

        await AddFilePathsAsync(dialog.FileNames).ConfigureAwait(true);
    }

    private async Task AddFilePathsAsync(IEnumerable<string> paths)
    {
        var candidate = new List<string>(selectedPaths);
        foreach (var path in paths)
        {
            if (File.Exists(path) && !candidate.Contains(path, StringComparer.OrdinalIgnoreCase))
            {
                candidate.Add(path);
            }
        }

        var validation = SharedFileSelectionValidator.Validate(candidate);
        if (!validation.Succeeded)
        {
            MessageBox.Show(validation.Error ?? UiStrings.T("文件选择无效。", "Invalid file selection."), "WinAirReceiver", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }

        selectedPaths.Clear();
        selectedPaths.AddRange(validation.Files.Select(static f => f.FullPath));
        RenderSelectedFiles();
        await EnsureActiveSessionAndSyncFilesAsync().ConfigureAwait(true);
    }

    private async Task RemoveSelectedFilesAsync()
    {
        if (sharedFileListBox.SelectedIndices.Count == 0)
        {
            return;
        }

        var toRemove = sharedFileListBox.SelectedIndices.Cast<int>().OrderByDescending(static i => i).ToArray();
        foreach (var idx in toRemove)
        {
            if (idx >= 0 && idx < selectedPaths.Count)
            {
                selectedPaths.RemoveAt(idx);
            }
        }

        RenderSelectedFiles();
        if (coordinator.GetUiState(DateTimeOffset.UtcNow).IsActive)
        {
            await EnsureActiveSessionAndSyncFilesAsync().ConfigureAwait(true);
        }
    }

    private void RenderSelectedFiles()
    {
        sharedFileListBox.BeginUpdate();
        try
        {
            sharedFileListBox.Items.Clear();
            foreach (var path in selectedPaths)
            {
                var info = new FileInfo(path);
                sharedFileListBox.Items.Add(new FileItemRow(info.Name, info.Exists ? FormatBytes(info.Length) : "--"));
            }

            filesEmptyLabel.Visible = selectedPaths.Count == 0;
        }
        finally
        {
            sharedFileListBox.EndUpdate();
        }
    }

    private void OnFilesDragEnter(object? sender, DragEventArgs e)
    {
        if (e.Data?.GetDataPresent(DataFormats.FileDrop) == true)
        {
            e.Effect = DragDropEffects.Copy;
        }
    }

    private async void OnFilesDragDrop(object? sender, DragEventArgs e)
    {
        if (e.Data?.GetData(DataFormats.FileDrop) is not string[] dropped || dropped.Length == 0)
        {
            return;
        }

        SwitchTab(MainTab.Exchange);
        await AddFilePathsAsync(dropped).ConfigureAwait(true);
    }

    private async Task SendClipboardTextAsync()
    {
        string text;
        try
        {
            if (!Clipboard.ContainsText())
            {
                MessageBox.Show(UiStrings.T("当前剪贴板里没有文本。", "Clipboard does not contain text."), "WinAirReceiver", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }

            text = Clipboard.GetText();
        }
        catch (Exception ex) when (ex is ExternalException or InvalidOperationException)
        {
            MessageBox.Show(ex.Message, "WinAirReceiver", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }

        await SendTextMessageAsync(text).ConfigureAwait(true);
    }

    private async Task PasteFromClipboardAsync(bool allowTextFallback, bool showEmptyHint)
    {
        List<string>? droppedFiles = null;
        string? screenshotPath = null;
        bool hasText = false;
        try
        {
            if (Clipboard.ContainsFileDropList())
            {
                var dropList = Clipboard.GetFileDropList();
                var files = new List<string>(dropList.Count);
                foreach (string? item in dropList)
                {
                    if (!string.IsNullOrWhiteSpace(item) && File.Exists(item))
                    {
                        files.Add(item);
                    }
                }

                if (files.Count > 0)
                {
                    droppedFiles = files;
                }
            }
            else if (Clipboard.ContainsImage())
            {
                using var image = Clipboard.GetImage();
                if (image is not null)
                {
                    var dir = EnsureClipboardStagingDir();
                    var candidate = Path.Combine(dir, $"screenshot-{DateTime.Now:yyyyMMdd-HHmmss-fff}.png");
                    image.Save(candidate, System.Drawing.Imaging.ImageFormat.Png);
                    screenshotPath = candidate;
                }
            }
            else if (allowTextFallback && Clipboard.ContainsText())
            {
                hasText = true;
            }
        }
        catch (Exception ex) when (ex is ExternalException or InvalidOperationException or IOException or UnauthorizedAccessException)
        {
            MessageBox.Show(ex.Message, "WinAirReceiver", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }

        if (droppedFiles is not null)
        {
            await AddFilePathsAsync(droppedFiles).ConfigureAwait(true);
            return;
        }

        if (screenshotPath is not null)
        {
            await AddFilePathsAsync([screenshotPath]).ConfigureAwait(true);
            return;
        }

        if (hasText)
        {
            await SendClipboardTextAsync().ConfigureAwait(true);
            return;
        }

        if (showEmptyHint)
        {
            MessageBox.Show(
                UiStrings.T("剪贴板中没有图片或文件（可先截图或复制文件后再粘贴）。", "Clipboard does not contain an image or files."),
                "WinAirReceiver",
                MessageBoxButtons.OK,
                MessageBoxIcon.Information);
        }
    }

    private string EnsureClipboardStagingDir()
    {
        if (string.IsNullOrEmpty(clipboardStagingDir))
        {
            clipboardStagingDir = Path.Combine(Path.GetTempPath(), "WinAirReceiver-Clipboard", Guid.NewGuid().ToString("N"));
        }

        Directory.CreateDirectory(clipboardStagingDir);
        return clipboardStagingDir;
    }

    private void TryDeleteClipboardStagingDir()
    {
        if (string.IsNullOrEmpty(clipboardStagingDir))
        {
            return;
        }

        try
        {
            if (Directory.Exists(clipboardStagingDir))
            {
                Directory.Delete(clipboardStagingDir, recursive: true);
            }
        }
        catch (Exception)
        {
        }
    }

    private async Task SendTextMessageAsync(string rawText)
    {
        if (!FormUrlEncodedParser.TryNormalizeMessageText(rawText, out var normalized))
        {
            MessageBox.Show(UiStrings.T("请输入有效文本（不超过 16,384 字符）。", "Enter non-empty text (up to 16,384 chars)."), "WinAirReceiver", MessageBoxButtons.OK, MessageBoxIcon.Information);
            return;
        }

        if (!coordinator.GetUiState(DateTimeOffset.UtcNow).IsActive)
        {
            if (!await StartNewSessionAsync().ConfigureAwait(true))
            {
                return;
            }
        }

        var result = coordinator.TrySendFromPc(normalized, DateTimeOffset.UtcNow);
        if (result.Status == FileExchangeMessageStatus.Success)
        {
            messageInputBox.Clear();
            RefreshView();
        }
        else
        {
            MessageBox.Show(UiStrings.T("发送文本失败。", "Could not send message."), "WinAirReceiver", MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }
    }

    private void OnCoordinatorMessageReceived(object? sender, SharedMessageSnapshot message)
    {
        SafeUi(() =>
        {
            if (autoCopyToggle.Checked)
            {
                try
                {
                    Clipboard.SetText(message.Text);
                }
                catch (Exception)
                {
                }
            }

            RefreshView();
        });
    }

    private void SyncMessageList(IReadOnlyList<SharedMessageSnapshot> messages)
    {
        var sig = messages.Count == 0
            ? string.Empty
            : $"{messages.Count}:{messages[^1].MessageId}";
        if (string.Equals(sig, lastMessageSignature, StringComparison.Ordinal) && lastFileCount == selectedPaths.Count)
        {
            return;
        }

        lastFileCount = selectedPaths.Count;
        lastMessageSignature = sig;
        messageListBox.BeginUpdate();
        try
        {
            messageListBox.Items.Clear();
            foreach (var msg in messages)
            {
                messageListBox.Items.Add(msg);
            }

            msgsEmptyLabel.Visible = messages.Count == 0;
            if (messageListBox.Items.Count > 0)
            {
                messageListBox.TopIndex = Math.Max(0, messageListBox.Items.Count - 1);
            }
        }
        finally
        {
            messageListBox.EndUpdate();
        }
    }

    private void CopySelectedMessage()
    {
        if (messageListBox.SelectedItem is not SharedMessageSnapshot msg)
        {
            if (messageListBox.Items.Count == 0)
            {
                return;
            }

            msg = (SharedMessageSnapshot)messageListBox.Items[^1]!;
            messageListBox.SelectedIndex = messageListBox.Items.Count - 1;
        }

        try
        {
            Clipboard.SetText(msg.Text);
        }
        catch (Exception)
        {
        }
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
            exchangeMetaLabel.Text = UiStrings.T("已复制直连链接 ✓", "Link copied ✓");
        }
        catch (Exception)
        {
        }
    }

    private void CopyJoinCode()
    {
        if (string.IsNullOrWhiteSpace(joinCodeBox.Text) || !copyCodeBtn.Enabled)
        {
            return;
        }

        try
        {
            Clipboard.SetText(joinCodeBox.Text);
            exchangeMetaLabel.Text = UiStrings.T("已复制加入码 ✓", "Code copied ✓");
        }
        catch (Exception)
        {
        }
    }

    private async Task CopyShortcutUploadUrlAsync()
    {
        var settings = getSettings();
        var host = ResolveLanUrlHost(settings);
        var url = $"http://{host}:{settings.HttpPort}/upload?filename=";
        await CopyUrlToClipboardWithFeedbackAsync(copyUploadUrlBtn, url, UiStrings.T("复制地址", "Copy URL")).ConfigureAwait(true);
    }

    private async Task CopyShortcutPullUrlAsync()
    {
        var key = await ensureShortcutPullKeyAsync().ConfigureAwait(true);
        var settings = getSettings();
        var host = ResolveLanUrlHost(settings);
        var url = $"http://{host}:{settings.HttpPort}/shortcut/pull?key={Uri.EscapeDataString(key)}";
        await CopyUrlToClipboardWithFeedbackAsync(copyPullUrlBtn, url, UiStrings.T("复制地址", "Copy URL")).ConfigureAwait(true);
    }

    private string ResolveLanUrlHost(WindowsReceiverSettings settings)
    {
        var address = receiverHost.LocalAddress;
        if (address is null)
        {
            try
            {
                address = NetworkInterfaceSelector.SelectCandidate(settings.InterfaceAddress).Address;
            }
            catch (Exception)
            {
            }
        }

        return address is null
            ? "<PC-IP>"
            : (address.AddressFamily == AddressFamily.InterNetworkV6 ? $"[{address}]" : address.ToString());
    }

    private async Task CopyUrlToClipboardWithFeedbackAsync(ModernButton button, string url, string restoreText)
    {
        try
        {
            Clipboard.SetText(url);
            button.Text = UiStrings.T("已复制 ✓", "Copied ✓");
            button.UpdateAutoSizeWidth();
            await Task.Delay(1500).ConfigureAwait(true);
            if (!IsDisposed && !Disposing)
            {
                button.Text = restoreText;
                button.UpdateAutoSizeWidth();
            }
        }
        catch (Exception ex) when (ex is ExternalException or InvalidOperationException)
        {
            MessageBox.Show(ex.Message, "WinAirReceiver", MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }
    }

    private void DrawSharedFileItem(object? sender, DrawItemEventArgs e)
    {
        if (e.Index < 0 || e.Index >= sharedFileListBox.Items.Count)
        {
            return;
        }

        var row = (FileItemRow)sharedFileListBox.Items[e.Index];
        ModernGraphics.ConfigureHighQuality(e.Graphics);
        using var clear = new SolidBrush(ModernPalette.CardBg);
        e.Graphics.FillRectangle(clear, e.Bounds);

        var selected = (e.State & DrawItemState.Selected) != 0;
        var pad2 = S(2);
        var pad6 = S(6);
        var pad4 = S(4);
        var itemRect = new RectangleF(e.Bounds.X + pad2, e.Bounds.Y + pad2, e.Bounds.Width - pad6, e.Bounds.Height - pad4);
        using var path = ModernGraphics.CreateRoundedPath(itemRect, S(8));
        using var fill = new SolidBrush(selected ? ModernPalette.AccentSoft : ModernPalette.SecondaryBg);
        using var border = new Pen(selected ? ModernPalette.AccentSoftBorder : ModernPalette.CardBorder, 1f);
        e.Graphics.FillPath(fill, path);
        e.Graphics.DrawPath(border, path);

        var badgeSize = S(20);
        var badgeRect = new RectangleF(itemRect.X + S(10), itemRect.Y + Math.Max(1f, (itemRect.Height - badgeSize) / 2f), badgeSize, badgeSize);
        using var badgePath = ModernGraphics.CreateRoundedPath(badgeRect, S(5));
        using var badgeFill = new SolidBrush(selected ? ModernPalette.Accent : ModernPalette.NeutralPill);
        e.Graphics.FillPath(badgeFill, badgePath);
        TextRenderer.DrawText(
            e.Graphics,
            "F",
            smallFont,
            Rectangle.Round(badgeRect),
            selected ? Color.White : ModernPalette.InkMuted,
            TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);

        var sizeW = S(78);
        var sizeRect = new Rectangle((int)itemRect.Right - S(88), (int)itemRect.Y, sizeW, (int)itemRect.Height);
        var nameLeft = (int)itemRect.X + S(38);
        var nameRect = new Rectangle(nameLeft, (int)itemRect.Y, Math.Max(S(40), (int)itemRect.Width - S(130)), (int)itemRect.Height);
        TextRenderer.DrawText(
            e.Graphics,
            row.Name,
            uiFont,
            nameRect,
            ModernPalette.Ink,
            TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
        TextRenderer.DrawText(
            e.Graphics,
            row.Size,
            smallFont,
            sizeRect,
            ModernPalette.InkMuted,
            TextFormatFlags.Right | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);
    }

    private void DrawMessageItem(object? sender, DrawItemEventArgs e)
    {
        if (e.Index < 0 || e.Index >= messageListBox.Items.Count)
        {
            return;
        }

        var msg = (SharedMessageSnapshot)messageListBox.Items[e.Index];
        ModernGraphics.ConfigureHighQuality(e.Graphics);
        using var clear = new SolidBrush(ModernPalette.CardBg);
        e.Graphics.FillRectangle(clear, e.Bounds);

        var selected = (e.State & DrawItemState.Selected) != 0;
        var isPc = msg.Sender == SharedMessageSender.Pc;
        var pad2 = S(2);
        var pad3 = S(3);
        var pad6 = S(6);
        var itemRect = new RectangleF(e.Bounds.X + pad2, e.Bounds.Y + pad3, e.Bounds.Width - pad6, e.Bounds.Height - pad6);
        using var path = ModernGraphics.CreateRoundedPath(itemRect, S(8));
        var fillColor = isPc ? ModernPalette.AccentSoft : ModernPalette.SecondaryBg;
        var borderColor = selected ? ModernPalette.Accent : (isPc ? ModernPalette.AccentSoftBorder : ModernPalette.CardBorder);
        using var fill = new SolidBrush(fillColor);
        using var border = new Pen(borderColor, selected ? 1.5f : 1f);
        e.Graphics.FillPath(fill, path);
        e.Graphics.DrawPath(border, path);

        var who = isPc ? UiStrings.T("电脑", "PC") : UiStrings.T("手机", "Phone");
        var metaText = $"{who} · {msg.CreatedAtUtc.ToLocalTime():HH:mm}";
        var preview = msg.Text.Replace('\n', ' ');

        var pad10 = S(10);
        var pad20 = S(20);
        var tagRect = new Rectangle((int)itemRect.X + pad10, (int)itemRect.Y + S(3), Math.Max(1, (int)itemRect.Width - pad20), S(16));
        var bodyRect = new Rectangle((int)itemRect.X + pad10, (int)itemRect.Y + S(19), Math.Max(1, (int)itemRect.Width - pad20), S(20));
        TextRenderer.DrawText(
            e.Graphics,
            metaText,
            smallFont,
            tagRect,
            isPc ? ModernPalette.AccentInk : ModernPalette.InkMuted,
            TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);
        TextRenderer.DrawText(
            e.Graphics,
            preview,
            uiFont,
            bodyRect,
            ModernPalette.Ink,
            TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
    }

    private async Task ShowCastMenuAsync()
    {
        if (senderCoordinator.Status.State != SenderCoordinatorState.Stopped)
        {
            await stopCastingAsync().ConfigureAwait(true);
            return;
        }

        var localAddress = receiverHost.LocalAddress;
        if (localAddress is null || localAddress.AddressFamily != System.Net.Sockets.AddressFamily.InterNetwork)
        {
            MessageBox.Show(UiStrings.T("请先启动接收器或确保存在可用局域网 IPv4 接口。", "Start receiver on a private IPv4 network first."), "WinAirReceiver", MessageBoxButtons.OK, MessageBoxIcon.Information);
            return;
        }

        castBtn.Enabled = false;
        try
        {
            using var cancellation = new CancellationTokenSource(TimeSpan.FromSeconds(3));
            var targets = await senderTargetBrowser.DiscoverAsync(localAddress, cancellation.Token).ConfigureAwait(true);
            var menu = new ContextMenuStrip();
            var filtered = targets.Where(t => !(receiverHost.State == ReceiverHostState.Running && receiverHost.LocalAddress?.Equals(t.Address) == true)).ToArray();
            if (filtered.Length == 0)
            {
                menu.Items.Add(new ToolStripMenuItem(UiStrings.T("未发现局域网 AirPlay 音箱", "No RAOP targets found")) { Enabled = false });
            }
            else
            {
                foreach (var target in filtered)
                {
                    var item = new ToolStripMenuItem($"{target.DisplayName} ({target.Address})");
                    item.Click += async (_, _) => await startCastingAsync(target, false).ConfigureAwait(true);
                    menu.Items.Add(item);
                }
            }

            menu.Show(castBtn, new Point(0, castBtn.Height));
        }
        finally
        {
            castBtn.Enabled = true;
        }
    }

    private async void UpdateArtworkAsync(byte[]? artworkBytes)
    {
        var version = Interlocked.Increment(ref artworkDecodeVersion);
        if (artworkBytes is null || artworkBytes.Length == 0)
        {
            SetArtwork(null, version);
            return;
        }

        var bytes = artworkBytes.ToArray();
        Image? decoded = null;
        try
        {
            decoded = await Task.Run(() =>
            {
                using var ms = new MemoryStream(bytes);
                using var src = Image.FromStream(ms);
                return (Image)new Bitmap(src);
            }).ConfigureAwait(true);
            SetArtwork(decoded, version);
            decoded = null;
        }
        catch (Exception ex) when (ex is ArgumentException or IOException or OutOfMemoryException)
        {
            SetArtwork(null, version);
        }
        finally
        {
            decoded?.Dispose();
        }
    }

    private void SetArtwork(Image? image, int version)
    {
        if (version != artworkDecodeVersion)
        {
            image?.Dispose();
            return;
        }

        var prev = currentArtwork;
        currentArtwork = image;
        artworkCard.ArtworkImage = currentArtwork;
        prev?.Dispose();
    }

    private void SafeUi(Action action)
    {
        if (IsDisposed || Disposing)
        {
            return;
        }

        if (InvokeRequired)
        {
            try
            {
                BeginInvoke(action);
            }
            catch (ObjectDisposedException)
            {
            }

            return;
        }

        action();
    }

    private void TryApplyRoundedWindowCorners()
    {
        try
        {
            var preference = 2; // DWMWCP_ROUND
            _ = DwmSetWindowAttribute(Handle, 33, ref preference, sizeof(int));
        }
        catch (Exception)
        {
        }
    }

    private void TryApplyImmersiveDarkTitleBar()
    {
        try
        {
            var dark = ModernPalette.IsDark ? 1 : 0;
            _ = DwmSetWindowAttribute(Handle, 20, ref dark, sizeof(int));
        }
        catch (Exception)
        {
        }
    }

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int attrValue, int attrSize);

    private static FontFamily SelectUiFontFamily()
    {
        foreach (var name in new[] { "Segoe UI Variable Text", "Microsoft YaHei UI", "Segoe UI" })
        {
            try
            {
                using var test = new Font(name, 9.5f);
                if (string.Equals(test.FontFamily.Name, name, StringComparison.OrdinalIgnoreCase))
                {
                    return test.FontFamily;
                }
            }
            catch (Exception)
            {
            }
        }

        return SystemFonts.MessageBoxFont?.FontFamily ?? FontFamily.GenericSansSerif;
    }

    private void LayoutHeader()
    {
        if (IsDisposed || Disposing)
        {
            return;
        }

        var headerHeight = headerBar.ClientSize.Height;
        if (headerHeight <= 0)
        {
            return;
        }

        var padX = S(18);
        appTitle.Size = appTitle.PreferredSize;
        headerToggleBtn.UpdateAutoSizeWidth();
        headerLangBtn.UpdateAutoSizeWidth();
        diagBtn.UpdateAutoSizeWidth();

        var x = padX;
        PlaceHeaderLeft(appBadge, ref x, headerHeight, S(10));
        PlaceHeaderLeft(appTitle, ref x, headerHeight, S(12));
        PlaceHeaderLeft(statePill, ref x, headerHeight, S(8));
        PlaceHeaderLeft(headerToggleBtn, ref x, headerHeight, 0);

        var rightWidth = tabBar.Width + S(10) + headerLangBtn.Width + S(8) + diagBtn.Width + padX;
        var neededClientWidth = headerToggleBtn.Right + S(24) + rightWidth;
        var chromeWidth = Math.Max(0, Width - ClientSize.Width);
        var minWindowWidth = Math.Max(S(960), neededClientWidth + chromeWidth);
        if (MinimumSize.Width != minWindowWidth)
        {
            MinimumSize = new Size(minWindowWidth, MinimumSize.Height);
        }

        if (WindowState != FormWindowState.Minimized && ClientSize.Width < neededClientWidth)
        {
            ClientSize = new Size(neededClientWidth, ClientSize.Height);
        }

        var rx = headerBar.ClientSize.Width - padX;
        PlaceHeaderRight(diagBtn, ref rx, headerHeight, S(8));
        PlaceHeaderRight(headerLangBtn, ref rx, headerHeight, S(10));
        PlaceHeaderRight(tabBar, ref rx, headerHeight, 0);
    }

    private static void PlaceHeaderLeft(System.Windows.Forms.Control control, ref int x, int headerHeight, int gapAfter)
    {
        control.Location = new Point(x, Math.Max(0, (headerHeight - control.Height) / 2));
        x += control.Width + gapAfter;
    }

    private static void PlaceHeaderRight(System.Windows.Forms.Control control, ref int rightX, int headerHeight, int gapBefore)
    {
        rightX -= control.Width;
        control.Location = new Point(rightX, Math.Max(0, (headerHeight - control.Height) / 2));
        rightX -= gapBefore;
    }

    private int S(int px) => LogicalToDeviceUnits(px);

    private Size SS(int w, int h) => LogicalToDeviceUnits(new Size(w, h));

    private Padding SP(int all)
    {
        var scaled = S(all);
        return new Padding(scaled);
    }

    private Padding SP(int left, int top, int right, int bottom) => new(S(left), S(top), S(right), S(bottom));

    private ModernButton CreateButton(ModernButtonKind kind, string text, Action action)
    {
        var button = new ModernButton(kind) { AutoSize = true, Font = uiFont, Text = text };
        button.Click += (_, _) => action();
        return button;
    }

    private ModernButton CreateButton(ModernButtonKind kind, string text, Func<Task> action)
    {
        var button = new ModernButton(kind) { AutoSize = true, Font = uiFont, Text = text };
        button.Click += async (_, _) => await action().ConfigureAwait(true);
        return button;
    }

    private void AddSettingRow(TableLayoutPanel table, int row, Label label, System.Windows.Forms.Control control)
    {
        table.RowStyles.Add(new RowStyle(SizeType.Absolute, S(40)));
        table.Controls.Add(label, 0, row);
        table.Controls.Add(control, 1, row);
    }

    private static string? NormalizeOptionalCustomJoinCode(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return null;
        }

        return FileExchangeSecrets.TryNormalizeJoinCode(text, out var normalized)
            ? normalized
            : null;
    }

    private static string FormatRemaining(TimeSpan remaining)
    {
        if (remaining <= TimeSpan.Zero)
        {
            return "0m";
        }

        return remaining.TotalHours >= 1
            ? string.Create(System.Globalization.CultureInfo.InvariantCulture, $"{(int)remaining.TotalHours}h {remaining.Minutes:00}m")
            : string.Create(System.Globalization.CultureInfo.InvariantCulture, $"{remaining.Minutes}m {remaining.Seconds:00}s");
    }

    private static string FormatTime(TimeSpan value)
    {
        return value.TotalHours >= 1
            ? $"{(int)value.TotalHours}:{value.Minutes:00}:{value.Seconds:00}"
            : $"{(int)value.TotalMinutes}:{value.Seconds:00}";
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

    private sealed record FileItemRow(string Name, string Size);

    private sealed record LanguageOption(string Code, string Label)
    {
        public override string ToString() => Label;
    }

    private sealed record ThemeOption(string Code, string Label)
    {
        public override string ToString() => Label;
    }

    private sealed record AudioDeviceOption(string? DeviceId, string? RawDeviceName, bool FollowDefault, string DisplayName)
    {
        public override string ToString() => DisplayName;
    }

    private sealed class AppLogoBadge : System.Windows.Forms.Control
    {
        public AppLogoBadge()
        {
            DoubleBuffered = true;
            Size = LogicalToDeviceUnits(new Size(28, 28));
            BackColor = ModernPalette.CardBg;
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            ModernGraphics.ConfigureHighQuality(e.Graphics);
            var s = Math.Min(Width, Height) / 28f;
            var rect = new RectangleF(0.5f, 0.5f, Width - 1.5f, Height - 1.5f);
            using var path = ModernGraphics.CreateRoundedPath(rect, 8f * s);
            using var brush = new LinearGradientBrush(
                new Rectangle(0, 0, Width, Height),
                ModernPalette.Accent,
                ModernPalette.AccentHover,
                LinearGradientMode.ForwardDiagonal);
            e.Graphics.FillPath(brush, path);

            using var pen = new Pen(Color.White, 2f * s) { StartCap = LineCap.Round, EndCap = LineCap.Round };
            e.Graphics.DrawArc(pen, 6f * s, 6f * s, 16f * s, 16f * s, 225, 90);
            e.Graphics.DrawArc(pen, 9.5f * s, 9.5f * s, 9f * s, 9f * s, 225, 90);
            using var dot = new SolidBrush(Color.White);
            e.Graphics.FillEllipse(dot, 12.2f * s, 16.5f * s, 3.6f * s, 3.6f * s);
        }
    }
}
