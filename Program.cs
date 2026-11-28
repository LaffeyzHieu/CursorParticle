using System.Diagnostics;
using System.Drawing.Drawing2D;

namespace CursorParticles;

static class Program
{
    [STAThread]
    static int Main(string[] args)
    {
        ApplicationConfiguration.Initialize();   // sets PerMonitorV2 DPI, so cursor coords are real pixels

        if (args.Length > 0 && args[0] == "--selftest") return SelfTest.Run();
        if (args.Length > 1 && args[0] == "--snapshot") { Snapshot(args[1]); return 0; }
        if (args.Length > 1 && args[0] == "--autostart") { Autostart.Set(args[1] == "on"); return 0; }
        if (args.Length > 1 && args[0] == "--snapshot-settings") { SnapshotSettings(args[1]); return 0; }

        using var single = new Mutex(true, @"Local\CursorParticles", out bool first);
        if (!first) return 0;   // already running
        Application.Run(new TrayApp());
        return 0;
    }

    /// <summary>Fakes a wavy mouse swipe for each mode and saves the result as one PNG grid.</summary>
    static void Snapshot(string path)
    {
        const int W = 520, H = 300;
        var modes = Enum.GetValues<Mode>();
        using var r = new Renderer();
        using var sheet = new Bitmap(W * 3, H * 2);
        using var g = Graphics.FromImage(sheet);
        g.Clear(Color.FromArgb(30, 30, 36));
        g.SmoothingMode = SmoothingMode.AntiAlias;
        using var font = new Font("Segoe UI", 11);

        for (int i = 0; i < modes.Length; i++)
        {
            int ox = (i % 3) * W, oy = (i / 3) * H;
            var ps = new ParticleSystem(seed: 42 + i) { Mode = modes[i] };
            float px = 40, py = H / 2f;
            const float dt = 1 / 60f;
            for (int f = 0; f < 50; f++)   // ~0.8s swipe left → right
            {
                float nx = 40 + f * 8.6f, ny = H / 2f + MathF.Sin(f * 0.18f) * 70;
                ps.Move(px, py, nx, ny, dt);
                ps.Update(dt);
                px = nx; py = ny;
            }
            r.Render(ps, 0, 0, W, H);
            using (var layer = r.CopyToBitmap(W, H)) g.DrawImage(layer, ox, oy);
            DrawArrowCursor(g, ox + px, oy + py);
            g.DrawString($"{modes[i]}  ({ps.Items.Count} particles)", font, Brushes.Gray, ox + 10, oy + 8);
            g.DrawRectangle(Pens.DimGray, ox, oy, W - 1, H - 1);
        }
        sheet.Save(path, System.Drawing.Imaging.ImageFormat.Png);
    }

    static void SnapshotSettings(string path)
    {
        using var r = new Renderer();
        var icons = Enum.GetValues<Kind>().ToDictionary(k => k, k => r.SpriteBitmap(k, 32));
        var s = new AppSettings { Mode = Mode.Fire, Density = 1.5f, Gravity = 0.6f, ExcludedApps = { "Client-Win64-Shipping.exe", "vlc.exe" } };
        using var f = new SettingsForm(s, () => "con trỏ đang bị ẩn (game / video)", icons)
        { StartPosition = FormStartPosition.Manual, Location = new Point(-5000, -5000), ShowInTaskbar = false };
        f.Show();
        Application.DoEvents();
        using var bmp = new Bitmap(f.Width, f.Height);
        f.DrawToBitmap(bmp, new Rectangle(0, 0, f.Width, f.Height));
        bmp.Save(path, System.Drawing.Imaging.ImageFormat.Png);
        f.Close();
    }

    static void DrawArrowCursor(Graphics g, float x, float y)
    {
        PointF[] pts = { new(0, 0), new(0, 17), new(4.5f, 13), new(8, 20), new(10.5f, 19), new(7, 12), new(12.5f, 12) };
        for (int i = 0; i < pts.Length; i++) pts[i] = new(pts[i].X + x, pts[i].Y + y);
        g.FillPolygon(Brushes.White, pts);
        g.DrawPolygon(Pens.Black, pts);
    }
}

static class SelfTest
{
    static int _fail;

    static void Check(bool ok, string what)
    {
        Console.WriteLine((ok ? "PASS " : "FAIL ") + what);
        if (!ok) _fail++;
    }

    public static int Run()
    {
        try
        {
            Logic();
            Sprites();
            Hiding();
            Window();
        }
        catch (Exception e) { Console.WriteLine("FAIL exception: " + e); _fail++; }
        Console.WriteLine(_fail == 0 ? "ALL PASS" : $"{_fail} FAILED");
        return _fail == 0 ? 0 : 1;
    }

