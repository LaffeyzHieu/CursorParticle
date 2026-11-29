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
        if (args.Length > 1 && args[0] == "--snapshot-settings") { SnapshotSettings(args[1], args.Length > 2 && args[2] == "glow"); return 0; }

        using var single = new Mutex(true, @"Local\CursorParticles", out bool first);
        if (!first) return 0;   // already running
        Application.Run(new TrayApp());
        return 0;
    }

    /// <summary>Fakes a wavy mouse swipe for each animation/content pair and saves the result as one PNG grid.</summary>
    static void Snapshot(string path)
    {
        const int W = 520, H = 300;
        var panels = new (Anim anim, string content, Color color)[]
        {
            (Anim.Rise, "🔥", Color.White), (Anim.Twinkle, "✨", Color.White), (Anim.Fall, "⭐", Color.White),
            (Anim.Comet, "☄️", Color.White), (Anim.Fall, "💖 🌸 🍀", Color.White), (Anim.Twinkle, "hi ♥ xin chào", Color.FromArgb(255, 140, 190)),
            (Anim.Glow, "", TrayApp.GlowColors[0].color), (Anim.Glow, "", TrayApp.GlowColors[1].color), (Anim.Glow, "", TrayApp.GlowColors[2].color),
        };
        using var r = new Renderer();
        using var sheet = new Bitmap(W * 3, H * ((panels.Length + 2) / 3));
        using var g = Graphics.FromImage(sheet);
        g.Clear(Color.FromArgb(30, 30, 36));
        g.SmoothingMode = SmoothingMode.AntiAlias;
        using var font = new Font("Segoe UI", 11);

        for (int i = 0; i < panels.Length; i++)
        {
            int ox = (i % 3) * W, oy = (i / 3) * H;
            var (anim, content, color) = panels[i];
            r.SetContent(Content.Tokenize(content), color);
            r.SetGlowColor(color);
            var ps = new ParticleSystem(seed: 42 + i) { Anim = anim };
            ps.SetContent(r.Tokens, r.Aspects);
            float px = 40, py = H / 2f;
            const float dt = 1 / 60f;
            int frames = anim == Anim.Glow ? 80 : 50;   // motes are slow: give them time to spread out
            for (int f = 0; f < frames; f++)   // ~0.8s swipe left → right
            {
                float nx = 40 + f * 8.6f * 50 / frames, ny = H / 2f + MathF.Sin(f * 0.18f) * 70;
                ps.Move(px, py, nx, ny, dt);
                ps.Update(dt);
                px = nx; py = ny;
            }
            r.Render(ps, 0, 0, W, H);
            using (var layer = r.CopyToBitmap(W, H)) g.DrawImage(layer, ox, oy);
            DrawArrowCursor(g, ox + px, oy + py);
            var what = anim == Anim.Glow ? ColorTranslator.ToHtml(color) : $"\"{content}\"";
            g.DrawString($"{anim}: {what}  ({ps.Items.Count} particles)", font, Brushes.Gray, ox + 10, oy + 8);
            g.DrawRectangle(Pens.DimGray, ox, oy, W - 1, H - 1);
        }
        sheet.Save(path, System.Drawing.Imaging.ImageFormat.Png);
    }

    static void SnapshotSettings(string path, bool glow = false)
    {
        using var r = new Renderer();
        var s = new AppSettings { Animation = Anim.Fall, Content = "💖 🌸 hi", TextColor = "#FF8CBE", Density = 1.5f, Gravity = 0.6f, ExcludedApps = { "Client-Win64-Shipping.exe", "vlc.exe" } };
        if (glow) s.Animation = Anim.Glow;
        using var f = new SettingsForm(s, () => "con trỏ đang bị ẩn (game / video)", r)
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
            Tokens();
            Sprites();
            Glow();
            Hiding();
            Window();
        }
        catch (Exception e) { Console.WriteLine("FAIL exception: " + e); _fail++; }
        Console.WriteLine(_fail == 0 ? "ALL PASS" : $"{_fail} FAILED");
        return _fail == 0 ? 0 : 1;
    }

    static ParticleSystem Swipe(Anim a, float distance = 600)
    {
        var ps = new ParticleSystem(seed: 7) { Anim = a };
        const float dt = 1 / 60f, step = 10;
        for (float x = 0; x < distance; x += step) { ps.Move(x, 300, x + step, 300, dt); ps.Update(dt); }
        return ps;
    }

    static void Logic()
    {
        foreach (var m in Enum.GetValues<Anim>())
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

        var fire = new ParticleSystem(seed: 3) { Anim = Anim.Rise };
        fire.Spawn(500, 500, 0, 0);
        for (int i = 0; i < 20; i++) fire.Update(1 / 60f);
        Check(fire.Items[0].Y < 500, "Rise: particles go up");

        var star = new ParticleSystem(seed: 3) { Anim = Anim.Fall };
        star.Spawn(500, 500, 0, 0);
        for (int i = 0; i < 50; i++) star.Update(1 / 60f);
        Check(star.Items[0].Y > 500, "Fall: particles fall with gravity");

        // Content is independent of the animation: several tokens get picked at random.
        var multi = new ParticleSystem(seed: 4) { Anim = Anim.Fall };
        multi.SetContent(new[] { "💖", "🌸", "hello" }, new[] { 1f, 1f, 3.5f });
        for (int i = 0; i < 60; i++) multi.Spawn(0, 0, 0, 0);
        Check(Enumerable.Range(0, 3).All(k => multi.Items.Any(p => p.Sprite == k)), "every token gets used as a particle");
        var word = multi.Items.First(p => p.Sprite == 2);
        var bw = new ParticleSystem { Anim = Anim.Fall };
        bw.SetContent(new[] { "hello" }, new[] { 3.5f });
        word.Rot = 0; word.Sprite = 0; bw.Items.Add(word);
        Check(bw.Bounds().Width > bw.Bounds().Height * 0.9, $"bounds account for wide text ({bw.Bounds().Size})");

        // Comet: the comet emoji turns to face its flight, plain text only leans a little.
        var comet = new ParticleSystem(seed: 6) { Anim = Anim.Comet };
        comet.SetContent(new[] { "☄️", "hi" }, new[] { 1f, 1.8f });
        comet.Spawn(0, 0, -900, 0, sprite: 0); comet.Spawn(0, 0, -900, 0, sprite: 1);
        for (int i = 0; i < 10; i++) comet.Update(1 / 60f);
        Check(MathF.Abs(comet.Items[1].Rot) <= 0.41f, $"comet with text stays mostly upright ({comet.Items[1].Rot:F2} rad)");
        var c0 = comet.Items[0];
        Check(MathF.Abs(c0.Rot - (MathF.Atan2(c0.VY, c0.VX) - 3 * MathF.PI / 4)) < 0.05f, "comet emoji faces its direction of flight");

        var many = new ParticleSystem(seed: 5) { Anim = Anim.Rise, MaxParticles = 100 };
        for (int i = 0; i < 100; i++) many.Move(0, 0, 500, 0, 1 / 60f);
        Check(many.Items.Count <= 100, $"particle cap respected ({many.Items.Count})");

        var ps2 = Swipe(Anim.Comet);
        var b = ps2.Bounds();
        Check(ps2.Items.All(p => b.Contains((int)p.X, (int)p.Y)), $"bounds contain every particle ({b})");
    }

    static void Tokens()
    {
        Check(Content.Tokenize("🔥 ✨ hello").SequenceEqual(new[] { "🔥", "✨", "hello" }), "tokenize: spaces split tokens");
        Check(Content.Tokenize("💖🌸☄️").SequenceEqual(new[] { "💖", "🌸", "☄️" }), "tokenize: emoji run splits per emoji (comet keeps its FE0F)");
        Check(Content.Tokenize("👨‍👩‍👧").Count == 1, "tokenize: ZWJ family emoji stays one particle");
        Check(Content.Tokenize("xin chào").SequenceEqual(new[] { "xin", "chào" }), "tokenize: Vietnamese words stay whole");
        Check(Content.Tokenize("   ").Count == 0 && new AppSettings { Content = " " }.Tokens.Count == 1, "empty input falls back to one default particle");
        Check(Content.Tokenize(string.Concat(Enumerable.Repeat("⭐", 100))).Count == Content.MaxTokens, "token count is capped");
    }

    /// <summary>Checks the emoji came out in color (Segoe UI Emoji color layers), not as a gray outline.</summary>
    static void Sprites()
    {
        using var r = new Renderer();
        foreach (var k in new[] { "🔥", "✨", "⭐", "☄️", "💖" })
        {
            using var bmp = r.TextBitmap(k, 64, Color.White);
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
            Check(opaque > 64 * 64 * 0.08, $"{k} sprite has content ({opaque} px)");
            Check(colorful > opaque * 0.3, $"{k} sprite is in color ({colorful}/{opaque} colorful px)");
        }

        // Text uses the chosen color and is wider than tall.
        r.SetContent(new[] { "hello", "♥" }, Color.Red);
        Check(r.Aspects[0] > 1.6f && r.Aspects[1] < 1.3f, $"text sprite is wide, symbol is ~square ({r.Aspects[0]:F2}, {r.Aspects[1]:F2})");
        using var red = r.TextBitmap("hello", 64, Color.Red);
        int reds = 0;
        for (int y = 0; y < 64; y++) for (int x = 0; x < 64; x++) { var c = red.GetPixel(x, y); if (c.A > 200 && c.R > 200 && c.G < 60) reds++; }
        Check(reds > 30, $"text is drawn in the chosen color ({reds} red px)");
    }

    /// <summary>Light motes: soft halo + hot core, blinking, drifting, light adding up.</summary>
    static void Glow()
    {
        using var r = new Renderer();
        Check(r.Additive, "Direct2D 1.1 available: overlapping motes add their light");
        var green = TrayApp.GlowColors[0].color;
        using var bmp = r.GlowBitmap(64, green);
        var center = bmp.GetPixel(32, 32);
        Check(center.A > 230 && center.R > 220 && center.G > 240 && center.B > 200, $"mote core is white-hot ({center})");
        var mid = bmp.GetPixel(32 + 14, 32);
        Check(mid.A > 20 && mid.A < 200 && mid.G > mid.B + 20, $"halo is soft and tinted ({mid})");
        var edge = bmp.GetPixel(1, 32);
        Check(edge.A < 10, $"halo fades to nothing at the edge ({edge.A})");
        // Smooth falloff: alpha never jumps between neighbouring pixels (no hard "disc" edge).
        int maxStep = 0;
        for (int x = 46; x < 63; x++) maxStep = Math.Max(maxStep, Math.Abs(bmp.GetPixel(x, 32).A - bmp.GetPixel(x - 1, 32).A));
        Check(maxStep < 25, $"halo falloff is smooth (max alpha step {maxStep})");

        // Blinking: each mote goes dim and flashes bright, and not all in sync.
        var ps = new ParticleSystem(seed: 11) { Anim = Anim.Glow };
        ps.Move(0, 300, 300, 300, 0.2f);
        var p0 = ps.Items[0];
        float lo = 1, hi = 0;
        for (int i = 0; i < 120; i++) { p0.Age = i / 60f; float b = ParticleSystem.Brightness(p0); lo = Math.Min(lo, b); hi = Math.Max(hi, b); }
        Check(lo < 0.2f && hi > 0.9f, $"a mote blinks between dim and bright ({lo:F2}..{hi:F2})");
        var now = ps.Items.Select(p => ParticleSystem.Brightness(p)).ToList();
        Check(now.Max() - now.Min() > 0.3f, "motes blink out of sync");
        Check(ps.Items.Select(p => p.Sprite).Distinct().Count() > 1, "motes use several tints");

        // Motion: they wander around instead of flying in a straight line or falling.
        var start = ps.Items.Select(p => (p.X, p.Y)).ToList();
        for (int i = 0; i < 60; i++) ps.Update(1 / 60f);
        var moved = ps.Items.Zip(start, (p, s) => MathF.Sqrt((p.X - s.X) * (p.X - s.X) + (p.Y - s.Y) * (p.Y - s.Y))).ToList();
        Check(moved.Average() > 8 && moved.Average() < 120, $"motes drift lazily ({moved.Average():F0}px in 1s)");
        Check(ps.Items.Average(p => p.Y) < 300, "motes float up a little by default");

        // Rendering a swarm: additive light gets brighter where motes overlap.
        var one = new ParticleSystem(seed: 1) { Anim = Anim.Glow };
        one.Spawn(50, 50, 0, 0, sprite: 0);
        var a = one.Items[0]; a.X = 50; a.Y = 50; a.Age = 0.5f; a.Phase = -a.Freq * 0.5f + MathF.PI / 2; one.Items[0] = a;   // peak
        r.Render(one, 0, 0, 100, 100);
        using (var single = r.CopyToBitmap(100, 100))
        {
            one.Items.Add(a);
            r.Render(one, 0, 0, 100, 100);
            using var two = r.CopyToBitmap(100, 100);
            var s1 = single.GetPixel(50 + 10, 50); var s2 = two.GetPixel(50 + 10, 50);
            Check(s1.A > 0 && s2.A > s1.A * 1.6, $"two motes on top of each other glow brighter ({s1.A} -> {s2.A})");
        }
        Check(new AppSettings { GlowColor = "#123456" }.Glow.ToArgb() == Color.FromArgb(0x12, 0x34, 0x56).ToArgb(), "glow color setting round-trips");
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
        ov.Settings.Content = "🔥 ✨ ⭐ ☄️ hello"; ov.Settings.NotifyChanged();
        var ps = ov.Particles; ps.Anim = Anim.Fall; ps.Density = 3;
        for (int i = 0; i < 40; i++) ps.Move(cx - 300 + i * 15, cy, cx - 285 + i * 15, cy, 1 / 60f);
        Check(ov.Present(), "UpdateLayeredWindow succeeds");
        Check(Native.IsWindowVisible(ov.Handle), "overlay is visible while particles exist");

        var hit = Native.WindowFromPoint(new Native.POINT { X = (int)ps.Items[^1].X, Y = (int)ps.Items[^1].Y });
        Check(hit != ov.Handle, "clicks pass through the overlay (WindowFromPoint skips it)");

        // Perf: worst-ish case, full particle cap spread over a wide box.
        ps.MaxParticles = 500;
        for (int i = 0; i < 600; i++) ps.Spawn(cx - 700 + i * 2.3f, cy + (i % 7) * 40 - 140, 0, 0);
        var sw = Stopwatch.StartNew();
        const int N = 60;
        for (int i = 0; i < N; i++) { ps.Update(0.001f); ov.Present(); }
        double ms = sw.Elapsed.TotalMilliseconds / N;
        Check(ms < 12, $"500 particles in {ps.Bounds().Width}x{ps.Bounds().Height}: {ms:F2} ms/frame (budget 12)");

        ps.Items.Clear();
        ps.Anim = Anim.Glow;
        for (int i = 0; i < 600; i++) ps.Spawn(cx - 700 + i * 2.3f, cy + (i % 7) * 40 - 140, 0, 0);
        sw.Restart();
        for (int i = 0; i < N; i++) { ps.Update(1 / 60f); ov.Present(); }
        ms = sw.Elapsed.TotalMilliseconds / N;
        Check(ms < 12, $"{ps.Items.Count} glow motes (cap) in {ps.Bounds().Width}x{ps.Bounds().Height}: {ms:F2} ms/frame (budget 12)");

        ps.Items.Clear();
        ov.Present();
        Check(!Native.IsWindowVisible(ov.Handle), "overlay hides when the trail is gone");

    }

    static void Hiding()
    {
        // Settings round-trip (uses CURSORPARTICLES_DATA if set).
        var s = new AppSettings { Animation = Anim.Comet, Content = "🚀 hi", TextColor = "#FF0000", Gravity = 2.5f, HideWhenFullscreen = false, ExcludedApps = { "Game.exe" } };
        s.Save();
        var l = AppSettings.Load();
        Check(l.Animation == Anim.Comet && l.Content == "🚀 hi" && l.Color.ToArgb() == Color.Red.ToArgb() && l.Gravity == 2.5f
              && !l.HideWhenFullscreen && l.IsExcluded("game.EXE"),
              "settings.json saved and loaded (excluded apps match case-insensitively)");
        Check(!File.ReadAllText(Path.Combine(AppSettings.Dir, "settings.json")).Contains("\"Mode\""), "no legacy Mode field written");

        // Old settings ("Mode": 1 = Sparkle) migrate to Twinkle + sparkle emoji.
        File.WriteAllText(Path.Combine(AppSettings.Dir, "settings.json"), "{\"Mode\": 1, \"Density\": 0.72}");
        var m = AppSettings.Load();
        Check(m.Animation == Anim.Twinkle && m.Content == "✨" && Math.Abs(m.Density - 0.72f) < 0.001, "old Mode setting migrates (Sparkle -> Twinkle + sparkle)");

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
        var a = new ParticleSystem(seed: 9) { Anim = Anim.Fall };
        var b = new ParticleSystem(seed: 9) { Anim = Anim.Fall, LifeScale = 2, SizeScale = 1.5f, GravityScale = 0 };
        a.Spawn(0, 0, 0, 0); b.Spawn(0, 0, 0, 0);
        Check(Math.Abs(b.Items[0].Life - a.Items[0].Life * 2) < 0.001 && Math.Abs(b.Items[0].Size - a.Items[0].Size * 1.5f) < 0.001,
              "life and size scales apply");
        for (int i = 0; i < 40; i++) { a.Update(1 / 60f); b.Update(1 / 60f); }
        Check(b.Items[0].Y < a.Items[0].Y, "gravity 0 makes stars float instead of fall");
        int Count(float d) { var p = new ParticleSystem(seed: 2) { Anim = Anim.Rise, Density = d }; p.Move(0, 0, 400, 0, 0.1f); return p.Items.Count; }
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
