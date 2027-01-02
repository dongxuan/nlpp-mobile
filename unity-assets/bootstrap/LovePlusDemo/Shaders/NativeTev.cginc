// SMAT stage layout is verified against code.bin 0x125fa8/0x127874.
// Records latch the preceding stage into the delayed combiner buffer.
int _NativeTevCount;
float4 _NativeTevOperations[6];
float4 _NativeTevRgbSources[6];
float4 _NativeTevAlphaSources[6];
float4 _NativeTevRgbOperands[6];
float4 _NativeTevAlphaOperands[6];
float4 _NativeTevConstants[6];
float4 _NativeConstant0;
float4 _NativeTevBuffer;
// Keep sampled TEV inputs in float until the explicit native byte rounding.
// Mixed low-precision samplers also corrupt composed LUT evaluation on the
// tested Metal backend; the paired fragment regression exercises both paths.
sampler2D_float _NativeTex1;
sampler2D_float _NativeTex2;
sampler2D_float _NativeTex0;
int _NativeSamplerCount;
float4 _NativeSampler0, _NativeSampler1, _NativeSampler2;
float _NativeSamplerBias0, _NativeSamplerBias1, _NativeSamplerBias2;
float4 _NativeTextureSize0, _NativeTextureSize1, _NativeTextureSize2;
#include "NativeSampler.cginc"

float4 NativeSource(int source, float4 vertex, float4 primary, float4 secondary,
    float4 tex0, float4 tex1, float4 tex2, float4 previous, float4 buffer, float4 constantValue)
{
    if (source == 0) return vertex;
    if (source == 1) return primary;
    if (source == 2) return secondary;
    if (source == 3) return tex0;
    if (source == 4) return tex1;
    if (source == 5) return tex2;
    if (source == 13) return buffer;
    if (source == 14) return constantValue;
    if (source == 15) return previous;
    return 0;
}

float3 NativeRgbOperand(float4 source, int operand)
{
    uint u = (uint)operand;
    uint channel = u >> 1;
    float3 result = source.rgb;
    if (channel == 1u) result = source.aaa;
    else if (channel == 2u) result = source.rrr;
    else if (channel == 4u) result = source.ggg;
    else if (channel == 6u) result = source.bbb;
    return (u & 1u) != 0u ? 1.0 - result : result;
}

float NativeAlphaOperand(float4 source, int operand)
{
    uint u = (uint)operand;
    uint channel = u >> 1;
    float value = channel == 0u ? source.a : channel == 1u ? source.r : channel == 2u ? source.g : source.b;
    return (u & 1u) != 0u ? 1.0 - value : value;
}

float3 NativeCombine(int operation, float3 a, float3 b, float3 c)
{
    if (operation == 0) return a;
    if (operation == 1) return a * b;
    if (operation == 2) return a + b;
    if (operation == 3) return a + b - 0.5;
    if (operation == 4) return a * c + b * (1 - c);
    if (operation == 5) return a - b;
    if (operation == 6 || operation == 7) return 4 * dot(a - 0.5, b - 0.5);
    if (operation == 8) return a * b + c;
    if (operation == 9) return min(a + b, 1) * c;
    return 0;
}

float4 _NativeManmUvEnabled;
float4 _NativeManmUvRows[6];

float2 NativeManmUv(float2 uv, int unit)
{
    if (_NativeManmUvEnabled[unit] == 0) return uv;
    // Converted GLBs flip V. Conjugate the original UV matrix by that
    // conversion, rather than reversing the animation's translation sign.
    float3 original = float3(uv.x, 1 - uv.y, 1);
    float2 transformed = float2(dot(_NativeManmUvRows[unit * 2].xyz, original),
        dot(_NativeManmUvRows[unit * 2 + 1].xyz, original));
    return float2(transformed.x, 1 - transformed.y);
}

#if defined(_NATIVE_TEV_2)
    #define LOVEPLUS_MAX_TEV_STAGES 2
#elif defined(_NATIVE_TEV_3)
    #define LOVEPLUS_MAX_TEV_STAGES 3
#else
    #define LOVEPLUS_MAX_TEV_STAGES 6
#endif

