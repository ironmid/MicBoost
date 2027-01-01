namespace MicBoost;

sealed class MainForm : Form
{
    const int MaxGainDb = 30;

    readonly Settings settings = Settings.Load();
    readonly ComboBox inputs = NewCombo(), outputs = NewCombo(), noise = NewCombo();
    readonly TrackBar gain = new() { Minimum = 0, Maximum = MaxGainDb, TickFrequency = 3, Dock = DockStyle.Fill, AccessibleName = "Kazanç" };
    readonly Label gainLabel = NewLabel("");
    readonly Meter inputMeter = new() { AccessibleName = "Gelen seviye" }, outputMeter = new() { AccessibleName = "Giden seviye" };
    readonly Label status = new() { Dock = DockStyle.Fill, AutoSize = false, Height = 44, TextAlign = ContentAlignment.MiddleLeft };
    readonly Button toggle = new() { AutoSize = true, MinimumSize = new(110, 32), Anchor = AnchorStyles.Right };
    readonly Button refresh = new() { Text = "Aygıtları yenile", AutoSize = true, MinimumSize = new(110, 32), Anchor = AnchorStyles.Left };
    readonly NotifyIcon tray = new() { Text = "MicBoost", Visible = true };
    readonly System.Windows.Forms.Timer timer = new() { Interval = 50 };

    Engine? engine;
    bool wanted = true, loading, exiting, startHidden, explainedTray;
    long retryAt, nextScan;

    public MainForm(bool startHidden, WaitHandle showRequest)
    {
        this.startHidden = startHidden;
        Icon = Icon.ExtractAssociatedIcon(Environment.ProcessPath!);
        tray.Icon = Icon;
        Text = "MicBoost";
        AutoScaleMode = AutoScaleMode.Font;
        Font = new Font("Segoe UI", 10);
        FormBorderStyle = FormBorderStyle.FixedSingle;
        MaximizeBox = false;
        StartPosition = FormStartPosition.CenterScreen;
        ClientSize = new(520, 395);

        var grid = new TableLayoutPanel { Dock = DockStyle.Fill, Padding = new(16), ColumnCount = 2 };
        grid.ColumnStyles.Add(new(SizeType.AutoSize));
        grid.ColumnStyles.Add(new(SizeType.Percent, 100));
        AddRow(grid, NewLabel("Mikrofon"), inputs);
        AddRow(grid, NewLabel("Çıkış"), outputs);
        AddRow(grid, NewLabel("Gürültü engelleme"), noise);
        AddRow(grid, gainLabel, gain);
        AddRow(grid, NewLabel("Gelen"), inputMeter);
        AddRow(grid, NewLabel("Giden"), outputMeter);
        grid.Controls.Add(status);
        grid.SetColumnSpan(status, 2);
        AddRow(grid, refresh, toggle);
        Controls.Add(grid);
        MainMenuStrip = NewSettingsMenu();
        Controls.Add(MainMenuStrip);

        var menu = new ContextMenuStrip();
        menu.Items.Add("Göster", null, (_, _) => Restore());
        menu.Items.Add("Çıkış", null, (_, _) => Exit());
        tray.ContextMenuStrip = menu;
        tray.DoubleClick += (_, _) => Restore();

        gain.Value = Math.Clamp(settings.GainDb, 0, MaxGainDb);
        ShowGain();
        gain.ValueChanged += (_, _) =>
        {
            settings.GainDb = gain.Value;
            ShowGain();
            if (engine != null) engine.GainDb = gain.Value;
        };
        noise.Items.AddRange(["Kapalı", "Standart", "Güçlü (konuşmazken tam sessiz)"]);
        noise.SelectedIndex = Math.Clamp((int)settings.Noise, 0, noise.Items.Count - 1);
        noise.SelectedIndexChanged += (_, _) =>
        {
            settings.Noise = (NoiseMode)noise.SelectedIndex;
            Restart();
        };
        inputs.SelectedIndexChanged += (_, _) => DeviceChanged();
        outputs.SelectedIndexChanged += (_, _) => DeviceChanged();
        refresh.Click += (_, _) => { LoadDevices(); Restart(); };
        toggle.Click += (_, _) => { wanted = !wanted; Restart(); };
        timer.Tick += (_, _) =>
        {
            if (showRequest.WaitOne(0)) Restore();
            Tick();
        };

        LoadDevices();
        Restart();
        timer.Start();
    }

    MenuStrip NewSettingsMenu()
    {
        var autostart = new ToolStripMenuItem("Windows ile başlat (gizli)") { CheckOnClick = true, Checked = Autostart.Enabled };
        autostart.CheckedChanged += (_, _) => Autostart.Enabled = autostart.Checked;
        var closeToTray = new ToolStripMenuItem("Kapatınca gizli simgelere küçült") { CheckOnClick = true, Checked = settings.CloseToTray };
        closeToTray.CheckedChanged += (_, _) => settings.CloseToTray = closeToTray.Checked;

        var root = new ToolStripMenuItem("&Ayarlar");
        root.DropDownItems.AddRange([autostart, closeToTray, new ToolStripSeparator(), new ToolStripMenuItem("Çıkış", null, (_, _) => Exit())]);
        var strip = new MenuStrip();
        strip.Items.Add(root);
        return strip;
    }

    void Exit()
    {
        exiting = true;
        Close();
    }

