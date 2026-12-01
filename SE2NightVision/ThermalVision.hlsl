// SE2NightVision: thermal vision, white = hot. Runs in place on the tone-mapped LDR image
// (after ToneMappingJob, before the UI). Served to the engine by the plugin and compiled by the
// game's own DXC pipeline. Save this file while the game runs to recompile it.
//
// Heat comes from the plugin's heat buffer: the engine's highlight geometry pass, redirected,
// where every block/character was highlighted with colour sRGB(heat/4, 0, 1) - B = 1 is our marker.
// Heat is continuous (blocks heating up / cooling down sit between levels); brightness is
// interpolated between the configured level brightnesses. No highlight (planet, sky, voxels) = 0.

cbuffer ThermalConstants : register(b0)
{
    float4 LevelsA;     // brightness of heat levels 0..3 (0..1)
    float4 LevelsB;     // x: level 4, y: cold detail (scene luminance mixed into level 0), z: hot detail, w: glow strength
    float4 Fx;          // x: glow radius (px), y: noise, z: time (s), w: depth tolerance (relative)
    uint4  Info;        // xy: target size, z: has heat buffer
};

RWTexture2D<unorm float4> Target     : register(u0);
Texture2D<float4>         Heat       : register(t0);
Texture2D<float>          HeatDepth  : register(t1);
Texture2D<float>          SceneDepth : register(t2);

float LevelBrightness(int level)
{
    if (level <= 0) return LevelsA.x;
    if (level == 1) return LevelsA.y;
    if (level == 2) return LevelsA.z;
    if (level == 3) return LevelsA.w;
    return LevelsB.x;
}

// Continuous heat 0..4 -> brightness, linear between neighbouring levels.
float HeatBrightness(float heat)
{
    int lo = (int)floor(heat);
    return lerp(LevelBrightness(lo), LevelBrightness(lo + 1), heat - lo);
}

float SrgbFromLinear(float c)
{
    return c <= 0.0031308 ? c * 12.92 : 1.055 * pow(c, 1.0 / 2.4) - 0.055;
}

float Hash(uint2 p, uint seed)
{
    uint h = p.x * 1973u + p.y * 9277u + seed * 26699u;
    h = (h ^ (h >> 13u)) * 1274126177u;
    h ^= h >> 16u;
    return (h & 0xFFFFu) / 65535.0;
}

// Heat (0..4, continuous) at a target pixel, or 0 if none / hidden behind non-heated scenery.
float HeatAt(int2 targetPixel)
{
    if (Info.z == 0)
        return 0;
    uint hw, hh, sw, sh;
    Heat.GetDimensions(hw, hh);
    SceneDepth.GetDimensions(sw, sh);
    float2 uv = (clamp(targetPixel, int2(0, 0), int2(Info.xy) - 1) + 0.5) / (float2)Info.xy;
    int2 hp = int2(uv * float2(hw, hh));
    int2 sp = int2(uv * float2(sw, sh));

    float4 h = Heat.Load(int3(hp, 0));
    if (h.a < 0.5)
        return 0;

    // Occlusion: reversed-Z (larger = nearer). Hidden if the scene is clearly nearer than the heat surface.
    float hd = HeatDepth.Load(int3(hp, 0));
    float sd = SceneDepth.Load(int3(sp, 0));
    if (sd > hd * (1.0 + Fx.w) + 1e-7)
        return 0;

    // Not one of ours (e.g. the stock "hover" highlight): it is still a block, so level 1.
    if (h.b < 0.9 || h.g > 0.05)
        return 1;
    // The RT is _SRGB, so the load returned linear; undo that to get the encoded byte back exactly.
    return clamp(SrgbFromLinear(saturate(h.r)) * 4.0, 0.0, 4.0);
}

[numthreads(8, 8, 1)]
void __ComputeShader(uint3 id : SV_DispatchThreadID)
{
    if (id.x >= Info.x || id.y >= Info.y)
        return;

    float4 src = Target[id.xy];
    float lum = dot(src.rgb, float3(0.2126, 0.7152, 0.0722));

    float heat = HeatAt(int2(id.xy));
    float v;
    if (heat <= 0.0)
        v = LevelsA.x + LevelsB.y * lum;                                       // faint cold scenery
    else
        v = HeatBrightness(heat) * (1.0 - LevelsB.z + LevelsB.z * lum);        // heat, a hint of surface detail

    // Soft heat bloom around hot objects: max brightness of nearby heat, fading with distance.
    if (LevelsB.w > 0 && Fx.x > 0.5)
    {
        float glow = 0;
        [unroll] for (int ring = 1; ring <= 2; ring++)
        {
            float r = Fx.x * ring * 0.5;
            float fall = ring == 1 ? 1.0 : 0.55;
            [unroll] for (int k = 0; k < 8; k++)
            {
                float a = k * 0.785398 + ring * 0.39;
                float nh = HeatAt(int2(id.xy) + int2(round(float2(cos(a), sin(a)) * r)));
                if (nh > 0)
                    glow = max(glow, HeatBrightness(nh) * fall);
            }
        }
        v = max(v, glow * LevelsB.w);
    }

    // Sensor noise, refreshed every ~30 ms.
    v += (Hash(id.xy, (uint)(Fx.z * 33.0)) - 0.5) * Fx.y;

    v = saturate(v);
    Target[id.xy] = float4(v, v, v, src.a);
}