float4 EvaluateNativeTevSamples(float4 tex0, float4 tex1, float4 tex2, float4 vertex, float4 primary, float4 secondary,
    float4 constant0, float4 constant1)
{
    float4 previous = 0;
    float4 buffer = _NativeTevBuffer;
    [unroll]
    for (int stage = 0; stage < LOVEPLUS_MAX_TEV_STAGES; stage++)
    {
        if (stage >= _NativeTevCount) break;
        float4 operations = _NativeTevOperations[stage];
        float4 rgbSources = _NativeTevRgbSources[stage];
        float4 alphaSources = _NativeTevAlphaSources[stage];
        float4 rgbOperands = _NativeTevRgbOperands[stage];
        float4 alphaOperands = _NativeTevAlphaOperands[stage];
        int selector = (int)rgbSources.w;
        float4 constantValue = selector == 0 ? constant0 :
            selector == 1 ? constant1 :
            selector == 2 ? _NativeTevConstants[2] :
            selector == 3 ? _NativeTevConstants[3] :
            selector == 4 ? _NativeTevConstants[4] : _NativeTevConstants[5];
        float3 rgb0 = NativeRgbOperand(NativeSource((int)rgbSources.x, vertex, primary, secondary,
            tex0, tex1, tex2, previous, buffer, constantValue), (int)rgbOperands.x);
        float3 rgb1 = NativeRgbOperand(NativeSource((int)rgbSources.y, vertex, primary, secondary,
            tex0, tex1, tex2, previous, buffer, constantValue), (int)rgbOperands.y);
        float3 rgb2 = NativeRgbOperand(NativeSource((int)rgbSources.z, vertex, primary, secondary,
            tex0, tex1, tex2, previous, buffer, constantValue), (int)rgbOperands.z);
        float alpha0 = NativeAlphaOperand(NativeSource((int)alphaSources.x, vertex, primary, secondary,
            tex0, tex1, tex2, previous, buffer, constantValue), (int)alphaOperands.x);
        float alpha1 = NativeAlphaOperand(NativeSource((int)alphaSources.y, vertex, primary, secondary,
            tex0, tex1, tex2, previous, buffer, constantValue), (int)alphaOperands.y);
        float alpha2 = NativeAlphaOperand(NativeSource((int)alphaSources.z, vertex, primary, secondary,
            tex0, tex1, tex2, previous, buffer, constantValue), (int)alphaOperands.z);
        float3 rgbResult = NativeCombine((int)operations.x, rgb0, rgb1, rgb2);
        float alphaResult = operations.x == 7 ? rgbResult.r :
            NativeCombine((int)operations.y, alpha0.xxx, alpha1.xxx, alpha2.xxx).r;
        // Native stage-i flags capture stage i-1 for the following consumer.
        if (rgbOperands.w != 0) buffer.rgb = previous.rgb;
        if (alphaOperands.w != 0) buffer.a = previous.a;
        float4 quantized = floor(saturate(float4(rgbResult, alphaResult)) * 255 + 0.5) / 255;
        previous = saturate(quantized * float4(operations.zzz, operations.w));
    }
    return previous;
}

float _LovePlusFastTev;
float _LovePlusHairQuality;

bool UseFastHair()
{
    return _LovePlusFastTev == 5 && _NativeTevCount == 5 && _NativeSamplerCount == 2 &&
        _LovePlusHairQuality > 0;
}

float _LovePlusFastCharacters;
float _LovePlusFastBackgrounds;

float4 LovePlusRoundStage(float4 value)
{
    return floor(saturate(value) * 255 + 0.5) / 255;
}

float4 NativeSampleOrHardware(sampler2D_float source, float2 uv, float2 size, float4 state, float bias)
{
#if defined(_NATIVE_HW_SAMPLER)
    return tex2D(source, uv);
#else
    return NativeSample(source, uv, size, state, bias);
#endif
}

