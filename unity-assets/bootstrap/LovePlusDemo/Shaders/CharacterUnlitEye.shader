Shader "LovePlus/Character Unlit Eye"
{
    Properties
    {
        [HideInInspector] _NativeCharacterClipRange ("Native Character Clip Range", Vector) = (0,0,0,0)
        [HideInInspector] _NativeCharacterClipPlane ("Native Character Clip Plane", Vector) = (0,0,0,0)
        [HideInInspector] _NativeAlphaTest ("Native Alpha Test / -1 Legacy", Float) = -1
        [HideInInspector] _NativeAlphaFunction ("Native Alpha Compare", Float) = 1
        [HideInInspector] _NativeAlphaReference ("Native Alpha Reference Byte", Float) = 0
        [HideInInspector] _NativeCull ("Native Cull", Float) = 0
        [HideInInspector] _NativeZTest ("Native Depth Compare", Float) = 4
        [HideInInspector] _NativeZWrite ("Native Depth Write", Float) = 1
        [HideInInspector] _NativeColorMask ("Native Color Mask", Float) = 15
        [HideInInspector] _NativeSrcBlend ("Native Source RGB", Float) = 1
        [HideInInspector] _NativeDstBlend ("Native Destination RGB", Float) = 0
        [HideInInspector] _NativeSrcBlendAlpha ("Native Source Alpha", Float) = 1
        [HideInInspector] _NativeDstBlendAlpha ("Native Destination Alpha", Float) = 0
        [HideInInspector] _NativeBlendOp ("Native RGB Equation", Float) = 0
        [HideInInspector] _NativeBlendOpAlpha ("Native Alpha Equation", Float) = 0
        [HideInInspector] _NativeStencilCompare ("Native Stencil Compare", Float) = 8
        [HideInInspector] _NativeStencilReadMask ("Native Stencil Read Mask", Float) = 255
        [HideInInspector] _NativeStencilWriteMask ("Native Stencil Write Mask", Float) = 0
        [HideInInspector] _NativeStencilRef ("Native Stencil Reference", Float) = 0
        [HideInInspector] _NativeStencilFail ("Native Stencil Fail", Float) = 0
        [HideInInspector] _NativeStencilZFail ("Native Stencil Depth Fail", Float) = 0
        [HideInInspector] _NativeStencilPass ("Native Stencil Pass", Float) = 0
        [MainTexture] _MainTex ("Original Eye", 2D) = "white" {}
        _EyeWetTex ("Original Eye Wetness Channels", 2D) = "black" {}
        _EyeLightTex ("Original Eye Highlight Channels", 2D) = "black" {}
        [HideInInspector] _LovePlusFastTev ("Matched TEV formula", Float) = 0
        [HideInInspector] _NativeTevCount ("Native TEV Stages", Float) = 0
        [HideInInspector] _NativeTex1 ("Native Texture 1", 2D) = "black" {}
        [HideInInspector] _NativeTex0 ("Native Texture 0", 2D) = "white" {}
        [HideInInspector] _NativeTex2 ("Native Texture 2", 2D) = "black" {}
        [HideInInspector] _NativeConstant0 ("Native Constant 0", Color) = (1,1,1,1)
        [HideInInspector] _NativeLighting ("Native Lighting", Float) = 0
        [HideInInspector] _NativeLightingLut ("Native Lighting LUT", 2D) = "white" {}
        _FragmentPrimary ("Fragment Primary", Color) = (1,1,1,1)
        _FragmentSecondary ("Fragment Secondary", Color) = (0,0,0,0)
        [MainColor] _Color ("Tint", Color) = (1, 1, 1, 1)
    }

    SubShader
    {
        Tags { "RenderType" = "Opaque" }

        Pass
        {
            Cull [_NativeCull]
            ZWrite [_NativeZWrite]
            ZTest [_NativeZTest]
            ColorMask [_NativeColorMask]
            Blend [_NativeSrcBlend] [_NativeDstBlend], [_NativeSrcBlendAlpha] [_NativeDstBlendAlpha]
            BlendOp [_NativeBlendOp], [_NativeBlendOpAlpha]
            Stencil
            {
                Ref [_NativeStencilRef]
                ReadMask [_NativeStencilReadMask]
                WriteMask [_NativeStencilWriteMask]
                Comp [_NativeStencilCompare]
                Fail [_NativeStencilFail]
                ZFail [_NativeStencilZFail]
                Pass [_NativeStencilPass]
            }

            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma target 3.0
            #pragma multi_compile_fog
            #pragma multi_compile_local _ _NATIVE_HW_SAMPLER
            #pragma multi_compile_local_fragment _ _NATIVE_ACTOR_UNCLIPPED
            #pragma multi_compile_local _ _NATIVE_LIGHTING_NO_LUT
            #pragma multi_compile_local _ _NATIVE_TEV_2 _NATIVE_TEV_3
            #include "UnityCG.cginc"
            #include "NativeRenderState.cginc"
            #define LOVEPLUS_DIAGNOSTICS 1
            #include "NativeLighting.cginc"
            #include "NativeVertexSkin.cginc"
            #include "NativeTev.cginc"

            struct AppData
            {
                float4 vertex : POSITION;
                float3 normal : NORMAL;
                NATIVE_VERTEX_INPUTS
                float4 color : COLOR;
                float2 uv : TEXCOORD0;
            };

            struct Varyings
            {
                float4 position : SV_POSITION;
                float2 uv : TEXCOORD0;
                float3 worldNormal : TEXCOORD2;
                float3 worldPosition : TEXCOORD3;
                float4 nativeQuaternion : TEXCOORD4;
                float4 color : COLOR;
                UNITY_FOG_COORDS(1)
            };

            sampler2D_float _MainTex;
            sampler2D _EyeWetTex;
            sampler2D _EyeLightTex;
            float4 _MainTex_ST;
            fixed4 _Color;
            float4 _FragmentPrimary, _FragmentSecondary;

            Varyings vert(AppData input)
            {
                Varyings output;
                output.position = UnityObjectToClipPos(input.vertex);
                output.worldNormal = UnityObjectToWorldNormal(input.normal);
                output.nativeQuaternion = NativeSkinQuaternion(input.nativeNormal, input.nativeIndices, input.nativeWeights,
                    input.firstNormal, input.firstIndices, input.firstWeights);
                output.worldPosition = mul(unity_ObjectToWorld, input.vertex).xyz;
                output.color = input.color;
                output.uv = TRANSFORM_TEX(input.uv, _MainTex);
                UNITY_TRANSFER_FOG(output, output.position);
                return output;
            }

            // Preserve TEV byte/255 values until framebuffer conversion.
            float4 frag(Varyings input) : SV_Target
            {
                NativeCharacterClip(input.worldPosition);
                UNITY_BRANCH
                if (_LovePlusDiagnostic == 1)
                {
                    float4 plain = tex2D(_MainTex, input.uv);
                    NativeAlphaTest(plain.a, 0);
                    return plain;
                }
                float4 primary = _FragmentPrimary, secondary = _FragmentSecondary;
                NativeSkinLighting(input.nativeQuaternion, input.worldNormal, input.worldPosition, primary, secondary);
                float4 color;
                if (_NativeTevCount > 0)
                {
                    float4 fallbackTex0 = _NativeSamplerCount > 0 ? float4(1, 1, 1, 1) : tex2D(_MainTex, input.uv);
                    color = EvaluateNativeTev(input.uv, fallbackTex0, input.color, primary, secondary);
                }
                else
                {
                    color = tex2D(_MainTex, input.uv) * _Color;
                }
                NativeAlphaTest(color.a, 0);
                UNITY_APPLY_FOG(input.fogCoord, color);
                return color;
            }
            ENDCG
        }
    }

    Fallback "Unlit/Texture"
}
