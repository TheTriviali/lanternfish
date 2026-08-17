#include "_common.hlsli"

// NEON RIPPLE - overhaul.
//
// v1 was a single expanding shockwave ring over a static dot grid - simple enough that
// there wasn't much to look at between beats. This version keeps that same shockwave
// concept but repeats it into an endless train of rings marching outward (a cheap
// distance-domain repeat, not a loop of instances), adds angular spokes so the rings
// read as a mandala rather than plain circles, and layers in a decaying feedback trail
// (gain < 1, matches the pattern already proven safe in helix-of-life) so motion leaves
// a soft afterglow instead of a hard-edged instant. Audio now goes through SmoothAudio()
// (see _common.hlsli) so amplitude surges instead of jumping frame to frame - ring
// travel speed itself stays a pure function of Time throughout, so nothing snaps.

float3 Palette(float t)
{
    return 0.5 + 0.5 * cos(6.28318 * (t + float3(0.0, 0.33, 0.67)));
}

float4 main(float4 pos : SV_Position, float2 tex : TEXCOORD0) : SV_Target
{
    float dt = (DeltaTime > 0.0) ? DeltaTime : (1.0 / 60.0);
    SmoothedAudio sm = SmoothAudio(dt, 4.0);

    float2 uv = (tex - 0.5) * 2.0;
    uv.x *= Resolution.x / Resolution.y;

    float dist  = length(uv);
    float angle = atan2(uv.y, uv.x);

    // ---- Ring train: infinite shockwaves expanding from centre, pure-Time phase -------
    float speed   = 0.42;
    float spacing = 0.34;
    float travel  = dist - Time * speed;
    float cellPos = travel / spacing;
    float nearest = round(cellPos) * spacing;
    float distToRing = abs(travel - nearest);

    float farFade  = exp(-dist * 0.55);              // rings fade out as they age/expand
    float coreFade = saturate(dist * 2.2);            // and fade in near the origin

    float ringGlow = (0.018 / (distToRing + 0.010)) * farFade * coreFade;

    // ---- Angular spokes give the rings mandala detail instead of plain circles --------
    float spokes = pow(abs(sin(angle * 10.0 + Time * 0.35)), 3.0);

    float hue = dist * 0.35 + Time * 0.05 + sm.treble * 0.25;
    float3 ringColor = Palette(hue);

    float3 col = ringColor * ringGlow * (0.55 + sm.level * 1.1);
    col += ringColor * spokes * ringGlow * 0.5;

    // Bright core flash, amplitude only from smoothed Bass - no phase term, so it swells
    // rather than strobes.
    float core = 0.045 / (dist + 0.05);
    col += Palette(hue + 0.5) * core * (0.12 + sm.bass * 0.55) * farFade;

    // ---- Background energy field --------------------------------------------------------
    float grid = sin(uv.x * 20.0 + Time * 0.4) * sin(uv.y * 20.0 + Time * 0.4);
    col += float3(0.16, 0.05, 0.26) * max(grid, 0.0) * (0.15 + sm.level * 0.35);

    // ---- Decaying feedback trail (gain < 1: a slow rotate+zoom plus exponential fade) --
    float rot = 0.09 * dt;
    float s, c; sincos(rot, s, c);
    float2 centered = uv;
    centered = mul(float2x2(c, -s, s, c), centered) * (1.0 - 0.006);
    float2 trailUV = centered;
    trailUV.x /= max(Resolution.x / Resolution.y, 0.001);
    trailUV = trailUV * 0.5 + 0.5;

    float trailFade = 3.4;
    float3 feedback = PreviousFrame.SampleLevel(LinearClamp, trailUV, 0).rgb * exp(-trailFade * dt);
    col += feedback;

    float vignette = smoothstep(1.5, 0.2, dist);
    col *= vignette;

    return float4(saturate(col), WriteAudioMemAlpha(pos.xy, sm, 1.0));
}
