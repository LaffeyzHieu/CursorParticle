using System.Diagnostics;

namespace CursorParticles;

/// <summary>
/// The invisible window the particles live in. It is layered (per-pixel alpha), click-through,
/// topmost and never activates. Instead of covering the whole screen it is resized every frame
/// to just the box around the particles, so each frame only pushes a small bitmap.
/// </summary>
public sealed class OverlayWindow : NativeWindow, IDisposable
{
    public readonly ParticleSystem Particles = new();
    public readonly Renderer Renderer = new();
    public readonly AppSettings Settings;
    public bool Enabled = true;

    /// <summary>Why the trail is hidden right now (null = showing). Read by the settings window.</summary>
    public string? HiddenReason { get; private set; }

    readonly System.Windows.Forms.Timer _timer = new() { Interval = 15 };
    readonly Stopwatch _clock = Stopwatch.StartNew();
    double _last;
    Native.POINT _lastCursor;
    bool _shown;

    public long Frames;            // for the selftest
    public double LastFrameMs;

    public OverlayWindow(AppSettings? settings = null)
    {
        Settings = settings ?? new AppSettings();
        CreateHandle(new CreateParams
        {
            Caption = "CursorParticles",
            Style = Native.WS_POPUP,
            ExStyle = Native.WS_EX_LAYERED | Native.WS_EX_TRANSPARENT | Native.WS_EX_TOPMOST
                    | Native.WS_EX_TOOLWINDOW | Native.WS_EX_NOACTIVATE,
            Width = 1, Height = 1,
        });
        Native.GetCursorPos(out _lastCursor);
        _last = _clock.Elapsed.TotalSeconds;
        _timer.Tick += (_, _) => Tick();
        ApplySettings();
        Settings.Changed += ApplySettings;
    }

    void ApplySettings()
    {
        Particles.Anim = Settings.Animation;
        Renderer.SetContent(Settings.Tokens, Settings.Color);           // no-op if unchanged
        Renderer.SetGlowColor(Settings.Glow);
        Particles.SetContent(Renderer.Tokens, Renderer.Aspects);
        Particles.Density = Settings.Density;
        Particles.LifeScale = Settings.Life;
        Particles.GravityScale = Settings.Gravity;
        Particles.SizeScale = Settings.Size;
    }

    public void Start() => _timer.Start();

    void Tick()
    {
        double now = _clock.Elapsed.TotalSeconds;
        float dt = (float)Math.Clamp(now - _last, 0.001, 0.05);
        _last = now;

        Native.GetCursorPos(out var c);
        HiddenReason = Enabled ? HideGate.Check(Settings) : "đang tạm tắt";
        if (HiddenReason != null)
        {
            // e.g. a game hid the cursor to turn the camera: drop the trail right away.
            Particles.Items.Clear();
        }
        else if (c.X != _lastCursor.X || c.Y != _lastCursor.Y)
            Particles.Move(_lastCursor.X, _lastCursor.Y, c.X, c.Y, dt);
        _lastCursor = c;

        Particles.Update(dt);
        Present();
    }

    /// <summary>Draws the current particles and pushes them to the screen (or hides when there are none).</summary>
    public bool Present()
    {
        if (Particles.Items.Count == 0)
        {
            if (_shown) { Native.ShowWindow(Handle, Native.SW_HIDE); _shown = false; }
            return true;
        }
        var t0 = Stopwatch.GetTimestamp();
        var b = Particles.Bounds();
        // A huge box (particles left behind on another monitor) is fine, just cap it.
        b.Width = Math.Min(b.Width, 8192); b.Height = Math.Min(b.Height, 8192);
        Renderer.Render(Particles, b.X, b.Y, b.Width, b.Height);

        var dst = new Native.POINT { X = b.X, Y = b.Y };
        var size = new Native.SIZE { Cx = b.Width, Cy = b.Height };
        var src = new Native.POINT();
        var blend = new Native.BLENDFUNCTION { SourceConstantAlpha = 255, AlphaFormat = 1 /* AC_SRC_ALPHA */ };
        bool ok = Native.UpdateLayeredWindow(Handle, IntPtr.Zero, ref dst, ref size, Renderer.MemDC, ref src, 0, ref blend, Native.ULW_ALPHA);
        if (!_shown)
        {
            Native.ShowWindow(Handle, Native.SW_SHOWNOACTIVATE);
            // Something else may have gone topmost after us (e.g. taskbar); get back on top.
            Native.SetWindowPos(Handle, Native.HWND_TOPMOST, 0, 0, 0, 0, Native.SWP_NOMOVE | Native.SWP_NOSIZE | Native.SWP_NOACTIVATE);
            _shown = true;
        }
        Frames++;
        LastFrameMs = Stopwatch.GetElapsedTime(t0).TotalMilliseconds;
        return ok;
    }

