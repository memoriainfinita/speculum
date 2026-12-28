using System;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using System.Windows.Forms;

public class LauncherForm : Form
{
    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr SendMessage(IntPtr hWnd, int msg, IntPtr wParam, string lParam);
    private const int EM_SETCUEBANNER = 0x1501;

    private void SetCue(TextBox tb, string example)
    {
        SendMessage(tb.Handle, EM_SETCUEBANNER, IntPtr.Zero, example);
    }

    // Ctrl+C is how scrcpy is asked to close cleanly on Windows: it finishes the file being
    // recorded and puts the phone settings back, which killing the process does not.
    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool AttachConsole(uint processId);
    [DllImport("kernel32.dll")]
    private static extern bool FreeConsole();
    [DllImport("kernel32.dll")]
    private static extern bool SetConsoleCtrlHandler(IntPtr handler, bool add);
    [DllImport("kernel32.dll")]
    private static extern bool GenerateConsoleCtrlEvent(uint ctrlEvent, uint processGroupId);

    private ToolTip toolTip;

    private Label lblStatus;
    private Button btnRefresh;

    private TabControl tabControl;
    // One tab per thing you configure, not per how advanced it is. The earlier
    // Basic/Advanced split sorted by the user's skill instead of by subject, and every
    // feature ended up spread over several tabs: recording lived in three of them, and
    // the video source sat on a different tab from the camera settings it governs.
    private TabPage tabConnection, tabVideo, tabAudio, tabWindow, tabRecording, tabOther;

    // Connection
    private RadioButton rbUsb, rbWifi;
    private Button btnConnectWifi, btnLowLatencyPreset;

    // Video
    private CheckBox cbNoVideo, cbNoVideoPlayback;
    private TextBox txtMaxSize, txtBitrate, txtMaxFps, txtCrop;
    private ComboBox cmbVideoCodec, cmbVideoSource, cmbDisplayOrientation;
    private TextBox txtCameraId, txtCameraSize, txtCameraFps, txtCameraAr;
    private ComboBox cmbCameraFacing;
    private CheckBox cbCameraHighSpeed, cbCameraTorch;
    private TextBox txtCameraZoom;

    // Audio
    private CheckBox cbNoAudio, cbNoAudioPlayback, cbAudioDup;
    private ComboBox cmbAudioSource, cmbAudioCodec;
    private TextBox txtAudioBitrate;

    // Window
    private RadioButton rbNormal, rbFullscreen, rbBorderless, rbReadOnly;
    private TextBox txtWindowX, txtWindowY, txtWindowWidth, txtWindowHeight, txtWindowTitle;
    private CheckBox cbNoWindow;
    private TextBox txtStartApp, txtNewDisplay, txtDisplayId;

    // Recording
    private CheckBox cbRecord;
    private ComboBox cmbRecordFormat, cmbRecordOrientation;
    private TextBox txtTimeLimit;

    // Control and other
    private CheckBox cbShowTouches, cbStayAwake;
    private CheckBox cbOtg, cbTurnScreenOff, cbKeepActive, cbPowerOffOnClose, cbNoPowerOn;
    private ComboBox cmbKeyboard, cmbMouse, cmbGamepad;
    private ComboBox cmbVerbosity;
    private CheckBox cbPrintFps, cbNoClipboardSync, cbKillAdbOnClose;

    private Button btnClearAdvanced;
    private Label lblExtra;
    private TextBox txtExtra;

    private Button btnStart, btnStop, btnRestartAdb, btnStopAdb, btnRecordings;

    private ComboBox cmbTools;
    private Button btnRunTool;

    private Label lblLog;
    private TextBox txtLog;

    // The adb server is a single machine-wide daemon: it may be in use by Android Studio,
    // another terminal or another window of this app. It is only stopped on exit if this
    // session started it, so the system is left as it was found.
    private bool adbWasAlreadyRunning;

    // The scrcpy started from this window, while it runs, and the file it records to.
    private Process session;
    private string recordingFile;
    // The scrcpy that was asked to close and has not: the next Stop forces it.
    private int stopAskedFor;
    private bool busy;

    public LauncherForm()
    {
        Text = "Speculum";

        // The icon is embedded in the .exe with /win32icon (see README). Extracting it
        // from there avoids duplicating it as a resource and guarantees that the title
        // bar, the taskbar and Explorer all show exactly the same one. If it fails,
        // WinForms falls back to its default and nothing breaks.
        try { this.Icon = System.Drawing.Icon.ExtractAssociatedIcon(Application.ExecutablePath); }
        catch { }
        // Layout. What stays outside the tabs is only what gets pressed every time:
        // Start, Stop and the status. Everything else moved to the tab whose subject it
        // belongs to — the ADB buttons to Connection, Recordings to Recording, the tools
        // dropdown to the Diagnostics group. The bottom strip used to be 350 px, 45% of
        // the window, giving an action pressed every time, maintenance pressed once a
        // month and diagnostics all the same visual weight, with a 208 px log presiding
        // over the lot to show four lines of adb noise.
        const int margin = 10;
        const int actionBar = 32;
        const int logHeight = 70;       // about four lines; drag the splitter for more
        const int bottomPanel = actionBar + 8 + 16 + 2 + logHeight;
        const int splitterH = 5;
        const int tabsWanted = 400;     // the tallest tab is ~368 px plus its header
        const int tabsMin = 150;        // below this the panels scroll instead

        // Never open taller than the screen: on a laptop that would push the buttons under
        // the taskbar with no way to reach them.
        int chrome = 39;                // provisional; corrected below from the real frame
        int maxClient = Screen.PrimaryScreen.WorkingArea.Height - chrome;
        int clientH = Math.Min(margin + tabsWanted + splitterH + bottomPanel + margin, maxClient);
        clientH = Math.Max(clientH, margin + tabsMin + splitterH + bottomPanel + margin);

        FormBorderStyle = FormBorderStyle.Sizable;
        Padding = new Padding(margin);
        ClientSize = new Size(620, clientH);
        // Now that the form has its real frame, size the minimum from the actual chrome
        // instead of a guess, and keep the minimum width equal to the default so the
        // 10 px margins stay even on both sides.
        int frameH = Height - ClientSize.Height;
        int frameW = Width - ClientSize.Width;
        MinimumSize = new Size(frameW + 620, frameH + margin + tabsMin + splitterH + bottomPanel + margin);
        StartPosition = FormStartPosition.CenterScreen;

        toolTip = new ToolTip { AutoPopDelay = 12000, InitialDelay = 300, ReshowDelay = 100, ShowAlways = true };

        // The tabs are docked to fill, so they take every pixel the bottom strip does not.
        tabControl = new TabControl { Dock = DockStyle.Fill };
        tabConnection = new TabPage("Connection");
        tabVideo = new TabPage("Video");
        tabAudio = new TabPage("Audio");
        tabWindow = new TabPage("Window");
        tabRecording = new TabPage("Recording");
        tabOther = new TabPage("Control and other");
        tabControl.TabPages.Add(tabConnection);
        tabControl.TabPages.Add(tabVideo);
        tabControl.TabPages.Add(tabAudio);
        tabControl.TabPages.Add(tabWindow);
        tabControl.TabPages.Add(tabRecording);
        tabControl.TabPages.Add(tabOther);
        Controls.Add(tabControl);

        BuildConnectionTab();
        BuildVideoTab();
        BuildAudioTab();
        BuildWindowTab();
        BuildRecordingTab();
        BuildOtherTab();

        // --- the strip that never moves ---
        // The size is set before any child is added, not left to the dock: a right-anchored
        // child records its distance to the right edge when it is added, so on a panel
        // still at its default width the offset comes out negative and the control lands
        // off the window once the dock widens it.
        var pnlBottom = new Panel { Dock = DockStyle.Bottom, Size = new Size(600, bottomPanel) };

        btnStart = new Button { Text = "Start scrcpy", Location = new Point(0, 0), Size = new Size(120, actionBar) };
        btnStart.Click += (s, e) => Launch();
        pnlBottom.Controls.Add(btnStart);

        btnStop = new Button { Text = "Stop scrcpy", Location = new Point(130, 0), Size = new Size(120, actionBar) };
        btnStop.Click += async (s, e) =>
        {
            try { await Stop(); }
            catch (Exception ex) { Log("ERROR closing scrcpy: " + ex.Message); }
            if (IsDisposed) return;
            btnStop.Enabled = true;
            btnStart.Enabled = !busy;
        };
        pnlBottom.Controls.Add(btnStop);

        // Status sits next to the buttons whose effect it reports, not in a corner of its
        // own at the top of the window.
        lblStatus = new Label
        {
            Text = "Checking status...",
            Location = new Point(260, 8),
            Size = new Size(220, 20),
            TextAlign = ContentAlignment.MiddleRight,
            Anchor = AnchorStyles.Top | AnchorStyles.Right
        };
        pnlBottom.Controls.Add(lblStatus);

        btnRefresh = new Button { Text = "Refresh", Location = new Point(490, 3), Size = new Size(110, 26), Anchor = AnchorStyles.Top | AnchorStyles.Right };
        btnRefresh.Click += async (s, e) => await Busy(RefreshStatus);
        pnlBottom.Controls.Add(btnRefresh);

        lblLog = new Label { Text = "Log — drag the divider above to make it taller", Location = new Point(0, 40), AutoSize = true, ForeColor = SystemColors.GrayText };
        pnlBottom.Controls.Add(lblLog);

        txtLog = new TextBox
        {
            Location = new Point(0, 58),
            Size = new Size(600, logHeight),
            Multiline = true,
            ReadOnly = true,
            ScrollBars = ScrollBars.Vertical,
            Font = new Font("Consolas", 8.5f),
            Anchor = AnchorStyles.Top | AnchorStyles.Bottom | AnchorStyles.Left | AnchorStyles.Right
        };
        pnlBottom.Controls.Add(txtLog);

        // The splitter lets the log be dragged taller when something needs reading, and
        // shrink back afterwards, instead of the layout having to guess one right height.
        var split = new Splitter { Dock = DockStyle.Bottom, Height = splitterH, MinSize = 90, MinExtra = 220 };
        Controls.Add(split);
        Controls.Add(pnlBottom);

        // Called last: the strip's controls have to exist before they can be given one.
        SetUpTooltips();

        Load += async (s, e) =>
        {
            // Before RefreshStatus(), which queries adb and would therefore start it.
            adbWasAlreadyRunning = Process.GetProcessesByName("adb").Length > 0;
            MigrateLegacyRecordingsFolder();
            await Busy(RefreshStatus);
        };

        FormClosing += (s, e) => StopAdbIfWeStartedIt();
    }

