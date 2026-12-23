// Original SoftSin snow coverage kernel for the audited RenderStack inputs.
// D3D11 built-in deferred rendering. No game shader code is included.
#include "UnityShaderVariables.cginc"
Texture2D<float4> _SoftSinCameraNormals;
Texture2D<float4> _SnowNormalCopy;
Texture2D<float> _SoftSinCameraDepth;
Texture2D<float> _CameraDepthTexture;
Texture2D<float> _WeatherDepthMap;
Texture2D<float> _DisableSnowMask;
Texture2D<float> _swampSnowIgnoreMask;
Texture2D<float> _SoftSinCharacterMask;
SamplerState sampler_WeatherDepthMap;
SamplerState sampler_DisableSnowMask;
SamplerState sampler_swampSnowIgnoreMask;
SamplerState sampler_SoftSinCharacterMask;

float4x4 _SnowInverseViewProjection;
float _SnowRenderProjection;
float _SnowDepthSource;
float _SnowProbeMode;
float _SnowProbeFrame;
float4 _SnowActiveSize;
float3 _MapStart;
float3 _MapScale;
float _SurfaceSnowIntensity;
float4 _SnowColor;
float _SnowSlope;
float _SnowEdge;
float _SnowOcclusionBias;

struct VertexOut
{
    float4 position : SV_POSITION;
    float2 uv : TEXCOORD0;
    nointerpolation float4 inverseRow0 : TEXCOORD1;
    nointerpolation float4 inverseRow1 : TEXCOORD2;
    nointerpolation float4 inverseRow2 : TEXCOORD3;
    nointerpolation float4 inverseRow3 : TEXCOORD4;
};

float4 Cross4(float4 a, float4 b, float4 c)
{
    return float4(dot(a.yzw, cross(b.yzw, c.yzw)),
        -dot(a.xzw, cross(b.xzw, c.xzw)),
        dot(a.xyw, cross(b.xyw, c.xyw)),
        -dot(a.xyz, cross(b.xyz, c.xyz)));
}

float4x4 Inverse4(float4x4 transformMatrix)
{
    float4 a = Cross4(transformMatrix[1], transformMatrix[2], transformMatrix[3]);
    float4 b = -Cross4(transformMatrix[0], transformMatrix[2], transformMatrix[3]);
    float4 c = Cross4(transformMatrix[0], transformMatrix[1], transformMatrix[3]);
    float4 d = -Cross4(transformMatrix[0], transformMatrix[1], transformMatrix[2]);
    float determinant = dot(transformMatrix[0], a);
    return transpose(float4x4(a, b, c, d)) / determinant;
}

uint2 SourcePixel(float2 uv, uint width, uint height)
{
    float2 extent = float2(width, height);
    // A scale-up target can have allocation padding outside the camera's active rectangle.
    if (all(_SnowActiveSize.xy > 0.0)) extent = min(extent, _SnowActiveSize.xy);
    return min(uint2(saturate(uv) * extent), uint2(extent) - 1);
}

VertexOut FullscreenVertex(uint vertex : SV_VertexID)
{
    VertexOut v;
    float2 uv = float2((vertex << 1) & 2, vertex & 2);
    v.uv = uv;
    // Use the graphics view-projection at this draw, after camera/optic and FOV updates.
    // Three fullscreen vertices perform the inverse once per vertex.
    float4x4 inverse = _SnowRenderProjection > 0.5 ? mul(UNITY_MATRIX_I_V, Inverse4(UNITY_MATRIX_P)) : _SnowInverseViewProjection;
    v.inverseRow0 = inverse[0];
    v.inverseRow1 = inverse[1];
    v.inverseRow2 = inverse[2];
    v.inverseRow3 = inverse[3];
    v.position = float4(uv.x * 2.0 - 1.0, 1.0 - uv.y * 2.0, 0.0, 1.0);
    return v;
}

