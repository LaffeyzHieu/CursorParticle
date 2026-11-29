using System.Drawing.Imaging;
using System.Numerics;
using Vortice.Direct2D1;
using Vortice.DirectWrite;
using Vortice.DXGI;
using Vortice.Mathematics;
using Color = System.Drawing.Color;

namespace CursorParticles;

/// <summary>
/// Draws particles with Direct2D into a GDI DIB section, which UpdateLayeredWindow then puts on screen.
/// Direct2D is used (instead of GDI+) because it can draw *color* emoji from Segoe UI Emoji.
/// Each token (emoji or word) is rasterized once into a sprite; every frame is just "draw sprite N times".
/// </summary>
public sealed class Renderer : IDisposable
{
    public const int SpritePx = 72;          // sprite height; width follows the text
    const int Pad = 8;                       // room for glyph overhang + shadow

    readonly ID2D1Factory _factory;
    readonly IDWriteFactory _dwrite;
    readonly IDWriteTextFormat _format;
    ID2D1DCRenderTarget _rt = null!;
    readonly List<Sprite> _sprites = new();
    List<string> _tokens = new() { "⭐" };
    Color _color = Color.White;
    readonly List<GlowSprite> _glow = new();
    Color _glowColor = Color.FromArgb(0xCC, 0xFF, 0x66);
    ID2D1DeviceContext? _dc;                 // same object as _rt, newer interface: needed for additive blending

    /// <summary>One light mote: wide soft halo + small hot core + a faint 4-point flare for the flash peaks.</summary>
    sealed record GlowSprite(Sprite Halo, Sprite Core, Sprite Flare) : IDisposable
    {
        public void Dispose() { Halo.Dispose(); Core.Dispose(); Flare.Dispose(); }
    }

    sealed record Sprite(ID2D1BitmapRenderTarget Target, ID2D1Bitmap Bitmap, float Aspect) : IDisposable
    {
        // The bitmap belongs to its render target: keep both alive together (else DrawBitmap crashes).
        public void Dispose() { Bitmap.Dispose(); Target.Dispose(); }
    }

    IntPtr _memDC, _dib, _oldBmp, _bits;
    int _dibW, _dibH;

    public IntPtr MemDC => _memDC;
    /// <summary>width / height of each content sprite, same order as the tokens.</summary>
    public IReadOnlyList<float> Aspects => _sprites.Select(s => s.Aspect).ToList();
    public IReadOnlyList<string> Tokens => _tokens;

    public Renderer()
    {
        _factory = D2D1.D2D1CreateFactory<ID2D1Factory>(Vortice.Direct2D1.FactoryType.SingleThreaded);
        _dwrite = DWrite.DWriteCreateFactory<IDWriteFactory>(Vortice.DirectWrite.FactoryType.Shared);
        // Segoe UI for letters (incl. Vietnamese); DirectWrite falls back to Segoe UI Emoji for emoji.
        _format = _dwrite.CreateTextFormat("Segoe UI", Vortice.DirectWrite.FontWeight.SemiBold,
            Vortice.DirectWrite.FontStyle.Normal, Vortice.DirectWrite.FontStretch.Normal, SpritePx * 0.72f);
        _format.WordWrapping = WordWrapping.NoWrap;
        _memDC = Native.CreateCompatibleDC(IntPtr.Zero);
        CreateTarget();
    }

    void CreateTarget()
    {
        var props = new RenderTargetProperties
        {
            Type = RenderTargetType.Default,
            PixelFormat = new Vortice.DCommon.PixelFormat(Format.B8G8R8A8_UNorm, Vortice.DCommon.AlphaMode.Premultiplied),
            DpiX = 96, DpiY = 96,           // 1 DIP = 1 pixel, we work in physical pixels
            Usage = RenderTargetUsage.None,
            MinLevel = Vortice.Direct2D1.FeatureLevel.Default,
        };
        _rt = _factory.CreateDCRenderTarget(props);
        _rt.TextAntialiasMode = Vortice.Direct2D1.TextAntialiasMode.Grayscale; // ClearType breaks on transparent bg
        _dc = _rt.QueryInterfaceOrNull<ID2D1DeviceContext>();
        BuildSprites();
        BuildGlow();
    }