    private ComboBox NewCombo(string[] values, Point loc, int width)
    {
        var c = new ComboBox { Location = loc, Size = new Size(width, 21), DropDownStyle = ComboBoxStyle.DropDownList };
        c.Items.Add("(default)");
        c.Items.AddRange(values);
        c.SelectedIndex = 0;
        return c;
    }

    private string ComboValue(ComboBox c)
    {
        if (c.SelectedIndex <= 0) return "";
        return c.SelectedItem.ToString();
    }

    // Every tab hosts its controls in an AutoScroll panel, so a window smaller than the
    // content scrolls instead of hiding it. At the default size nothing needs to.
    private Panel NewTabPanel(TabPage page)
    {
        var pnl = new Panel { Dock = DockStyle.Fill, AutoScroll = true };
        page.Controls.Add(pnl);
        return pnl;
    }

    private void BuildConnectionTab()
    {
        var pnl = NewTabPanel(tabConnection);

        var grp = new GroupBox { Text = "How to reach the phone", Location = new Point(6, 6), Size = new Size(560, 180) };

        rbUsb = new RadioButton { Text = "USB", Location = new Point(10, 25), Checked = true, AutoSize = true };
        rbWifi = new RadioButton { Text = "WiFi", Location = new Point(10, 51), AutoSize = true };

        btnConnectWifi = new Button { Text = "Pair over WiFi (uses USB)", Location = new Point(10, 79), Size = new Size(260, 26) };
        btnConnectWifi.Click += async (s, e) => await Busy(ConnectWifi);
        btnLowLatencyPreset = new Button { Text = "Preset: low-latency WiFi", Location = new Point(10, 109), Size = new Size(260, 26) };
        btnLowLatencyPreset.Click += (s, e) => ApplyLowLatencyPreset();

        // Let the label wrap on its own: hard line breaks inside a sentence fight the
        // control width, and the last line ends up clipped as soon as the text grows.
        var lblHint = new Label
        {
            Text = "Pairing needs the cable connected once. After that you can unplug it.\r\n\r\n"
                 + "The phone forgets WiFi debugging when it reboots, so it has to be paired "
                 + "again after a restart.\r\n\r\n"
                 + "Use the ADB buttons below if the connection stops responding.",
            Location = new Point(290, 25),
            Size = new Size(260, 145),
            ForeColor = SystemColors.GrayText
        };

        grp.Controls.Add(rbUsb); grp.Controls.Add(rbWifi);
        grp.Controls.Add(btnConnectWifi); grp.Controls.Add(btnLowLatencyPreset);
        grp.Controls.Add(lblHint);
        pnl.Controls.Add(grp);

        // adb is how the connection is made, so its maintenance belongs here rather than
        // in a permanent strip at the bottom of the window.
        var grpAdb = new GroupBox { Text = "adb server", Location = new Point(6, 194), Size = new Size(560, 95) };

        btnRestartAdb = new Button { Text = "Restart ADB", Location = new Point(10, 25), Size = new Size(130, 30) };
        btnRestartAdb.Click += async (s, e) => await Busy(RestartAdb);
        btnStopAdb = new Button { Text = "Stop ADB", Location = new Point(150, 25), Size = new Size(130, 30) };
        btnStopAdb.Click += async (s, e) => await Busy(StopAdb);
        grpAdb.Controls.Add(btnRestartAdb); grpAdb.Controls.Add(btnStopAdb);

        var lblAdbNote = new Label
        {
            Text = "adb restarts itself as soon as anything needs it again, 'Refresh' included, "
                 + "so stopping it does not keep it stopped for long.",
            Location = new Point(10, 62),
            Size = new Size(540, 28),
            ForeColor = SystemColors.GrayText
        };
        grpAdb.Controls.Add(lblAdbNote);

        pnl.Controls.Add(grpAdb);
    }

    private void BuildVideoTab()
    {
        var pnl = NewTabPanel(tabVideo);

        // --- Video ---
        var grpVideo = new GroupBox { Text = "Video", Location = new Point(6, 6), Size = new Size(560, 145) };
        cbNoVideo = new CheckBox { Text = "No video", Location = new Point(10, 20), AutoSize = true };
        cbNoVideoPlayback = new CheckBox { Text = "No playback on PC", Location = new Point(220, 20), AutoSize = true };
        grpVideo.Controls.Add(cbNoVideo);
        grpVideo.Controls.Add(cbNoVideoPlayback);

        var lblMaxSize = new Label { Text = "Max size (-m):", Location = new Point(10, 52), AutoSize = true };
        txtMaxSize = new TextBox { Location = new Point(120, 49), Size = new Size(70, 20) };
        var lblBitrate = new Label { Text = "Bitrate (-b):", Location = new Point(210, 52), AutoSize = true };
        txtBitrate = new TextBox { Location = new Point(295, 49), Size = new Size(70, 20) };
        var lblMaxFps = new Label { Text = "Max FPS:", Location = new Point(385, 52), AutoSize = true };
        txtMaxFps = new TextBox { Location = new Point(450, 49), Size = new Size(60, 20) };
        grpVideo.Controls.Add(lblMaxSize); grpVideo.Controls.Add(txtMaxSize);
        grpVideo.Controls.Add(lblBitrate); grpVideo.Controls.Add(txtBitrate);
        grpVideo.Controls.Add(lblMaxFps); grpVideo.Controls.Add(txtMaxFps);

        var lblCodec = new Label { Text = "Video codec:", Location = new Point(10, 82), AutoSize = true };
        cmbVideoCodec = NewCombo(new[] { "h264", "h265", "av1", "vp8", "vp9" }, new Point(100, 79), 120);
        var lblVSource = new Label { Text = "Source:", Location = new Point(240, 82), AutoSize = true };
        cmbVideoSource = NewCombo(new[] { "display", "camera" }, new Point(290, 79), 110);
        grpVideo.Controls.Add(lblCodec); grpVideo.Controls.Add(cmbVideoCodec);
        grpVideo.Controls.Add(lblVSource); grpVideo.Controls.Add(cmbVideoSource);

        var lblCrop = new Label { Text = "Crop (w:h:x:y):", Location = new Point(10, 112), AutoSize = true };
        txtCrop = new TextBox { Location = new Point(130, 109), Size = new Size(150, 20) };
        var lblOrient = new Label { Text = "Orientation:", Location = new Point(300, 112), AutoSize = true };
        cmbDisplayOrientation = NewCombo(new[] { "0", "90", "180", "270", "flip0", "flip90", "flip180", "flip270" }, new Point(375, 109), 130);
        grpVideo.Controls.Add(lblCrop); grpVideo.Controls.Add(txtCrop);
        grpVideo.Controls.Add(lblOrient); grpVideo.Controls.Add(cmbDisplayOrientation);

        pnl.Controls.Add(grpVideo);

        // --- Camera ---
        // The camera settings sit under the video source they depend on: they only mean
        // anything when the source is the camera, and the app switches it for you.
        var grpCam = new GroupBox { Text = "Camera (used when the source above is 'camera')", Location = new Point(6, 159), Size = new Size(560, 175) };

        var lblId = new Label { Text = "Camera id:", Location = new Point(10, 26), AutoSize = true };
        txtCameraId = new TextBox { Location = new Point(100, 23), Size = new Size(60, 20) };
        SetCue(txtCameraId, "e.g. 0");
        var lblFacing = new Label { Text = "Facing:", Location = new Point(190, 26), AutoSize = true };
        cmbCameraFacing = NewCombo(new[] { "front", "back", "external" }, new Point(240, 23), 110);
        grpCam.Controls.Add(lblId); grpCam.Controls.Add(txtCameraId);
        grpCam.Controls.Add(lblFacing); grpCam.Controls.Add(cmbCameraFacing);

        var lblSize = new Label { Text = "Size:", Location = new Point(10, 58), AutoSize = true };
        txtCameraSize = new TextBox { Location = new Point(100, 55), Size = new Size(110, 20) };
        SetCue(txtCameraSize, "e.g. 1920x1080");
        var lblFps = new Label { Text = "FPS:", Location = new Point(230, 58), AutoSize = true };
        txtCameraFps = new TextBox { Location = new Point(270, 55), Size = new Size(60, 20) };
        SetCue(txtCameraFps, "e.g. 30");
        var lblAr = new Label { Text = "Aspect ratio:", Location = new Point(350, 58), AutoSize = true };
        txtCameraAr = new TextBox { Location = new Point(430, 55), Size = new Size(65, 20) };
        SetCue(txtCameraAr, "e.g. 16:9");
        grpCam.Controls.Add(lblSize); grpCam.Controls.Add(txtCameraSize);
        grpCam.Controls.Add(lblFps); grpCam.Controls.Add(txtCameraFps);
        grpCam.Controls.Add(lblAr); grpCam.Controls.Add(txtCameraAr);

        var lblZoom = new Label { Text = "Zoom:", Location = new Point(10, 90), AutoSize = true };
        txtCameraZoom = new TextBox { Location = new Point(100, 87), Size = new Size(60, 20) };
        SetCue(txtCameraZoom, "e.g. 2.0");
        cbCameraHighSpeed = new CheckBox { Text = "High speed", Location = new Point(190, 89), AutoSize = true };
        cbCameraTorch = new CheckBox { Text = "Torch on", Location = new Point(330, 89), AutoSize = true };
        grpCam.Controls.Add(lblZoom); grpCam.Controls.Add(txtCameraZoom);
        grpCam.Controls.Add(cbCameraHighSpeed);
        grpCam.Controls.Add(cbCameraTorch);

        var lblCamNote = new Label
        {
            Text = "Filling in any of these switches the source above to 'camera' automatically.\r\n"
                 + "There is no touch control from a camera: scrcpy captures video, not the screen.",
            Location = new Point(10, 120),
            Size = new Size(540, 40),
            ForeColor = SystemColors.GrayText
        };
        grpCam.Controls.Add(lblCamNote);

        pnl.Controls.Add(grpCam);

        // Examples and explanations for the video fields
        SetCue(txtMaxSize, "e.g. 1080");
        SetCue(txtBitrate, "e.g. 8M");
        SetCue(txtMaxFps, "e.g. 30");
        SetCue(txtCrop, "e.g. 1080:1920:0:0");
    }

