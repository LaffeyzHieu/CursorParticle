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
        Particles.Mode = Settings.Mode;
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
    readonly Dictionary<Mode, ToolStripMenuItem> _modeItems = new();
    readonly Dictionary<Kind, Bitmap> _icons = new();
    readonly ToolStripMenuItem _pause = new("Tạm tắt") { CheckOnClick = true };
    SettingsForm? _form;

    public static readonly (Mode mode, string label)[] Modes =
    {
        (Mode.Fire, "Lửa"), (Mode.Sparkle, "Lấp lánh"), (Mode.Star, "Ngôi sao"),
        (Mode.Comet, "Sao chổi"), (Mode.Mix, "Trộn tất cả"),
    };

    public TrayApp()
    {
        _overlay = new OverlayWindow(_settings);
        foreach (var k in Enum.GetValues<Kind>()) _icons[k] = _overlay.Renderer.SpriteBitmap(k, 32);

        var menu = new ContextMenuStrip();
        var settingsItem = new ToolStripMenuItem("Cài đặt…") { Font = new Font(menu.Font, FontStyle.Bold) };
        settingsItem.Click += (_, _) => ShowSettings();
        menu.Items.Add(settingsItem);
        menu.Items.Add(new ToolStripSeparator());
        foreach (var (mode, label) in Modes)
        {
            var item = new ToolStripMenuItem(label, mode == Mode.Mix ? null : _icons[(Kind)mode]);
            item.Click += (_, _) => { _settings.Mode = mode; _settings.NotifyChanged(); };
            _modeItems[mode] = item;
            menu.Items.Add(item);
        }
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

        _settings.Changed += SyncModeUi;
        SyncModeUi();
        _overlay.Start();
    }

    void ShowSettings()
    {
        if (_form is { IsDisposed: false }) { _form.Activate(); return; }
        _form = new SettingsForm(_settings, () => _overlay.HiddenReason, _icons);
        _form.Show();
    }

    void SyncModeUi()
    {
        var m = _settings.Mode;
        foreach (var (mode, item) in _modeItems) item.Checked = mode == m;
        var iconKind = m == Mode.Mix ? Kind.Sparkle : (Kind)m;
        var old = _tray.Icon;
        _tray.Icon = Icon.FromHandle(_icons[iconKind].GetHicon());
        old?.Dispose();
        _tray.Text = "Cursor Particles — " + Modes.First(x => x.mode == m).label;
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