float4 CopySurface(VertexOut i) : SV_Target
{
    uint normalWidth, normalHeight, depthWidth, depthHeight;
    _SoftSinCameraNormals.GetDimensions(normalWidth, normalHeight);
    _SoftSinCameraDepth.GetDimensions(depthWidth, depthHeight);
    if (normalWidth <= 1 || normalHeight <= 1 || depthWidth <= 1 || depthHeight <= 1)
        return 0.0;
    uint2 normalPixel = SourcePixel(i.uv, normalWidth, normalHeight);
    uint2 depthPixel = SourcePixel(i.uv, depthWidth, depthHeight);
    float3 normal = _SoftSinCameraNormals.Load(int3(normalPixel, 0)).xyz;
    float depth = _SoftSinCameraDepth.Load(int3(depthPixel, 0));
    if (_SnowDepthSource > 0.5)
    {
        uint nativeWidth, nativeHeight;
        _CameraDepthTexture.GetDimensions(nativeWidth, nativeHeight);
        if (nativeWidth > 1 && nativeHeight > 1)
            depth = _CameraDepthTexture.Load(int3(SourcePixel(i.uv, nativeWidth, nativeHeight), 0));
    }
    return float4(normal, depth);
}

float Noise(float2 coordinate)
{
    float2 cell = floor(coordinate);
    float2 f = frac(coordinate);
    f = f * f * (3.0 - 2.0 * f);
    float4 h = frac(sin(float4(dot(cell, float2(127.1, 311.7)),
        dot(cell + float2(1, 0), float2(127.1, 311.7)),
        dot(cell + float2(0, 1), float2(127.1, 311.7)),
        dot(cell + 1, float2(127.1, 311.7)))) * 43758.5453);
    return lerp(lerp(h.x, h.y, f.x), lerp(h.z, h.w, f.x), f.y);
}

struct CoverageOutput
{
    float4 albedo : SV_Target0;
    float4 specular : SV_Target1;
    float4 normal : SV_Target2;
    float4 emission : SV_Target3;
};

struct SurfaceState
{
    float3 world;
    float depth;
    float normalY;
    float mapHeight;
    float roof;
    float excluded;
    float nativeMask;
    float characterMask;
    float exposed;
    float nearFade;
    float coverage;
    float grain;
};

