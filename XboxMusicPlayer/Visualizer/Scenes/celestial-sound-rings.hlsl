#include "_common.hlsli"

float4 main(float4 pos : SV_Position, float2 uv : TEXCOORD0) : SV_Target
{
    float2 p = (uv - 0.5) * float2(Resolution.x / max(Resolution.y, 1.0), 1.0);
    
    float r = length(p);
    float angle = atan2(p.y, p.x);
    
    float colR = 0.0;
    float colG = 0.0;
    float colB = 0.0;
    
    [unroll]
    for (int i = 1; i <= 6; i++)
    {
        float fi = float(i);
        float specSample = SpectrumAt(fi / 6.0);
        float ringRadius = 0.15 * fi + specSample * 0.2 + Bass * 0.05;
        float ringWidth = 0.01 + Mid * 0.02;
        
        float dist = abs(r - ringRadius);
        float intensity = smoothstep(ringWidth, 0.0, dist);
        
        float wave = sin(angle * float(i) + Time * (2.0 + fi * 0.5));
        intensity *= (0.5 + 0.5 * wave);
        
        colR += intensity * (0.2 + specSample * 1.5);
        colG += intensity * (0.4 + Treble * 1.0);
        colB += intensity * (0.8 + Level * 0.5);
    }
    
    float core = 0.05 / max(r - (0.05 + Bass * 0.1), 1e-4);
    float3 col = float3(colR, colG, colB) + float3(0.8, 0.4, 1.0) * core * (0.5 + Level);
    
    float3 prev = PreviousFrame.SampleLevel(LinearClamp, uv, 0).rgb;
    col += prev * 0.82;
    
    return float4(col, 1.0);
}