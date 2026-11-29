using System.Globalization;

namespace CursorParticles;

/// <summary>How particles move. What they look like is separate (any emoji or text, see <see cref="Content"/>).</summary>
public enum Anim { Rise, Twinkle, Fall, Comet }

public struct Particle
{
    public Anim Anim;
    public int Sprite;              // index into the content tokens
    public float X, Y, VX, VY;      // pixels, pixels/second (screen coords, y points down)
    public float Age, Life;         // seconds
    public float Size;              // height in pixels (width = Size * aspect of its sprite)
    public float Rot, VRot;         // radians, radians/second
    public float Phase;             // random offset for twinkle/wobble

    public readonly float T => Age / Life;  // 0..1 progress through its life
}

/// <summary>Turns what the user typed into particle tokens.</summary>
public static class Content
{
    public const int MaxTokens = 24;

    /// <summary>
    /// "🔥 ✨ hello" → ["🔥", "✨", "hello"]. Runs of emoji without spaces are split per emoji
    /// ("💖🌸" → 2 particles); words with letters/digits stay whole.
    /// </summary>
    public static List<string> Tokenize(string? text)
    {
        var list = new List<string>();
        foreach (var word in (text ?? "").Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries))
        {
            if (word.Any(char.IsLetterOrDigit)) list.Add(Truncate(word, 20));
            else
            {
                var e = StringInfo.GetTextElementEnumerator(word);   // keeps 👨‍👩‍👧 / ☄️ together
                while (e.MoveNext()) list.Add((string)e.Current);
            }
            if (list.Count >= MaxTokens) break;
        }
        if (list.Count > MaxTokens) list.RemoveRange(MaxTokens, list.Count - MaxTokens);
        return list;
    }

    static string Truncate(string s, int maxElements)
    {
        var si = new StringInfo(s);
        return si.LengthInTextElements <= maxElements ? s : si.SubstringByTextElements(0, maxElements);
    }

    /// <summary>
    /// Some emoji are drawn "pointing" somewhere; the comet animation turns them to face where they fly.
    /// Angle (radians, screen coords) of where the glyph's head points; null = keep it upright.
    /// </summary>
    public static float? HeadAngle(string token) => token.TrimEnd('️') switch
    {
        "☄" => 3 * MathF.PI / 4,       // head bottom-left
        "🚀" => -MathF.PI / 4,          // nose top-right
        "✈" => -MathF.PI / 4,
        "🛸" or "🌠" => MathF.PI * 0.8f,
        _ => null,
    };
}

/// <summary>
/// Pure logic, no drawing: spawns particles along the cursor path and moves them.
/// Kept separate so --selftest can check it without a window.
/// </summary>
public sealed class ParticleSystem
{
    public readonly List<Particle> Items = new();
    public Anim Anim = Anim.Fall;
    public int MaxParticles = 500;
    public float Density = 1f;      // >1 = more particles per pixel moved
    public float LifeScale = 1f;    // >1 = particles live longer
    public float GravityScale = 1f; // >1 = falling animations fall faster, 0 = they float
    public float SizeScale = 1f;

    /// <summary>Per content token: width/height, and where its head points (comet). Set by the owner.</summary>
    public float[] Aspects = { 1f };
    public float?[] HeadAngles = { null };

    readonly Random _rng;
    float _carry;                   // distance moved since the last spawn

    public ParticleSystem(int seed = 0) => _rng = seed == 0 ? new Random() : new Random(seed);

    float R(float a, float b) => a + (float)_rng.NextDouble() * (b - a);

    public void SetContent(IReadOnlyList<string> tokens, IReadOnlyList<float> aspects)
    {
        Aspects = aspects.ToArray();
        HeadAngles = tokens.Select(Content.HeadAngle).ToArray();
    }

    float Aspect(int sprite) => Aspects.Length == 0 ? 1 : Aspects[sprite % Aspects.Length];

    static float Spacing(Anim a) => a switch
    {
        Anim.Rise => 9, Anim.Twinkle => 12, Anim.Fall => 20, _ => 34,
    };

    /// <summary>The cursor moved from (x0,y0) to (x1,y1) during dt seconds.</summary>
    public void Move(float x0, float y0, float x1, float y1, float dt)
    {
        float dx = x1 - x0, dy = y1 - y0;
        float dist = MathF.Sqrt(dx * dx + dy * dy);
        if (dist < 0.5f) return;
        // Teleports (e.g. jumping to another monitor) shouldn't draw a line of particles across the screen.
        if (dist > 600) { _carry = 0; return; }

        float vx = dx / MathF.Max(dt, 0.001f), vy = dy / MathF.Max(dt, 0.001f);
        // Wide text particles need more room or they pile into a smear.
        float avgAspect = Aspects.Length == 0 ? 1 : MathF.Max(1, Aspects.Average());
        float spacing = Spacing(Anim) * MathF.Sqrt(avgAspect) / MathF.Max(Density, 0.1f);
        _carry += dist;
        while (_carry >= spacing)
        {
            _carry -= spacing;
            float f = 1 - _carry / dist;            // position along this segment
            if (f < 0) f = 0;
            Spawn(x0 + dx * f, y0 + dy * f, vx, vy);
        }
    }

