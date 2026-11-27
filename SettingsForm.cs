using System.Diagnostics;

namespace CursorParticles;

/// <summary>Settings window (opened from the tray). Every change applies live and is saved right away.</summary>
public sealed class SettingsForm : Form
{
    readonly AppSettings _s;
    readonly Func<string?> _hiddenReason;
    readonly ListBox _apps = new() { IntegralHeight = false, Height = 96, Dock = DockStyle.Fill };
    readonly Label _status = new() { AutoSize = true, ForeColor = Color.DimGray, Margin = new Padding(0, 10, 0, 0) };
    readonly System.Windows.Forms.Timer _statusTimer = new() { Interval = 300 };
    readonly List<Action> _reload = new();

    public SettingsForm(AppSettings settings, Func<string?> hiddenReason, IReadOnlyDictionary<Kind, Bitmap> icons)
    {
        _s = settings;
        _hiddenReason = hiddenReason;

        Text = "Cursor Particles — Cài đặt";
        Font = new Font("Segoe UI", 9.5f);
        AutoScaleMode = AutoScaleMode.Dpi;
        FormBorderStyle = FormBorderStyle.FixedSingle;
        MaximizeBox = false;
        StartPosition = FormStartPosition.CenterScreen;
        AutoSize = true;
        AutoSizeMode = AutoSizeMode.GrowAndShrink;
        BackColor = Color.White;
        Icon = Icon.FromHandle(icons[Kind.Sparkle].GetHicon());

        var grid = new TableLayoutPanel
        {
            ColumnCount = 3, AutoSize = true, Padding = new Padding(18, 12, 18, 14), Dock = DockStyle.Fill,
        };
        grid.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        grid.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 260));
        grid.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 52));
        Controls.Add(grid);

        void Section(string title)
        {
            var l = new Label { Text = title, AutoSize = true, Font = new Font(Font, FontStyle.Bold), Margin = new Padding(0, 12, 0, 4) };
            grid.Controls.Add(l); grid.SetColumnSpan(l, 3);
        }
        void Row(string label, Control c, Control? right = null)
        {
            grid.Controls.Add(new Label { Text = label, AutoSize = true, Anchor = AnchorStyles.Left, Margin = new Padding(0, 6, 12, 6) });
            c.Anchor = AnchorStyles.Left | AnchorStyles.Right;
            grid.Controls.Add(c);
            grid.Controls.Add(right ?? new Label());
        }
        void Full(Control c) { grid.Controls.Add(c); grid.SetColumnSpan(c, 3); }

        // ---- Hiệu ứng ----
        Section("Hiệu ứng");
        var mode = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList };
        foreach (var (_, label) in TrayApp.Modes) mode.Items.Add(label);
        mode.SelectedIndexChanged += (_, _) =>
        {
            var m = TrayApp.Modes[mode.SelectedIndex].mode;
            if (_s.Mode != m) { _s.Mode = m; _s.NotifyChanged(); }
        };
        _reload.Add(() => mode.SelectedIndex = Array.FindIndex(TrayApp.Modes, x => x.mode == _s.Mode));
        Row("Kiểu", mode);

        Slider("Số lượng", 25, 300, () => _s.Density, v => _s.Density = v);
        Slider("Thời gian sống", 30, 300, () => _s.Life, v => _s.Life = v);
        Slider("Tốc độ rơi", 0, 300, () => _s.Gravity, v => _s.Gravity = v);
        Slider("Kích thước", 50, 200, () => _s.Size, v => _s.Size = v);

        var reset = new Button { Text = "Về mặc định", AutoSize = true, Anchor = AnchorStyles.Left };
        reset.Click += (_, _) => { _s.ResetEffects(); _s.NotifyChanged(); Reload(); };
        grid.Controls.Add(new Label()); grid.Controls.Add(reset); grid.Controls.Add(new Label());

        // ---- Tự ẩn ----
        Section("Tự ẩn");
        Check("Ẩn khi có app đang toàn màn hình", () => _s.HideWhenFullscreen, v => _s.HideWhenFullscreen = v);
        Check("Ẩn khi con trỏ bị ẩn (game xoay camera, xem video…)", () => _s.HideWhenCursorHidden, v => _s.HideWhenCursorHidden = v);

        var appsLabel = new Label { Text = "Luôn ẩn khi đang dùng các app này:", AutoSize = true, Margin = new Padding(0, 8, 0, 4) };
        Full(appsLabel);
        Full(_apps);

        var buttons = new FlowLayoutPanel { AutoSize = true, Margin = new Padding(0, 6, 0, 0), WrapContents = false };
        var addRunning = new Button { Text = "Thêm app đang mở…", AutoSize = true };
        addRunning.Click += (_, _) => RunningAppsMenu().Show(addRunning, new Point(0, addRunning.Height));
        var addFile = new Button { Text = "Chọn file .exe…", AutoSize = true };
        addFile.Click += (_, _) =>
        {
            using var dlg = new OpenFileDialog { Filter = "Ứng dụng (*.exe)|*.exe", Title = "Chọn app để ẩn hiệu ứng" };
            if (dlg.ShowDialog(this) == DialogResult.OK) AddApp(Path.GetFileName(dlg.FileName));
        };
        var remove = new Button { Text = "Xóa", AutoSize = true };
        remove.Click += (_, _) =>
        {
            if (_apps.SelectedItem is string a) { _s.ExcludedApps.Remove(a); _s.NotifyChanged(); Reload(); }
        };
        buttons.Controls.AddRange(new Control[] { addRunning, addFile, remove });
        Full(buttons);

        Full(_status);

        _statusTimer.Tick += (_, _) => UpdateStatus();
        _statusTimer.Start();
        Reload();
        UpdateStatus();
    }

    void Slider(string label, int min, int max, Func<float> get, Action<float> set)
    {
        var tb = new TrackBar { Minimum = min, Maximum = max, TickFrequency = 25, SmallChange = 5, LargeChange = 25, AutoSize = false, Height = 32 };
        var val = new Label { AutoSize = true, Anchor = AnchorStyles.Left, ForeColor = Color.DimGray };
        tb.ValueChanged += (_, _) =>
        {
            val.Text = $"{tb.Value / 100f:0.00}×";
            float v = tb.Value / 100f;
            if (Math.Abs(get() - v) > 0.001f) { set(v); _s.NotifyChanged(); }
        };
        _reload.Add(() => tb.Value = Math.Clamp((int)MathF.Round(get() * 100), min, max));
        var grid = (TableLayoutPanel)Controls[0];
        grid.Controls.Add(new Label { Text = label, AutoSize = true, Anchor = AnchorStyles.Left, Margin = new Padding(0, 6, 12, 6) });
        tb.Anchor = AnchorStyles.Left | AnchorStyles.Right;
        grid.Controls.Add(tb);
        grid.Controls.Add(val);
    }

    void Check(string text, Func<bool> get, Action<bool> set)
    {
        var cb = new CheckBox { Text = text, AutoSize = true, Margin = new Padding(0, 3, 0, 3) };
        cb.CheckedChanged += (_, _) => { if (get() != cb.Checked) { set(cb.Checked); _s.NotifyChanged(); } };
        _reload.Add(() => cb.Checked = get());
        var grid = (TableLayoutPanel)Controls[0];
        grid.Controls.Add(cb); grid.SetColumnSpan(cb, 3);
    }

    void Reload()
    {
        foreach (var r in _reload) r();
        _apps.Items.Clear();
        foreach (var a in _s.ExcludedApps) _apps.Items.Add(a);
    }

    void AddApp(string exe)
    {
        if (_s.IsExcluded(exe)) return;
        _s.ExcludedApps.Add(exe);
        _s.NotifyChanged();
        Reload();
    }

    /// <summary>Apps that currently have a window, e.g. "Client-Win64-Shipping.exe — Wuthering Waves".</summary>
    ContextMenuStrip RunningAppsMenu()
    {
        var menu = new ContextMenuStrip();
        int self = Environment.ProcessId;
        var apps = Process.GetProcesses()
            .Where(p => { try { return p.Id != self && p.MainWindowHandle != IntPtr.Zero && p.MainWindowTitle.Length > 0; } catch { return false; } })
            .GroupBy(p => p.ProcessName + ".exe", StringComparer.OrdinalIgnoreCase)
            .Select(g => (exe: g.Key, title: g.First().MainWindowTitle))
            .OrderBy(a => a.exe, StringComparer.OrdinalIgnoreCase);
        foreach (var (exe, title) in apps)
        {
            var t = title.Length > 45 ? title[..45] + "…" : title;
            var item = new ToolStripMenuItem($"{exe}   —   {t}") { Enabled = !_s.IsExcluded(exe) };
            item.Click += (_, _) => AddApp(exe);
            menu.Items.Add(item);
        }
        if (menu.Items.Count == 0) menu.Items.Add(new ToolStripMenuItem("(không có app nào)") { Enabled = false });
        return menu;
    }

    void UpdateStatus()
    {
        var r = _hiddenReason();
        _status.Text = r == null ? "● Đang hiện hiệu ứng" : "○ Đang ẩn vì " + r;
    }

    protected override void OnFormClosed(FormClosedEventArgs e)
    {
        _statusTimer.Dispose();
        base.OnFormClosed(e);
    }
}