    private void BuildAudioTab()
    {
        var pnl = NewTabPanel(tabAudio);

        var grpAudio = new GroupBox { Text = "Audio", Location = new Point(6, 6), Size = new Size(560, 115) };
        cbNoAudio = new CheckBox { Text = "No audio", Location = new Point(10, 20), AutoSize = true };
        cbNoAudioPlayback = new CheckBox { Text = "No playback on PC", Location = new Point(180, 20), AutoSize = true };
        cbAudioDup = new CheckBox { Text = "Duplicate audio", Location = new Point(390, 20), AutoSize = true };
        grpAudio.Controls.Add(cbNoAudio);
        grpAudio.Controls.Add(cbNoAudioPlayback);
        grpAudio.Controls.Add(cbAudioDup);

        var lblASource = new Label { Text = "Audio source:", Location = new Point(10, 52), AutoSize = true };
        cmbAudioSource = NewCombo(new[] { "output", "playback", "mic", "mic-unprocessed", "mic-camcorder", "mic-voice-recognition", "mic-voice-communication", "voice-call", "voice-call-uplink", "voice-call-downlink", "voice-performance" }, new Point(100, 49), 190);
        var lblACodec = new Label { Text = "Codec:", Location = new Point(300, 52), AutoSize = true };
        cmbAudioCodec = NewCombo(new[] { "opus", "aac", "flac", "raw" }, new Point(345, 49), 100);
        grpAudio.Controls.Add(lblASource); grpAudio.Controls.Add(cmbAudioSource);
        grpAudio.Controls.Add(lblACodec); grpAudio.Controls.Add(cmbAudioCodec);

        var lblABitrate = new Label { Text = "Audio bitrate:", Location = new Point(10, 82), AutoSize = true };
        txtAudioBitrate = new TextBox { Location = new Point(100, 79), Size = new Size(90, 20) };
        grpAudio.Controls.Add(lblABitrate); grpAudio.Controls.Add(txtAudioBitrate);

        pnl.Controls.Add(grpAudio);

        SetCue(txtAudioBitrate, "e.g. 128K");
    }

    private void BuildWindowTab()
    {
        var pnl = NewTabPanel(tabWindow);

        // --- How it opens ---
        var grpMode = new GroupBox { Text = "How the window opens", Location = new Point(6, 6), Size = new Size(560, 70) };
        rbNormal = new RadioButton { Text = "Normal", Location = new Point(10, 30), Checked = true, AutoSize = true };
        rbFullscreen = new RadioButton { Text = "Fullscreen", Location = new Point(100, 30), AutoSize = true };
        rbBorderless = new RadioButton { Text = "Borderless (for OBS)", Location = new Point(210, 30), AutoSize = true };
        rbReadOnly = new RadioButton { Text = "Read-only (no control)", Location = new Point(370, 30), AutoSize = true };
        grpMode.Controls.Add(rbNormal); grpMode.Controls.Add(rbFullscreen);
        grpMode.Controls.Add(rbBorderless); grpMode.Controls.Add(rbReadOnly);
        pnl.Controls.Add(grpMode);

        // --- Position and title ---
        var grpWindow = new GroupBox { Text = "Position, size and title", Location = new Point(6, 84), Size = new Size(560, 115) };

        var lblWx = new Label { Text = "Position X:", Location = new Point(10, 26), AutoSize = true };
        txtWindowX = new TextBox { Location = new Point(85, 23), Size = new Size(60, 20) };
        var lblWy = new Label { Text = "Y:", Location = new Point(160, 26), AutoSize = true };
        txtWindowY = new TextBox { Location = new Point(180, 23), Size = new Size(60, 20) };
        var lblWw = new Label { Text = "Width:", Location = new Point(260, 26), AutoSize = true };
        txtWindowWidth = new TextBox { Location = new Point(305, 23), Size = new Size(60, 20) };
        var lblWh = new Label { Text = "Height:", Location = new Point(380, 26), AutoSize = true };
        txtWindowHeight = new TextBox { Location = new Point(428, 23), Size = new Size(60, 20) };
        SetCue(txtWindowX, "e.g. 0"); SetCue(txtWindowY, "e.g. 0");
        SetCue(txtWindowWidth, "e.g. 1280"); SetCue(txtWindowHeight, "e.g. 720");
        grpWindow.Controls.Add(lblWx); grpWindow.Controls.Add(txtWindowX);
        grpWindow.Controls.Add(lblWy); grpWindow.Controls.Add(txtWindowY);
        grpWindow.Controls.Add(lblWw); grpWindow.Controls.Add(txtWindowWidth);
        grpWindow.Controls.Add(lblWh); grpWindow.Controls.Add(txtWindowHeight);

        var lblWt = new Label { Text = "Title:", Location = new Point(10, 58), AutoSize = true };
        txtWindowTitle = new TextBox { Location = new Point(85, 55), Size = new Size(240, 20) };
        SetCue(txtWindowTitle, "e.g. Phone (OBS)");
        grpWindow.Controls.Add(lblWt); grpWindow.Controls.Add(txtWindowTitle);

        cbNoWindow = new CheckBox { Text = "No window (--no-window)", Location = new Point(10, 85), AutoSize = true };
        grpWindow.Controls.Add(cbNoWindow);

        pnl.Controls.Add(grpWindow);

        // --- Apps and displays ---
        var grpApps = new GroupBox { Text = "What to show in it", Location = new Point(6, 207), Size = new Size(560, 115) };

        var lblSa = new Label { Text = "Start app:", Location = new Point(10, 26), AutoSize = true };
        txtStartApp = new TextBox { Location = new Point(95, 23), Size = new Size(230, 20) };
        SetCue(txtStartApp, "e.g. org.videolan.vlc");
        grpApps.Controls.Add(lblSa); grpApps.Controls.Add(txtStartApp);

        var lblNd = new Label { Text = "New display:", Location = new Point(10, 56), AutoSize = true };
        txtNewDisplay = new TextBox { Location = new Point(110, 53), Size = new Size(130, 20) };
        SetCue(txtNewDisplay, "e.g. 1920x1080");
        var lblDi = new Label { Text = "or existing display (id):", Location = new Point(260, 56), AutoSize = true };
        txtDisplayId = new TextBox { Location = new Point(410, 53), Size = new Size(60, 20) };
        SetCue(txtDisplayId, "e.g. 0");
        grpApps.Controls.Add(lblNd); grpApps.Controls.Add(txtNewDisplay);
        grpApps.Controls.Add(lblDi); grpApps.Controls.Add(txtDisplayId);

        var lblAnote = new Label { Text = "'New display' and 'existing display' are mutually exclusive: use only one.", Location = new Point(10, 85), AutoSize = true, ForeColor = SystemColors.GrayText };
        grpApps.Controls.Add(lblAnote);

        pnl.Controls.Add(grpApps);
    }

    private void BuildRecordingTab()
    {
        var pnl = NewTabPanel(tabRecording);

        // Recording used to be spread over three tabs: the checkbox on Basic, the format
        // on Window and capture, and the time limit under Advanced/Other.
        var grp = new GroupBox { Text = "Record the session to a file", Location = new Point(6, 6), Size = new Size(560, 160) };

        cbRecord = new CheckBox { Text = "Record this session", Location = new Point(10, 25), AutoSize = true };
        grp.Controls.Add(cbRecord);

        var lblRf = new Label { Text = "Format:", Location = new Point(10, 58), AutoSize = true };
        cmbRecordFormat = NewCombo(new[] { "mp4", "mkv", "m4a", "mka", "opus", "aac", "flac", "wav" }, new Point(75, 55), 100);
        var lblRo = new Label { Text = "Orientation:", Location = new Point(210, 58), AutoSize = true };
        cmbRecordOrientation = NewCombo(new[] { "0", "90", "180", "270" }, new Point(295, 55), 120);
        grp.Controls.Add(lblRf); grp.Controls.Add(cmbRecordFormat);
        grp.Controls.Add(lblRo); grp.Controls.Add(cmbRecordOrientation);

        var lblTl = new Label { Text = "Time limit (s):", Location = new Point(10, 90), AutoSize = true };
        txtTimeLimit = new TextBox { Location = new Point(110, 87), Size = new Size(60, 20) };
        SetCue(txtTimeLimit, "e.g. 600");
        grp.Controls.Add(lblTl); grp.Controls.Add(txtTimeLimit);

        // The button that opens the folder belongs next to the setting that fills it.
        btnRecordings = new Button { Text = "Open Recordings folder", Location = new Point(10, 120), Size = new Size(180, 28) };
        btnRecordings.Click += (s, e) => OpenRecordingsFolder();
        grp.Controls.Add(btnRecordings);

        var lblNote = new Label
        {
            Text = "Files are named with the date and time, next to the .exe.",
            Location = new Point(200, 126),
            AutoSize = true,
            ForeColor = SystemColors.GrayText
        };
        grp.Controls.Add(lblNote);

        pnl.Controls.Add(grp);
    }

