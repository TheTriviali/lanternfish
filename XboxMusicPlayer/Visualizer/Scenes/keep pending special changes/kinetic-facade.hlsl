#include "_common.hlsli"

float4 main(float4 pos : SV_Position, float2 uv : TEXCOORD0) : SV_Target
{
    float2 p = (uv - 0.5) * float2(Resolution.x / max(Resolution.y, 1.0), 1.0);
    
    // Raymarch setup for 3D modular grid
    float3 ro = float3(0.0, 1.0, -3.0 + Time * 0.3); // Camera moving through the loom
    float3 rd = normalize(float3(p, 1.0));
    
    float t = 0.0;
    float d = 0.0;
    int steps = 0;
    
    // Raymarch modular architecture repetition
    [unroll]
    for (int i = 0; i < 48; i++) {
        float3 posVal = ro + rd * t;
        
        // Repetition: Infinite 3D modular lattice
        float3 q = frac(posVal + 0.5) - 0.5;
        
        // Element height based on Bass load
        float3 elementId = floor(posVal + 0.5);
        float specA = SpectrumAt(frac((elementId.x + elementId.y + elementId.z) * 0.113));
        float h = 0.2 + specA * 1.5 + Bass * 0.5;
        
        // Modular cube primitive (Kinetic rotation)
        float rotA = Time * 0.5 + specA * 2.0;
        float2x2 rotMat = float2x2(cos(rotA), -sin(rotA), sin(rotA), cos(rotA));
        q.xz = mul(q.xz, rotMat);
        
        float moduleBox = length(max(abs(q) - float3(0.1, h, 0.1), 0.0)) - 0.02;
        d = moduleBox;
        t += d * 0.75;
        if (d < 0.001 || t > 12.0) break;
        steps = i;
    }
    
    // Modular color palette (Textile derived)
    float3 col = float3(0.0, 0.0, 0.0);
    
    if (d < 0.001) {
        float ao = 1.0 / (1.0 + float(steps) * 0.1);
        float3 neonMagenta = float3(1.0, 0.1, 0.8);
        float3 neonYellow = float3(1.0, 1.0, 0.0);
        float3 dynamicColor = lerp(neonMagenta, neonYellow, frac(t * 0.1));
        
        col = dynamicColor * ao * (0.8 + Level * 2.0);
    }
    
    // Dark background energy field
    float bgGlow = 0.05 / max(length(p), 1e-4);
    col += float3(0.05, 0.1, 0.2) * bgGlow * (1.0 + Bass);
    
    // Temporal feedback for tracing effect
    float3 prev = PreviousFrame.SampleLevel(LinearClamp, uv, 0).rgb;
    col += prev * 0.84;
    
    return float4(col, 1.0);
}