float4 EvaluateNativeTevCoordinates(float2 sourceUv0, float2 sourceUv1, float2 sourceUv2,
    float4 tex0, float4 vertex, float4 primary, float4 secondary,
    float4 constant0, float4 constant1)
{
#ifdef LOVEPLUS_DIAGNOSTICS
    UNITY_BRANCH
    if (_LovePlusDiagnostic == 5)
    {
        float4 diagTex0 = _NativeSamplerCount > 0
            ? NativeSampleOrHardware(_NativeTex0, NativeManmUv(sourceUv0, 0), _NativeTextureSize0.xy, _NativeSampler0, _NativeSamplerBias0)
            : tex0;
        return diagTex0 * primary;
    }
#endif
#if defined(_NATIVE_ACTOR_DETAIL)
    // Only complete matches of the stage descriptors reach this variant.
    // Keep the byte rounding and post-rounding scale at every stage boundary.
    float4 t = NativeSampleOrHardware(_NativeTex0, NativeManmUv(sourceUv0, 0),
        _NativeTextureSize0.xy, _NativeSampler0, _NativeSamplerBias0);
#if !defined(LOVEPLUS_FACE_OVERLAY)
    UNITY_BRANCH
    if (_LovePlusFastTev != 16)
    {
        if (_LovePlusFastTev == 2)
        {
            float4 c = LovePlusRoundStage(float4(t.rgb * primary.rgb, constant0.a));
            c = LovePlusRoundStage(float4(c.rgb * constant0.rgb, c.a));
            return LovePlusRoundStage(float4(c.rgb + secondary.aaa, c.a));
        }
        bool specular = _LovePlusFastTev == 1 || _LovePlusFastTev == 14;
        float alpha = specular ? t.a : vertex.a * t.a;
        float3 rgb = primary.rgb * t.rgb + (specular ? secondary.aaa : (float3)0);
        float4 lit = LovePlusRoundStage(float4(rgb, alpha));
        if (_LovePlusFastTev == 1 || _LovePlusFastTev == 17) return lit;
        float3 tint = specular ? _NativeTevConstants[2].rgb : _NativeTevConstants[5].rgb;
        lit = saturate(lit * _NativeTevOperations[0].zzzw);
        return LovePlusRoundStage(float4(lit.rgb * tint, lit.a));
    }
#endif
    // Expression program 16 latches stage 1 before sampling the detail layer.
    // Use its raw texture alpha to interpolate; output coverage still comes from TEXU 0.
    float4 detail = NativeSampleOrHardware(_NativeTex1, NativeManmUv(sourceUv1, 1),
        _NativeTextureSize1.xy, _NativeSampler1, _NativeSamplerBias1);
    float4 c = saturate(LovePlusRoundStage(t) * _NativeTevOperations[0].zzzw);
    c = saturate(LovePlusRoundStage(float4(c.rgb * constant1.rgb, c.a)) * _NativeTevOperations[1].zzzw);
    float3 saved = c.rgb;
    c = saturate(LovePlusRoundStage(float4(detail.rgb * constant0.rgb, c.a)) * _NativeTevOperations[2].zzzw);
    c = saturate(LovePlusRoundStage(float4(c.rgb * detail.a + saved * (1 - detail.a), c.a)) * _NativeTevOperations[3].zzzw);
    return LovePlusRoundStage(float4(c.rgb * primary.rgb + secondary.aaa, c.a));
#else
    // Match the byte rounding after EACH stage. Constants may change with clothing.
    bool character = _LovePlusFastTev == 1 || _LovePlusFastTev == 2;
    bool environment = _LovePlusFastTev == 3 || _LovePlusFastTev == 4;
    float4 result = 0;
    UNITY_BRANCH
    if (UseFastHair())
    {
        float4 baseHair = NativeSampleOrHardware(_NativeTex0, NativeManmUv(sourceUv0, 0),
            _NativeTextureSize0.xy, _NativeSampler0, _NativeSamplerBias0);
        float4 c = LovePlusRoundStage(baseHair);
        c.rgb = saturate(c.rgb * 4);
        c = LovePlusRoundStage(float4(c.rgb * constant1.rgb, c.a));
        c.rgb = saturate(c.rgb * 2);
        c = LovePlusRoundStage(float4(c.rgb * primary.rgb, c.a));
        UNITY_BRANCH
        if (_LovePlusHairQuality == 1)
        {
            float3 mask = NativeSampleOrHardware(_NativeTex1, NativeManmUv(sourceUv1, 1),
                _NativeTextureSize1.xy, _NativeSampler1, _NativeSamplerBias1).rgb;
            c = LovePlusRoundStage(float4(mask * secondary.rgb + c.rgb, c.a));
            c = LovePlusRoundStage(float4(c.rgb + secondary.aaa, c.a));
        }
        result = c;
    }
    else if (_NativeSamplerCount == 1 && ((character && _LovePlusFastCharacters > 0) ||
        (environment && _LovePlusFastBackgrounds > 0)))
    {
        float4 t = NativeSampleOrHardware(_NativeTex0, NativeManmUv(sourceUv0, 0),
            _NativeTextureSize0.xy, _NativeSampler0, _NativeSamplerBias0);
        if (_LovePlusFastTev == 1)
            result = LovePlusRoundStage(float4(primary.rgb * t.rgb + secondary.aaa, t.a));
        else if (_LovePlusFastTev == 2)
        {
            float4 c = LovePlusRoundStage(float4(t.rgb * primary.rgb, constant0.a));
            c = LovePlusRoundStage(float4(c.rgb * constant0.rgb, c.a));
            result = LovePlusRoundStage(float4(c.rgb + secondary.aaa, c.a));
        }
        else
        {
            result = LovePlusRoundStage(float4(primary.rgb * t.rgb, vertex.a * t.a));
            if (_LovePlusFastTev == 3)
                result = LovePlusRoundStage(float4(result.rgb * constant0.rgb, result.a));
        }
    }
    else
    {
        float2 uv0 = NativeManmUv(sourceUv0, 0), uv1 = NativeManmUv(sourceUv1, 1),
            uv2 = NativeManmUv(sourceUv2, 2);
#if defined(_NATIVE_HW_SAMPLER)
        if (_NativeSamplerCount > 0) tex0 = tex2D(_NativeTex0, uv0);
        float4 tex1 = _NativeSamplerCount > 1 ? tex2D(_NativeTex1, uv1) : float4(0, 0, 0, 1);
        float4 tex2 = _NativeSamplerCount > 2 ? tex2D(_NativeTex2, uv2) : float4(0, 0, 0, 1);
#else
        if (_NativeSamplerCount > 0)
            tex0 = NativeSample(_NativeTex0, uv0, _NativeTextureSize0.xy, _NativeSampler0, _NativeSamplerBias0);
        float4 tex1 = _NativeSamplerCount > 1
            ? NativeSample(_NativeTex1, uv1, _NativeTextureSize1.xy, _NativeSampler1, _NativeSamplerBias1)
            : tex2D(_NativeTex1, uv1);
        float4 tex2 = _NativeSamplerCount > 2
            ? NativeSample(_NativeTex2, uv2, _NativeTextureSize2.xy, _NativeSampler2, _NativeSamplerBias2)
            : tex2D(_NativeTex2, uv2);
#endif
        result = EvaluateNativeTevSamples(tex0, tex1, tex2, vertex, primary, secondary, constant0, constant1);
    }
    return result;
#endif
}

float4 EvaluateNativeTevConstants(float2 uv, float4 tex0, float4 vertex, float4 primary, float4 secondary,
    float4 constant0, float4 constant1)
{
    return EvaluateNativeTevCoordinates(uv, uv, uv, tex0, vertex, primary, secondary,
        constant0, constant1);
}

float4 EvaluateNativeTev(float2 uv, float4 tex0, float4 vertex, float4 primary, float4 secondary)
{
    return EvaluateNativeTevConstants(uv, tex0, vertex, primary, secondary, _NativeConstant0, _NativeTevConstants[1]);
}

// Native 6aded8 stage 5: modulate previous RGB by projected TEXU2,
// leave previous alpha unchanged.
sampler2D_float _NativeSunbeams;
float4x4 _NativeSunbeamsProjection;
float _NativeSunbeamsReceiver;
float3 NativeSunbeamStage(float3 previous, float3 worldPosition)
{
    if (_NativeSunbeamsReceiver == 0) return previous;
    float2 uv = mul(_NativeSunbeamsProjection, float4(worldPosition, 1)).xy;
    return floor(saturate(previous * tex2D(_NativeSunbeams, uv).rgb) * 255 + .5) / 255;
}
