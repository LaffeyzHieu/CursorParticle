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
        BuildSprites();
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
        foreach (var p in ps.Items)
        {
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
        var hr = _rt.EndDraw();
        if (hr.Failure)
        {
            // Device lost (driver reset, RDP, ...): rebuild everything and skip this frame.
            foreach (var sp in _sprites) sp.Dispose();
            _sprites.Clear();
            _rt.Dispose();
            CreateTarget();
        }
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