    static ParticleSystem Swipe(Mode m, float distance = 600)
    {
        var ps = new ParticleSystem(seed: 7) { Mode = m };
        const float dt = 1 / 60f, step = 10;
        for (float x = 0; x < distance; x += step) { ps.Move(x, 300, x + step, 300, dt); ps.Update(dt); }
        return ps;
    }

    static void Logic()
    {
        foreach (var m in Enum.GetValues<Mode>())
        {
            var ps = Swipe(m);
            Check(ps.Items.Count > 5, $"{m}: swipe spawns particles ({ps.Items.Count})");
            for (int i = 0; i < 200; i++) ps.Update(1 / 60f);
            Check(ps.Items.Count == 0, $"{m}: all particles die within ~3s");
        }

        var still = new ParticleSystem(seed: 1);
        for (int i = 0; i < 60; i++) { still.Move(100, 100, 100, 100, 1 / 60f); still.Update(1 / 60f); }
        Check(still.Items.Count == 0, "no particles when the cursor is still");

        var jump = new ParticleSystem(seed: 1);
        jump.Move(0, 0, 3000, 0, 1 / 60f);
        Check(jump.Items.Count == 0, "teleport (monitor jump) does not spawn a line of particles");

        var fire = new ParticleSystem(seed: 3) { Mode = Mode.Fire };
        fire.Spawn(Kind.Fire, 500, 500, 0, 0);
        for (int i = 0; i < 20; i++) fire.Update(1 / 60f);
        Check(fire.Items[0].Y < 500, "fire rises");

        var star = new ParticleSystem(seed: 3);
        star.Spawn(Kind.Star, 500, 500, 0, 0);
        for (int i = 0; i < 50; i++) star.Update(1 / 60f);
        Check(star.Items[0].Y > 500, "stars fall with gravity");

        var many = new ParticleSystem(seed: 5) { Mode = Mode.Fire, MaxParticles = 100 };
        for (int i = 0; i < 100; i++) many.Move(0, 0, 500, 0, 1 / 60f);
        Check(many.Items.Count <= 100, $"particle cap respected ({many.Items.Count})");

        var ps2 = Swipe(Mode.Mix);
        var b = ps2.Bounds();
        Check(ps2.Items.All(p => b.Contains((int)p.X, (int)p.Y)), $"bounds contain every particle ({b})");
    }

    /// <summary>Checks the emoji came out in color (Segoe UI Emoji color layers), not as a gray outline.</summary>
    static void Sprites()
    {
        using var r = new Renderer();
        foreach (var k in Enum.GetValues<Kind>())
        {
            using var bmp = r.SpriteBitmap(k, 64);
            int opaque = 0, colorful = 0;
            for (int y = 0; y < 64; y++)
                for (int x = 0; x < 64; x++)
                {
                    var c = bmp.GetPixel(x, y);
                    if (c.A < 128) continue;
                    opaque++;
                    int max = Math.Max(c.R, Math.Max(c.G, c.B)), min = Math.Min(c.R, Math.Min(c.G, c.B));
                    if (max - min > 60) colorful++;
                }
            Check(opaque > 64 * 64 * 0.08, $"{Renderer.Emoji[k]} sprite has content ({opaque} px)");
            Check(colorful > opaque * 0.3, $"{Renderer.Emoji[k]} sprite is in color ({colorful}/{opaque} colorful px)");
        }
    }

    static void Window()
    {
        using var ov = new OverlayWindow();
        int ex = Native.GetWindowLong(ov.Handle, Native.GWL_EXSTYLE);
        Check((ex & Native.WS_EX_LAYERED) != 0 && (ex & Native.WS_EX_TRANSPARENT) != 0
              && (ex & Native.WS_EX_NOACTIVATE) != 0 && (ex & Native.WS_EX_TOPMOST) != 0,
              "overlay is layered + click-through + no-activate + topmost");

        // Put a fat trail in the middle of the primary screen and show it.
        var sc = Screen.PrimaryScreen!.Bounds;
        int cx = sc.X + sc.Width / 2, cy = sc.Y + sc.Height / 2;
        var ps = ov.Particles; ps.Mode = Mode.Mix; ps.Density = 3;
        for (int i = 0; i < 40; i++) ps.Move(cx - 300 + i * 15, cy, cx - 285 + i * 15, cy, 1 / 60f);
        Check(ov.Present(), "UpdateLayeredWindow succeeds");
        Check(Native.IsWindowVisible(ov.Handle), "overlay is visible while particles exist");

        var hit = Native.WindowFromPoint(new Native.POINT { X = (int)ps.Items[^1].X, Y = (int)ps.Items[^1].Y });
        Check(hit != ov.Handle, "clicks pass through the overlay (WindowFromPoint skips it)");

        // Perf: worst-ish case, full particle cap spread over a wide box.
        ps.MaxParticles = 500;
        for (int i = 0; i < 600; i++) ps.Spawn((Kind)(i % 4), cx - 700 + i * 2.3f, cy + (i % 7) * 40 - 140, 0, 0);
        var sw = Stopwatch.StartNew();
        const int N = 60;
        for (int i = 0; i < N; i++) { ps.Update(0.001f); ov.Present(); }
        double ms = sw.Elapsed.TotalMilliseconds / N;
        Check(ms < 12, $"500 particles in {ps.Bounds().Width}x{ps.Bounds().Height}: {ms:F2} ms/frame (budget 12)");

        ps.Items.Clear();
        ov.Present();
        Check(!Native.IsWindowVisible(ov.Handle), "overlay hides when the trail is gone");

    }

