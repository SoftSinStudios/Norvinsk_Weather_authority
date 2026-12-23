Shader "SoftSin/SurfaceSnowCoverage"
{
    Properties
    {
        _SurfaceSnowIntensity ("Snow coverage", Range(0,1)) = 0.90
        _SnowColor ("Snow reflectance", Color) = (0.91,0.91,0.92,1)
        _SnowSlope ("Minimum upward normal", Range(0,1)) = 0.08
        _SnowEdge ("Slope falloff", Range(0.01,1)) = 0.44
        _SnowOcclusionBias ("Height tolerance", Float) = 0.0015
        [HideInInspector] _SnowRenderProjection ("Render-time projection", Float) = 1
        [HideInInspector] _SnowDepthSource ("Depth source", Float) = 0
        [HideInInspector] _SnowProbeMode ("Probe mode", Float) = 0
        [HideInInspector] _SnowProbeFrame ("Probe frame", Float) = 0
        [HideInInspector] _SnowActiveSize ("Camera input size", Vector) = (0,0,0,0)
        [HideInInspector] _SoftSinCharacterMask ("Camera-local character mask", 2D) = "black" {}
        [HideInInspector] _DisableSnowMask ("Camera snow exclusion", 2D) = "black" {}
        [HideInInspector] _swampSnowIgnoreMask ("Camera swamp exclusion", 2D) = "black" {}
        _TilingFactor ("Map texture tiling", Vector) = (1,1,0,0)
        _NoiseTilingFactor ("Map noise tiling", Vector) = (1,1,0,0)
        _SnowEncodedEmission ("Native emission encoding", Float) = 0
        _MapBoundsMin ("Native map minimum", Vector) = (0,0,0,0)
        _MapBoundsMax ("Native map maximum", Vector) = (1,1,1,0)
        _TextureTiling ("Native texture tiling", Vector) = (1,1,0,0)
        _NoiseTiling ("Native noise tiling", Vector) = (1,1,0,0)
        _MapDownscale ("Native map downscale", Float) = 1
    }
    SubShader
    {
        Cull Off ZWrite Off ZTest Always
        Pass
        {
            Name "CopySurface"
            Blend Off
            HLSLPROGRAM
            #pragma target 5.0
            #pragma only_renderers d3d11
            #pragma vertex FullscreenVertex
            #pragma fragment CopySurface
            #include "SurfaceSnow.hlsl"
            ENDHLSL
        }
        Pass
        {
            Name "Coverage"
            Stencil { Ref 0 ReadMask 3 Comp Equal Pass Keep Fail Keep ZFail Keep }
            Blend 0 SrcAlpha OneMinusSrcAlpha, Zero One
            Blend 1 SrcAlpha OneMinusSrcAlpha, Zero OneMinusSrcAlpha
            ColorMask RGB 0
            ColorMask RGBA 1
            ColorMask 0 2
            ColorMask 0 3
            HLSLPROGRAM
            #pragma target 5.0
            #pragma only_renderers d3d11
            #pragma vertex FullscreenVertex
            #pragma fragment CoverSurface
            #include "SurfaceSnow.hlsl"
            ENDHLSL
        }
        Pass
        {
            Name "Probe"
            Blend Off
            HLSLPROGRAM
            #pragma target 5.0
            #pragma only_renderers d3d11
            #pragma vertex FullscreenVertex
            #pragma fragment ProbeSurface
            #include "SurfaceSnow.hlsl"
            ENDHLSL
        }
    }
    Fallback Off
}
