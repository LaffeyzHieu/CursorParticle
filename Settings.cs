using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace CursorParticles;

/// <summary>Everything the user can change. Saved as settings.json (like SharedPreferences).</summary>
public sealed class AppSettings
{
    public Anim Animation { get; set; } = Anim.Fall;           // chuyển động
    public string Content { get; set; } = "⭐";                // emoji / chữ, cách nhau bằng dấu cách
    public string TextColor { get; set; } = "#FFFFFF";        // màu cho chữ (emoji giữ màu riêng)
    public string GlowColor { get; set; } = "#CCFF66";        // màu đốm sáng (chuyển động Đốm sáng)
    public float Density { get; set; } = 1;     // số lượng
    public float Life { get; set; } = 1;        // thời gian sống
    public float Gravity { get; set; } = 1;     // tốc độ rơi
    public float Size { get; set; } = 1;        // kích thước
    public bool HideWhenFullscreen { get; set; } = true;
    public bool HideWhenCursorHidden { get; set; } = true;
    public List<string> ExcludedApps { get; set; } = new();   // "game.exe", compared case-insensitively

    /// <summary>v1/v2 stored one "Mode" (Fire/Sparkle/Star/Comet/Mix) that was both motion and emoji.</summary>
    [JsonPropertyName("Mode"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public int? LegacyMode { get; set; }

    [JsonIgnore] public List<string> Tokens => CursorParticles.Content.Tokenize(Content) is { Count: > 0 } t ? t : new() { "⭐" };
    [JsonIgnore] public Color Color
    {
        get { try { return ColorTranslator.FromHtml(TextColor); } catch { return Color.White; } }
        set => TextColor = ColorTranslator.ToHtml(Color.FromArgb(value.R, value.G, value.B));
    }

    [JsonIgnore] public Color Glow
    {
        get { try { return ColorTranslator.FromHtml(GlowColor); } catch { return Color.FromArgb(0xCC, 0xFF, 0x66); } }
        set => GlowColor = ColorTranslator.ToHtml(Color.FromArgb(value.R, value.G, value.B));
    }

    void MigrateLegacy()
    {
        if (LegacyMode is not int m) return;
        (Animation, Content) = m switch
        {
            0 => (Anim.Rise, "🔥"), 1 => (Anim.Twinkle, "✨"), 3 => (Anim.Comet, "☄️"), _ => (Anim.Fall, "⭐"),
        };
        LegacyMode = null;
    }

    public event Action? Changed;
    public void NotifyChanged() { Save(); Changed?.Invoke(); }

    /// <summary>Folder can be overridden with CURSORPARTICLES_DATA for tests.</summary>
    public static string Dir => Environment.GetEnvironmentVariable("CURSORPARTICLES_DATA") is { Length: > 0 } d
        ? d : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "CursorParticles");
    static string FilePath => Path.Combine(Dir, "settings.json");
    static readonly JsonSerializerOptions Json = new() { WriteIndented = true };

    public static AppSettings Load()
    {
        try
        {
            if (File.Exists(FilePath))
            {
                var s = JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(FilePath)) ?? new();
                s.MigrateLegacy();
                return s;
            }
            // v1 only stored the mode name in mode.txt
            var old = Path.Combine(Dir, "mode.txt");
            if (File.Exists(old))
            {
                var s = new AppSettings { LegacyMode = Array.IndexOf(new[] { "Fire", "Sparkle", "Star", "Comet", "Mix" }, File.ReadAllText(old).Trim()) };
                s.MigrateLegacy();
                return s;
            }
        }
        catch { }
        return new AppSettings();
    }

    public void Save()
    {
        try { Directory.CreateDirectory(Dir); File.WriteAllText(FilePath, JsonSerializer.Serialize(this, Json)); } catch { }
    }

    public void ResetEffects() { Density = Life = Gravity = Size = 1; }

    public bool IsExcluded(string? exe) =>
        exe != null && ExcludedApps.Any(a => string.Equals(a, exe, StringComparison.OrdinalIgnoreCase));
}

/// <summary>
/// Decides whether the trail should be hidden right now. Checked every frame, so everything here is cheap.
/// </summary>
public static class HideGate
{
    /// <summary>What we know about the screen right now (filled from Win32 by <see cref="Observe"/>).</summary>
    public record struct Snapshot(bool CursorShowing, string? ForegroundExe, bool ForegroundFullscreen);

