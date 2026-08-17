#include "_common.hlsli"

float4 main(float4 pos : SV_Position, float2 uv : TEXCOORD0) : SV_Target
{
    float2 p = (uv - 0.5) * float2(Resolution.x / max(Resolution.y, 1.0), 1.0);
    float r = length(p);
    float angle = atan2(p.y, p.x);
    
    // Recursive data center grid subdivision
    float scale = 4.0;
    float2 gridUv = p;
    float2 tile = frac(gridUv * scale);
    float2 id = floor(gridUv * scale);
    
    // Core activity and load (Bass/Mid driven)
    float coreLoad = SpectrumAt(frac((id.x + id.y) * 0.23));
    float processorGlow = smoothstep(0.1 + coreLoad * 0.4, 0.0, length(tile - 0.5));
    
    // Data packet flow lines (Grid pathways)
    float pathwayA = abs(frac(angle * 5.0 / 3.14159 + r * 2.0 - Time) - 0.5);
    float pathwayB = abs(frac(angle * 5.0 / 3.14159 - r * 2.0 - Time * 1.5) - 0.5);
    // The square artifacts Noah reported (2026-08-09) were here: pathEdge used to be
    // `0.05 + coreLoad * 0.1`, and coreLoad is derived from `id`, the grid CELL INDEX - a
    // step function that is constant across each cell and jumps at cell boundaries. Feeding
    // it into the width of a smooth screen-wide radial field made the pathway lines change
    // thickness in visible squares, and the feedback trail below smeared those edges on
    // motion. Width now comes from a continuous global signal; coreLoad stays on the
    // per-cell processor glow, where being blocky is the entire point.
    float pathEdge = 0.05 + Mid * 0.1;
    
    float pathway = smoothstep(pathEdge, 0.0, min(pathwayA, pathwayB));
    
    // Data bottleneck alert (Treble spike)
    float bottleneck = smoothstep(0.5, 0.8, Treble);
    
    float3 neonCyan = float3(0.0, 0.8, 1.0); // Normal core flow
    float3 neonOrange = float3(1.0, 0.4, 0.0); // Stressed core bottleneck
    
    float3 gridCol = lerp(neonCyan, neonOrange, bottleneck);
    
    float3 col = gridCol * pathway * (0.6 + Level * 1.5);
    col += float3(1.0, 0.8, 0.3) * processorGlow * (0.8 + coreLoad * 2.0);
    
    // Dark core atmospheric depth. Was `/ max(r, 1e-4)`, which reaches ~500x at the centre
    // pixel and then gets multiplied to ~5.5x again by the 0.82 feedback below - that is the
    // blown-out white core in Noah's screenshot. scenes/CLAUDE.md's own bug list says to
    // prefer an exp() falloff over a guarded reciprocal for exactly this reason: it is both
    // safer and prettier, and it cannot spike no matter how small r gets.
    col += float3(0.02, 0.03, 0.05) * (0.5 + 6.0 * exp(-7.0 * r));
    col *= smoothstep(1.5, 0.3, r);
    
    // Temporal feedback for data trace decay
    float3 prev = PreviousFrame.SampleLevel(LinearClamp, uv, 0).rgb;
    col += prev * 0.82;
    
    return float4(col, 1.0);
}