    void LoadDevices()
    {
        loading = true;
        Fill(inputs, DataFlow.Capture, settings.InputId, name => name.Contains("Razer"));
        // The endpoint prefix is localized ("CABLE Input", "Hoparlör"), the driver name is not.
        Fill(outputs, DataFlow.Render, settings.OutputId, name => name.Contains("VB-Audio Virtual Cable") && !name.Contains("In 16", StringComparison.OrdinalIgnoreCase));
        loading = false;
    }

    // Only a saved or a virtual-cable output is preselected: a real speaker would play the mic aloud.
    static void Fill(ComboBox combo, DataFlow flow, string? savedId, Predicate<string> preferred)
    {
        var devices = Devices.List(flow);
        combo.Items.Clear();
        combo.Items.AddRange([.. devices]);
        combo.SelectedItem = devices.Find(d => d.Id == savedId)
            ?? devices.Find(d => preferred(d.Name));
    }

    void DeviceChanged()
    {
        if (loading) return;
        settings.InputId = (inputs.SelectedItem as AudioDevice)?.Id;
        settings.OutputId = (outputs.SelectedItem as AudioDevice)?.Id;
        Restart();
    }

    void Restart()
    {
        engine?.Dispose();
        engine = null;
        inputMeter.Level = outputMeter.Level = 0;
        toggle.Text = wanted ? "Durdur" : "Başlat";

        if (!wanted)
            status.Text = "Durduruldu. Bu çıkışı kullanan uygulamalara ses gitmiyor.";
        else if (inputs.SelectedItem is not AudioDevice input)
            status.Text = "Mikrofon seç.";
        else if (outputs.SelectedItem is not AudioDevice output)
            status.Text = "Sanal kablo bulunamadı. VB-CABLE kur, sonra \"Aygıtları yenile\"ye bas.";
        else
        {
            engine = new Engine(input.Id, output.Id, gain.Value, settings.Noise);
            status.Text = "Başlatılıyor…";
        }
    }

    void Tick()
    {
        if (engine == null)
        {
            // At logon the audio devices can appear after the app does.
            if (!wanted || inputs.DroppedDown || outputs.DroppedDown || Environment.TickCount64 < nextScan) return;
            nextScan = Environment.TickCount64 + 3000;
            LoadDevices();
            if (inputs.SelectedItem != null && outputs.SelectedItem != null) Restart();
            return;
        }
        if (engine.Faulted)
        {
            if (retryAt == 0)
            {
                retryAt = Environment.TickCount64 + 2000;
                inputMeter.Level = outputMeter.Level = 0;
                status.Text = $"Ses aygıtı açılamadı, yeniden deneniyor: {engine.Error?.Message}";
            }
            else if (Environment.TickCount64 >= retryAt)
            {
                retryAt = 0;
                Restart();
            }
            return;
        }
        retryAt = 0;
        float incoming = engine.TakeInputPeak();
        inputMeter.Level = incoming;
        outputMeter.Level = engine.TakeOutputPeak();
        if (incoming > 0)
            status.Text = engine.RawCapture ? "Çalışıyor. Windows ses efektleri atlanıyor." : "Çalışıyor. Sürücü ham modu desteklemiyor.";
    }

    void ShowGain() => gainLabel.Text = $"Kazanç +{gain.Value} dB";

    protected override void SetVisibleCore(bool value)
    {
        if (startHidden && value)
        {
            CreateHandle();
            value = false;
        }
        base.SetVisibleCore(value);
    }

    void Restore()
    {
        startHidden = false;
        Show();
        WindowState = FormWindowState.Normal;
        Activate();
    }

    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        settings.Save();
        if (e.CloseReason == CloseReason.UserClosing && settings.CloseToTray && !exiting)
        {
            e.Cancel = true;
            Hide();
            if (!explainedTray)
                tray.ShowBalloonTip(3000, "MicBoost çalışmaya devam ediyor", "Kapatmak için simgeye sağ tıkla.", ToolTipIcon.Info);
            explainedTray = true;
            return;
        }
        timer.Stop();
        engine?.Dispose();
        tray.Dispose();
        base.OnFormClosing(e);
    }

    static ComboBox NewCombo() => new() { DropDownStyle = ComboBoxStyle.DropDownList, Dock = DockStyle.Fill, Margin = new(3, 5, 3, 5) };

    static Label NewLabel(string text) => new() { Text = text, AutoSize = true, MinimumSize = new(115, 0), Anchor = AnchorStyles.Left };

    static void AddRow(TableLayoutPanel grid, Control left, Control right)
    {
        grid.Controls.Add(left);
        grid.Controls.Add(right);
    }
}

/// Peak meter over -60..0 dBFS with a slow fall.
sealed class Meter : Control
{
    const float FloorDb = -60;
    float shown = FloorDb;

    public Meter()
    {
        DoubleBuffered = true;
        Dock = DockStyle.Fill;
        Height = 22;
        Margin = new(3, 5, 3, 5);
    }

    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    public float Level
    {
        set
        {
            float db = value > 0 ? Math.Max(FloorDb, 20 * MathF.Log10(value)) : FloorDb;
            shown = Math.Max(db, shown - 2);
            Invalidate();
        }
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        e.Graphics.Clear(SystemColors.ControlDark);
        int width = (int)(Width * (shown - FloorDb) / -FloorDb);
        e.Graphics.FillRectangle(shown > -6 ? Brushes.Orange : Brushes.MediumSeaGreen, 0, 0, width, Height);
        TextRenderer.DrawText(e.Graphics, shown <= FloorDb ? "sessiz" : $"{shown:0} dB", Font, ClientRectangle,
            SystemColors.ControlText, TextFormatFlags.Right | TextFormatFlags.VerticalCenter);
    }
}