    /// <summary>Pure decision, testable. Returns why we hide (Vietnamese, shown in settings) or null.</summary>
    public static string? Decide(AppSettings s, Snapshot o)
    {
        if (s.HideWhenCursorHidden && !o.CursorShowing) return "con trỏ đang bị ẩn (game / video)";
        if (s.IsExcluded(o.ForegroundExe)) return $"đang ở trong {o.ForegroundExe}";
        if (s.HideWhenFullscreen && o.ForegroundFullscreen) return $"{o.ForegroundExe ?? "app"} đang toàn màn hình";
        return null;
    }

    public static string? Check(AppSettings s) => Decide(s, Observe(s.ExcludedApps.Count > 0 || s.HideWhenFullscreen));

    public static Snapshot Observe(bool needExe = true)
    {
        var ci = new CURSORINFO { cbSize = Marshal.SizeOf<CURSORINFO>() };
        // Games hide the cursor while you turn the camera; flags == 0 means hidden.
        bool showing = !GetCursorInfo(ref ci) || (ci.flags & CURSOR_SHOWING) != 0;

        var fg = GetForegroundWindow();
        string? exe = needExe ? ExeOf(fg) : null;
        bool full = IsFullscreen(fg) || IsD3DFullscreen();
        return new Snapshot(showing, exe, full);
    }

    // --- fullscreen ---------------------------------------------------------------------------

    /// <summary>True if the window covers its whole monitor (borderless fullscreen games, F11, video players).</summary>
    public static bool IsFullscreen(IntPtr hwnd)
    {
        if (hwnd == IntPtr.Zero || IsShell(hwnd) || IsZoomed(hwnd)) return false;  // a maximized window isn't "fullscreen"
        if (!GetWindowRect(hwnd, out var r)) return false;
        var mon = MonitorFromWindow(hwnd, 2 /* NEAREST */);
        var mi = new MONITORINFO { cbSize = Marshal.SizeOf<MONITORINFO>() };
        if (!GetMonitorInfo(mon, ref mi)) return false;
        var m = mi.rcMonitor;
        return r.Left <= m.Left && r.Top <= m.Top && r.Right >= m.Right && r.Bottom >= m.Bottom;
    }

    /// <summary>Exclusive-mode Direct3D fullscreen (older games), which may not even report a big window.</summary>
    static bool IsD3DFullscreen() => SHQueryUserNotificationState(out int st) == 0 && st == 3 /* QUNS_RUNNING_D3D_FULL_SCREEN */;

    static bool IsShell(IntPtr hwnd)
    {
        var sb = new System.Text.StringBuilder(64);
        GetClassName(hwnd, sb, sb.Capacity);
        var c = sb.ToString();
        return c is "Progman" or "WorkerW" or "Shell_TrayWnd" or "Shell_SecondaryTrayWnd";
    }

    // --- foreground process name (cached: looking it up is the only non-trivial call) ---------

    static uint _cachedPid;
    static string? _cachedExe;

    public static string? ExeOf(IntPtr hwnd)
    {
        if (hwnd == IntPtr.Zero) return null;
        GetWindowThreadProcessId(hwnd, out uint pid);
        if (pid == 0) return null;
        if (pid == _cachedPid) return _cachedExe;
        string? exe = null;
        try { using var p = Process.GetProcessById((int)pid); exe = p.ProcessName + ".exe"; } catch { }
        _cachedPid = pid; _cachedExe = exe;
        return exe;
    }

    // --- Win32 ---------------------------------------------------------------------------------

    const int CURSOR_SHOWING = 1;
    [StructLayout(LayoutKind.Sequential)] struct CURSORINFO { public int cbSize, flags; public IntPtr hCursor; public Native.POINT pt; }
    [StructLayout(LayoutKind.Sequential)] public struct RECT { public int Left, Top, Right, Bottom; }
    [StructLayout(LayoutKind.Sequential)] struct MONITORINFO { public int cbSize; public RECT rcMonitor, rcWork; public int dwFlags; }

    [DllImport("user32.dll")] static extern bool GetCursorInfo(ref CURSORINFO ci);
    [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] static extern bool GetWindowRect(IntPtr h, out RECT r);
    [DllImport("user32.dll")] static extern bool IsZoomed(IntPtr h);
    [DllImport("user32.dll")] static extern IntPtr MonitorFromWindow(IntPtr h, int flags);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern bool GetMonitorInfo(IntPtr mon, ref MONITORINFO mi);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetClassName(IntPtr h, System.Text.StringBuilder sb, int max);
    [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr h, out uint pid);
    [DllImport("shell32.dll")] static extern int SHQueryUserNotificationState(out int state);
}