    static void Hiding()
    {
        // Settings round-trip (uses CURSORPARTICLES_DATA if set).
        var s = new AppSettings { Mode = Mode.Comet, Gravity = 2.5f, HideWhenFullscreen = false, ExcludedApps = { "Game.exe" } };
        s.Save();
        var l = AppSettings.Load();
        Check(l.Mode == Mode.Comet && l.Gravity == 2.5f && !l.HideWhenFullscreen && l.IsExcluded("game.EXE"),
              "settings.json saved and loaded (excluded apps match case-insensitively)");

        // The decision itself, with made-up observations.
        var on = new AppSettings();
        var normal = new HideGate.Snapshot(true, "explorer.exe", false);
        Check(HideGate.Decide(on, normal) == null, "shows on a normal desktop");
        Check(HideGate.Decide(on, normal with { CursorShowing = false }) != null, "hides when a game hides the cursor (camera turn)");
        Check(HideGate.Decide(on, normal with { ForegroundFullscreen = true }) != null, "hides when the foreground app is fullscreen");
        var off = new AppSettings { HideWhenCursorHidden = false, HideWhenFullscreen = false };
        Check(HideGate.Decide(off, normal with { CursorShowing = false, ForegroundFullscreen = true }) == null, "both hide options can be turned off");
        var ex = new AppSettings { ExcludedApps = { "Client-Win64-Shipping.exe" } };
        Check(HideGate.Decide(ex, normal with { ForegroundExe = "client-win64-shipping.exe" }) != null, "hides inside an excluded app");

        // Particle knobs actually change the particles.
        var a = new ParticleSystem(seed: 9) { Mode = Mode.Star };
        var b = new ParticleSystem(seed: 9) { Mode = Mode.Star, LifeScale = 2, SizeScale = 1.5f, GravityScale = 0 };
        a.Spawn(Kind.Star, 0, 0, 0, 0); b.Spawn(Kind.Star, 0, 0, 0, 0);
        Check(Math.Abs(b.Items[0].Life - a.Items[0].Life * 2) < 0.001 && Math.Abs(b.Items[0].Size - a.Items[0].Size * 1.5f) < 0.001,
              "life and size scales apply");
        for (int i = 0; i < 40; i++) { a.Update(1 / 60f); b.Update(1 / 60f); }
        Check(b.Items[0].Y < a.Items[0].Y, "gravity 0 makes stars float instead of fall");
        int Count(float d) { var p = new ParticleSystem(seed: 2) { Mode = Mode.Fire, Density = d }; p.Move(0, 0, 400, 0, 0.1f); return p.Items.Count; }
        Check(Count(2) > Count(1) * 1.7, $"amount slider: density 2 spawns ~2x ({Count(1)} -> {Count(2)})");

        // Real windows: a borderless window covering the monitor counts as fullscreen, a small one doesn't.
        var sc = Screen.PrimaryScreen!.Bounds;
        using var big = new Form { FormBorderStyle = FormBorderStyle.None, StartPosition = FormStartPosition.Manual, Bounds = sc, ShowInTaskbar = false, Opacity = 0.01 };
        using var small = new Form { FormBorderStyle = FormBorderStyle.None, StartPosition = FormStartPosition.Manual, Bounds = new Rectangle(sc.X + 10, sc.Y + 10, 300, 200), ShowInTaskbar = false, Opacity = 0.01 };
        big.Show(); small.Show(); Application.DoEvents();
        Check(HideGate.IsFullscreen(big.Handle), "borderless window covering the screen = fullscreen");
        Check(!HideGate.IsFullscreen(small.Handle), "small window is not fullscreen");
        Check(HideGate.ExeOf(small.Handle) == Process.GetCurrentProcess().ProcessName + ".exe", $"foreground exe lookup ({HideGate.ExeOf(small.Handle)})");
        big.Close(); small.Close();

        var now = HideGate.Observe();
        Console.WriteLine($"info  right now: cursor showing={now.CursorShowing}, fg={now.ForegroundExe}, fullscreen={now.ForegroundFullscreen}");
    }
}