    public void Spawn(float x, float y, float cvx, float cvy, int sprite = -1)
    {
        if (Items.Count >= MaxParticles) Items.RemoveAt(0);   // drop the oldest
        var p = new Particle
        {
            Anim = Anim, X = x + R(-4, 4), Y = y + R(-4, 4), Phase = R(0, MathF.Tau),
            Sprite = sprite >= 0 ? sprite : _rng.Next(Math.Max(1, Aspects.Length)),
        };
        switch (Anim)
        {
            case Anim.Rise:     // rises and shrinks, a bit of the cursor's momentum (fire)
                p.Size = R(22, 34); p.Life = R(0.45f, 0.8f);
                p.VX = R(-25, 25) - cvx * 0.04f; p.VY = R(-120, -50);
                p.Rot = R(-0.25f, 0.25f);
                break;
            case Anim.Twinkle:  // pops out in a random direction, twinkles (sparkles)
                p.Size = R(14, 26); p.Life = R(0.4f, 0.75f);
                float a = R(0, MathF.Tau), s = R(20, 70);
                p.VX = MathF.Cos(a) * s; p.VY = MathF.Sin(a) * s;
                p.Rot = R(-0.4f, 0.4f);
                break;
            case Anim.Fall:     // hops up a little, then falls with gravity, spinning (stars)
                p.Size = R(18, 30); p.Life = R(0.9f, 1.4f);
                p.VX = R(-70, 70) + cvx * 0.08f; p.VY = R(-160, -40);
                p.Rot = R(0, MathF.Tau); p.VRot = R(-5, 5);
                break;
            case Anim.Comet:    // flies backwards from the cursor's motion, falls, faces where it flies
                p.Size = R(26, 36); p.Life = R(0.6f, 1.0f);
                p.VX = -cvx * 0.12f + R(-60, 60); p.VY = -cvy * 0.12f + R(-60, 20);
                break;
        }
        // Letters only fill ~half the line height, so words need a bigger box than emoji to be readable.
        float aspect = Aspect(p.Sprite);
        if (aspect > 1.3f) p.Size *= 1.35f;
        if (aspect > 1.3f && Anim == Anim.Fall) p.VRot *= 0.35f;   // long words spinning fast are unreadable
        p.Size *= SizeScale;
        p.Life *= LifeScale;
        Items.Add(p);
    }

    public void Update(float dt)
    {
        for (int i = Items.Count - 1; i >= 0; i--)
        {
            var p = Items[i];
            p.Age += dt;
            if (p.Age >= p.Life) { Items.RemoveAt(i); continue; }
            switch (p.Anim)
            {
                case Anim.Rise:
                    p.VY -= 140 * dt;                                       // hot air goes up
                    p.VX += MathF.Sin(p.Phase + p.Age * 14) * 160 * dt;     // flicker side to side
                    p.VX *= 1 - 2.5f * dt;
                    break;
                case Anim.Twinkle:
                    p.VX *= 1 - 3.5f * dt; p.VY *= 1 - 3.5f * dt;          // strong drag
                    p.VY += 25 * GravityScale * dt;
                    break;
                case Anim.Fall:
                    p.VY += 520 * GravityScale * dt;                        // gravity
                    p.VX *= 1 - 0.8f * dt;
                    break;
                case Anim.Comet:
                    p.VY += 260 * GravityScale * dt;
                    p.VX *= 1 - 0.6f * dt;
                    var head = HeadAngles.Length == 0 ? null : HeadAngles[p.Sprite % HeadAngles.Length];
                    p.Rot = head is float h
                        ? MathF.Atan2(p.VY, p.VX) - h                       // ☄️ 🚀: point where it flies
                        : Math.Clamp(p.VX * 0.002f, -0.4f, 0.4f);           // others: just lean a bit
                    break;
            }
            p.X += p.VX * dt; p.Y += p.VY * dt; p.Rot += p.VRot * dt;
            Items[i] = p;
        }
    }

    /// <summary>Visual scale multiplier for a particle right now.</summary>
    public static float Scale(in Particle p)
    {
        float t = p.T;
        return p.Anim switch
        {
            Anim.Rise => (1 - 0.75f * t) * (0.92f + 0.08f * MathF.Sin(p.Phase + p.Age * 30)),
            Anim.Twinkle => (0.55f + 0.5f * MathF.Abs(MathF.Sin(p.Phase + p.Age * 16))) * (1 - 0.4f * t),
            Anim.Fall => 1 - 0.35f * t,
            _ => 1 - 0.3f * t,
        };
    }

    /// <summary>Opacity 0..1: quick fade in, fade out at the end.</summary>
    public static float Opacity(in Particle p)
    {
        float t = p.T;
        float fadeIn = MathF.Min(1, p.Age / 0.05f);
        float fadeStart = p.Anim == Anim.Rise ? 0.35f : 0.6f;
        float fadeOut = t < fadeStart ? 1 : 1 - (t - fadeStart) / (1 - fadeStart);
        return Math.Clamp(fadeIn * fadeOut, 0, 1);
    }

    /// <summary>Screen rectangle that contains every particle (rounded out), or Empty.</summary>
    public Rectangle Bounds()
    {
        if (Items.Count == 0) return Rectangle.Empty;
        float l = float.MaxValue, t = float.MaxValue, r = float.MinValue, b = float.MinValue;
        foreach (var p in Items)
        {
            float hgt = p.Size * Scale(p), wid = hgt * Aspect(p.Sprite);
            // Rotated box fits in a circle of half its diagonal.
            float h = MathF.Sqrt(wid * wid + hgt * hgt) / 2 + 2;
            l = MathF.Min(l, p.X - h); t = MathF.Min(t, p.Y - h);
            r = MathF.Max(r, p.X + h); b = MathF.Max(b, p.Y + h);
        }
        int x = (int)MathF.Floor(l), y = (int)MathF.Floor(t);
        return new Rectangle(x, y, (int)MathF.Ceiling(r) - x, (int)MathF.Ceiling(b) - y);
    }
}