    /// <summary>What the particles look like: one sprite per token, text drawn in <paramref name="color"/>.</summary>
    public void SetContent(IReadOnlyList<string> tokens, Color color)
    {
        if (tokens.Count == 0) tokens = new[] { "⭐" };
        if (tokens.SequenceEqual(_tokens) && color.ToArgb() == _color.ToArgb() && _sprites.Count > 0) return;
        _tokens = tokens.ToList();
        _color = color;
        BuildSprites();
    }

    /// <summary>Color of the light motes (Glow animation).</summary>
    public void SetGlowColor(Color color)
    {
        if (color.ToArgb() == _glowColor.ToArgb() && _glow.Count > 0) return;
        _glowColor = color;
        BuildGlow();
    }

    /// <summary>True if overlapping motes add up their light (needs the Direct2D 1.1 interface).</summary>
    public bool Additive => _dc != null;

    void BuildGlow()
    {
        foreach (var g in _glow) g.Dispose();
        _glow.Clear();
        // A few nearby tints so a swarm doesn't look flat: the color itself, hue a bit either way, and a paler one.
        var c = _glowColor;
        Color[] tints = { c, ShiftHue(c, 14), ShiftHue(c, -14), Mix(c, Color.White, 0.35f) };
        foreach (var t in tints.Take(ParticleSystem.GlowTints)) _glow.Add(MakeGlow(t));
    }

    const int GlowPx = 128;

    GlowSprite MakeGlow(Color c)
    {
        EnsureDib(GlowPx, GlowPx);
        _rt.BindDC(_memDC, new Vortice.RawRect(0, 0, GlowPx, GlowPx));
        // Halo: two gaussians (tight + wide) so it looks like light scattering, not a flat disc.
        var halo = Radial(r =>
        {
            float a = 0.75f * MathF.Exp(-MathF.Pow(r / 0.2f, 2)) + 0.38f * MathF.Exp(-MathF.Pow(r / 0.5f, 2));
            return (c, a * (1 - r * r));
        });
        // Core: white-hot center fading into the color.
        var core = Radial(r =>
        {
            var col = Mix(Color.White, c, Math.Clamp(r * 1.8f, 0, 1));
            float a = MathF.Exp(-MathF.Pow(r / 0.38f, 2)) * (1 - r * r);
            return (col, a);
        });
        // Flare: thin horizontal + vertical streaks, like light catching a camera lens.
        var flare = _rt.CreateCompatibleRenderTarget(new Vortice.Mathematics.Size(GlowPx, GlowPx), null, null, CompatibleRenderTargetOptions.None);
        flare.BeginDraw();
        flare.Clear(new Color4(0, 0, 0, 0));
        using (var stops = Stops(flare, r => (Mix(Color.White, c, r), MathF.Pow(1 - r, 2.2f))))
        using (var b = flare.CreateRadialGradientBrush(new RadialGradientBrushProperties(new Vector2(GlowPx / 2f), Vector2.Zero, GlowPx / 2f, GlowPx / 30f), stops))
        using (var b2 = flare.CreateRadialGradientBrush(new RadialGradientBrushProperties(new Vector2(GlowPx / 2f), Vector2.Zero, GlowPx / 30f, GlowPx / 2f), stops))
        {
            flare.FillRectangle(new Rect(0, 0, GlowPx, GlowPx), b);
            flare.FillRectangle(new Rect(0, 0, GlowPx, GlowPx), b2);
        }
        flare.EndDraw();
        return new GlowSprite(halo, core, new Sprite(flare, flare.Bitmap, 1));
    }

    /// <summary>A round sprite whose color/alpha at distance r (0 center .. 1 edge) comes from <paramref name="f"/>.</summary>
    Sprite Radial(Func<float, (Color c, float a)> f)
    {
        var brt = _rt.CreateCompatibleRenderTarget(new Vortice.Mathematics.Size(GlowPx, GlowPx), null, null, CompatibleRenderTargetOptions.None);
        brt.BeginDraw();
        brt.Clear(new Color4(0, 0, 0, 0));
        using (var stops = Stops(brt, f))
        using (var b = brt.CreateRadialGradientBrush(new RadialGradientBrushProperties(new Vector2(GlowPx / 2f), Vector2.Zero, GlowPx / 2f, GlowPx / 2f), stops))
            brt.FillRectangle(new Rect(0, 0, GlowPx, GlowPx), b);
        brt.EndDraw();
        return new Sprite(brt, brt.Bitmap, 1);
    }