    public void Dispose()
    {
        Settings.Changed -= ApplySettings;
        _timer.Dispose();
        DestroyHandle();
        Renderer.Dispose();
    }
}

/// <summary>Tray icon + menu. Like a Service with a notification on Android: no main window.</summary>
public sealed class TrayApp : ApplicationContext
{
    readonly AppSettings _settings = AppSettings.Load();
    readonly OverlayWindow _overlay;
    readonly NotifyIcon _tray = new();
    readonly Dictionary<Anim, ToolStripMenuItem> _animItems = new();
    readonly ToolStripMenuItem _content = new("Particle");
    readonly ToolStripMenuItem _glowMenu = new("Màu đốm sáng");
    readonly ToolStripMenuItem _pause = new("Tạm tắt") { CheckOnClick = true };
    SettingsForm? _form;
    string? _iconFor;

    public static readonly (Anim anim, string label, string sample)[] Anims =
    {
        (Anim.Rise, "Bay lên", "như lửa"), (Anim.Twinkle, "Lấp lánh", "bắn ra rồi nhấp nháy"),
        (Anim.Fall, "Rơi và xoay", "như ngôi sao"), (Anim.Comet, "Văng ra", "như sao chổi"),
        (Anim.Glow, "Đốm sáng", "lập lòe như đom đóm"),
    };

    /// <summary>Glow colors offered in the menu and settings window.</summary>
    public static readonly (string name, Color color)[] GlowColors =
    {
        ("Xanh vàng", Color.FromArgb(0xCC, 0xFF, 0x66)), ("Vàng ấm", Color.FromArgb(0xFF, 0xC8, 0x4A)),
        ("Lam ngọc", Color.FromArgb(0x5C, 0xE6, 0xFF)), ("Tím", Color.FromArgb(0xB4, 0x7C, 0xFF)),
        ("Hồng", Color.FromArgb(0xFF, 0x7A, 0xC8)), ("Trắng", Color.FromArgb(0xF2, 0xF6, 0xFF)),
    };

    /// <summary>One-click particle choices (also shown as buttons in the settings window).</summary>
    public static readonly string[] Presets = { "🔥", "✨", "⭐", "☄️", "💖", "🌸", "❄️", "🍀", "🎉", "💧", "🫧", "🍂" };

