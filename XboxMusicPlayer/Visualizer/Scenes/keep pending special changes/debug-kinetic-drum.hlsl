#include "_common.hlsli"

// DEBUG KINETIC DRUM - a diagnostic scene and a shader integration test. Never ship this.
//
// Seed 01 fragments mined from the supplied draw:
//   DUM -> drum, MOV -> move, NEIR -> near, ICAL -> mechanical, and repeated QQ/VV/GGG runs
//   -> paired hardware marks and a three-light inspection rhythm.
//
// Structure family: CLOSED-FORM-SIM (diagnostic). The nearest existing scenes are
// chladni-cymatics (standing-wave plate), string-matrix (one string per band), and
// lightning-propagation (closed-form moving paths). This is different because it is one broad,
// asymmetric rectangular membrane with travelling diagonal modes, a deformed etched surface,
// and fixed mechanical registration bolts; it is not a radial nodal field, a string bank, or a
// branching discharge.
//
// Reactivity map:
//   Bass bends the membrane and moves the frame geometry; Mid advances the travelling modes;
//   SpectrumAt/Treble changes the etched mode weights and line glow; Punch drives only the four
//   local inspection bolts; ShelfIndex changes the plate's colour state.

#define PI 3.14159265

float SdRoundBox(float2 p, float2 halfSize, float radius)
{
    float2 q = abs(p) - halfSize + radius;
    return length(max(q, 0.0)) + min(max(q.x, q.y), 0.0) - radius;
}

float Stroke(float distanceValue, float width)
{
    return 1.0 - smoothstep(0.0, width + fwidth(distanceValue), abs(distanceValue));
}

float3 PlateColour(float state)
{
    float3 cold = float3(0.04, 0.34, 0.62);
    float3 warm = float3(0.64, 0.16, 0.32);
    return lerp(cold, warm, saturate(state));
}

float4 main(float4 pos : SV_Position, float2 uv : TEXCOORD0) : SV_Target
{
    float aspect = Resolution.x / max(Resolution.y, 1.0);
    float2 p = (uv - 0.5) * 2.0;
    p.x *= aspect;

    float2 plateHalf = float2(1.32, 0.72);
    float plateDistance = SdRoundBox(p, plateHalf, 0.065);
    float plateMask = 1.0 - smoothstep(0.0, 0.018, plateDistance);
    float plateEdge = Stroke(plateDistance, 0.014);

    // The plate is a closed-form sum of travelling modes. The loop count is fixed so the
    // diagnostic costs the same at silence and at full volume.
    float2 membrane = p / plateHalf;
    float modeField = 0.0;
    float modeWeight = 0.0;
    float midPhase = Time * (0.62 + Mid * 0.92) + Mid * 2.4;

    [unroll]
    for (int i = 0; i < 5; i++)
    {
        float fi = (float)i + 1.0;
        float band = SpectrumAt((fi - 0.5) / 5.0);
        float2 waveVector = float2(0.82 + fi * 0.47, 1.15 - fi * 0.09);
        float travellingPhase = dot(membrane, waveVector) * PI
                              + midPhase * (0.76 + fi * 0.13);
        float weight = 0.12 + band * (0.24 + Treble * 0.34);
        modeField += sin(travellingPhase) * weight / fi;
        modeWeight += weight / fi;
    }

    float normalizedField = modeField / max(modeWeight, 1e-3);
    float bassBend = 0.035 + Bass * 0.13;
    float2 deformed = membrane;
    deformed.y += normalizedField * bassBend;
    deformed.x += sin(membrane.y * 3.0 + midPhase) * Bass * 0.045;

    // Etched tracks make the membrane's motion legible from a distance. Treble brightens the
    // fine inspection marks, while the bass displacement physically bends their positions.
    float trackPhase = (deformed.y + 1.0) * 4.6 + normalizedField * 0.82 + Time * 0.08;
    float trackDistance = abs(frac(trackPhase) - 0.5);
    float tracks = 1.0 - smoothstep(0.012, 0.062, trackDistance);
    float nodalLines = 1.0 - smoothstep(0.008, 0.055, abs(normalizedField));
    float crossTrack = 1.0 - smoothstep(0.012, 0.048,
        abs(frac((deformed.x + 1.0) * 3.2 - normalizedField * 0.45) - 0.5));

    float state = saturate(0.22 + ShelfIndex * 0.56 + Treble * 0.22);
    float3 plateColour = PlateColour(state);
    float3 col = float3(0.004, 0.008, 0.019);

    // A restrained aura keeps the whole plate readable during silence without becoming a wash.
    float aura = exp(-abs(plateDistance) * 7.0) * (0.10 + ShelfPos * 0.10);
    col += plateColour * aura;
    col += plateColour * plateMask * (0.012 + abs(normalizedField) * 0.035);
    col += plateColour * plateMask * nodalLines * (0.18 + Mid * 0.42);
    col += plateColour * plateMask * tracks * (0.18 + Treble * 0.70);
    col += float3(0.52, 0.78, 1.0) * plateMask * crossTrack * (0.08 + Treble * 0.32);
    col += float3(0.42, 0.72, 1.0) * plateEdge * (0.45 + Bass * 0.65);

    // Four paired registration bolts are local accents, not a second radial composition.
    float bolts = 0.0;
    [unroll]
    for (int i = 0; i < 4; i++)
    {
        float sx = (i == 0 || i == 2) ? -1.0 : 1.0;
        float sy = (i < 2) ? -1.0 : 1.0;
        float2 boltPos = float2(sx * 1.14, sy * 0.56);
        float boltDistance = length(p - boltPos);
        float bolt = 1.0 - smoothstep(0.008, 0.035, boltDistance);
        float boltRing = 1.0 - smoothstep(0.010, 0.020, abs(boltDistance - 0.045));
        bolts += bolt * (0.35 + Punch * 1.55) + boltRing * (0.20 + Treble * 0.48);
    }
    col += float3(1.0, 0.50, 0.18) * bolts * 0.32;

    // A slow, narrow sweep checks that Time and the panel aspect are both wired correctly.
    float sweep = 1.0 - smoothstep(0.0, 0.025,
        abs(frac((p.x * 0.18 + p.y * 0.07) + Time * 0.045) - 0.5));
    col += float3(0.26, 0.58, 0.84) * sweep * plateMask * (0.08 + Headroom * 0.18);

    col *= 0.72 + plateMask * 0.28;
    col = saturate((col * (2.51 * col + 0.03)) / (col * (2.43 * col + 0.59) + 0.14));
    return float4(col, 1.0);
}
