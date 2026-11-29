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

    public SettingsForm(AppSettings settings, Func<string?> hiddenReason, Renderer renderer)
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
        using (var ic = renderer.TextBitmap("✨", 32, Color.White)) Icon = Icon.FromHandle(ic.GetHicon());

        var grid = new TableLayoutPanel
        {
            ColumnCount = 3, AutoSize = true, Padding = new Padding(18, 12, 18, 14), Dock = DockStyle.Fill,
        };
        grid.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        grid.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 300));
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
        var anim = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList };
        foreach (var (_, label, sample) in TrayApp.Anims) anim.Items.Add($"{label}  ({sample})");
        anim.SelectedIndexChanged += (_, _) =>
        {
            var a = TrayApp.Anims[anim.SelectedIndex].anim;
            if (_s.Animation != a) { _s.Animation = a; _s.NotifyChanged(); Reload(); }
        };
        _reload.Add(() => anim.SelectedIndex = Array.FindIndex(TrayApp.Anims, x => x.anim == _s.Animation));
        Row("Chuyển động", anim);

        // Particle content: free text, applied after a short pause in typing.
        var content = new TextBox { Font = new Font("Segoe UI Emoji", 11f) };
        var typing = new System.Windows.Forms.Timer { Interval = 350 };
        typing.Tick += (_, _) =>
        {
            typing.Stop();
            if (content.Text.Trim().Length > 0 && content.Text != _s.Content) { _s.Content = content.Text; _s.NotifyChanged(); }
        };
        content.TextChanged += (_, _) => { typing.Stop(); typing.Start(); };
        Disposed += (_, _) => typing.Dispose();
        _reload.Add(() => { if (content.Text != _s.Content) content.Text = _s.Content; });

        var color = new Button { Width = 34, Height = 26, FlatStyle = FlatStyle.Flat, Anchor = AnchorStyles.Left };
        color.FlatAppearance.BorderColor = Color.Silver;
        var tip = new ToolTip();
        tip.SetToolTip(color, "Màu chữ (emoji giữ màu riêng)");
        color.Click += (_, _) =>
        {
            using var dlg = new ColorDialog { Color = _s.Color, FullOpen = true };
            if (dlg.ShowDialog(this) == DialogResult.OK) { _s.Color = dlg.Color; _s.NotifyChanged(); Reload(); }
        };
        _reload.Add(() => color.BackColor = _s.Color);
        // Emoji/text rows and glow rows swap places depending on the motion. A TableLayoutPanel skips hidden
        // cells and shifts the rest, so always hide/show whole rows (all 3 cells).
        int emojiStart = grid.Controls.Count;
        Row("Particle", content, color);

        var hint = new Label
        {
            Text = "Gõ emoji hoặc chữ, cách nhau bằng dấu cách (Win + . mở bảng emoji). Ô màu bên phải là màu chữ.",
            AutoSize = true, MaximumSize = new Size(300, 0), ForeColor = Color.Gray, Margin = new Padding(0, 0, 0, 4),
        };
        grid.Controls.Add(new Label()); grid.Controls.Add(hint); grid.Controls.Add(new Label());

        // Preset chips: click to add/remove one emoji.
        var chips = new FlowLayoutPanel { AutoSize = true, WrapContents = true, MaximumSize = new Size(300, 0), Margin = new Padding(0, 0, 0, 4) };
        foreach (var p in TrayApp.Presets)
        {
            var b = new Button { Image = renderer.TextBitmap(p, 22, Color.White), Size = new Size(34, 30), FlatStyle = FlatStyle.Flat, Margin = new Padding(0, 0, 4, 4) };
            b.FlatAppearance.BorderColor = Color.Gainsboro;
            tip.SetToolTip(b, "Thêm / bỏ " + p);
            b.Click += (_, _) =>
            {
                var tokens = Content.Tokenize(_s.Content);
                if (!tokens.Remove(p)) tokens.Add(p);
                if (tokens.Count == 0) return;   // keep at least one
                _s.Content = string.Join(" ", tokens);
                _s.NotifyChanged();
                Reload();
            };
            _reload.Add(() => b.BackColor = Content.Tokenize(_s.Content).Contains(p) ? Color.FromArgb(225, 236, 252) : Color.White);
            chips.Controls.Add(b);
        }
        grid.Controls.Add(new Label()); grid.Controls.Add(chips); grid.Controls.Add(new Label());
        var emojiRows = grid.Controls.Cast<Control>().Skip(emojiStart).ToList();

        // Glow motes: pick a light color instead of emoji/text.
        var glowChips = new FlowLayoutPanel { AutoSize = true, WrapContents = true, MaximumSize = new Size(300, 0), Margin = new Padding(0, 2, 0, 4) };
        foreach (var (name, gc) in TrayApp.GlowColors)
        {
            var b = new Button { Image = renderer.GlowBitmap(26, gc), Size = new Size(38, 34), FlatStyle = FlatStyle.Flat, Margin = new Padding(0, 0, 4, 4), BackColor = Color.FromArgb(28, 28, 34) };
            b.FlatAppearance.BorderColor = Color.Gainsboro;
            tip.SetToolTip(b, name);
            b.Click += (_, _) => { _s.Glow = gc; _s.NotifyChanged(); Reload(); };
            _reload.Add(() => { b.FlatAppearance.BorderColor = gc.ToArgb() == _s.Glow.ToArgb() ? Color.DodgerBlue : Color.Gainsboro; b.FlatAppearance.BorderSize = gc.ToArgb() == _s.Glow.ToArgb() ? 2 : 1; });
            glowChips.Controls.Add(b);
        }
        var glowCustom = new Button { Text = "Khác…", AutoSize = true, Height = 34, Margin = new Padding(0, 0, 4, 4) };
        glowCustom.Click += (_, _) =>
        {
            using var dlg = new ColorDialog { Color = _s.Glow, FullOpen = true };
            if (dlg.ShowDialog(this) == DialogResult.OK) { _s.Glow = dlg.Color; _s.NotifyChanged(); Reload(); }
        };
        glowChips.Controls.Add(glowCustom);
        var glowLabel = new Label { Text = "Màu đốm sáng", AutoSize = true, Anchor = AnchorStyles.Left, Margin = new Padding(0, 6, 12, 6) };
        int glowStart = grid.Controls.Count;
        grid.Controls.Add(glowLabel); grid.Controls.Add(glowChips); grid.Controls.Add(new Label());
        var glowRows = grid.Controls.Cast<Control>().Skip(glowStart).ToList();

        // Show only what matters for the chosen motion.
        _reload.Add(() =>
        {
            bool glow = _s.Animation == Anim.Glow;
            foreach (var c in emojiRows) c.Visible = !glow;
            foreach (var c in glowRows) c.Visible = glow;
        });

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
