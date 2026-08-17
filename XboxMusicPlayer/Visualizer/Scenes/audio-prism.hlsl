#include "_common.hlsli"

float4 main(float4 pos : SV_Position, float2 tex : TEXCOORD0) : SV_Target
{
    float2 uv = (tex - 0.5) * 2.0;
    uv.x *= Resolution.x / Resolution.y;

    // Own EMA of the audio bands (see _common.hlsli) - this scene used to feed raw Bass
    // straight into the tunnel's travel offset, which teleported the whole depth pattern
    // on every transient given the envelope's fast attack. Smoothed here so the tunnel
    // still surges with the music, just continuously instead of snapping.
    float dt = (DeltaTime > 0.0) ? DeltaTime : (1.0 / 60.0);
    SmoothedAudio sm = SmoothAudio(dt, 3.5);

    // --- Continuous Axial Tunnel Roll ---
    float rollSpeed = Time * 0.08; // Smooth, hypnotic rotation
    float2x2 roll = float2x2(cos(rollSpeed), -sin(rollSpeed), sin(rollSpeed), cos(rollSpeed));
    uv = mul(uv, roll);

    float r = length(uv);
    float safeR = max(r, 0.001); // Prevent center division by zero
    float angle = atan2(uv.y, uv.x);

    // --- Polygonal Prism Geometry ---
    float sides = 6.0; // Hexagonal tunnel cross-section
    float segment = 6.2831853 / sides;

    // Fold angle to create flat tunnel sides and sharp corner ridges
    float facetedAngle = abs(frac(angle / segment - 0.5) - 0.5) * segment;

    // True polygonal depth mapping (makes the walls feel flat, not round)
    float wallDist = cos(facetedAngle) * safeR;
    float depth = 1.0 / max(wallDist, 0.001);

    // Speed bursts driven by heavy rhythms - smoothed Bass now, so this glides in.
    float travelSpeed = Time * 2.0 + pow(max(sm.bass, 0.0), 2.0) * 3.0;
    float tunnelZ = depth + travelSpeed;

    // --- Wall Facet Grid & Crystal Lines ---
    float longitudinalRays = abs(sin(facetedAngle * sides + Time * 0.5));
    float latitudinalRings = abs(sin(tunnelZ * 2.0));

    // Sharp glowing crystal lattice along the tunnel walls
    float grid = longitudinalRays * latitudinalRings;
    float crystalEdge = 0.02 / max(grid, 0.003);

    // Spectral Prism Color Dispersion (R, G, B phase-shifted along depth)
    float3 prismColor;
    prismColor.r = sin(tunnelZ * 1.5 + sm.treble * 3.0) * 0.5 + 0.5;
    prismColor.g = cos(facetedAngle * 4.0 + Time) * 0.5 + 0.5;
    prismColor.b = sin(tunnelZ * 2.0 + sm.bass * 4.0) * 0.5 + 0.5;

    // Blinding core light at the distant end of the tunnel
    float distantLight = 0.08 / safeR;
    float3 coreColor = float3(0.9, 0.4, 1.0) * distantLight * (0.8 + sm.bass * 1.2);

    // Combine wall facets, spectral colors, and distant light
    float3 finalColor = (prismColor * crystalEdge * (0.5 + sm.level * 1.5)) + coreColor;

    // Soft corner vignette to keep eyes focused down the center corridor
    float borderFade = smoothstep(2.5, 0.4, r);
    finalColor *= borderFade;

    return float4(finalColor, WriteAudioMemAlpha(pos.xy, sm, 1.0));
}