    private void BuildOtherTab()
    {
        var pnl = NewTabPanel(tabOther);

        // --- Control and input ---
        var grpControl = new GroupBox { Text = "Control and input", Location = new Point(6, 6), Size = new Size(560, 145) };
        cbShowTouches = new CheckBox { Text = "Show touches", Location = new Point(10, 22), AutoSize = true };
        cbStayAwake = new CheckBox { Text = "Keep screen awake", Location = new Point(150, 22), AutoSize = true };
        cbOtg = new CheckBox { Text = "OTG mode", Location = new Point(330, 22), AutoSize = true };
        grpControl.Controls.Add(cbShowTouches);
        grpControl.Controls.Add(cbStayAwake);
        grpControl.Controls.Add(cbOtg);

        cbTurnScreenOff = new CheckBox { Text = "Turn screen off on start", Location = new Point(10, 48), AutoSize = true };
        cbPowerOffOnClose = new CheckBox { Text = "Turn screen off on close", Location = new Point(220, 48), AutoSize = true };
        grpControl.Controls.Add(cbTurnScreenOff);
        grpControl.Controls.Add(cbPowerOffOnClose);

        cbNoPowerOn = new CheckBox { Text = "Do not power on at start", Location = new Point(10, 74), AutoSize = true };
        cbKeepActive = new CheckBox { Text = "Simulate activity", Location = new Point(220, 74), AutoSize = true };
        grpControl.Controls.Add(cbNoPowerOn);
        grpControl.Controls.Add(cbKeepActive);

        var lblKeyboard = new Label { Text = "Keyboard:", Location = new Point(10, 108), AutoSize = true };
        cmbKeyboard = NewCombo(new[] { "disabled", "sdk", "uhid", "aoa" }, new Point(80, 105), 100);
        var lblMouse = new Label { Text = "Mouse:", Location = new Point(190, 108), AutoSize = true };
        cmbMouse = NewCombo(new[] { "disabled", "sdk", "uhid", "aoa" }, new Point(240, 105), 100);
        var lblGamepad = new Label { Text = "Gamepad:", Location = new Point(355, 108), AutoSize = true };
        cmbGamepad = NewCombo(new[] { "disabled", "uhid", "aoa" }, new Point(420, 105), 100);
        grpControl.Controls.Add(lblKeyboard); grpControl.Controls.Add(cmbKeyboard);
        grpControl.Controls.Add(lblMouse); grpControl.Controls.Add(cmbMouse);
        grpControl.Controls.Add(lblGamepad); grpControl.Controls.Add(cmbGamepad);

        pnl.Controls.Add(grpControl);

        // --- Diagnostics ---
        var grpOther = new GroupBox { Text = "Diagnostics", Location = new Point(6, 159), Size = new Size(560, 120) };
        var lblVerbosity = new Label { Text = "Verbosity:", Location = new Point(10, 22), AutoSize = true };
        cmbVerbosity = NewCombo(new[] { "verbose", "debug", "info", "warn", "error" }, new Point(80, 19), 110);
        cbPrintFps = new CheckBox { Text = "FPS counter", Location = new Point(210, 22), AutoSize = true };
        cbNoClipboardSync = new CheckBox { Text = "No clipboard sync", Location = new Point(330, 22), AutoSize = true };
        grpOther.Controls.Add(lblVerbosity); grpOther.Controls.Add(cmbVerbosity);
        grpOther.Controls.Add(cbPrintFps);
        grpOther.Controls.Add(cbNoClipboardSync);

        cbKillAdbOnClose = new CheckBox { Text = "Kill adb on close", Location = new Point(10, 50), AutoSize = true };
        grpOther.Controls.Add(cbKillAdbOnClose);

        // Asking scrcpy what the phone supports is diagnostics, so it lives with the rest
        // of it instead of competing with Start and Stop for attention.
        var lblTools = new Label { Text = "Ask scrcpy:", Location = new Point(10, 87), AutoSize = true };
        cmbTools = new ComboBox { Location = new Point(85, 84), Size = new Size(345, 23), DropDownStyle = ComboBoxStyle.DropDownList };
        cmbTools.Items.AddRange(new object[] {
            "scrcpy version",
            "List encoders",
            "List cameras",
            "List camera sizes",
            "List displays",
            "List installed apps"
        });
        cmbTools.SelectedIndex = 0;
        btnRunTool = new Button { Text = "Run", Location = new Point(440, 83), Size = new Size(100, 25) };
        btnRunTool.Click += async (s, e) => await Busy(RunTool);
        grpOther.Controls.Add(lblTools); grpOther.Controls.Add(cmbTools); grpOther.Controls.Add(btnRunTool);

        pnl.Controls.Add(grpOther);

        btnClearAdvanced = new Button { Text = "Clear every option", Location = new Point(6, 287), Size = new Size(200, 26) };
        btnClearAdvanced.Click += (s, e) => ClearAdvanced();
        pnl.Controls.Add(btnClearAdvanced);

        lblExtra = new Label { Text = "Extra flags not listed anywhere above (appended as typed):", Location = new Point(6, 321), AutoSize = true };
        pnl.Controls.Add(lblExtra);

        txtExtra = new TextBox { Location = new Point(6, 345), Size = new Size(560, 23) };
        pnl.Controls.Add(txtExtra);

        SetCue(txtExtra, "e.g. --push-target=/sdcard/Download/");
    }

    // Every interactive control gets a tooltip, and every tooltip has to say something the
    // caption does not: one that just repeats the label teaches people to stop reading
    // them. Where a control maps to a scrcpy flag the flag is named at the end, so the
    // interface can be matched against scrcpy's own documentation and against the free
    // flags field. They all live here rather than beside each control: one place to read,
    // and nothing new can be added to a tab without the gap being obvious.
    private void Tip(Control c, string text, string flag)
    {
        toolTip.SetToolTip(c, flag == null ? text : text + "\r\n\r\nscrcpy: " + flag);
    }

    private void Tip(Control c, string text)
    {
        Tip(c, text, null);
    }

