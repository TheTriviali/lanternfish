#include "_common.hlsli"

// Pseudo-random hash generator for glitter micro-facets
float hash21(float2 p)
{
    p = frac(p * float2(123.34, 456.21));
    p += dot(p, p + 45.32);
    return frac(p.x * p.y);
}

float4 main(float4 pos : SV_Position, float2 tex : TEXCOORD0) : SV_Target
{
    float dt = (DeltaTime > 0.0) ? DeltaTime : (1.0 / 60.0);
    SmoothedAudio sm = SmoothAudio(dt, 3.5);

    // Aspect-ratio corrected space
    float2 uv = (tex - 0.5) * 2.0;
    uv.x *= Resolution.x / Resolution.y;

    // --- 1. Organic Undulation (Underwater Swimming Motion) ---
    // Was a constant 0.1 amplitude regardless of audio, which read as restless even in
    // silence. Now the idle sway is small and most of the motion is earned by loudness.
    float swayAmount = 0.02 + sm.level * 0.09;
    float waveX = sin(uv.y * 3.0 + Time * 0.6) * swayAmount;
    float waveY = cos(uv.x * 2.0 + Time * 0.45) * swayAmount;
    float2 distortedUV = uv + float2(waveX, waveY);

    // Audio-driven rhythmic body pulse
    distortedUV *= 1.0 - (sm.bass * 0.08);

    // --- 2. Staggered Scale Grid Tiling ---
    float2 scaleDensity = float2(10.0, 14.0);
    float2 gridUV = distortedUV * scaleDensity;

    // Stagger every second row by 0.5 to offset scale centers (brick/scale layout)
    gridUV.x += step(1.0, ModPositive(gridUV.y, 2.0)) * 0.5;

    float2 cellID = floor(gridUV);
    float2 cellUV = frac(gridUV) - 0.5;

    // --- 3. Scale Curvature & Overlap Distance Field ---
    // Offset center upward to give scales their rounded bottom shape
    float2 scaleCenter = cellUV - float2(0.0, -0.2);
    float scaleDist = length(scaleCenter);

    // Soft scale edge mask (creates depth shadow under overlapping scales)
    float scaleMask = smoothstep(0.55, 0.1, scaleDist);
    float scaleEdge = smoothstep(0.48, 0.52, scaleDist);

    // --- 4. Micro-Normal Estimation for Curved Pearl Reflection ---
    // Pseudo-3D surface vector for each individual scale facet
    float3 N = normalize(float3(-cellUV.x * 2.5, -cellUV.y * 2.5, 0.6));

    // Dynamic light direction rotating around the scene - slowed way down so it isn't
    // sweeping visibly every couple of seconds when the room is quiet.
    float3 lightDir = normalize(float3(sin(Time * 0.18), cos(Time * 0.14), 1.0));
    float diff = max(dot(N, lightDir), 0.0);

    // --- 5. Iridescent Holographic Pearl Color ---
    // Shift color based on scale angle + audio frequencies
    float iridPhase = dot(N.xy, float2(1.0, 1.0)) * 1.5 + Time * 0.12 + sm.mid * 1.0;

    // Mermaid palette: Emerald, Aquamarine, Violet, Magenta
    float3 palA = float3(0.5, 0.5, 0.5);
    float3 palB = float3(0.5, 0.5, 0.5);
    float3 palC = float3(1.0, 1.0, 1.0);
    float3 palD = float3(0.30, 0.60, 0.90);
    float3 iridescentColor = palA + palB * cos(6.28318 * (palC * iridPhase + palD));

    // --- 6. Glitter & Sparkle Engine ---
    // The flicker cadence used to be `Time * 12.0 * (1.0 + Treble)` - Time multiplied by
    // an audio-scaled rate, which is exactly the invariant-1 trap: it recomputes the
    // whole flicker history from t=0 every time Treble moves, snapping harder the longer
    // the scene has run. The cadence is now a flat rate; Treble only controls how much of
    // the surface catches light, which is a legitimate amplitude effect.
    float glitterSeed = hash21(cellID + floor(Time * 9.0));
    float angleSparkle = pow(max(dot(N, lightDir), 0.0), 32.0);

    float glitterExp = lerp(20.0, 10.0, saturate(sm.treble));   // louder treble = more sparkles catch
    float glitter = pow(glitterSeed, glitterExp) * (1.4 + sm.treble * 7.0) * angleSparkle;
    float3 glitterColor = float3(1.0, 0.95, 0.8) * glitter;

    // --- 7. Final Composite ---
    float3 scaleBase = iridescentColor * (diff * 0.6 + 0.4);

    // Add rim highlights and deep blue shadow between scale overlaps
    float3 shadowColor = float3(0.02, 0.05, 0.15);
    float3 finalColor = lerp(shadowColor, scaleBase, scaleMask);

    // Inject glitter glints
    finalColor += glitterColor * scaleMask;

    // Outer edge shadow accent
    finalColor -= scaleEdge * 0.25;

    // Subtle edge vignette
    finalColor *= smoothstep(1.7, 0.4, length(uv));

    return float4(saturate(finalColor * (0.8 + sm.level * 0.8)), WriteAudioMemAlpha(pos.xy, sm, 1.0));
}