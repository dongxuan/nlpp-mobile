Shader "LovePlus/Character Unlit Face Overlay"
{
    Properties
    {
        [HideInInspector] _NativeCharacterClipRange ("Native Character Clip Range", Vector) = (0,0,0,0)
        [HideInInspector] _NativeCharacterClipPlane ("Native Character Clip Plane", Vector) = (0,0,0,0)
        [HideInInspector] _LovePlusFastTev ("Matched TEV formula", Float) = 0
        [HideInInspector] _NativeTevCount ("Original COMB Stage Count", Int) = 0
        [HideInInspector] _NativeTex0 ("Original TEXU Unit 0", 2D) = "white" {}
        [HideInInspector] _NativeTex1 ("Original TEXU Unit 1", 2D) = "black" {}
        [HideInInspector] _NativeTex2 ("Original TEXU Unit 2", 2D) = "black" {}
        [HideInInspector] _NativeConstant0 ("Original MATC Constant 0", Color) = (1, 1, 1, 1)
        [HideInInspector] _NativeLighting ("Native Fragment Lighting", Float) = 0
        [HideInInspector] _NativeLightingLut ("Native DUMP Lookup Tables", 2D) = "black" {}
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
        [MainTexture] _MainTex ("Original Face Color Mask", 2D) = "white" {}
        _FaceDetailTex ("Original Face Detail", 2D) = "white" {}
        [MainColor] _Color ("Tint", Color) = (1, 1, 1, 1)
        [HideInInspector] _PortraitCoverage ("Offscreen Portrait Coverage", Float) = 0
        _FaceConstant1 ("SMAT Constant 1", Color) = (0, 0, 0, 1)
        _FaceConstant0 ("Native SMAT Constant 0", Color) = (1, 1, 1, 1)
        _FaceFragmentPrimary ("PICA Fragment Primary Input", Color) = (1, 1, 1, 1)
        _FaceFragmentSecondary ("PICA Fragment Secondary Input", Color) = (0, 0, 0, 0)
        [HideInInspector] _TevRgbScales ("SMAT RGB Scales 0-3", Vector) = (1, 1, 1, 1)
        [HideInInspector] _TevRgbScale4 ("SMAT RGB Scale 4", Float) = 1
    }

    SubShader
    {
        Tags
        {
            "Queue" = "AlphaTest"
            "RenderType" = "TransparentCutout"
            "IgnoreProjector" = "True"
        }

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
            #pragma multi_compile_local_fragment _ _NATIVE_ACTOR_UNCLIPPED _NATIVE_ACTOR_DETAIL _NATIVE_ACTOR_DETAIL_UNCLIPPED
            #pragma multi_compile_local _ _NATIVE_LIGHTING_NO_LUT
            #pragma multi_compile_local _ _NATIVE_TEV_2 _NATIVE_TEV_3
            #include "UnityCG.cginc"
            #include "NativeRenderState.cginc"
            #define LOVEPLUS_DIAGNOSTICS 1
            #include "NativeLighting.cginc"
            #include "NativeVertexSkin.cginc"
            #define LOVEPLUS_FACE_OVERLAY 1
            #include "NativeTev.cginc"

            struct AppData
            {
                float4 vertex : POSITION;
                float3 normal : NORMAL;
                NATIVE_VERTEX_INPUTS
                float2 uv : TEXCOORD0;
                float4 color : COLOR;
            };

            struct Varyings
            {
                float4 position : SV_POSITION;
                float3 worldNormal : TEXCOORD2;
                float3 worldPosition : TEXCOORD3;
                float4 nativeQuaternion : TEXCOORD4;
                float2 uv : TEXCOORD0;
                UNITY_FOG_COORDS(1)
                float4 color : COLOR;
            };

            sampler2D_float _MainTex;
            float4 _MainTex_ST;
            sampler2D_float _FaceDetailTex;
            fixed4 _Color;
            float _PortraitCoverage;
            fixed4 _FaceConstant1;
            fixed4 _FaceConstant0;
            fixed4 _FaceFragmentPrimary;
            fixed4 _FaceFragmentSecondary;
            float4 _TevRgbScales;
            float _TevRgbScale4;

            Varyings vert(AppData input)
            {
                Varyings output;
                output.position = UnityObjectToClipPos(input.vertex);
                output.worldNormal = UnityObjectToWorldNormal(input.normal);
                output.nativeQuaternion = NativeSkinQuaternion(input.nativeNormal, input.nativeIndices, input.nativeWeights,
                    input.firstNormal, input.firstIndices, input.firstWeights);
                output.worldPosition = mul(unity_ObjectToWorld, input.vertex).xyz;
                output.uv = TRANSFORM_TEX(input.uv, _MainTex);
                output.color = input.color;
                UNITY_TRANSFER_FOG(output, output.position);
                return output;
            }

            // Preserve TEV byte/255 values until framebuffer conversion.
            float4 frag(Varyings input) : SV_Target
            {
                NativeCharacterClip(input.worldPosition);
#if !defined(_NATIVE_ACTOR_UNCLIPPED)
                UNITY_BRANCH
                if (_LovePlusDiagnostic == 2) discard;
#endif
                float4 primary = _FaceFragmentPrimary, secondary = _FaceFragmentSecondary;
                NativeSkinLighting(input.nativeQuaternion, input.worldNormal, input.worldPosition, primary, secondary);
                if (_NativeTevCount > 0)
                {
                    float4 fallbackTex0 = _NativeSamplerCount > 0 ? float4(1, 1, 1, 1) : tex2D(_MainTex, input.uv);
                    float4 native = EvaluateNativeTevConstants(input.uv, fallbackTex0,
                        input.color, primary, secondary, _FaceConstant0, _FaceConstant1);
                    NativeAlphaTest(native.a, 0);
                    UNITY_APPLY_FOG(input.fogCoord, native);
                    // Native face alpha is a TEV mask, not surface coverage.
                    // Offscreen UI portraits need opaque surviving face pixels.
                    native.a = max(native.a, _PortraitCoverage);
                    return native;
                }
                fixed4 faceColor = tex2D(_MainTex, input.uv);
                fixed4 detail = tex2D(_FaceDetailTex, input.uv);

                // Original material-3 TEV stages 0/1 are captured in the
                // previous buffer before stage 2 replaces "previous" with
                // face_02. Stage 3 interpolates using face_02 alpha; face_col
                // alpha is not the framebuffer blend mask.
                float3 stage0 = saturate(faceColor.rgb * _TevRgbScales.x);
                float3 previousBuffer = saturate(stage0 * _FaceConstant1.rgb * _TevRgbScales.y);
                float3 stage2 = saturate(detail.rgb * _FaceConstant0.rgb * _TevRgbScales.z);
                float3 combined = saturate(lerp(previousBuffer, stage2, detail.a) * _TevRgbScales.w);
                fixed4 color;
                color.rgb = saturate(
                    (combined * primary.rgb +
                    secondary.a) * _TevRgbScale4) *
                    _Color.rgb;
                color.a = faceColor.a * _Color.a;
                NativeAlphaTest(color.a, 0);
                UNITY_APPLY_FOG(input.fogCoord, color);
                color.a = max(color.a, _PortraitCoverage);
                return color;
            }
            ENDCG
        }
    }

    Fallback "Unlit/Transparent"
}