    private void SetUpTooltips()
    {
        // --- Connection ---
        Tip(rbUsb, "Uses the phone connected by cable. This is the reliable one: no pairing, "
            + "no latency from the network.", "-d");
        Tip(rbWifi, "Uses a phone already paired over the network, so no cable is needed. "
            + "Pair it first with the button below, with the cable plugged in.", "-e");
        Tip(btnConnectWifi, "Does the whole pairing in one go: puts the phone into TCP mode, finds "
            + "its address on your network, and connects. The cable has to be plugged in for this, "
            + "but not afterwards.");
        Tip(btnLowLatencyPreset, "Fills in bitrate, size and fps on the Video tab with values that "
            + "cope with a weak signal. Nothing hidden: every value it sets is visible and editable "
            + "there, and you can change any of them afterwards.");
        Tip(btnRestartAdb, "Stops and starts the adb server. The thing to try first when the phone "
            + "stops being detected, or shows up as unauthorised after replugging it.");
        Tip(btnStopAdb, "Stops the adb server and leaves it stopped, releasing the phone. Note it "
            + "comes back by itself the moment anything needs it again.");

        // --- Video ---
        Tip(cbNoVideo, "Captures no image at all. For recording sound only, or for controlling the "
            + "phone blind over OTG. With this on, the recording format has to be an audio one.",
            "--no-video");
        Tip(cbNoVideoPlayback, "Still captures the image but does not draw it on the PC. What you "
            + "want when recording to a file and the window would only waste CPU.",
            "--no-video-playback");
        Tip(txtMaxSize, "Limits the maximum width and height of the image in pixels (the other side "
            + "adjusts on its own to keep the ratio).\r\nLower value = smoother but worse looking. "
            + "Empty = no limit.", "-m");
        Tip(txtBitrate, "Video quality and weight: a number followed by K (thousands) or M "
            + "(millions) of bits per second.\r\nDefaults to 8M. For WiFi with a weak signal, "
            + "try 2M.", "-b");
        Tip(txtMaxFps, "Maximum frames per second of the capture. Empty = no limit. Typical values: "
            + "30 or 60. Lowering it is the cheapest way to save bandwidth.", "--max-fps");
        Tip(txtCrop, "Crops the screen that is sent. Format: width:height:x:y in pixels, relative "
            + "to the natural orientation of the phone (usually portrait).", "--crop");
        Tip(cmbVideoCodec, "Codec the phone uses to compress the image. Leave it alone unless you "
            + "have a reason: scrcpy's default (h264) is the most widely supported.", "--video-codec");
        Tip(cmbVideoSource, "What to capture: 'display' is the normal screen. 'camera' uses one of "
            + "the phone cameras instead of the screen, which is what turns it into a webcam "
            + "(requires Android 12+).", "--video-source");
        Tip(cmbDisplayOrientation, "Rotates or flips the image you see. The numbers are degrees of "
            + "clockwise rotation; 'flip' mirrors it. Does not affect a recording — that has its "
            + "own setting on the Recording tab.", "--display-orientation");

        Tip(txtCameraId, "Id of the camera to use. 'Ask scrcpy' on the Control and other tab lists "
            + "them. If you set this, leave 'Facing' alone.", "--camera-id");
        Tip(cmbCameraFacing, "Picks the camera by its position instead of by id: front, back or "
            + "external. Cannot be combined with 'Camera id'.", "--camera-facing");
        Tip(txtCameraSize, "Capture resolution. Cameras only accept certain sizes: use 'Ask scrcpy' "
            + "on the Control and other tab to list the ones yours supports.", "--camera-size");
        Tip(txtCameraFps, "Frames per second the camera captures at. Like the size, only certain "
            + "values are accepted, and 'Ask scrcpy' lists them next to each size.", "--camera-fps");
        Tip(txtCameraAr, "Aspect ratio: 16:9, 4:3, or a number such as 1.6. Applied by cropping "
            + "what is left over, so you lose part of the frame.", "--camera-ar");
        Tip(txtCameraZoom, "Optical or digital zoom level. 1.0 is no zoom. How far it goes depends "
            + "on the lens.", "--camera-zoom");
        Tip(cbCameraHighSpeed, "Enables the phone's high frame rate recording mode. It heavily "
            + "restricts which sizes and fps are accepted, so expect to have to pick from a much "
            + "shorter list.", "--camera-high-speed");
        Tip(cbCameraTorch, "Turns the flash on as a continuous light for as long as the capture "
            + "lasts, not as a flash.", "--camera-torch");

        // --- Audio ---
        Tip(cbNoAudio, "Captures no sound at all. Useful when you only want the picture, or when "
            + "the phone is too old to support audio forwarding (it needs Android 11+).",
            "--no-audio");
        Tip(cbNoAudioPlayback, "Still captures the sound but does not play it on the PC. What you "
            + "want when recording audio to a file and you do not need to hear it live.",
            "--no-audio-playback");
        Tip(cbAudioDup, "Plays the sound on the PC and leaves it coming out of the phone too. "
            + "Without this, capturing the audio takes it away from the phone speaker.",
            "--audio-dup");
        Tip(cmbAudioSource, "Where the sound comes from: 'output' is everything the phone plays "
            + "(the default), 'mic' is the microphone, and the rest are specific recording sources.",
            "--audio-source");
        Tip(cmbAudioCodec, "Audio compression format. Defaults to 'opus'. Use 'aac' if whatever "
            + "you feed the recording into does not understand opus.", "--audio-codec");
        Tip(txtAudioBitrate, "Audio quality: a number followed by K or M. Defaults to 128K, which "
            + "is plenty for speech.", "--audio-bit-rate");

        // --- Window ---
        Tip(rbNormal, "A normal resizable window that you can click into to control the phone.");
        Tip(rbFullscreen, "Opens filling the screen. Press F11 in the scrcpy window to come back "
            + "out of it.", "-f");
        Tip(rbBorderless, "No title bar and always on top, which is what makes it clean to capture "
            + "in OBS: no chrome to crop out and nothing covering it.",
            "--window-borderless --always-on-top");
        Tip(rbReadOnly, "Mirrors the phone without sending it any click or keystroke. Safe for "
            + "showing something without touching it by accident.", "-n");
        string posHelp = "Position and size of the window when it opens, in pixels. Handy to keep "
                       + "it always in the same place and capture it in OBS without moving it every "
                       + "time.";
        Tip(txtWindowX, posHelp, "--window-x");
        Tip(txtWindowY, posHelp, "--window-y");
        Tip(txtWindowWidth, posHelp, "--window-width");
        Tip(txtWindowHeight, posHelp, "--window-height");
        Tip(txtWindowTitle, "Text of the title bar. Helps to tell the window apart when several are "
            + "open, and to select it by title in OBS.", "--window-title");
        Tip(cbNoWindow, "Opens no window at all. Only makes sense together with recording or with "
            + "OTG control: otherwise you will see nothing.", "--no-window");
        Tip(txtStartApp, "Launches that app on the phone when connecting. Takes the package name. "
            + "With a leading '?' it searches by name (e.g. ?VLC). 'Ask scrcpy' can list them.",
            "--start-app");
        Tip(txtNewDisplay, "Creates a new virtual display on the phone instead of mirroring the "
            + "real one, so the phone screen stays free for something else. Format: width x height, "
            + "optionally /dpi (e.g. 1920x1080/240). Empty = default size.", "--new-display");
        Tip(txtDisplayId, "Mirrors a specific display of the phone. 'Ask scrcpy' lists the available "
            + "ids. Cannot be combined with 'New display'.", "--display-id");

        // --- Recording ---
        Tip(cbRecord, "Saves the session to a file named with the date and time, in the Recordings "
            + "folder next to the .exe. The mirror window still works as usual while it records.",
            "-r");
        Tip(cmbRecordFormat, "Format of the recorded file, mp4 by default. The audio-only ones (m4a, "
            + "mka, opus, aac, flac, wav) need video disabled on the Video tab, and aac, flac and "
            + "wav need their codec on the Audio tab ('raw' for wav).", "--record-format");
        Tip(cmbRecordOrientation, "Rotation baked into the recorded file. It does not affect what "
            + "you see on screen, only what ends up saved.", "--record-orientation");
        Tip(txtTimeLimit, "Stops the session automatically after this many seconds, recording or "
            + "not. Handy for fixed-length captures you do not want to sit and watch.",
            "--time-limit");
        Tip(btnRecordings, "Opens the folder the recordings are saved to, next to the .exe. "
            + "It is created the first time you record.");

        // --- Control and other ---
        Tip(cbShowTouches, "Makes the phone draw a circle wherever it is touched, including your "
            + "clicks from the PC. Meant for demos and screencasts. It changes a setting on the "
            + "phone itself, which scrcpy puts back on exit.", "-t");
        Tip(cbStayAwake, "Stops the phone screen turning off while it is plugged in and mirroring. "
            + "Only works over USB.", "-w");
        Tip(cbOtg, "Turns the PC into a keyboard and mouse for the phone over USB, with no mirroring "
            + "at all — there is nothing to see, only to control. Works even without adb debugging.",
            "--otg");
        Tip(cbTurnScreenOff, "Turns the phone screen off while you keep controlling it from the PC. "
            + "Saves battery and keeps whatever you are doing off the phone's own display.", "-S");
        Tip(cbPowerOffOnClose, "Turns the phone screen off when the mirror window closes, instead of "
            + "leaving it lit.", "--power-off-on-close");
        Tip(cbNoPowerOn, "Leaves the phone asleep when connecting. Without this, starting a mirror "
            + "wakes the phone up.", "--no-power-on");
        Tip(cbKeepActive, "Keeps the phone from going idle by pretending there is activity, even "
            + "with the screen off.", "--keep-active");
        Tip(cmbKeyboard, "How key presses reach the phone.\r\n'sdk' is the normal one and what you "
            + "want. 'uhid' pretends to be a physical keyboard, which fixes layout problems but needs "
            + "the phone to accept it. 'aoa' does the same in OTG mode, the only place where it works "
            + "on Windows.", "--keyboard");
        Tip(cmbMouse, "How clicks and mouse movement reach the phone.\r\n'sdk' is the normal one. "
            + "'uhid' pretends to be a physical mouse and gives you a pointer on the phone itself. "
            + "'aoa' does the same in OTG mode, the only place where it works on Windows.", "--mouse");
        Tip(cmbGamepad, "Forwards a controller plugged into the PC to the phone. Requires a "
            + "controller to actually be connected; 'disabled' is the default.", "--gamepad");
        Tip(cmbVerbosity, "How much technical detail scrcpy prints into the log. Raise it to 'debug' "
            + "when something fails and you want to know why. It changes nothing about the image.",
            "-V");
        Tip(cbPrintFps, "Prints the frame rate into the log while running. A way to tell whether a "
            + "stutter is the capture or the network.", "--print-fps");
        Tip(cbNoClipboardSync, "Stops the phone and the PC sharing what you copy. Turn it on if you "
            + "would rather the phone did not see your clipboard.", "--no-clipboard-autosync");
        Tip(cbKillAdbOnClose, "Has scrcpy stop the adb server when the mirror closes. Note this app "
            + "already leaves adb as it found it, so you rarely need this.", "--kill-adb-on-close");
        Tip(cmbTools, "Runs scrcpy just to ask it something and prints the answer in the log. "
            + "Nothing is mirrored and no setting on any tab is used.");
        Tip(btnRunTool, "Asks the phone the question selected on the left and writes the answer to "
            + "the log. The phone has to be connected.");
        Tip(btnClearAdvanced, "Resets every field on every tab except the connection, so nothing is "
            + "left set on a tab you are not looking at.");
        Tip(txtExtra, "Type here any scrcpy flag exactly as you would in a terminal, for anything "
            + "not covered above. Several can be given separated by spaces.\r\n"
            + "Example: --push-target=/sdcard/Download/");

        // --- Outside the tabs ---
        Tip(btnStart, "Launches the mirror with everything set on the tabs. The exact command is "
            + "written to the log, so you can always see what was actually run.");
        Tip(btnStop, "Asks the running scrcpy to close, so a recording is finished properly. If it does "
            + "not answer, pressing it again forces it. Does not touch the adb server.");
        Tip(btnRefresh, "Asks adb which devices are connected and updates the status. Starts the "
            + "adb server if it is not already running.");
        Tip(txtLog, "What this app and scrcpy have to say: the command launched, the devices found, "
            + "answers from 'Ask scrcpy', and any error. Drag the divider above to make it taller.");
    }

    private void ClearAdvanced()
    {
        cbNoVideo.Checked = false; cbNoVideoPlayback.Checked = false;
        txtMaxSize.Text = ""; txtBitrate.Text = ""; txtMaxFps.Text = ""; txtCrop.Text = "";
        cmbVideoCodec.SelectedIndex = 0; cmbVideoSource.SelectedIndex = 0; cmbDisplayOrientation.SelectedIndex = 0;

        cbNoAudio.Checked = false; cbNoAudioPlayback.Checked = false; cbAudioDup.Checked = false;
        cmbAudioSource.SelectedIndex = 0; cmbAudioCodec.SelectedIndex = 0; txtAudioBitrate.Text = "";

        cbOtg.Checked = false; cbTurnScreenOff.Checked = false; cbKeepActive.Checked = false;
        cbPowerOffOnClose.Checked = false; cbNoPowerOn.Checked = false;
        cmbKeyboard.SelectedIndex = 0; cmbMouse.SelectedIndex = 0; cmbGamepad.SelectedIndex = 0;

        txtTimeLimit.Text = ""; cmbVerbosity.SelectedIndex = 0;
        cbPrintFps.Checked = false; cbNoClipboardSync.Checked = false; cbKillAdbOnClose.Checked = false;

        txtWindowX.Text = ""; txtWindowY.Text = ""; txtWindowWidth.Text = ""; txtWindowHeight.Text = "";
        txtWindowTitle.Text = ""; cbNoWindow.Checked = false;
        cmbRecordFormat.SelectedIndex = 0; cmbRecordOrientation.SelectedIndex = 0;
        txtStartApp.Text = ""; txtNewDisplay.Text = ""; txtDisplayId.Text = "";

        txtCameraId.Text = ""; cmbCameraFacing.SelectedIndex = 0; txtCameraSize.Text = "";
        txtCameraFps.Text = ""; txtCameraAr.Text = ""; txtCameraZoom.Text = "";
        cbCameraHighSpeed.Checked = false; cbCameraTorch.Checked = false;

        cbRecord.Checked = false; cbShowTouches.Checked = false; cbStayAwake.Checked = false;
        rbNormal.Checked = true;

        txtExtra.Text = "";
        Log("Every option reset, on all tabs except the connection.");
    }

    private void ApplyLowLatencyPreset()
    {
        txtBitrate.Text = "2M";
        txtMaxSize.Text = "800";
        txtMaxFps.Text = "30";
        tabControl.SelectedTab = tabVideo;
        Log("Low-latency preset applied: bitrate 2M, max size 800, 30 fps (editable on the Video tab).");
    }