    public TrayApp()
    {
        _overlay = new OverlayWindow(_settings);
        var r = _overlay.Renderer;

        var menu = new ContextMenuStrip();
        var settingsItem = new ToolStripMenuItem("Cài đặt…") { Font = new Font(menu.Font, FontStyle.Bold) };
        settingsItem.Click += (_, _) => ShowSettings();
        menu.Items.Add(settingsItem);
        menu.Items.Add(new ToolStripSeparator());

        menu.Items.Add(new ToolStripMenuItem("Chuyển động") { Enabled = false });
        foreach (var (anim, label, _) in Anims)
        {
            var item = new ToolStripMenuItem("    " + label);
            item.Click += (_, _) => { _settings.Animation = anim; _settings.NotifyChanged(); };
            _animItems[anim] = item;
            menu.Items.Add(item);
        }

        // Particle ▸ presets + "Tự nhập…"
        foreach (var p in Presets)
        {
            var item = new ToolStripMenuItem(p, r.TextBitmap(p, 32, Color.White)) { Tag = p };
            item.Click += (_, _) => { _settings.Content = p; _settings.NotifyChanged(); };
            _content.DropDownItems.Add(item);
        }
        _content.DropDownItems.Add(new ToolStripSeparator());
        _content.DropDownItems.Add("Tự nhập emoji / chữ…", null, (_, _) => ShowSettings());
        menu.Items.Add(_content);

        foreach (var (name, color) in GlowColors)
        {
            var item = new ToolStripMenuItem(name, r.GlowBitmap(32, color)) { Tag = color };
            item.Click += (_, _) => { _settings.Glow = color; _settings.NotifyChanged(); };
            _glowMenu.DropDownItems.Add(item);
        }
        _glowMenu.DropDownItems.Add(new ToolStripSeparator());
        _glowMenu.DropDownItems.Add("Màu khác…", null, (_, _) => ShowSettings());
        menu.Items.Add(_glowMenu);
        menu.Items.Add(new ToolStripSeparator());

        // Quick toggles, same values as in the settings window.
        var hideFull = new ToolStripMenuItem("Ẩn khi toàn màn hình") { CheckOnClick = true };
        hideFull.Click += (_, _) => { _settings.HideWhenFullscreen = hideFull.Checked; _settings.NotifyChanged(); };
        var hideCursor = new ToolStripMenuItem("Ẩn khi con trỏ bị ẩn (game)") { CheckOnClick = true };
        hideCursor.Click += (_, _) => { _settings.HideWhenCursorHidden = hideCursor.Checked; _settings.NotifyChanged(); };
        menu.Items.Add(hideFull);
        menu.Items.Add(hideCursor);
        menu.Items.Add(_pause);
        var auto = new ToolStripMenuItem("Chạy cùng Windows") { Checked = Autostart.IsEnabled(), CheckOnClick = true };
        auto.CheckedChanged += (_, _) => Autostart.Set(auto.Checked);
        menu.Items.Add(auto);
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add("Thoát", null, (_, _) => ExitThread());
        menu.Opening += (_, _) =>
        {
            hideFull.Checked = _settings.HideWhenFullscreen;
            hideCursor.Checked = _settings.HideWhenCursorHidden;
        };

        _pause.CheckedChanged += (_, _) => _overlay.Enabled = !_pause.Checked;
        _tray.ContextMenuStrip = menu;
        _tray.Visible = true;
        _tray.MouseClick += (_, e) => { if (e.Button == MouseButtons.Left) _pause.Checked = !_pause.Checked; };
        _tray.DoubleClick += (_, _) => ShowSettings();

        _settings.Changed += SyncUi;
        SyncUi();
        _overlay.Start();
    }

    void ShowSettings()
    {
        if (_form is { IsDisposed: false }) { _form.Activate(); return; }
        _form = new SettingsForm(_settings, () => _overlay.HiddenReason, _overlay.Renderer);
        _form.Show();
    }

    void SyncUi()
    {
        foreach (var (anim, item) in _animItems) item.Checked = anim == _settings.Animation;
        foreach (ToolStripItem i in _content.DropDownItems)
            if (i is ToolStripMenuItem mi && mi.Tag is string p) mi.Checked = _settings.Content.Trim() == p;
        _content.Text = "Particle:  " + (_settings.Content.Length > 24 ? _settings.Content[..24] + "…" : _settings.Content);
        // Glow motes are drawn light, not emoji: show the menu that matters for the current motion.
        bool glow = _settings.Animation == Anim.Glow;
        _content.Visible = !glow;
        _glowMenu.Visible = glow;
        foreach (ToolStripItem i in _glowMenu.DropDownItems)
            if (i is ToolStripMenuItem mi && mi.Tag is Color c) mi.Checked = c.ToArgb() == _settings.Glow.ToArgb();

        // Tray icon = first particle token, or a mote (only re-render when it changes).
        var first = glow ? "glow:" + _settings.GlowColor : _settings.Tokens[0];
        if (first != _iconFor)
        {
            _iconFor = first;
            using var bmp = glow ? _overlay.Renderer.GlowBitmap(32) : _overlay.Renderer.TextBitmap(first, 32);
            var old = _tray.Icon;
            _tray.Icon = Icon.FromHandle(bmp.GetHicon());
            old?.Dispose();
        }
        var t = $"Cursor Particles — {Anims.First(x => x.anim == _settings.Animation).label}" + (glow ? "" : $": {_settings.Content}");
        _tray.Text = t.Length > 63 ? t[..63] : t;   // NotifyIcon text limit
    }

    protected override void ExitThreadCore()
    {
        _form?.Close();
        _tray.Visible = false;
        _tray.Dispose();
        _overlay.Dispose();
        base.ExitThreadCore();
    }
}
