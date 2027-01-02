Shader "LovePlus/Character Unlit Hair Photography Depth"
{
    Properties
    {
        [HideInInspector] _PhotoNativeEyePlane ("Native Eye Plane", Vector) = (0,0,0,0)
        [HideInInspector] _PhotoNativeClipZPlane ("Native Clip Z Plane", Vector) = (0,0,0,0)
        [HideInInspector] _PhotoNativeRange ("Native Range", Vector) = (0,0,0,0)
        [HideInInspector] _PhotoNativeDepthScale ("Native W Depth Scale", Float) = 0
        [HideInInspector] _PhotoNativeDepthOffset ("Native W Depth Offset", Float) = 0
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
        [MainTexture] _MainTex ("Original Hair Luminance", 2D) = "white" {}
        _HairSpecTex ("Original Hair Specular Mask", 2D) = "black" {}
        _HairColor ("SMAT Constant 1 / Fashion Hair Color", Color) = (0.149, 0.149, 0.2, 1)
        _HairFragmentPrimary ("PICA Fragment Primary Input", Color) = (1, 1, 1, 1)
        _HairFragmentSecondary ("PICA Fragment Secondary Input", Color) = (0, 0, 0, 0)
        [HideInInspector] _TevRgbScales ("SMAT RGB Scales 0-3", Vector) = (1, 1, 1, 1)
        [HideInInspector] _TevRgbScale4 ("SMAT RGB Scale 4", Float) = 1
        [HideInInspector] _TevLitTexture ("Native Two Stage Texture Program", Float) = 0
        [HideInInspector] _FadeColor ("Fade Color", Color) = (0, 0, 0, 1)
        [HideInInspector] _FadeAmount ("Fade Amount", Range(0, 1)) = 0
        [HideInInspector] _BackgroundPixelOffset ("Background Pixel Offset", Vector) = (0, 0, 0, 0)
        [HideInInspector] _HairCameraOffset ("Forehead Hair Camera Offset", Float) = 0
        _Cutoff ("Alpha Cutoff", Range(0, 1)) = 0.02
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
            #pragma fragment captureFrag
            #pragma target 3.0
            #pragma multi_compile_fog
            #pragma multi_compile_local _ _NATIVE_HW_SAMPLER
            #pragma multi_compile_local _ _NATIVE_LIGHTING_NO_LUT
            #pragma multi_compile_local _ _NATIVE_TEV_2 _NATIVE_TEV_3
            #include "UnityCG.cginc"
            #include "NativeRenderState.cginc"
            #include "NativePhotographyDepth.cginc"
            #include "NativeLighting.cginc"
            #include "NativeVertexSkin.cginc"
            #include "NativeTev.cginc"

            struct AppData
            {
                float4 vertex : POSITION;
                float3 normal : NORMAL;
                NATIVE_VERTEX_INPUTS
                float2 uv : TEXCOORD0;
                fixed4 color : COLOR;
            };

            struct Varyings
            {
                float4 position : SV_POSITION;
                float3 worldNormal : TEXCOORD2;
                float3 worldPosition : TEXCOORD3;
                float4 nativeQuaternion : TEXCOORD4;
                float2 uv : TEXCOORD0;
                UNITY_FOG_COORDS(1)
                fixed4 color : COLOR;
            };

            sampler2D_float _MainTex;
            sampler2D_float _HairSpecTex;
            float4 _MainTex_ST;
            fixed4 _HairColor;
            fixed4 _HairFragmentPrimary;
            fixed4 _HairFragmentSecondary;
            float4 _TevRgbScales;
            float _TevRgbScale4;
            float _TevLitTexture;
            fixed4 _FadeColor;
            half _FadeAmount;
            float4 _BackgroundPixelOffset;
            float _HairCameraOffset;
            float _Cutoff;

            Varyings vert(AppData input)
            {
                Varyings output;
                float4 viewPosition = mul(UNITY_MATRIX_MV, input.vertex);
                // Diagnostic-only depth probe; production leaves this at zero.
                // Composite inverse references must be corrected at binding.
                viewPosition.z += max(0.0, _HairCameraOffset);
                output.position = mul(UNITY_MATRIX_P, viewPosition);
                output.worldPosition = mul(unity_ObjectToWorld, input.vertex).xyz;
                output.position.xy +=
                    (_BackgroundPixelOffset.xy * 2.0 / _ScreenParams.xy) *
                output.position.w;
                UNITY_BRANCH
                if (IsOpaqueColorMaskedDepthPass())
                {
                    output.worldNormal = 0;
                    output.nativeQuaternion = 0;
                    output.uv = 0;
                    output.color = 0;
                    UNITY_TRANSFER_FOG(output, output.position);
                    return output;
                }
                output.worldNormal = UnityObjectToWorldNormal(input.normal);
                output.nativeQuaternion = NativeSkinQuaternion(input.nativeNormal, input.nativeIndices, input.nativeWeights,
                    input.firstNormal, input.firstIndices, input.firstWeights);
                output.uv = TRANSFORM_TEX(input.uv, _MainTex);
                output.color = input.color;
                UNITY_TRANSFER_FOG(output, output.position);
                return output;
            }

            // Preserve TEV byte/255 values until framebuffer conversion.
            float4 frag(Varyings input) : SV_Target
            {
                NativeCharacterClip(input.worldPosition);
                float4 primary = _HairFragmentPrimary, secondary = _HairFragmentSecondary;
                UNITY_BRANCH
                if (UseFastHair() && _LovePlusHairQuality == 2)
                {
                    float3 n = mul((float3x3)UNITY_MATRIX_V, input.worldNormal);
                    primary = float4((0.68 + 0.32 * saturate(n.y * 0.7 + abs(n.z))).xxx, 1);
                    secondary = 0;
                }
                else
                {
                    NativeSkinLighting(input.nativeQuaternion, input.worldNormal, input.worldPosition, primary, secondary);
                }
                if (_NativeTevCount > 0)
                {
                    float4 fallbackTex0 = _NativeSamplerCount > 0 ? float4(1, 1, 1, 1) : tex2D(_MainTex, input.uv);
                    float4 native = EvaluateNativeTevConstants(input.uv, fallbackTex0,
                        input.color, primary, secondary, _NativeConstant0, _HairColor);
                    NativeAlphaTest(native.a, _Cutoff);
                    native.rgb = lerp(native.rgb, _FadeColor.rgb, saturate(_FadeAmount));
                    UNITY_APPLY_FOG(input.fogCoord, native);
                    return native;
                }
                fixed4 luminance = tex2D(_MainTex, input.uv);
                fixed3 specular = tex2D(_HairSpecTex, input.uv).rgb;

                // The native descriptor writer 0x125fa8 supplies per-stage
                // scales. Clamp AFTER EACH stage, not once at the end.
                // The binding accepts only this verified operation sequence.
                float3 stage0 = saturate(luminance.rgb * _TevRgbScales.x);
                float3 stage1 = saturate(stage0 * _HairColor.rgb * _TevRgbScales.y);
                float3 stage2 = saturate(stage1 * primary.rgb * _TevRgbScales.z);
                float3 stage3 = saturate(
                    (specular * secondary.rgb + stage2) * _TevRgbScales.w);
                float3 decodedTev = saturate(
                    (stage3 + secondary.a) * _TevRgbScale4);
                float alpha = luminance.a;
                if (_TevLitTexture > 0.5)
                {
                    float3 lit0 = saturate(primary.rgb * luminance.rgb * _TevRgbScales.x);
                    decodedTev = saturate((secondary.rgb + lit0) * _TevRgbScales.y);
                    alpha = saturate(input.color.a * luminance.a);
                }
                fixed3 color = decodedTev;
                color = lerp(color, _FadeColor.rgb, saturate(_FadeAmount));
                fixed4 result = fixed4(color, alpha);
                NativeAlphaTest(result.a, _Cutoff);
                UNITY_APPLY_FOG(input.fogCoord, result);
                return result;
            }
            NativePhotoFragment captureFrag(Varyings input)
            {
                UNITY_BRANCH
                if (IsOpaqueColorMaskedDepthPass())
                {
                    NativeCharacterClip(input.worldPosition);
                    return NativePhotoOutput(float4(0, 0, 0, 1), input.worldPosition);
                }
                // Execute the unchanged original material fragment first: alpha
                // rejection, TEV, UV routing and all discard paths are retained.
                return NativePhotoOutput(frag(input), input.worldPosition);
            }
            ENDCG
        }
    }

    // Fallbacks also contribute local keywords. Keep actor color variants
    // out of the depth pass, including its explicit native depth output.
    Fallback "LovePlus/Character Unlit Cutout Photography Depth"
}
