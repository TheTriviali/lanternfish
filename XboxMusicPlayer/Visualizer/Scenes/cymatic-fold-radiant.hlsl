#include "_common.hlsli"

// CYMATIC FOLD RADIANT - variant of cymatic-fold.hlsl. What people track in the
// original is the glowing dots and how they intersect radially, so this variant leans
// straight into that: an explicit 8-fold kaleidoscope mirror runs BEFORE the iterated
// abs-fold, which turns the intersections into a genuinely radial mandala instead of a
// pattern that merely happens to look radial from the rotation. Warm amber/gold instead
// of the original's purple/cyan. Audio goes through SmoothAudio() for less snap.

float4 main(float4 pos : SV_Position, float2 tex : TEXCOORD0) : SV_Target
{
    float dt = (DeltaTime > 0.0) ? DeltaTime : (1.0 / 60.0);
    SmoothedAudio sm = SmoothAudio(dt, 3.5);

    float2 uv = (tex - 0.5) * 2.0;
    uv.x *= Resolution.x / Resolution.y;

    // Explicit N-fold radial mirror.
    float ang = atan2(uv.y, uv.x);
    float r   = length(uv);
    float N   = 8.0;
    float seg = 6.28318 / N;
    ang = abs(ModPositive(ang, seg) - seg * 0.5);
    uv = float2(cos(ang), sin(ang)) * r;

    float2 z = uv * 1.6;
    float accumulation = 0.0;

    float rotSpeed = Time * 0.12;
    float2x2 rot = float2x2(cos(rotSpeed), -sin(rotSpeed), sin(rotSpeed), cos(rotSpeed));

    float foldPush = 0.28 + sm.bass * 0.22 + sm.mid * 0.08;

    for (int i = 0; i < 6; i++)
    {
        z = mul(z, rot);
        z = abs(z) - float2(foldPush, foldPush);

        float d = length(z);
        accumulation += 0.01 / max(d, 0.002);
    }

    float3 colorA = float3(0.85, 0.50, 0.04);   // amber
    float3 colorB = float3(1.00, 0.86, 0.42);   // warm gold-white

    float3 finalColor = lerp(colorA, colorB, sin(accumulation * 0.5 + Time) * 0.5 + 0.5);
    finalColor *= accumulation * (0.2 + sm.level * 1.3);

    return float4(finalColor, WriteAudioMemAlpha(pos.xy, sm, 1.0));
}