    static ID2D1GradientStopCollection Stops(ID2D1RenderTarget rt, Func<float, (Color c, float a)> f)
    {
        const int N = 24;   // enough stops that the falloff curve is smooth
        var stops = new GradientStop[N + 1];
        for (int i = 0; i <= N; i++)
        {
            float r = i / (float)N;
            var (c, a) = f(r);
            stops[i] = new GradientStop(r, new Color4(c.R / 255f, c.G / 255f, c.B / 255f, Math.Clamp(a, 0, 1)));
        }
        return rt.CreateGradientStopCollection(stops, Gamma.Linear, ExtendMode.Clamp);
    }

    static Color Mix(Color a, Color b, float t) => Color.FromArgb(
        (int)(a.R + (b.R - a.R) * t), (int)(a.G + (b.G - a.G) * t), (int)(a.B + (b.B - a.B) * t));

    static Color ShiftHue(Color c, float degrees)
    {
        // HSV round trip (System.Drawing only gives HSL getters).
        float r = c.R / 255f, g = c.G / 255f, b = c.B / 255f;
        float max = MathF.Max(r, MathF.Max(g, b)), min = MathF.Min(r, MathF.Min(g, b)), d = max - min;
        if (d < 0.01f) return c;   // gray/white: no hue to shift
        float h = max == r ? (g - b) / d % 6 : max == g ? (b - r) / d + 2 : (r - g) / d + 4;
        h = ((h * 60 + degrees) % 360 + 360) % 360;
        float s = d / max, v = max;
        float cc = v * s, x = cc * (1 - MathF.Abs(h / 60 % 2 - 1)), m = v - cc;
        var (r1, g1, b1) = (int)(h / 60) switch
        {
            0 => (cc, x, 0f), 1 => (x, cc, 0f), 2 => (0f, cc, x), 3 => (0f, x, cc), 4 => (x, 0f, cc), _ => (cc, 0f, x),
        };
        return Color.FromArgb((int)((r1 + m) * 255), (int)((g1 + m) * 255), (int)((b1 + m) * 255));
    }

    void EnsureDib(int w, int h)
    {
        if (w <= _dibW && h <= _dibH) return;
        // Grow with headroom so a growing trail doesn't reallocate every frame.
        int nw = Math.Max(w, _dibW), nh = Math.Max(h, _dibH);
        nw = (nw + 255) & ~255; nh = (nh + 255) & ~255;
        var bmi = new Native.BITMAPINFOHEADER
        {
            biSize = System.Runtime.InteropServices.Marshal.SizeOf<Native.BITMAPINFOHEADER>(),
            biWidth = nw, biHeight = -nh,   // negative = top-down rows
            biPlanes = 1, biBitCount = 32,
        };
        var dib = Native.CreateDIBSection(IntPtr.Zero, ref bmi, 0, out var bits, IntPtr.Zero, 0);
        if (dib == IntPtr.Zero) throw new InvalidOperationException("CreateDIBSection failed");
        var old = Native.SelectObject(_memDC, dib);
        if (_dib != IntPtr.Zero) Native.DeleteObject(_dib); else _oldBmp = old;
        _dib = dib; _bits = bits; _dibW = nw; _dibH = nh;
    }

    void BuildSprites()
    {
        foreach (var sp in _sprites) sp.Dispose();
        _sprites.Clear();
        foreach (var t in _tokens) _sprites.Add(MakeSprite(t, _color));
    }

