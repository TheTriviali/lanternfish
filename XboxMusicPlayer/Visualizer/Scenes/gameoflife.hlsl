#include "_common.hlsli"

// Psychedelic Conway's Game of Life over a day/night cycle, running off the
// PreviousFrame feedback texture (t1).
//
// Two layers share the one feedback buffer:
//
//   ALPHA  = the authoritative cell state (1.0 alive / 0.5 dead). Alpha is not shown on
//            screen, which frees the entire RGB range for colour. Both values are kept
//            fairly opaque as a hedge in case a compositor ever honours the channel.
//   RGB    = life glow + comet trails, fed back through a slow rotate+zoom and an
//            exponential fade. Nothing reads RGB back as state, so it can do what it
//            likes.
//
// The simulation is stepped far slower than the render rate. Evaluating Life at 60Hz
// turns generations over faster than the eye resolves and the board reads as television
// static; at ~11Hz you can actually watch gliders glide.
//
// FEEDBACK STABILITY: whatever this shader returns becomes next frame's input, so the
// trail layer's per-frame gain must stay below 1 or the screen blooms to white. Two
// consequences run through this file:
//   * The bead halo is computed analytically from neighbouring cells rather than by
//     blurring the buffer - summing a blur back in would push the gain over 1.
//   * The sky is NOT part of the feedback layer. A constant additive term would settle
//     at sky/(1-decay), roughly 25x, and white out almost immediately. Because the sky
//     is a pure function of (uv, time) it can be evaluated at the warped coordinate and
//     subtracted back off when the buffer is read, leaving only the life layer to decay.

static const float  CellSize       = 7.0;
static const float  StepsPerSecond = 11.0;
static const float  TrailFadeRate  = 3.2;              // higher = shorter, punchier trails
static const float  SwirlRate      = 0.18;             // radians/sec of glow rotation
static const float  ZoomRate       = 0.05;             // per-sec drift of the glow
static const float2 NurseryTiles   = float2(7.0, 4.0); // stratification grid
static const float  ColonyRadius   = 4.5;              // in cells, uniform
static const float  DayLength      = 30.0;             // seconds per full day/night cycle

// Hash without sine (Dave Hoskins). The usual frac(p*123.34) style hash bands badly on
// lattice inputs like tile indices, which showed up as the same regions winning the
// colonisation roll over and over.
float Hash21(float2 p)
{
    float3 p3 = frac(p.xyx * 0.1031);
    p3 += dot(p3, p3.yzx + 33.33);
    return frac((p3.x + p3.y) * p3.z);
}

float2 Hash22(float2 p)
{
    float3 p3 = frac(p.xyx * float3(0.1031, 0.1030, 0.0973));
    p3 += dot(p3, p3.yzx + 33.33);
    return frac((p3.xx + p3.yz) * p3.zy);
}

// Iñigo Quílez cosine palette - cheap, smooth, loops seamlessly in hue.
float3 Palette(float t)
{
    return 0.5 + 0.5 * cos(6.28318 * (t + float3(0.0, 0.33, 0.67)));
}

// 1 at high noon, 0 at midnight. The smoothstep makes the cycle dwell at full day and
// full night rather than sweeping linearly through both.
float DayAmount(float t)
{
    return smoothstep(0.15, 0.85, 0.5 + 0.5 * cos(frac(t / DayLength) * 6.28318));
}

