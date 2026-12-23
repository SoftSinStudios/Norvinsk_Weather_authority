Shader "SoftSin/CharacterSnowMask"
{
    SubShader
    {
        Pass
        {
            Name "CharacterProtection"
            Cull Off ZWrite Off ZTest Always
            Blend One One
            BlendOp Max
            ColorMask R
            HLSLPROGRAM
            #pragma target 5.0
            #pragma only_renderers d3d11
            #pragma vertex MaskVertex
            #pragma fragment MaskFragment
            Texture2D<float4> _SnowNormalCopy;
            #include "UnityCG.cginc"
            float4 MaskVertex(float4 vertex : POSITION) : SV_POSITION
            {
                return UnityObjectToClipPos(vertex);
            }
            float MaskFragment(float4 position : SV_POSITION) : SV_Target
            {
                uint width, height;
                _SnowNormalCopy.GetDimensions(width, height);
                if (width <= 1 || height <= 1) discard;
                int2 pixel = min(int2(position.xy), int2(width - 1,height - 1));
                float visibleDepth = _SnowNormalCopy.Load(int3(pixel,0)).a;
                // Only the visible surface at this exact pixel may claim character exclusion.
                // A body hidden from the gameplay camera or drawn with a different FOV cannot mask terrain.
                if (visibleDepth <= 0.000001 ||
                    abs(position.z - visibleDepth) > max(0.0000001, visibleDepth * 0.001)) discard;
                return 1.0;
            }
            ENDHLSL
        }
        Pass
        {
            Name "NativeCharacterStencil"
            Cull Off ZWrite Off ZTest Always
            Stencil { Ref 0 ReadMask 3 Comp NotEqual Pass Keep Fail Keep ZFail Keep }
            Blend One One
            BlendOp Max
            ColorMask R
            HLSLPROGRAM
            #pragma target 5.0
            #pragma only_renderers d3d11
            #pragma vertex StencilVertex
            #pragma fragment StencilFragment
            float4 StencilVertex(uint id : SV_VertexID) : SV_POSITION
            {
                float2 uv = float2((id << 1) & 2, id & 2);
                return float4(uv.x * 2.0 - 1.0, 1.0 - uv.y * 2.0, 0.0, 1.0);
            }
            float StencilFragment() : SV_Target { return 1.0; }
            ENDHLSL
        }
    }
    Fallback Off
}
