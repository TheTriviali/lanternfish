#include "_common.hlsli"

// Guarantees stable 3D space rotation
float3x3 rotateX(float a) { float c = cos(a), s = sin(a); return float3x3(1, 0, 0,  0, c, -s,  0, s, c); }
float3x3 rotateY(float a) { float c = cos(a), s = sin(a); return float3x3(c, 0, s,  0, 1, 0,  -s, 0, c); }
float3x3 rotateZ(float a) { float c = cos(a), s = sin(a); return float3x3(c, -s, 0,  s, c, 0,  0, 0, 1); }

// Math-Guarded Mandelbox Distance Estimator
float map(float3 p, out float3 orbColor)
{
    float3 z = p;
    float dr = 1.0;
    float scale = 2.0 + max(Bass, 0.0) * 0.3;
    float orb = 1000.0;
    
    float3 rotVec = float3(Time * 0.04, Time * 0.05 + Mid * 0.2, Time * 0.02);
    float3x3 rotMat = mul(rotateX(rotVec.x), mul(rotateY(rotVec.y), rotateZ(rotVec.z)));

    // [loop] prevents compiler from exploding binary size
    [loop]
    for (int i = 0; i < 4; i++)
    {
        // Box Fold
        z = clamp(z, -1.0, 1.0) * 2.0 - z;
        
        // Sphere Fold
        float r2 = dot(z, z);
        if (r2 < 0.25)
        {
            z *= 4.0;
            dr *= 4.0;
        }
        else if (r2 < 1.0)
        {
            float factor = 1.0 / max(r2, 0.001);
            z *= factor;
            dr *= factor;
        }
        
        z = mul(rotMat, z) * scale + p;
        dr = dr * scale + 1.0;
        orb = min(orb, length(z));
    }
    
    float d = (length(z) - 0.8) / max(dr, 0.001);
    
    float colorPhase = orb * 0.15 + Time * 0.2 + Treble * 0.5;
    orbColor = 0.5 + 0.5 * cos(6.28318 * (colorPhase + float3(0.0, 0.33, 0.67)));
    
    return d;
}

// Lightweight Surface Normal Approximation
float3 calcNormal(float3 p)
{
    float2 e = float2(0.005, 0.0);
    float3 dummy;
    return normalize(float3(
        map(p + e.xyy, dummy) - map(p - e.xyy, dummy),
        map(p + e.yxy, dummy) - map(p - e.yxy, dummy),
        map(p + e.yyx, dummy) - map(p - e.yyx, dummy)
    ));
}

float4 main(float4 pos : SV_Position, float2 tex : TEXCOORD0) : SV_Target
{
    float2 uv = (tex - 0.5) * 2.0;
    uv.x *= Resolution.x / Resolution.y;

    // Camera setup
    float camDist = 3.2 - pow(max(Bass, 0.0), 2.0) * 0.5;
    float tCam = Time * 0.12;
    float3 ro = float3(cos(tCam) * camDist, sin(tCam * 0.8) * 1.0, sin(tCam) * camDist);
    float3 ta = float3(0.0, 0.0, 0.0);
    
    float3 ww = normalize(ta - ro);
    float3 uu = normalize(cross(ww, float3(0.001, 0.999, 0.0)));
    float3 vv = cross(uu, ww);
    float3 rd = normalize(uv.x * uu + uv.y * vv + 1.2 * ww);

    // Dynamic Raymarch Engine
    float t = 0.0;
    float maxDist = 9.0;
    float3 col = float3(0.01, 0.01, 0.03);
    float3 volumetricGlow = float3(0.0, 0.0, 0.0);

    // Swapped [unroll] to [loop] to eliminate compiler freezes!
    [loop]
    for (int i = 0; i < 24; i++)
    {
        float3 p = ro + rd * t;
        float3 orbColor;
        float d = map(p, orbColor);

        // Volumetric fog sampling
        volumetricGlow += orbColor * (0.01 / (0.008 + abs(d))) * (0.3 + Level * 1.2);

        if (abs(d) < 0.004)
        {
            float3 N = calcNormal(p);
            float3 lightDir = normalize(float3(1.0, 2.0, -1.5));
            float diff = max(dot(N, lightDir), 0.0);
            float rim = pow(1.0 - max(dot(-rd, N), 0.0), 3.0);
            
            col = orbColor * (diff * 0.7 + 0.3);
            col += float3(0.2, 0.8, 1.0) * rim * (1.0 + Treble * 2.0);
            break;
        }

        t += max(d * 0.7, 0.008); // Slightly higher step size for smooth 60fps on iGPU
        if (t > maxDist) break;
    }

    col += volumetricGlow * 0.2;
    col *= smoothstep(1.6, 0.3, length(uv));

    return float4(saturate(col), 1.0);
}