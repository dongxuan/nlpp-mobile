Shader "LovePlus/Character Unlit Cutout"
{
    Properties
    {
        [HideInInspector] _DiagnosticRole ("Diagnostic Role", Float) = 0
        [HideInInspector] _NativeCharacterClipRange ("Native Character Clip Range", Vector) = (0,0,0,0)
        [HideInInspector] _NativeCharacterClipPlane ("Native Character Clip Plane", Vector) = (0,0,0,0)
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
        [MainTexture] _MainTex ("Original Texture", 2D) = "white" {}
        [MainColor] _Color ("Tint", Color) = (1, 1, 1, 1)
        [HideInInspector] _PortraitCoverage ("Offscreen Portrait Coverage", Float) = 0
        _FragmentPrimary ("PICA Fragment Primary Input", Color) = (1, 1, 1, 1)
        _FragmentSecondary ("PICA Fragment Secondary Input", Color) = (0, 0, 0, 0)
        [HideInInspector] _NativeSunbeamsReceiver ("Original Scene Projection", Float) = 0
        [HideInInspector] _LovePlusFastTev ("Matched TEV formula", Float) = 0
        [HideInInspector] _NativeTevCount ("Original COMB Stage Count", Int) = 0
        [HideInInspector] _NativeTex1 ("Original TEXU Unit 1", 2D) = "black" {}
        [HideInInspector] _NativeTex0 ("Original TEXU Unit 0", 2D) = "white" {}
        [HideInInspector] _NativeTex2 ("Original TEXU Unit 2", 2D) = "black" {}
        [HideInInspector] _NativeUvSetCount ("Original SMES UV Set Count", Int) = 1
        [HideInInspector] _NativeConstant0 ("Original MATC Constant 0", Color) = (1, 1, 1, 1)
        [HideInInspector] _FadeColor ("Fade Color", Color) = (0, 0, 0, 1)
        [HideInInspector] _FadeAmount ("Fade Amount", Range(0, 1)) = 0
        [HideInInspector] _BackgroundPixelOffset ("Background Pixel Offset", Vector) = (0, 0, 0, 0)
        [HideInInspector] _BlurredBackground ("Blurred Background", 2D) = "white" {}
        [HideInInspector] _BackgroundBlurBlend ("Background Blur Blend", Range(0, 1)) = 0
        _Cutoff ("Alpha Cutoff", Range(0, 1)) = 0.02
        [HideInInspector] _SceneWeatherHsv ("Static background weather HSV", Vector) = (0,0,0,0)
        [HideInInspector] _SceneRain ("Procedural scene rain", Float) = 0
        [HideInInspector] _SceneTexturedParticle ("Textured scene particle", Float) = 0
        [HideInInspector] _PerioralShadowMask ("Perioral UV Shadow Softening", Vector) = (0,0,0,0)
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
            #pragma multi_compile_local_fragment _ _NATIVE_NO_CLIP _NATIVE_ACTOR_UNCLIPPED _NATIVE_ACTOR_DETAIL _NATIVE_ACTOR_DETAIL_UNCLIPPED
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
                float2 uv1 : TEXCOORD5;
                UNITY_FOG_COORDS(1)
                float4 color : COLOR;
            };

            sampler2D_float _MainTex;
            float4 _MainTex_ST;
            fixed4 _Color;
            float _PortraitCoverage;
            // Preserve TEV input precision until its explicit byte rounding.
            // A half-rounded fallback light can change the selected byte.
            float4 _FragmentPrimary;
            float4 _FragmentSecondary;
            fixed4 _FadeColor;
            half _FadeAmount;
            float4 _BackgroundPixelOffset;
            sampler2D _BlurredBackground;
            half _BackgroundBlurBlend;
            float _DiagnosticRole;
            float _Cutoff;
            int _NativeUvSetCount;
            float4 _SceneWeatherHsv;
            float _SceneRain;
            float _SceneTexturedParticle;
            float4 _PerioralShadowMask;

            float3 SceneWeatherColor(float3 rgb)
            {
                if (abs(_SceneWeatherHsv.y) + abs(_SceneWeatherHsv.z) < .000001) return rgb;
                #ifndef UNITY_COLORSPACE_GAMMA
                rgb = LinearToGammaSpace(rgb);
                #endif
                float high = max(rgb.r, max(rgb.g, rgb.b));
                float low = min(rgb.r, min(rgb.g, rgb.b));
                float delta = high - low;
                float saturation = saturate(delta / max(high, .000001) + _SceneWeatherHsv.y);
                float value = saturate(high + _SceneWeatherHsv.z);
                rgb = value * lerp(1, (rgb - low) / max(delta, .000001), saturation);
                #ifndef UNITY_COLORSPACE_GAMMA
                rgb = GammaToLinearSpace(rgb);
                #endif
                return rgb;
            }

            Varyings vert(AppData input)
            {
                Varyings output;
                output.position = UnityObjectToClipPos(input.vertex);
                float3 worldNormal = UnityObjectToWorldNormal(input.normal);
                float3 worldPosition = mul(unity_ObjectToWorld, input.vertex).xyz;
                output.worldPosition = worldPosition;
#if defined(_NATIVE_HW_SAMPLER) && defined(_NATIVE_LIGHTING_NO_LUT)
                if (_NativeVertexPath == 0 && _PerioralShadowMask.w <= 0 && !UseFastHair())
                {
                    float4 vPrimary = _FragmentPrimary, vSecondary = _FragmentSecondary;
                    NativeLighting(worldNormal, worldPosition, vPrimary, vSecondary);
                    output.worldNormal = vPrimary.rgb;
                    output.nativeQuaternion = float4(vSecondary.rgb, vPrimary.a);
                }
                else
#endif
                {
                    output.worldNormal = worldNormal;
                    output.nativeQuaternion = NativeSkinQuaternion(input.nativeNormal, input.nativeIndices, input.nativeWeights,
                        input.firstNormal, input.firstIndices, input.firstWeights);
                }
                output.position.xy +=
                    (_BackgroundPixelOffset.xy * 2.0 / _ScreenParams.xy) *
                output.position.w;
                output.uv = TRANSFORM_TEX(input.uv, _MainTex);
                // Static SMES meshes use TEXCOORD1 for their second UV set.
                // Skinned character GLBs use that same channel for the
                // recovered native normal and keep _NativeUvSetCount at one.
                output.uv1 = input.nativeNormal.xy;
                output.color = input.color;
                UNITY_TRANSFER_FOG(output, output.position);
                return output;
            }

            // Preserve TEV byte/255 values until framebuffer conversion.
            float4 frag(Varyings input) : SV_Target
            {
                if (_SceneTexturedParticle > .5)
                {
                    float4 flake = tex2D(_MainTex, input.uv) * input.color;
                    flake.a *= 1 - saturate(_FadeAmount);
                    return flake;
                }
                if (_SceneRain > .5)
                {
                    float edge = saturate(1 - abs(input.uv.x * 2 - 1));
                    float tail = saturate(sin(input.uv.y * 3.14159265));
                    return float4(input.color.rgb, input.color.a * edge * tail * (1 - saturate(_FadeAmount)));
                }
                NativeCharacterClip(input.worldPosition);
#if !defined(_NATIVE_ACTOR_UNCLIPPED)
                UNITY_BRANCH
                if (_DiagnosticRole > 0 && _LovePlusDiagnostic == _DiagnosticRole)
                {
                    if (_DiagnosticRole == 2) discard;
                    float4 plain = tex2D(_MainTex, input.uv);
                    NativeAlphaTest(plain.a, _Cutoff);
                    return plain;
                }
#endif
                float4 primary = _FragmentPrimary, secondary = _FragmentSecondary;
                UNITY_BRANCH
                if (UseFastHair() && _LovePlusHairQuality == 2 && _LovePlusDiagnostic != 5)
                {
                    // Single diffuse response. Retain the original UVs, alpha test, fog and fade.
                    float3 n = mul((float3x3)UNITY_MATRIX_V, input.worldNormal);
                    primary = float4((0.68 + 0.32 * saturate(n.y * 0.7 + abs(n.z))).xxx, 1);
                    secondary = 0;
                }
#if defined(_NATIVE_HW_SAMPLER) && defined(_NATIVE_LIGHTING_NO_LUT)
                else if (_NativeVertexPath == 0 && _PerioralShadowMask.w <= 0 && !UseFastHair())
                {
                    primary = float4(input.worldNormal, input.nativeQuaternion.w);
                    secondary = float4(input.nativeQuaternion.xyz, _NativeLighting != 0 ? 1.0 : _FragmentSecondary.a);
                }
#endif
                else
                {
                    NativeSkinLighting(input.nativeQuaternion, input.worldNormal, input.worldPosition, primary, secondary);
                    if (_NativeLighting != 0 && _PerioralShadowMask.w > 0)
                    {
                        float uWrapped = frac(input.uv.x);
                        float uDist = min(uWrapped, 1.0 - uWrapped);
                        float vWrapped = frac(input.uv.y);
                        float mu = 1.0 - smoothstep(_PerioralShadowMask.x, _PerioralShadowMask.y, uDist);
                        float mv = 1.0 - smoothstep(_PerioralShadowMask.w * 0.58, _PerioralShadowMask.w, abs(vWrapped - _PerioralShadowMask.z));
                        float3 litTarget = saturate(_NativeLightingAmbient.rgb + _NativeLightAmbient[0].rgb + _NativeLightDiffuse[0].rgb * 0.75);
                        primary.rgb = lerp(primary.rgb, max(primary.rgb, litTarget), mu * mv);
                    }
                }
                if (_NativeTevCount > 0)
                {
                    float2 uv1 = _NativeUvSetCount > 1 ? input.uv1 : input.uv;
                    float4 fallbackTex0 = _NativeSamplerCount > 0 ? float4(1, 1, 1, 1) : tex2D(_MainTex, input.uv);
                    float4 native = EvaluateNativeTevCoordinates(input.uv, uv1, input.uv,
                        fallbackTex0, input.color, primary, secondary,
                        _NativeConstant0, _NativeTevConstants[1]);
                    NativeAlphaTest(native.a, _Cutoff);
                    native.rgb = NativeSunbeamStage(native.rgb, input.worldPosition);
                    native.rgb = lerp(native.rgb, _FadeColor.rgb, saturate(_FadeAmount));
                    UNITY_APPLY_FOG(input.fogCoord, native);
                    native.a = max(native.a, _PortraitCoverage);
                    return native;
                }
                fixed4 baseColor = tex2D(_MainTex, input.uv);
                UNITY_BRANCH
                if (_BackgroundBlurBlend > 0)
                    baseColor.rgb = lerp(baseColor.rgb, tex2D(_BlurredBackground, input.uv).rgb, _BackgroundBlurBlend);
                baseColor *= _Color;
                baseColor.rgb = SceneWeatherColor(baseColor.rgb);
                NativeAlphaTest(baseColor.a, _Cutoff);
                fixed4 color = baseColor;
                // Original skin/body SMAT programs consume PICA fragment
                // inputs before their neutral material multiplier. The
                // source game supplies these as stable material inputs; a
                // Unity directional light creates incorrect black bands on
                // the converted split meshes.
                color.rgb = saturate(
                    baseColor.rgb * primary.rgb + secondary.a);
                color.rgb = lerp(color.rgb, _FadeColor.rgb, saturate(_FadeAmount));
                UNITY_APPLY_FOG(input.fogCoord, color);
                color.a = max(color.a, _PortraitCoverage);
                return color;
            }
            ENDCG
        }
    }

    Fallback "Unlit/Transparent Cutout"
}
