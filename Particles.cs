namespace CursorParticles;

public enum Kind { Fire, Sparkle, Star, Comet }

/// <summary>Which emoji the trail spawns. Mix = random per particle.</summary>
public enum Mode { Fire, Sparkle, Star, Comet, Mix }

public struct Particle
{
    public Kind Kind;
    public float X, Y, VX, VY;      // pixels, pixels/second (screen coords, y points down)
    public float Age, Life;         // seconds
    public float Size;              // pixels
    public float Rot, VRot;         // radians, radians/second
    public float Phase;             // random offset for twinkle/wobble

    public readonly float T => Age / Life;  // 0..1 progress through its life
}

/// <summary>
/// Pure logic, no drawing: spawns particles along the cursor path and moves them.
/// Kept separate so --selftest can check it without a window.
/// </summary>
public sealed class ParticleSystem
{
    public readonly List<Particle> Items = new();
    public Mode Mode = Mode.Mix;
    public int MaxParticles = 500;
    public float Density = 1f;      // >1 = more particles per pixel moved
    public float LifeScale = 1f;    // >1 = particles live longer
    public float GravityScale = 1f; // >1 = stars/comets fall faster, 0 = they float
    public float SizeScale = 1f;

    readonly Random _rng;
    float _carry;                   // distance moved since the last spawn

    public ParticleSystem(int seed = 0) => _rng = seed == 0 ? new Random() : new Random(seed);

    float R(float a, float b) => a + (float)_rng.NextDouble() * (b - a);

    static float Spacing(Mode m) => m switch
    {
        Mode.Fire => 9, Mode.Sparkle => 12, Mode.Star => 20, Mode.Comet => 34, _ => 13,
    };

    Kind PickKind() => Mode switch
    {
        Mode.Fire => Kind.Fire, Mode.Sparkle => Kind.Sparkle, Mode.Star => Kind.Star, Mode.Comet => Kind.Comet,
        // Mix: comets are big, keep them rarer
        _ => _rng.Next(10) switch { < 3 => Kind.Fire, < 6 => Kind.Sparkle, < 9 => Kind.Star, _ => Kind.Comet },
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
        float spacing = Spacing(Mode) / MathF.Max(Density, 0.1f);
        _carry += dist;
        while (_carry >= spacing)
        {
            _carry -= spacing;
            float f = 1 - _carry / dist;            // position along this segment
            if (f < 0) f = 0;
            Spawn(PickKind(), x0 + dx * f, y0 + dy * f, vx, vy);
        }
    }

    public void Spawn(Kind k, float x, float y, float cvx, float cvy)
    {
        if (Items.Count >= MaxParticles) Items.RemoveAt(0);   // drop the oldest
        var p = new Particle { Kind = k, X = x + R(-4, 4), Y = y + R(-4, 4), Phase = R(0, MathF.Tau) };
        switch (k)
        {
            case Kind.Fire:     // rises and shrinks, a bit of the cursor's momentum
                p.Size = R(22, 34); p.Life = R(0.45f, 0.8f);
                p.VX = R(-25, 25) - cvx * 0.04f; p.VY = R(-120, -50);
                p.Rot = R(-0.25f, 0.25f);
                break;
            case Kind.Sparkle:  // pops out in a random direction, twinkles
                p.Size = R(14, 26); p.Life = R(0.4f, 0.75f);
                float a = R(0, MathF.Tau), s = R(20, 70);
                p.VX = MathF.Cos(a) * s; p.VY = MathF.Sin(a) * s;
                p.Rot = R(-0.4f, 0.4f);
                break;
            case Kind.Star:     // hops up a little, then falls with gravity, spinning
                p.Size = R(18, 30); p.Life = R(0.9f, 1.4f);
                p.VX = R(-70, 70) + cvx * 0.08f; p.VY = R(-160, -40);
                p.Rot = R(0, MathF.Tau); p.VRot = R(-5, 5);
                break;
            case Kind.Comet:    // flies backwards from the cursor's motion, falls, points where it flies
                p.Size = R(26, 36); p.Life = R(0.6f, 1.0f);
                p.VX = -cvx * 0.12f + R(-60, 60); p.VY = -cvy * 0.12f + R(-60, 20);
                break;
        }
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
            switch (p.Kind)
            {
                case Kind.Fire:
                    p.VY -= 140 * dt;                                       // hot air goes up
                    p.VX += MathF.Sin(p.Phase + p.Age * 14) * 160 * dt;     // flicker side to side
                    p.VX *= 1 - 2.5f * dt;
                    break;
                case Kind.Sparkle:
                    p.VX *= 1 - 3.5f * dt; p.VY *= 1 - 3.5f * dt;          // strong drag
                    p.VY += 25 * GravityScale * dt;
                    break;
                case Kind.Star:
                    p.VY += 520 * GravityScale * dt;                        // gravity
                    p.VX *= 1 - 0.8f * dt;
                    break;
                case Kind.Comet:
                    p.VY += 260 * GravityScale * dt;
                    p.VX *= 1 - 0.6f * dt;
                    // The ☄️ glyph's head points down-left (135°), so rotate it to face its velocity.
                    p.Rot = MathF.Atan2(p.VY, p.VX) - 3 * MathF.PI / 4;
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
        return p.Kind switch
        {
            Kind.Fire => (1 - 0.75f * t) * (0.92f + 0.08f * MathF.Sin(p.Phase + p.Age * 30)),
            Kind.Sparkle => (0.55f + 0.5f * MathF.Abs(MathF.Sin(p.Phase + p.Age * 16))) * (1 - 0.4f * t),
            Kind.Star => 1 - 0.35f * t,
            _ => 1 - 0.3f * t,
        };
    }

    /// <summary>Opacity 0..1: quick fade in, fade out at the end.</summary>
    public static float Opacity(in Particle p)
    {
        float t = p.T;
        float fadeIn = MathF.Min(1, p.Age / 0.05f);
        float fadeStart = p.Kind == Kind.Fire ? 0.35f : 0.6f;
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
            float h = p.Size * Scale(p) * 0.75f + 2;   // half-size incl. rotation (√2/2 ≈ 0.71)
            l = MathF.Min(l, p.X - h); t = MathF.Min(t, p.Y - h);
            r = MathF.Max(r, p.X + h); b = MathF.Max(b, p.Y + h);
        }
        int x = (int)MathF.Floor(l), y = (int)MathF.Floor(t);
        return new Rectangle(x, y, (int)MathF.Ceiling(r) - x, (int)MathF.Ceiling(b) - y);
    }
}