    /// <summary>
    /// Rasterizes one token. Emoji keep their own colors (EnableColorFont); letters use the brush color.
    /// A soft dark shadow underneath keeps white text readable on light backgrounds.
    /// </summary>
    Sprite MakeSprite(string text, Color color)
    {
        using var layout = _dwrite.CreateTextLayout(text, _format, 4096, SpritePx);
        var m = layout.Metrics;
        int w = Math.Clamp((int)MathF.Ceiling(m.WidthIncludingTrailingWhitespace) + Pad * 2, SpritePx / 2, SpritePx * 8);
        int h = SpritePx;

        EnsureDib(w, h);
        _rt.BindDC(_memDC, new Vortice.RawRect(0, 0, w, h));
        var brt = _rt.CreateCompatibleRenderTarget(new Vortice.Mathematics.Size(w, h), null, null, CompatibleRenderTargetOptions.None);
        using var shadow = brt.CreateSolidColorBrush(new Color4(0, 0, 0, 0.35f));
        using var brush = brt.CreateSolidColorBrush(new Color4(color.R / 255f, color.G / 255f, color.B / 255f, 1));
        brt.TextAntialiasMode = Vortice.Direct2D1.TextAntialiasMode.Grayscale;
        var origin = new Vector2((w - m.WidthIncludingTrailingWhitespace) / 2, (h - m.Height) / 2);
        brt.BeginDraw();
        brt.Clear(new Color4(0, 0, 0, 0));
        // Shadow pass without color fonts = a dark silhouette of the glyphs.
        brt.DrawTextLayout(origin + new Vector2(1.5f, 2f), layout, shadow, DrawTextOptions.NoSnap);
        brt.DrawTextLayout(origin, layout, brush, DrawTextOptions.EnableColorFont | DrawTextOptions.NoSnap);
        brt.EndDraw();
        return new Sprite(brt, brt.Bitmap, w / (float)h);
    }

    /// <summary>Draws all particles into the DIB. (originX, originY) is the screen position of pixel (0,0).</summary>
    public void Render(ParticleSystem ps, int originX, int originY, int w, int h)
    {
        EnsureDib(w, h);
        _rt.BindDC(_memDC, new Vortice.RawRect(0, 0, w, h));
        _rt.BeginDraw();
        _rt.Clear(new Color4(0, 0, 0, 0));
        // Light adds up: overlapping motes get brighter (towards white) instead of covering each other.
        if (_dc != null && ps.Items.Any(p => p.Anim == Anim.Glow)) _dc.PrimitiveBlend = PrimitiveBlend.Add;
        foreach (var p in ps.Items)
        {
            if (p.Anim == Anim.Glow) { DrawGlow(p, originX, originY); continue; }
            float op = ParticleSystem.Opacity(p);
            if (op <= 0.01f) continue;
            float size = p.Size * ParticleSystem.Scale(p);
            var sp = _sprites[p.Sprite % _sprites.Count];
            float wid = size * sp.Aspect;
            _rt.Transform = Matrix3x2.CreateRotation(p.Rot) * Matrix3x2.CreateTranslation(p.X - originX, p.Y - originY);
            _rt.DrawBitmap(sp.Bitmap, new Rect(-wid / 2, -size / 2, wid, size), op,
                Vortice.Direct2D1.BitmapInterpolationMode.Linear, null);
        }
        _rt.Transform = Matrix3x2.Identity;
        if (_dc != null) _dc.PrimitiveBlend = PrimitiveBlend.SourceOver;
        var hr = _rt.EndDraw();
        if (hr.Failure)
        {
            // Device lost (driver reset, RDP, ...): rebuild everything and skip this frame.
            foreach (var sp in _sprites) sp.Dispose();
            _sprites.Clear();
            foreach (var g in _glow) g.Dispose();
            _glow.Clear();
            _dc?.Dispose(); _dc = null;
            _rt.Dispose();
            CreateTarget();
        }
    }

    void DrawGlow(in Particle p, int originX, int originY)
    {
        float op = ParticleSystem.Opacity(p);
        if (op <= 0.01f) return;
        float b = ParticleSystem.Brightness(p);
        float core = p.Size * ParticleSystem.Scale(p);
        var g = _glow[p.Sprite % _glow.Count];
        float x = p.X - originX, y = p.Y - originY;
        _rt.Transform = Matrix3x2.Identity;

        void Draw(Sprite t, float size, float alpha)
        {
            if (alpha <= 0.01f) return;
            _rt.DrawBitmap(t.Bitmap, new Rect(x - size / 2, y - size / 2, size, size), Math.Min(1, alpha),
                Vortice.Direct2D1.BitmapInterpolationMode.Linear, null);
        }
        // Halo breathes with the blink; the core never fully goes out, so you can follow each mote.
        Draw(g.Halo, core * ParticleSystem.HaloScale * (0.7f + 0.3f * b), op * (0.2f + 0.8f * b));
        Draw(g.Core, core * (0.8f + 0.4f * b), op * (0.45f + 0.55f * b));
        if (b > 0.6f) Draw(g.Flare, core * ParticleSystem.HaloScale * 0.65f, op * (b - 0.6f) / 0.4f * 0.45f);
    }

