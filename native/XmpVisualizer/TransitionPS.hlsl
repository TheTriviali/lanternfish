// Direct scene-to-scene transition. The outgoing composited frame is frozen at t0 and the
// newly rendered scene is sampled at t1. This shader is embedded in the native DLL because
// Xbox forbids runtime compilation and every scene transition uses the same compositor.
Texture2D Outgoing : register(t0);
Texture2D Incoming : register(t1);
SamplerState LinearClamp : register(s0);

cbuffer TransitionConstants : register(b0)
{
    float MixAmount;
    float3 Padding;
};

float4 main(float4 position : SV_Position, float2 uv : TEXCOORD0) : SV_Target
{
    float eased = smoothstep(0.0, 1.0, saturate(MixAmount));
    return lerp(Outgoing.Sample(LinearClamp, uv), Incoming.Sample(LinearClamp, uv), eased);
}