    private void Log(string text)
    {
        // What scrcpy and adb answer arrives later, when the window may be gone.
        if (IsDisposed || txtLog.IsDisposed) return;
        // A long session with the FPS counter on writes a line per second: keep the last part.
        if (txtLog.TextLength > 200000) txtLog.Text = txtLog.Text.Substring(txtLog.TextLength - 100000);
        txtLog.AppendText(text.TrimEnd() + Environment.NewLine);
        txtLog.SelectionStart = txtLog.Text.Length;
        txtLog.ScrollToCaret();
    }

    // The slow orders (adb, the questions to scrcpy) run outside the interface thread, one at a
    // time: meanwhile the window answers, and what would get in their way is disabled.
    private async Task Busy(Func<Task> work)
    {
        if (busy) return;
        busy = true;
        SetBusy(true);
        try { await work(); }
        catch (Exception ex) { Log("ERROR: " + ex.Message); }
        finally
        {
            busy = false;
            if (!IsDisposed) SetBusy(false);
        }
    }

    private void SetBusy(bool on)
    {
        foreach (var b in new[] { btnStart, btnRefresh, btnConnectWifi, btnRestartAdb, btnStopAdb, btnRunTool }) b.Enabled = !on;
        UseWaitCursor = on;
    }

    private static Task<string> RunCommand(string exe, string args, int timeoutMs = 15000)
    {
        return Task.Run(() => RunCommandSync(exe, args, timeoutMs));
    }

    // Looks for an executable in the system PATH. Returns null if it is not there.
    private static string FindInPath(string exe)
    {
        string path = Environment.GetEnvironmentVariable("PATH");
        if (string.IsNullOrEmpty(path)) return null;
        foreach (string dir in path.Split(Path.PathSeparator))
        {
            if (string.IsNullOrWhiteSpace(dir)) continue;
            try
            {
                string full = Path.Combine(dir.Trim(), exe);
                if (File.Exists(full)) return full;
            }
            catch { }   // malformed PATH entries: ignored
        }
        return null;
    }

    // Without scrcpy in the PATH, adb returns a "the system cannot find the file
    // specified" that tells the user neither what is missing nor how to install it.
    private bool CheckDependencies()
    {
        bool hasScrcpy = FindInPath("scrcpy.exe") != null;
        bool hasAdb = FindInPath("adb.exe") != null;
        if (hasScrcpy && hasAdb) return true;

        string missing = !hasScrcpy && !hasAdb ? "scrcpy.exe nor adb.exe"
                       : !hasScrcpy ? "scrcpy.exe" : "adb.exe";
        Log("=== Cannot find " + missing + " in the system PATH ===");
        Log("scrcpy is not installed, or its folder is not in the PATH.");
        Log("To install it (adb included):    winget install Genymobile.scrcpy");
        Log("Then close this window, open it again and press 'Refresh'.");
        Log("");
        return false;
    }

    private static string RunCommandSync(string exe, string args, int timeoutMs = 15000)
    {
        try
        {
            var psi = new ProcessStartInfo(exe, args)
            {
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                CreateNoWindow = true,
                // The adb server stays alive as a daemon and holds a handle on the
                // directory it was launched from, so that directory cannot be renamed or
                // moved until it dies. With the cwd in temp, the pin lands out of the way.
                WorkingDirectory = Path.GetTempPath()
            };

            // Both streams are read at the same time, not one after the other: reading
            // stdout to the end while stderr is never drained blocks the child as soon as
            // it fills the pipe buffer (~4 KB) and neither side moves on. It showed up
            // with long outputs such as --list-apps.
            // scrcpy writes in UTF-8; adb passes on what the phone says, UTF-8 too.
            psi.StandardOutputEncoding = Encoding.UTF8;
            psi.StandardErrorEncoding = Encoding.UTF8;

            var output = new StringBuilder();
            using (var p = new Process())
            using (var doneOut = new System.Threading.ManualResetEvent(false))
            using (var doneErr = new System.Threading.ManualResetEvent(false))
            {
                p.StartInfo = psi;
                DataReceivedEventHandler collect = (s, e) =>
                {
                    if (e.Data == null) return;
                    lock (output) output.AppendLine(e.Data);
                };
                p.OutputDataReceived += (s, e) => { if (e.Data == null) doneOut.Set(); else collect(s, e); };
                p.ErrorDataReceived += (s, e) => { if (e.Data == null) doneErr.Set(); else collect(s, e); };

                p.Start();
                p.BeginOutputReadLine();
                p.BeginErrorReadLine();

                if (!p.WaitForExit(timeoutMs))
                {
                    try { p.Kill(); } catch { }
                    lock (output) output.AppendLine("(cancelled: more than " + timeoutMs + " ms without finishing)");
                }
                // Margin for the last lines already in flight to arrive
                doneOut.WaitOne(2000);
                doneErr.WaitOne(2000);
            }
            lock (output) return output.ToString().Trim();
        }
        catch (Exception ex)
        {
            return "ERROR running " + exe + ": " + ex.Message;
        }
    }