    /// <summary>A single bright mote as a square Bitmap (tray icon, menu, tests).</summary>
    public Bitmap GlowBitmap(int px, Color? color = null)
    {
        var keep = _glowColor;
        if (color is Color c) SetGlowColor(c);
        var g = _glow[0];
        EnsureDib(px, px);
        _rt.BindDC(_memDC, new Vortice.RawRect(0, 0, px, px));
        _rt.BeginDraw();
        _rt.Clear(new Color4(0, 0, 0, 0));
        if (_dc != null) _dc.PrimitiveBlend = PrimitiveBlend.Add;
        foreach (var (t, s, a) in new[] { (g.Halo, 1.15f, 1f), (g.Core, 0.55f, 1f), (g.Flare, 1f, 0.6f) })
        {
            float w = px * s;
            _rt.DrawBitmap(t.Bitmap, new Rect((px - w) / 2, (px - w) / 2, w, w), a, Vortice.Direct2D1.BitmapInterpolationMode.Linear, null);
        }
        if (_dc != null) _dc.PrimitiveBlend = PrimitiveBlend.SourceOver;
        _rt.EndDraw();
        var result = CopyToBitmap(px, px);
        if (color != null) SetGlowColor(keep);
        return result;
    }

    /// <summary>Copies the top-left w×h of the DIB into a premultiplied-alpha Bitmap (snapshots, tray icon, tests).</summary>
    public unsafe Bitmap CopyToBitmap(int w, int h)
    {
        var bmp = new Bitmap(w, h, System.Drawing.Imaging.PixelFormat.Format32bppPArgb);
        var data = bmp.LockBits(new Rectangle(0, 0, w, h), ImageLockMode.WriteOnly, System.Drawing.Imaging.PixelFormat.Format32bppPArgb);
        for (int y = 0; y < h; y++)
            Buffer.MemoryCopy((byte*)_bits + (long)y * _dibW * 4, (byte*)data.Scan0 + (long)y * data.Stride, w * 4, w * 4);
        bmp.UnlockBits(data);
        return bmp;
    }

    /// <summary>Any token as a square Bitmap (tray icon, menu, preset buttons, tests). Wide text is scaled to fit.</summary>
    public Bitmap TextBitmap(string text, int px, Color? color = null)
    {
        using var sp = MakeSprite(text, color ?? _color);
        float w = px, h = px / sp.Aspect;
        if (sp.Aspect < 1) { h = px; w = px * sp.Aspect; }
        EnsureDib(px, px);
        _rt.BindDC(_memDC, new Vortice.RawRect(0, 0, px, px));
        _rt.BeginDraw();
        _rt.Clear(new Color4(0, 0, 0, 0));
        _rt.DrawBitmap(sp.Bitmap, new Rect((px - w) / 2, (px - h) / 2, w, h), 1, Vortice.Direct2D1.BitmapInterpolationMode.Linear, null);
        _rt.EndDraw();
        return CopyToBitmap(px, px);
    }

    public void Dispose()
    {
        foreach (var sp in _sprites) sp.Dispose();
        foreach (var g in _glow) g.Dispose();
        _dc?.Dispose();
        _rt.Dispose(); _format.Dispose(); _dwrite.Dispose(); _factory.Dispose();
        if (_memDC != IntPtr.Zero)
        {
            if (_oldBmp != IntPtr.Zero) Native.SelectObject(_memDC, _oldBmp);
            if (_dib != IntPtr.Zero) Native.DeleteObject(_dib);
            Native.DeleteDC(_memDC);
            _memDC = IntPtr.Zero;
        }
    }
}