// Background sky: stars at night, sun and godrays by day, warm light at the crossover.
// Must stay a pure function of (uv, t) - the feedback un-mixing above depends on being
// able to reproduce exactly what was written on a previous frame at a shifted position.
float3 Sky(float2 uv, float2 res, float aspect, float t, float level, float mid)
{
    float cycle = frac(t / DayLength);
    float day   = DayAmount(t);
    float night = 1.0 - day;

    // Real daylight overhead, near-black at midnight, so the cycle actually reads as
    // one. The bead exposure below compensates so they stay legible against the lighter
    // daytime sky.
    float3 col = lerp(float3(0.002, 0.004, 0.012), float3(0.11, 0.15, 0.24), day);
    col += day * float3(0.035, 0.030, 0.020) * uv.y;   // lighter toward the horizon

    // Dawn/dusk warmth, peaking when the sun is near the horizon.
    col += float3(0.10, 0.035, 0.010) * (4.0 * day * night);

    if (night > 0.01)
    {
        // One star per grid cell, jittered inside it, most cells empty. Aspect-corrected
        // so stars stay round on a wide window.
        float2 sp   = uv * float2(aspect, 1.0) * 90.0;
        float2 cell = floor(sp);
        float2 f    = frac(sp);

        // Softer than a true point: the feedback un-mix samples the buffer with bilinear
        // filtering but evaluates this function at a point, so a one-pixel spike would
        // not cancel exactly and would smear faint ghosts behind every star.
        float present  = step(0.86, Hash21(cell + 7.7));
        float d        = length(f - Hash22(cell));
        float twinkle  = 0.55 + 0.45 * sin(t * 2.5 + Hash21(cell * 1.3) * 6.28318);
        float star     = pow(saturate(1.0 - d * 2.2), 14.0) * present * twinkle;

        col += star * night * float3(0.90, 0.95, 1.00) * (0.8 + level * 0.6);
    }

    if (day > 0.01)
    {
        // Sun arcs across the sky over the cycle: high at noon, off-screen at midnight.
        // uv.y is 0 at the top of the screen, so smaller y is higher.
        float2 sun = float2(0.5 + 0.50 * sin(cycle * 6.28318),
                            0.55 - 0.45 * cos(cycle * 6.28318));

        // The sun and its shafts are evaluated once per CELL rather than per pixel, then
        // drawn as a soft dot inside that cell, so they break up into the same chunky
        // glowing grid as the life forms instead of resolving smoothly.
        float2 cp           = uv * res / CellSize;
        float2 cellCenterUV = (floor(cp) + 0.5) * CellSize / res;

        float2 dir = (cellCenterUV - sun) * float2(aspect, 1.0);
        float  r   = length(dir);
        float  ang = atan2(dir.y, dir.x);

        // Two beating angular frequencies so the shafts don't read as a regular fan.
        float rays = (0.5 + 0.5 * sin(ang * 26.0 + t * 0.60))
                   * (0.5 + 0.5 * sin(ang * 11.0 - t * 0.35));
        rays = pow(saturate(rays), 2.5);

        float shafts = rays * exp(-r * 1.6) * (0.55 + mid * 0.90);
        float disc   = exp(-r * r * 90.0) * 1.20 + exp(-r * 4.5) * 0.35;
        float field  = shafts * 0.5 + disc;

        // The dot grows with intensity and falls to zero at the cell edge. That last
        // part matters: the feedback un-mix samples the buffer with bilinear filtering
        // while evaluating this function at a point, so a hard cell-to-cell step would
        // leave a shimmering residue around every block edge.
        float2 local   = frac(cp) - 0.5;
        float  dl      = length(local) * 2.0;
        float  dotMask = 1.0 - smoothstep(0.15 + 0.55 * saturate(field), 1.0, dl);

        col += lerp(float3(1.00, 0.78, 0.45), float3(1.00, 0.92, 0.75), saturate(disc))
             * field * dotMask * day;
    }

    return col;
}

// Reads a cell's alive bit out of the feedback buffer's alpha. Load() rather than
// Sample() so the linear sampler cannot bleed neighbouring cells together and corrupt
// the neighbour count. Alpha is uniform across a cell even though RGB is shaded per
// pixel, so the centre texel is a valid representative.
bool CellAlive(float2 cellCoord, float2 res)
{
    float2 pixel = clamp((cellCoord + 0.5) * CellSize, float2(0, 0), res - 1.0);
    return PreviousFrame.Load(int3((int2)pixel, 0)).a > 0.75;
}

