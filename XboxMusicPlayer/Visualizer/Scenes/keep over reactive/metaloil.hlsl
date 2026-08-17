#include "_common.hlsli"

// Psychedelic Poker - spinning card suits with occasional DMT machine-elf joker
// Hearts, Clubs, Spades, Diamonds rotate and multiply, warped by audio reactivity.
// A trippy joker entity phases in and out at random intervals, grinning into the void.

static const float PI = 3.14159265;

// Hash without sine (prevents lattice banding on indexed lookups)
float Hash11(float p)
{
    p = frac(p * 0.1031);
    p *= p + 33.33;
    return frac(p * (p + p));
}

float Hash21(float2 p)
{
    float3 p3 = frac(p.xyx * 0.1031);
    p3 += dot(p3, p3.yzx + 33.33);
    return frac((p3.x + p3.y) * p3.z);
}

// Cosine palette - smooth, seamless hue cycles
float3 Palette(float t)
{
    return 0.5 + 0.5 * cos(6.28318 * (t + float3(0.0, 0.33, 0.67)));
}

// Quick 2D rotation
float2 Rot(float2 p, float a)
{
    float s = sin(a), c = cos(a);
    return float2(p.x * c - p.y * s, p.x * s + p.y * c);
}

// Simple SDF for a circle
float CircleSDF(float2 p, float r)
{
    return length(p) - r;
}

// Heart shape (simple approximation using distance field)
float HeartSDF(float2 p)
{
    p.y -= 0.25;
    float x = abs(p.x);
    return length(p - float2(x, max(0.0, p.y))) - (1.0 - x * x);
}

// Club shape (circle over square base)
float ClubSDF(float2 p)
{
    p = abs(p);
    float stem = max(p.x - 0.15, p.y - 0.5);
    float head = max(
        min(CircleSDF(p - float2(0.25, 0.0), 0.25), CircleSDF(p + float2(0.25, 0.0), 0.25)),
        CircleSDF(p - float2(0.0, 0.15), 0.25)
    );
    return min(stem, head);
}

// Spade shape (inverted heart over stem)
float SpadeSDF(float2 p)
{
    p.y += 0.25;
    p = abs(p);
    float stem = max(p.x - 0.1, -p.y - 0.4);
    float head = length(p - float2(0.0, abs(p.x) * 0.8)) - (0.35 - abs(p.x) * 0.2);
    return min(stem, head);
}

// Diamond shape
float DiamondSDF(float2 p)
{
    p = abs(p);
    return (p.x + p.y) - 0.6;
}

// Joker: a weird spiraling entity with wild eyes and a grin
float JokerSDF(float2 p, float time)
{
    float len = length(p);
    float ang = atan2(p.y, p.x);

    // Spiral wobble
    float spiral = sin(len * 3.0 - time * 2.5) * 0.15;
    float wobble = cos(ang * 5.0 + time * 1.8) * 0.1;

    // Main body is roughly circular
    float body = length(p) - (0.35 + spiral + wobble);

    // Evil grin: narrow horizontal band that flickers
    float grin = abs(p.y + 0.05) - (0.08 + sin(time * 4.0) * 0.03);
    grin = max(grin, -abs(p.x) + 0.25);

    // Eyes: two dots that spin
    float eyeL = length(p - float2(-0.15, 0.15 + sin(time * 3.0) * 0.05)) - 0.08;
    float eyeR = length(p - float2( 0.15, 0.15 + sin(time * 3.0 + 1.0) * 0.05)) - 0.08;

    float entity = min(body, min(grin, min(eyeL, eyeR)));

    return entity;
}

// Get suit at a folded/rotated space position
float SuitPattern(float2 p, float time, float bass)
{
    float ang = atan2(p.y, p.x);
    float len = length(p);

    // Fold around 4 suits (heart, club, spade, diamond)
    float suitAngle = ModPositive(ang + time * 0.5 + bass * 0.3, PI * 0.5);

    // Alternate suits based on angle sector
    float suitID = floor(ModPositive(ang / (PI * 0.5), 4.0));

    // Scale and position the suit
    float2 suitP = Rot(p, suitAngle) * 1.5;

    float d = 1000.0;
    if (abs(suitID - 0.0) < 0.5) d = HeartSDF(suitP);       // Heart (red)
    else if (abs(suitID - 1.0) < 0.5) d = ClubSDF(suitP);  // Club (black)
    else if (abs(suitID - 2.0) < 0.5) d = SpadeSDF(suitP); // Spade (black)
    else d = DiamondSDF(suitP);                             // Diamond (red)

    return d;
}

