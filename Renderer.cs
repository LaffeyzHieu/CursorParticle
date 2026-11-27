using System.Drawing.Imaging;
using System.Numerics;
using Vortice.DCommon;
using Vortice.Direct2D1;
using Vortice.DirectWrite;
using Vortice.DXGI;
using Vortice.Mathematics;

namespace CursorParticles;

/// <summary>
/// Draws particles with Direct2D into a GDI DIB section, which UpdateLayeredWindow then puts on screen.
/// Direct2D is used (instead of GDI+) because it can draw *color* emoji from Segoe UI Emoji.
/// Each emoji is rasterized once into a sprite; every frame is just "draw sprite N times".
/// </summary>
public sealed class Renderer : IDisposable
{
    public const int SpritePx = 72;

    public static readonly Dictionary<Kind, string> Emoji = new()
    {
        [Kind.Fire] = "🔥", [Kind.Sparkle] = "✨", [Kind.Star] = "⭐", [Kind.Comet] = "☄️",
    };

    readonly ID2D1Factory _factory;
    readonly IDWriteFactory _dwrite;
    ID2D1DCRenderTarget _rt = null!;
    readonly Dictionary<Kind, ID2D1Bitmap> _sprites = new();
    readonly List<ID2D1BitmapRenderTarget> _spriteTargets = new();

    IntPtr _memDC, _dib, _oldBmp, _bits;
    int _dibW, _dibH;

    public IntPtr MemDC => _memDC;

    public Renderer()
    {
        _factory = D2D1.D2D1CreateFactory<ID2D1Factory>(Vortice.Direct2D1.FactoryType.SingleThreaded);
        _dwrite = DWrite.DWriteCreateFactory<IDWriteFactory>(Vortice.DirectWrite.FactoryType.Shared);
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
        foreach (var s in _sprites.Values) s.Dispose();
        foreach (var t in _spriteTargets) t.Dispose();
        _sprites.Clear(); _spriteTargets.Clear();

        EnsureDib(SpritePx, SpritePx);
        _rt.BindDC(_memDC, new Vortice.RawRect(0, 0, SpritePx, SpritePx));
        using var format = _dwrite.CreateTextFormat("Segoe UI Emoji", Vortice.DirectWrite.FontWeight.Normal,
            Vortice.DirectWrite.FontStyle.Normal, Vortice.DirectWrite.FontStretch.Normal, SpritePx * 0.72f);
        format.TextAlignment = TextAlignment.Center;
        format.ParagraphAlignment = ParagraphAlignment.Center;

        foreach (var (kind, text) in Emoji)
        {
            var brt = _rt.CreateCompatibleRenderTarget(new Vortice.Mathematics.Size(SpritePx, SpritePx), null, null,
                CompatibleRenderTargetOptions.None);
            using var brush = brt.CreateSolidColorBrush(new Color4(1, 1, 1, 1));
            brt.TextAntialiasMode = Vortice.Direct2D1.TextAntialiasMode.Grayscale;
            brt.BeginDraw();
            brt.Clear(new Color4(0, 0, 0, 0));
            brt.DrawText(text, format, new Rect(0, 0, SpritePx, SpritePx), brush,
                DrawTextOptions.EnableColorFont | DrawTextOptions.NoSnap, MeasuringMode.Natural);
            brt.EndDraw();
            _sprites[kind] = brt.Bitmap;
            _spriteTargets.Add(brt);   // keep the target alive with its bitmap
        }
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
            _rt.Transform = Matrix3x2.CreateRotation(p.Rot) * Matrix3x2.CreateTranslation(p.X - originX, p.Y - originY);
            _rt.DrawBitmap(_sprites[p.Kind], new Rect(-size / 2, -size / 2, size, size), op,
                Vortice.Direct2D1.BitmapInterpolationMode.Linear, null);
        }
        _rt.Transform = Matrix3x2.Identity;
        var hr = _rt.EndDraw();
        if (hr.Failure)
        {
            // Device lost (driver reset, RDP, ...): rebuild everything and skip this frame.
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

    /// <summary>A single emoji sprite as a Bitmap, e.g. for the tray icon and menu.</summary>
    public Bitmap SpriteBitmap(Kind kind, int px)
    {
        EnsureDib(px, px);
        _rt.BindDC(_memDC, new Vortice.RawRect(0, 0, px, px));
        _rt.BeginDraw();
        _rt.Clear(new Color4(0, 0, 0, 0));
        _rt.DrawBitmap(_sprites[kind], new Rect(0, 0, px, px), 1, Vortice.Direct2D1.BitmapInterpolationMode.Linear, null);
        _rt.EndDraw();
        return CopyToBitmap(px, px);
    }

    public void Dispose()
    {
        foreach (var s in _sprites.Values) s.Dispose();
        foreach (var t in _spriteTargets) t.Dispose();
        _rt.Dispose(); _dwrite.Dispose(); _factory.Dispose();
        if (_memDC != IntPtr.Zero)
        {
            if (_oldBmp != IntPtr.Zero) Native.SelectObject(_memDC, _oldBmp);
            if (_dib != IntPtr.Zero) Native.DeleteObject(_dib);
            Native.DeleteDC(_memDC);
            _memDC = IntPtr.Zero;
        }
    }
}