float4 main(float4 pos : SV_Position, float2 uv : TEXCOORD0) : SV_Target
{
    float2 res       = Resolution;
    float2 cellPos   = pos.xy / CellSize;      // continuous position in cell units
    float2 cellCoord = floor(cellPos);
    float2 gridSize  = ceil(res / CellSize);
    float  aspect    = res.x / max(res.y, 1.0);

    // Guard against a host that never fills DeltaTime in: without this the fade and
    // swirl would multiply by zero and the glow would saturate to white.
    float dt = (DeltaTime > 0.0) ? DeltaTime : (1.0 / 60.0);

    bool self = CellAlive(cellCoord, res);

    // One pass gathers both the neighbour count for the rule and the outer glow. Glow
    // is accumulated from each live cell's centre in continuous cell units, so it
    // spills across cell boundaries instead of being clipped to this cell's square.
    int   neighbors = 0;
    float outerGlow = self ? exp(-dot(cellPos - (cellCoord + 0.5), cellPos - (cellCoord + 0.5)) * 1.2) : 0.0;

    [unroll]
    for (int dy = -1; dy <= 1; dy++)
    {
        [unroll]
        for (int dx = -1; dx <= 1; dx++)
        {
            if (dx == 0 && dy == 0) continue;

            float2 offset = float2(dx, dy);

            // Wrapped grid, so gliders sail off one edge and return on the other rather
            // than dying against a hard border. The glow uses the unwrapped offset,
            // since visually it should fall off by true screen distance.
            float2 nc = fmod(cellCoord + offset + gridSize, gridSize);
            if (CellAlive(nc, res))
            {
                neighbors++;
                float2 delta = cellPos - (cellCoord + offset + 0.5);
                outerGlow += exp(-dot(delta, delta) * 1.2);
            }
        }
    }

    // Advance the simulation only on frames that cross a step boundary. Every other
    // frame carries state through untouched while the glow layer keeps animating, so
    // colour stays smooth at 60fps over an 11Hz simulation.
    bool doStep = (DeltaTime > 0.0)
        ? floor(Time * StepsPerSecond) != floor((Time - DeltaTime) * StepsPerSecond)
        : true;

    bool next = self;
    if (doStep)
    {
        // Standard B3/S23.
        next = self ? (neighbors == 2 || neighbors == 3) : (neighbors == 3);

        // STRATIFIED RECOLONISATION. Not keyed off a "first frame" test, because this
        // scene can be switched into at any time and inherits an empty buffer, so a
        // start-of-time seed would never fire and the board would stay dead forever.
        //
        // Rolling each block independently let colonies clump by luck and left whole
        // regions starved, so instead the screen is divided into a fixed tile grid and
        // every tile seeds exactly one colony per epoch at a random point inside itself.
        // That guarantees even coverage while staying organic. Each tile also carries a
        // phase offset so tiles fire staggered rather than all bursting on one frame.
        //
        // Colonies are blobs, not single cells: a lone cell dies instantly at 0
        // neighbours and would only flicker, whereas a blob is viable. The
        // empty-neighbourhood gate means this never overwrites established life.
        if (!self && neighbors == 0)
        {
            float2 tileSize = gridSize / NurseryTiles;
            float2 tile     = floor(cellCoord / tileSize);

            float phase = Hash21(tile + 5.0);
            float epoch = floor(Time * 0.45 + phase);

            // Inset the centre so colonies stay well inside their tile instead of
            // straddling the boundary, which would undo the even spacing.
            float2 jitter = Hash22(tile + epoch * 37.0) * 0.7 + 0.15;
            float2 center = (tile + jitter) * tileSize;

            if (length(cellCoord - center) < ColonyRadius)
                next = Hash21(cellCoord * 1.7 + epoch * 31.0) > 0.42;
        }

        // Bass drops a single coherent colony rather than scattering loose pixels - a
        // burst reads as a musical event, random specks just read as noise.
        if (Bass > 0.6)
        {
            float  beat   = floor(Time * 2.0);
            float2 center = Hash22(float2(beat, beat * 3.7)) * gridSize;
            if (length(cellCoord - center) < ColonyRadius)
                next = Hash21(cellCoord * 3.1 + beat * 19.0) > 0.4;
        }
    }

    // ---- Trail layer ------------------------------------------------------------
    // Sample the previous frame through a slow rotate + drift about screen centre.
    // Aspect is corrected around the rotation so the swirl stays circular.
    float2 p = (uv - 0.5) * float2(aspect, 1.0);

    float s, c;
    sincos(SwirlRate * dt, s, c);
    p = mul(float2x2(c, -s, s, c), p) * (1.0 - ZoomRate * dt);

    float2 warpUV = p / float2(aspect, 1.0) + 0.5;

    // Subtract the sky that was written at that position on the previous frame, leaving
    // just the life layer to decay. Evaluated at warpUV and Time-dt rather than here and
    // now, so the steep gradient around the sun disc un-mixes cleanly.
    float3 skyPrev = Sky(warpUV, res, aspect, Time - dt, Level, Mid);
    float3 life = max(PreviousFrame.SampleLevel(LinearClamp, warpUV, 0).rgb - skyPrev, 0.0);
    life *= exp(-TrailFadeRate * dt);

    // ---- Colour -----------------------------------------------------------------
    float day = DayAmount(Time);

    // Hue drifts with time and radius for a slow rainbow bloom out of the centre,
    // nudges with neighbour density so busy clusters shimmer against sparse ones,
    // rotates with treble, and cools off after dark.
    float radius = length(p);
    float hue    = Time * 0.05 + radius * 0.40 + neighbors * 0.03 + Treble * 0.25 + day * 0.08;
    float3 tint  = Palette(hue);

    // Cells read as neon against the near-black night sky. They are pushed back up in
    // daylight rather than down, since they now have a much lighter sky to stand out
    // against and would otherwise disappear into it.
    float exposure = lerp(1.30, 1.05, day);

    // Outer glow, from this cell and its live neighbours.
    life += tint * outerGlow * 0.20 * exposure;

    // ---- Glassy bead ------------------------------------------------------------
    // Each live cell is shaded as a small glass dome rather than a flat square: a
    // hemisphere normal drives diffuse falloff, a tight Phong highlight, and a fresnel
    // rim. The dark gap left between beads is what gives the screen its contrast.
    if (next)
    {
        float2 local = frac(cellPos) - 0.5;
        float  d     = length(local) * 2.0;              // 0 at centre, 1 at cell edge
        float  bead  = 1.0 - smoothstep(0.70, 1.0, d);   // ascending edges: reversed is UB

        float  height = sqrt(saturate(1.0 - d * d));
        float3 n      = normalize(float3(local * 2.0, height * 0.9 + 0.25));
        float3 L      = normalize(float3(-0.45, -0.55, 0.70));   // upper-left, y is down

        float diffuse  = saturate(dot(n, L));
        float specular = pow(saturate(reflect(-L, n).z), 42.0);
        float fresnel  = pow(1.0 - saturate(n.z), 3.0);

        float3 body = tint * (0.45 + 0.85 * diffuse) * (1.0 + Bass * 0.9 + Level * 0.35);
        body += specular * 1.6;              // white glass highlight
        body += tint * fresnel * 0.5;        // lit rim

        life = max(life, body * bead * exposure);
    }

    float3 sky = Sky(uv, res, aspect, Time, Level, Mid);
    return float4(saturate(life + sky), next ? 1.0 : 0.5);
}