    // Recordings live next to the .exe, never in the current directory: the app is
    // portable and the cwd of the child processes is forced to temp.
    private static string RecordingsDir()
    {
        return Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "Recordings");
    }

    // The folder used to be called 'Grabaciones' when the interface was in Spanish.
    // Renaming it keeps the already recorded sessions reachable from the button instead
    // of stranding them in a folder the app no longer looks at.
    private void MigrateLegacyRecordingsFolder()
    {
        string legacy = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "Grabaciones");
        if (!Directory.Exists(legacy) || Directory.Exists(RecordingsDir())) return;
        try
        {
            Directory.Move(legacy, RecordingsDir());
            Log("Renamed the old 'Grabaciones' folder to 'Recordings'.");
        }
        catch (Exception ex)
        {
            Log("Could not rename the old 'Grabaciones' folder to 'Recordings': " + ex.Message);
            Log("The sessions recorded earlier are still there; move them by hand if you want them listed.");
        }
    }

    // One argument as Windows programs read it: in quotes when it has spaces or quotes, with
    // the quotes in it, and the backslashes before them, escaped.
    private static string Quote(string value)
    {
        if (value != "" && value.IndexOfAny(new[] { ' ', '\t', '"' }) < 0) return value;
        string escaped = Regex.Replace(value, "(\\\\*)\"", "$1$1\\\"");
        return "\"" + Regex.Replace(escaped, "(\\\\+)$", "$1$1") + "\"";
    }

    private static string Value(TextBox tb)
    {
        return Quote(tb.Text.Trim());
    }

    private string BuildFlags()
    {
        recordingFile = null;
        var parts = new System.Collections.Generic.List<string>();

        if (rbUsb.Checked) parts.Add("-d");
        else if (rbWifi.Checked) parts.Add("-e");

        if (rbFullscreen.Checked) parts.Add("-f");
        else if (rbBorderless.Checked) parts.Add("--window-borderless --always-on-top");
        else if (rbReadOnly.Checked) parts.Add("-n");

        if (cbShowTouches.Checked) parts.Add("-t");
        if (cbStayAwake.Checked) parts.Add("-w");

        if (cbRecord.Checked)
        {
            string dir = RecordingsDir();
            Directory.CreateDirectory(dir);
            string format = ComboValue(cmbRecordFormat);
            recordingFile = Path.Combine(dir, "scrcpy_" + DateTime.Now.ToString("yyyy-MM-dd_HHmmss") + "." + (format == "" ? "mp4" : format));
            parts.Add("-r " + Quote(recordingFile));
            // Only with a recording: on their own scrcpy refuses the first and ignores the second.
            if (format != "") parts.Add("--record-format=" + format);
            if (ComboValue(cmbRecordOrientation) != "") parts.Add("--record-orientation=" + ComboValue(cmbRecordOrientation));
        }

        // Advanced video
        if (cbNoVideo.Checked) parts.Add("--no-video");
        if (cbNoVideoPlayback.Checked) parts.Add("--no-video-playback");
        if (txtMaxSize.Text.Trim() != "") parts.Add("-m " + Value(txtMaxSize));
        if (txtBitrate.Text.Trim() != "") parts.Add("-b " + Value(txtBitrate));
        if (txtMaxFps.Text.Trim() != "") parts.Add("--max-fps " + Value(txtMaxFps));
        if (ComboValue(cmbVideoCodec) != "") parts.Add("--video-codec=" + ComboValue(cmbVideoCodec));
        if (ComboValue(cmbVideoSource) != "") parts.Add("--video-source=" + ComboValue(cmbVideoSource));
        if (txtCrop.Text.Trim() != "") parts.Add("--crop " + Value(txtCrop));
        if (ComboValue(cmbDisplayOrientation) != "") parts.Add("--display-orientation=" + ComboValue(cmbDisplayOrientation));

        // Advanced audio
        if (cbNoAudio.Checked) parts.Add("--no-audio");
        if (cbNoAudioPlayback.Checked) parts.Add("--no-audio-playback");
        if (cbAudioDup.Checked) parts.Add("--audio-dup");
        if (ComboValue(cmbAudioSource) != "") parts.Add("--audio-source=" + ComboValue(cmbAudioSource));
        if (ComboValue(cmbAudioCodec) != "") parts.Add("--audio-codec=" + ComboValue(cmbAudioCodec));
        if (txtAudioBitrate.Text.Trim() != "") parts.Add("--audio-bit-rate=" + Value(txtAudioBitrate));

        // Advanced control
        if (cbOtg.Checked) parts.Add("--otg");
        if (cbTurnScreenOff.Checked) parts.Add("-S");
        if (cbKeepActive.Checked) parts.Add("--keep-active");
        if (cbPowerOffOnClose.Checked) parts.Add("--power-off-on-close");
        if (cbNoPowerOn.Checked) parts.Add("--no-power-on");
        if (ComboValue(cmbKeyboard) != "") parts.Add("--keyboard=" + ComboValue(cmbKeyboard));
        if (ComboValue(cmbMouse) != "") parts.Add("--mouse=" + ComboValue(cmbMouse));
        if (ComboValue(cmbGamepad) != "") parts.Add("--gamepad=" + ComboValue(cmbGamepad));

        // Other
        if (txtTimeLimit.Text.Trim() != "") parts.Add("--time-limit=" + Value(txtTimeLimit));
        if (ComboValue(cmbVerbosity) != "") parts.Add("-V " + ComboValue(cmbVerbosity));
        if (cbPrintFps.Checked) parts.Add("--print-fps");
        if (cbNoClipboardSync.Checked) parts.Add("--no-clipboard-autosync");
        if (cbKillAdbOnClose.Checked) parts.Add("--kill-adb-on-close");

        // Window
        if (txtWindowX.Text.Trim() != "") parts.Add("--window-x=" + Value(txtWindowX));
        if (txtWindowY.Text.Trim() != "") parts.Add("--window-y=" + Value(txtWindowY));
        if (txtWindowWidth.Text.Trim() != "") parts.Add("--window-width=" + Value(txtWindowWidth));
        if (txtWindowHeight.Text.Trim() != "") parts.Add("--window-height=" + Value(txtWindowHeight));
        if (txtWindowTitle.Text.Trim() != "") parts.Add("--window-title=" + Value(txtWindowTitle));
        if (cbNoWindow.Checked) parts.Add("--no-window");

        // Apps and displays
        if (txtStartApp.Text.Trim() != "") parts.Add("--start-app=" + Value(txtStartApp));
        if (txtNewDisplay.Text.Trim() != "") parts.Add("--new-display=" + Value(txtNewDisplay));
        else if (txtDisplayId.Text.Trim() != "") parts.Add("--display-id=" + Value(txtDisplayId));

        // Camera
        if (txtCameraId.Text.Trim() != "") parts.Add("--camera-id=" + Value(txtCameraId));
        if (ComboValue(cmbCameraFacing) != "") parts.Add("--camera-facing=" + ComboValue(cmbCameraFacing));
        if (txtCameraSize.Text.Trim() != "") parts.Add("--camera-size=" + Value(txtCameraSize));
        if (txtCameraFps.Text.Trim() != "") parts.Add("--camera-fps=" + Value(txtCameraFps));
        if (txtCameraAr.Text.Trim() != "") parts.Add("--camera-ar=" + Value(txtCameraAr));
        if (txtCameraZoom.Text.Trim() != "") parts.Add("--camera-zoom=" + Value(txtCameraZoom));
        if (cbCameraHighSpeed.Checked) parts.Add("--camera-high-speed");
        if (cbCameraTorch.Checked) parts.Add("--camera-torch");

        if (!string.IsNullOrWhiteSpace(txtExtra.Text)) parts.Add(txtExtra.Text.Trim());

        return string.Join(" ", parts);
    }

    private static bool HasText(TextBox tb)
    {
        return tb.Text.Trim() != "";
    }

    // The camera fields do nothing while the video source is still the display, so it is
    // switched automatically instead of leaving the user with flags scrcpy ignores.
    private bool CameraConfigured()
    {
        return HasText(txtCameraId) || ComboValue(cmbCameraFacing) != "" || HasText(txtCameraSize)
            || HasText(txtCameraFps) || HasText(txtCameraAr) || HasText(txtCameraZoom)
            || cbCameraHighSpeed.Checked || cbCameraTorch.Checked;
    }

    // Returns the reason why it cannot be launched, or null if everything is fine.
    private string BlockingReason()
    {
        bool camera = ComboValue(cmbVideoSource) == "camera" || CameraConfigured();
        bool otg = cbOtg.Checked;
        bool recording = cbRecord.Checked;
        bool noPlayback = cbNoVideo.Checked || cbNoVideoPlayback.Checked || cbNoWindow.Checked;
        // Neither shown nor recorded: scrcpy turns the capture off by itself.
        bool noVideo = cbNoVideo.Checked || (noPlayback && !recording);
        bool noAudio = cbNoAudio.Checked || (cbNoAudioPlayback.Checked && !recording);
        string keyboard = ComboValue(cmbKeyboard), mouse = ComboValue(cmbMouse), gamepad = ComboValue(cmbGamepad);
        string displayId = txtDisplayId.Text.Trim();
        string videoCodec = ComboValue(cmbVideoCodec), audioCodec = ComboValue(cmbAudioCodec);

        // The same rules scrcpy checks before starting (validate_args in its app/src/cli.c),
        // said with the names of this window.
        if (HasText(txtNewDisplay) && HasText(txtDisplayId))
            return "'New display' and 'existing display (id)' cannot be used at the same time. "
                 + "Clear one of the two on the 'Window' tab.";
        if (HasText(txtCameraId) && ComboValue(cmbCameraFacing) != "")
            return "'Camera id' and 'Facing' cannot be used at the same time. Clear one of the two "
                 + "in the camera group on the 'Video' tab.";

        if (otg)
        {
            string with = Checked(rbReadOnly, cbRecord, cbShowTouches, cbStayAwake, cbTurnScreenOff, cbPowerOffOnClose);
            if (with != null) return "OTG mode only sends keyboard and mouse, so it cannot be used with '" + with + "'.";
            if (camera) return "OTG mode has no image, so it cannot be used with the camera.";
            if (displayId != "" && displayId != "0") return "OTG mode has no image, so it cannot be used with an existing display.";
            if (keyboard == "sdk" || keyboard == "uhid" || mouse == "sdk" || mouse == "uhid" || gamepad == "uhid")
                return "in OTG mode the keyboard, the mouse and the gamepad can only be 'aoa' or 'disabled'.";
            if (keyboard == "disabled" && mouse == "disabled" && gamepad != "aoa")
                return "in OTG mode with the keyboard, the mouse and the gamepad disabled there is nothing left to do.";
            return null;
        }

        // With the camera scrcpy turns both off, whatever they say.
        if (!camera && (keyboard == "aoa" || mouse == "aoa"))
            return "on Windows, 'aoa' for the keyboard or the mouse only works in OTG mode. 'uhid' does the same without it.";
        if (rbReadOnly.Checked)
        {
            string with = Checked(cbShowTouches, cbStayAwake, cbTurnScreenOff, cbPowerOffOnClose, cbKeepActive);
            if (with == null && HasText(txtStartApp)) with = "Start app";
            if (with != null) return "'Read-only' sends nothing to the phone, so it cannot be used with '" + with + "'.";
            if (noVideo && noAudio) return "with 'Read-only' and neither video nor audio there is nothing left to do.";
        }

        if (camera)
        {
            if (noVideo) return "the camera is chosen as the source, but the video is neither shown nor recorded.";
            if (HasText(txtNewDisplay) || (displayId != "" && displayId != "0"))
                return "the camera and a display cannot be shown at the same time. Clear the display on the 'Window' tab.";
            if (HasText(txtCameraSize) && (HasText(txtMaxSize) || HasText(txtCameraAr)))
                return "the camera 'Size' already sets the resolution: clear 'Max size' and 'Aspect ratio' on the 'Video' tab.";
            if (cbCameraHighSpeed.Checked && !HasText(txtCameraFps))
                return "'High speed' needs the camera 'FPS' to be filled in.";
        }
        else
        {
            if (HasText(txtNewDisplay) && noVideo) return "a new display needs the video to be shown or recorded.";
            if (mouse == "sdk" && noPlayback) return "the 'sdk' mouse needs the image on the PC. Choose 'uhid' or leave it by default.";
        }

        if (cbAudioDup.Checked)
        {
            string source = ComboValue(cmbAudioSource);
            if (noAudio) return "'Duplicate audio' cannot be used without audio.";
            if (source != "playback" && (source != "" || camera))
                return "'Duplicate audio' only works with the 'playback' audio source.";
        }

        if (!recording) return null;
        if (noVideo && noAudio) return "there is neither video nor audio to record.";
        string format = ComboValue(cmbRecordFormat);
        if (format == "") format = "mp4";
        if (format != "mp4" && format != "mkv" && !noVideo)
            return "'" + format + "' only holds audio. Turn on 'No video' on the 'Video' tab, or choose mp4 or mkv.";
        string needs = format == "wav" ? "raw" : format == "opus" || format == "aac" || format == "flac" ? format : null;
        if (needs != null && (audioCodec == "" ? "opus" : audioCodec) != needs)
            return "a '" + format + "' file needs the '" + needs + "' codec. Choose it on the 'Audio' tab.";
        if ((format == "mp4" || format == "m4a") && audioCodec == "raw" && !noAudio)
            return "'" + format + "' cannot hold 'raw' audio. Choose " + (format == "mp4" ? "mkv" : "mka or wav") + " as the recording format.";
        if (format == "mp4" && videoCodec == "vp8" && !noVideo)
            return "'mp4' cannot hold 'vp8' video. Choose mkv as the recording format.";

        return null;
    }

    // The caption of the first of these that is on, or null.
    private static string Checked(params ButtonBase[] options)
    {
        foreach (var o in options)
        {
            var check = o as CheckBox;
            var radio = o as RadioButton;
            if ((check != null && check.Checked) || (radio != null && radio.Checked)) return o.Text;
        }
        return null;
    }

    private void Launch()
    {
        try
        {
            if (!CheckDependencies()) return;
            bool running = Process.GetProcessesByName("scrcpy").Length > 0;
            if (running)
            {
                Log("scrcpy is already running.");
                return;
            }

            string reason = BlockingReason();
            if (reason != null)
            {
                Log("Cannot launch: " + reason);
                return;
            }

            if (CameraConfigured() && ComboValue(cmbVideoSource) != "camera")
            {
                cmbVideoSource.SelectedItem = "camera";
                Log("Camera options are set: video source switched to 'camera'.");
            }

            string flags = BuildFlags();
            Log("Launching: scrcpy " + flags);
            var psi = new ProcessStartInfo("scrcpy", flags)
            {
                UseShellExecute = false,
                // A console of its own without a window: Stop sends Ctrl+C through it.
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                StandardOutputEncoding = Encoding.UTF8,
                StandardErrorEncoding = Encoding.UTF8,
                WorkingDirectory = Path.GetTempPath()
            };
            var p = new Process { StartInfo = psi, EnableRaisingEvents = true };
            DataReceivedEventHandler toLog = (s, e) => { if (e.Data != null) OnUi(() => Log(e.Data)); };
            p.OutputDataReceived += toLog;
            p.ErrorDataReceived += toLog;
            string file = recordingFile;
            // The end is read from the process, not from its output: an adb server started by
            // scrcpy keeps that open for as long as it lives.
            p.Exited += (s, e) => OnUi(() => Ended(p, file));
            session = p;
            p.Start();
            p.BeginOutputReadLine();
            p.BeginErrorReadLine();
            ShowStatus();
        }
        catch (Exception ex)
        {
            session = null;
            Log("ERROR starting scrcpy: " + ex.Message);
        }
    }

    // From another thread to the interface, unless the window is already gone.
    private void OnUi(Action action)
    {
        try { BeginInvoke(action); }
        catch (InvalidOperationException) { }
    }

    private async void Ended(Process p, string file)
    {
        // The last lines may still be on their way.
        await Task.Delay(300);
        int code = p.ExitCode;
        if (session == p) session = null;
        p.Dispose();
        Log(code == 0 ? "scrcpy closed." : code == 2 ? "scrcpy closed: the phone was disconnected." : "scrcpy ended with an error (code " + code + "). What it said is above.");
        if (file != null && File.Exists(file)) Log("Recorded: " + file);
        if (!IsDisposed) ShowStatus();
    }

    private static bool Alive(Process p)
    {
        try { return !p.HasExited; }
        catch { return false; }
    }

    // scrcpy closes by itself when asked, and only then is the recorded file readable: an
    // mp4 cut short has no index. Force is the last resort, and only on a second press.
    private async Task Stop()
    {
        Process target = null;
        bool own = session != null && Alive(session);
        // A handle of its own: Ended lets go of the session's as soon as it finishes.
        if (own)
        {
            try { target = Process.GetProcessById(session.Id); }
            catch (ArgumentException) { return; }   // it has just finished, and Ended says so
        }
        else
        {
            Process[] others = Process.GetProcessesByName("scrcpy");
            if (others.Length == 0)
            {
                Log("scrcpy was not running.");
                ShowStatus();
                return;
            }
            target = others[0];
            if (target.Id != stopAskedFor && MessageBox.Show(this,
                    "The scrcpy that is running was not started from this window. Close it?",
                    "Speculum", MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) return;
        }

        if (target.Id == stopAskedFor)
        {
            stopAskedFor = 0;
            Log("Forcing scrcpy to close...");
            try { target.Kill(); }
            catch (Exception ex) { Log("ERROR closing scrcpy: " + ex.Message); }
        }
        else
        {
            Log("Closing scrcpy...");
            int id = target.Id;
            // Start too: what is launched while this window ignores Ctrl+C would ignore it as well.
            btnStop.Enabled = false;
            btnStart.Enabled = false;
            bool closed = await Task.Run(() => AskToClose(target, own) && target.WaitForExit(10000));
            if (IsDisposed) return;
            if (!closed && Alive(target))
            {
                stopAskedFor = id;
                Log("scrcpy has not closed. Press 'Stop scrcpy' again to force it: a recording in progress would be left unreadable.");
            }
        }
        // Ours says it when it ends.
        if (!own)
        {
            if (!Alive(target)) Log("scrcpy closed.");
            ShowStatus();
        }
    }

    // One started elsewhere may share its console with a terminal, so its window goes first.
    private static bool AskToClose(Process p, bool own)
    {
        try
        {
            if (!own && p.CloseMainWindow()) return true;
            FreeConsole();
            // One that has just started may not have its console ready yet.
            bool attached = AttachConsole((uint)p.Id);
            for (int i = 0; !attached && i < 10 && Alive(p); i++)
            {
                System.Threading.Thread.Sleep(200);
                attached = AttachConsole((uint)p.Id);
            }
            if (!attached) return p.CloseMainWindow();
            try
            {
                // This window is attached to the same console now: without this it would close too.
                SetConsoleCtrlHandler(IntPtr.Zero, true);
                return GenerateConsoleCtrlEvent(0, 0);
            }
            finally
            {
                FreeConsole();
                // The signal arrives on a thread of its own, a little later.
                System.Threading.Thread.Sleep(500);
                SetConsoleCtrlHandler(IntPtr.Zero, false);
            }
        }
        catch { return false; }
    }

    private async Task RestartAdb()
    {
        Log("Restarting the adb server...");
        Log(await RunCommand("adb", "kill-server"));
        Log(await RunCommand("adb", "start-server"));
        await RefreshStatus();
    }

    // On exit, the adb server is only stopped if this session started it and no scrcpy is
    // left using it. If it was already running when the app opened, it is left untouched:
    // it is a shared daemon and not ours.
    private void StopAdbIfWeStartedIt()
    {
        if (adbWasAlreadyRunning) return;
        if (Process.GetProcessesByName("scrcpy").Length > 0) return;
        if (Process.GetProcessesByName("adb").Length == 0) return;
        try { RunCommandSync("adb", "kill-server", 5000); } catch { }
    }

    private async Task StopAdb()
    {
        Log("Stopping the adb server...");
        Log(await RunCommand("adb", "kill-server"));
        Log("adb server stopped. Note: it will restart on its own as soon as any adb or scrcpy action runs (including 'Refresh').");
        ShowStatus();
    }

    // Only local network IPs are of any use: to connect over WiFi the PC has to be able to
    // reach the phone. Mobile data gives public IPs or shared-range ones (100.64.0.0/10,
    // the carrier CGNAT) that cannot be reached from the LAN.
    private static bool IsLocalNetworkIp(string ip)
    {
        string[] o = ip.Split('.');
        if (o.Length != 4) return false;
        int a, b;
        if (!int.TryParse(o[0], out a) || !int.TryParse(o[1], out b)) return false;

        if (a == 10) return true;                          // 10.0.0.0/8
        if (a == 192 && b == 168) return true;             // 192.168.0.0/16
        if (a == 172 && b >= 16 && b <= 31) return true;   // 172.16.0.0/12
        return false;
    }

    // The WiFi interface is not called wlan0 on every phone, so if there is nothing there
    // all of them are checked. The name varies with the modem vendor (rmnet on Qualcomm,
    // ccmni on MediaTek...), so a list of names is not enough: the IP is also required to
    // be a local network one.
    private async Task<string> GetPhoneIp()
    {
        string output = await RunCommand("adb", "-d shell ip -f inet addr show wlan0");
        Match m = Regex.Match(output, @"inet (\d+\.\d+\.\d+\.\d+)/");
        if (m.Success && IsLocalNetworkIp(m.Groups[1].Value))
        {
            Log("Interface wlan0, IP " + m.Groups[1].Value);
            return m.Groups[1].Value;
        }

        Log("wlan0 gives no local network IP; checking the remaining interfaces...");
        output = await RunCommand("adb", "-d shell ip -f inet addr show");

        string rejected = "";
        foreach (Match c in Regex.Matches(output, @"inet (\d+\.\d+\.\d+\.\d+)/\d+([^\r\n]*)"))
        {
            string candidate = c.Groups[1].Value;
            string rest = c.Groups[2].Value.TrimEnd();
            if (candidate.StartsWith("127.")) continue;
            if (!IsLocalNetworkIp(candidate))
            {
                rejected += "\r\n   " + candidate + " (" + rest.Trim() + ")";
                continue;
            }
            Log("Interface found: " + rest.Trim() + ", IP " + candidate);
            return candidate;
        }

        if (rejected != "")
        {
            Log("The phone only has IPs outside the local network, which are no use here:" + rejected);
            Log("Those are usually mobile data. Turn the phone WiFi on and connect it to the");
            Log("same network as this PC before pairing.");
        }
        else
        {
            Log("The phone has no interface with an IP. Check that WiFi is turned on.");
        }
        return null;
    }

    private async Task ConnectWifi()
    {
        Log("Switching the phone to TCP/IP mode (it must be connected over USB)...");
        // -d: the one on the cable, also when another is already connected over WiFi.
        string answer = await RunCommand("adb", "-d tcpip 5555");
        Log(answer);
        if (!answer.Contains("restarting in TCP mode"))
        {
            Log("The phone could not be switched. Check that it is the only one connected over USB");
            Log("and that it accepts debugging from this PC.");
            return;
        }

        await Task.Delay(1500);

        string ip = await GetPhoneIp();
        if (ip == null)
        {
            Log("Could not get the phone IP. Check that it is connected over USB");
            Log("and that its WiFi is on and joined to the same network as this PC.");
            return;
        }
        Log("Phone IP: " + ip);
        answer = await RunCommand("adb", "connect " + ip + ":5555");
        Log(answer);
        // adb ends well even when it cannot connect: only its text says it.
        if (Regex.IsMatch(answer, @"^(already )?connected to ", RegexOptions.Multiline))
        {
            rbWifi.Checked = true;
            Log("Paired. The cable can be unplugged.");
        }
        else
        {
            Log("Could not connect over WiFi, so the connection stays as it was. Check that the phone");
            Log("and this PC are on the same network, and that no VPN is taking that traffic.");
        }
        await RefreshStatus();
    }

    private void OpenRecordingsFolder()
    {
        string dir = RecordingsDir();
        Directory.CreateDirectory(dir);
        Process.Start("explorer.exe", dir);
    }

    private async Task RunTool()
    {
        string args;
        switch (cmbTools.SelectedItem.ToString())
        {
            case "scrcpy version": args = "-v"; break;
            case "List encoders": args = "--list-encoders"; break;
            case "List cameras": args = "--list-cameras"; break;
            case "List camera sizes": args = "--list-camera-sizes"; break;
            case "List displays": args = "--list-displays"; break;
            case "List installed apps": args = "--list-apps"; break;
            default: args = "-v"; break;
        }
        Log("Running: scrcpy " + args);
        Log(await RunCommand("scrcpy", args, 30000));
    }

    private void ShowStatus()
    {
        lblStatus.Text = "scrcpy: " + (Process.GetProcessesByName("scrcpy").Length > 0 ? "RUNNING" : "stopped")
                       + " | adb: " + (Process.GetProcessesByName("adb").Length > 0 ? "up" : "down");
    }

    private async Task RefreshStatus()
    {
        if (!CheckDependencies())
        {
            lblStatus.Text = "scrcpy: NOT INSTALLED — see the log";
            return;
        }
        Log("--- Devices ---");
        Log(await RunCommand("adb", "devices -l"));
        if (!IsDisposed) ShowStatus();
    }

    [STAThread]
    public static void Main()
    {
        Application.EnableVisualStyles();
        Application.SetCompatibleTextRenderingDefault(false);
        Application.Run(new LauncherForm());
    }
}
