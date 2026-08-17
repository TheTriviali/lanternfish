#include "_common.hlsli"

// CYMATIC FOLD NEBULA - second variant of cymatic-fold.hlsl. Each iteration of the fold
// now rotates a little faster than the last, so the accumulated dot pattern spirals into
// arms instead of sitting in uniform rings - a different fractal character from a small
// change to the same core loop. A decaying feedback trail (gain < 1, same proven pattern
// as helix-of-life) leaves comet trails behind the brightest intersections. Teal/magenta
// instead of purple/cyan. Audio goes through SmoothAudio() for less snap.

float4 main(float4 pos : SV_Position, float2 tex : TEXCOORD0) : SV_Target
{
    float dt = (DeltaTime > 0.0) ? DeltaTime : (1.0 / 60.0);
    SmoothedAudio sm = SmoothAudio(dt, 3.5);

    float2 uv = (tex - 0.5) * 2.0;
    uv.x *= Resolution.x / Resolution.y;

    // Cheap onset/beat proxy (2026-08-09). `Beat` is declared in the cbuffer but the pipeline
    // never populates it - it is permanently 0 - so a scene that wants beat response has to
    // derive one. Raw Bass has the pipeline's fast 0.55 attack; sm.bass is the same signal
    // lagged by SmoothAudio. Their positive difference therefore spikes exactly on a
    // transient and sits near zero during sustained loudness, which is what "reacts to the
    // beat" actually means. Free - both values are already in hand.
    float punch = saturate((Bass - sm.bass) * 3.0);

    float2 z = uv * 1.5;
    float accumulation = 0.0;

    float rotSpeed = Time * 0.12;
    float foldPush = 0.3 + sm.bass * 0.25 + punch * 0.10;

    for (int i = 0; i < 6; i++)
    {
        // Later iterations rotate faster - the fold spirals instead of just ringing.
        float rotI = rotSpeed * (1.0 + float(i) * 0.16);
        float2x2 rot = float2x2(cos(rotI), -sin(rotI), sin(rotI), cos(rotI));

        z = mul(z, rot);
        z = abs(z) - float2(foldPush, foldPush);

        float d = length(z);
        // Was 0.01 / max(d, 0.002): a 5.0 peak per iteration, 30 across the loop, then
        // multiplied by up to 1.5 below - ~45x into a saturate(), which is why Noah reported
        // the white glow overwhelming the scene. Softer numerator and a 3x wider guard drop
        // the per-iteration ceiling to ~1.3 without touching the pattern's shape.
        accumulation += 0.008 / max(d, 0.006);
    }

    float3 colorA = float3(0.0, 0.55, 0.55);   // teal
    float3 colorB = float3(0.95, 0.10, 0.55);  // magenta

    float3 finalColor = lerp(colorA, colorB, sin(accumulation * 0.5 + Time) * 0.5 + 0.5);
    finalColor *= accumulation * (0.2 + sm.level * 0.9 + punch * 0.5);

    // Filmic curve instead of a bare saturate(): highlights roll off into colour rather than
    // clipping to flat white, so a loud passage reads as bright teal/magenta, not a wash.
    finalColor = (finalColor * (2.51 * finalColor + 0.03)) / (finalColor * (2.43 * finalColor + 0.59) + 0.14);

    // Decaying feedback trail - lerp/exp-fade toward the previous frame, gain < 1.
    float aspect = Resolution.x / max(Resolution.y, 1.0);
    float2 centered = uv * (1.0 - 0.0045);
    float2 trailUV = centered;
    trailUV.x /= max(aspect, 0.001);
    trailUV = trailUV * 0.5 + 0.5;
    float3 feedback = PreviousFrame.SampleLevel(LinearClamp, trailUV, 0).rgb * exp(-3.6 * dt);
    finalColor += feedback;

    return float4(saturate(finalColor), WriteAudioMemAlpha(pos.xy, sm, 1.0));
}