float4 main(float4 pos : SV_Position, float2 tex : TEXCOORD0) : SV_Target
{
    float2 uv = (tex - 0.5) * 2.0;
    uv.x *= Resolution.x / Resolution.y;

    // ---- Psychedelic fluid warp (audio-driven) ----
    float2 p = uv;
    float warpIntensity = 0.4 + Bass * 0.6;

    for (int i = 1; i <= 3; i++)
    {
        float speed = Time * float(i) * 0.25 + Mid * 0.4;
        float fi = float(i);
        p.x += sin(p.y * 2.5 * fi + speed) * warpIntensity / (fi * 1.2);
        p.y += cos(p.x * 2.5 * fi + speed) * warpIntensity / (fi * 1.2);
    }

    float len = length(p);
    float ang = atan2(p.y, p.x);

    // ---- Card suit layer ----
    float suit = SuitPattern(p, Time, Bass);

    // ---- Radial kaleidoscope effect ----
    float2 p_kalei = p * 2.0;
    float kaleiAng = ModPositive(ang + Time * 0.3, PI * 0.5);
    p_kalei = Rot(p_kalei, kaleiAng);
    float suit2 = SuitPattern(p_kalei, Time, Treble);

    float minSuit = min(suit, suit2 * 0.85);

    // ---- Joker emergence (rare, psychedelic event) ----
    // Joker appears rarely and phases in/out
    float jokerSeed = Hash11(floor(Time * 2.0) * 3.7); // Changes every 0.5 sec
    float jokerAppear = 0.0;

    if (jokerSeed > 0.85) // 15% of the time
    {
        float jokerPhase = frac(Time * 2.0 + jokerSeed);
        float jokerFade = sin(jokerPhase * PI); // Rises and falls

        float joker = JokerSDF(p * 0.8 + float2(sin(Time * 1.2), cos(Time * 0.9)) * 0.3, Time);
        jokerAppear = exp(-joker * joker * 2.0) * jokerFade * 0.8;
    }

    // ---- Distance to nearest card edge ----
    float cardDist = minSuit;

    // ---- Neon card outline and glow ----
    float outline = smoothstep(0.05, 0.0, cardDist) * (0.6 + Level * 0.8);
    float cardGlow = 0.08 / max(abs(cardDist), 0.01);
    cardGlow *= (0.3 + Mid * 0.9);

    // ---- Color cycling based on position and audio ----
    float ang_norm = (ang + PI) / (2.0 * PI);
    float hue = ang_norm + Time * 0.08 + Bass * 0.2 + Treble * 0.15;
    float3 suitColor = Palette(hue);

    // ---- Build final color ----
    float3 col = float3(0.01, 0.0, 0.02); // Deep purple void

    // Cards with neon outlines
    col += suitColor * cardGlow * (1.0 + Bass * 0.5);
    col += float3(1.0, 0.3, 0.9) * outline * (0.4 + Level * 0.9); // Magenta neon rim

    // Joker: evil green/purple otherworldly tint
    float3 jokerColor = Palette(Time * 0.15 + 0.25);
    jokerColor = lerp(jokerColor, float3(0.2, 0.8, 0.4), 0.6); // Sickly green-purple
    col += jokerColor * jokerAppear * (0.7 + Treble * 0.8);

    // Psychedelic shimmer overlay (thin vertical bands)
    float shimmer = abs(sin(p.x * 12.0 + Time * 3.0 + Bass * 2.0)) * 0.3;
    col += Palette(Time * 0.2) * shimmer * (0.2 + Mid * 0.6);

    // ---- Radial distance layer (rings) ----
    float rings = abs(sin(len * 8.0 - Time * 1.5)) * 0.15;
    col += Palette(hue + 0.3) * rings * (0.15 + Level * 0.4);

    // ---- Vignette and fade ----
    float vignette = smoothstep(2.2, 0.5, len);
    col *= vignette * (0.7 + Bass * 0.6);

    // Bright bloom at the edges when bass hits
    col += float3(1.0, 0.2, 0.8) * pow(Level, 2.0) * (1.0 - vignette) * 0.3;

    // ---- Filmic curve for bright highlights ----
    col = saturate((col * (2.51 * col + 0.03)) / (col * (2.43 * col + 0.59) + 0.14));

    return float4(col, 1.0);
}