SurfaceState EvaluateSurface(VertexOut i, float2 uv, bool probe)
{
    SurfaceState state = (SurfaceState)0;
    uint width, height;
    _SnowNormalCopy.GetDimensions(width, height);
    if (width <= 1 || height <= 1) return state;
    uint2 pixel = min(uint2(saturate(uv) * float2(width, height)), uint2(width - 1, height - 1));
    float4 normalSample = _SnowNormalCopy.Load(int3(pixel, 0));
    state.depth = normalSample.a;
    float3 normal = normalSample.xyz * 2.0 - 1.0;
    float lengthSquared = dot(normal, normal);
    state.normalY = lengthSquared > 0.1 ? normal.y * rsqrt(lengthSquared) : -1.0;
    if (state.depth <= 0.000001 || (!probe && (state.normalY <= _SnowSlope || _SurfaceSnowIntensity <= 0.0))) return state;

    float4x4 inverse = float4x4(i.inverseRow0, i.inverseRow1, i.inverseRow2, i.inverseRow3);
    float4 worldH = mul(inverse, float4(uv.x * 2.0 - 1.0, 1.0 - uv.y * 2.0, state.depth, 1.0));
    if (!all(isfinite(worldH)) || abs(worldH.w) < 0.000001) return state;
    state.world = worldH.xyz / worldH.w;
    // Visible surfaces remain snowy at any camera distance. Character/weapon protection is depth-specific.
    state.nearFade = 1.0;

    uint mapWidth, mapHeight;
    _WeatherDepthMap.GetDimensions(mapWidth, mapHeight);
    if (mapWidth <= 1 || mapHeight <= 1 || any(abs(_MapScale) < 0.0000001)) return state;
    float3 map = (state.world - _MapStart) * _MapScale;
    state.mapHeight = map.y;
    if (any(map < 0.0) || any(map > 1.0)) return state;
    state.roof = _WeatherDepthMap.SampleLevel(sampler_WeatherDepthMap, map.xz, 0);
    // Filter visibility in texel space, preserving the distinction between open sky
    // and an occluding roof. Continuous tent weights avoid the old discrete bands.
    float2 mapSize = float2(mapWidth, mapHeight);
    float2 mapPixel = map.xz * mapSize - 0.5;
    float2 fuzz = float2(Noise(state.world.xz * 1.8), Noise(state.world.zx * 1.8 + 9.0)) - 0.5;
    float2 texelsPerMeter = abs(_MapScale.xz) * mapSize;
    float2 spacing = max(float2(1,1), texelsPerMeter * 0.75);
    mapPixel += fuzz * spacing * 1.2;
    float2 gridPixel = mapPixel / spacing;
    int2 center = int2(floor(gridPixel));
    float2 fraction = frac(gridPixel);
    float visibleSum = 0.0;
    float weightSum = 0.0;
    [unroll] for (int y = -1; y <= 2; y++)
    {
        [unroll] for (int x = -1; x <= 2; x++)
        {
            float2 weightAxis = max(0.0, 1.0 - abs(float2(x,y) - fraction) * 0.5);
            float weight = weightAxis.x * weightAxis.y;
            int2 coordinate = clamp(int2(round(float2(center + int2(x,y)) * spacing)), int2(0,0), int2(mapWidth - 1,mapHeight - 1));
            float roofHeight = _WeatherDepthMap.Load(int3(coordinate,0));
            float visibility = smoothstep(-2.0 * _SnowOcclusionBias, -0.2 * _SnowOcclusionBias, map.y - roofHeight);
            visibleSum += visibility * weight;
            weightSum += weight;
        }
    }
    state.exposed = visibleSum / max(weightSum, 0.001);
    state.nativeMask = max(_DisableSnowMask.SampleLevel(sampler_DisableSnowMask, uv, 0),
        _swampSnowIgnoreMask.SampleLevel(sampler_swampSnowIgnoreMask, uv, 0));
    state.characterMask = _SoftSinCharacterMask.SampleLevel(sampler_SoftSinCharacterMask, uv, 0);
    state.excluded = max(state.nativeMask, state.characterMask);
    float slope = smoothstep(_SnowSlope, _SnowSlope + _SnowEdge, state.normalY);
    float broad = Noise(state.world.xz * 0.28);
    state.grain = Noise(state.world.xz * 12.0);
    // Runtime diagnostic switches are neutral by default.
    float visible = _SnowProbeMode == 2.0 ? 1.0 : state.exposed;
    float excluded = _SnowProbeMode == 1.0 ? 0.0 : saturate(state.excluded);
    state.coverage = saturate(_SurfaceSnowIntensity * visible * (1.0 - excluded) *
        slope * state.nearFade * lerp(1.0, 1.22, broad));
    // Mode 3 exposes the underlying baked terrain without the deferred coating.
    if (_SnowProbeMode == 3.0) state.coverage = 0.0;
    return state;
}

CoverageOutput CoverSurface(VertexOut i)
{
    SurfaceState state = EvaluateSurface(i, saturate(i.uv), false);
    if (state.coverage <= 0.005) discard;
    CoverageOutput output;
    // Mode 5 removes procedural albedo variation while retaining the coverage mask.
    float grainTint = _SnowProbeMode == 5.0 ? 1.0 : lerp(0.95, 1.0, state.grain);
    output.albedo = float4(_SnowColor.rgb * grainTint, state.coverage);
    output.specular = float4(0.030, 0.030, 0.030, state.coverage);
    // Keep native normals at every distance. Rewriting the deferred normal target
    // produced visible terrain bands in the controlled in-raid comparison.
    output.normal = 0.0;
    output.emission = 0.0;
    return output;
}

float4 ProbeSurface(VertexOut i) : SV_Target
{
    float band = min(floor(i.uv.x * 4.0), 3.0);
    float2 uv = float2(frac(i.uv.x * 4.0), i.uv.y);
    SurfaceState state = EvaluateSurface(i, uv, true);
    if (band < 0.5) return float4(state.world, state.depth);
    if (band < 1.5) return float4(state.normalY, state.mapHeight, state.roof, state.excluded);
    if (band < 2.5) return float4(state.coverage, state.exposed, state.nearFade, _SnowProbeFrame);
    return float4(state.nativeMask, state.characterMask, state.excluded, 1.0);
}
