// SE2NightVision: green phosphor monotone, applied in place to the tone-mapped LDR image
// (right after ToneMappingJob, before the UI). Served to the engine by the plugin and compiled
// by the game's own DXC pipeline. Save this file while the game runs to recompile it.
//
// Input/output: Target holds sRGB-encoded values in a UNORM texture (ToneMapping.hlsl writes
// LinearToSRGB(color)), so all the shaping below happens in perceptual (sRGB) space.

cbuffer NightVisionConstants : register(b0)
{
    float4 Phosphor;    // rgb: phosphor colour at full brightness (sRGB 0..1), a: mix with original (1 = full monotone)
    float4 Shape;       // x: gamma (>1 = more contrast), y: gain, z: black level, w: highlight whitening
    float4 Fx;          // x: grain strength, y: vignette strength, z: time (s), w: unused
    uint4  Size;        // xy: target size in pixels
};

RWTexture2D<unorm float4> Target : register(u0);

float Hash(uint2 p, uint seed)
{
    uint h = p.x * 1973u + p.y * 9277u + seed * 26699u;
    h = (h ^ (h >> 13u)) * 1274126177u;
    h ^= h >> 16u;
    return (h & 0xFFFFu) / 65535.0;
}

[numthreads(8, 8, 1)]
void __ComputeShader(uint3 id : SV_DispatchThreadID)
{
    if (id.x >= Size.x || id.y >= Size.y)
        return;

    float4 src = Target[id.xy];

    // Perceptual luminance of the (already amplified) image.
    float lum = dot(src.rgb, float3(0.2126, 0.7152, 0.0722));
    float v = saturate(lum * Shape.y);
    v = pow(v, max(Shape.x, 0.01));

    // Sensor grain: changes every ~30 ms, stronger in the darks like a real intensifier tube.
    uint frame = (uint)(Fx.z * 33.0);
    float grain = (Hash(id.xy, frame) - 0.5) * Fx.x * (1.25 - v);
    v = saturate(v + grain);

    // Goggle vignette: round falloff, aspect-corrected.
    float2 uv = (id.xy + 0.5) / (float2)Size.xy * 2.0 - 1.0;
    uv.x *= (float)Size.x / (float)Size.y;
    float r = length(uv) / 1.6;
    v *= 1.0 - Fx.y * smoothstep(0.45, 1.0, r);

    // Black level -> phosphor green ramp, highlights bleed towards pale white.
    float3 mono = Phosphor.rgb * (Shape.z + (1.0 - Shape.z) * v);
    mono = lerp(mono, float3(1, 1, 1), Shape.w * pow(v, 4.0));

    Target[id.xy] = float4(lerp(src.rgb, saturate(mono), saturate(Phosphor.a)), src.a);
}
