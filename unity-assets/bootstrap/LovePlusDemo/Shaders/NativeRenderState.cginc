#ifndef LOVEPLUS_NATIVE_RENDER_STATE
#define LOVEPLUS_NATIVE_RENDER_STATE
#if defined(_NATIVE_ACTOR_DETAIL_UNCLIPPED)
    #define _NATIVE_ACTOR_DETAIL 1
    #define _NATIVE_ACTOR_UNCLIPPED 1
#endif
#if defined(_NATIVE_ACTOR_UNCLIPPED)
    #define _NATIVE_NO_CLIP 1
#endif
float _NativeAlphaTest, _NativeAlphaFunction, _NativeAlphaReference;
float _NativeColorMask;
float4 _NativeCharacterClipPlane, _NativeCharacterClipRange;
bool IsOpaqueColorMaskedDepthPass()
{
#if defined(_NATIVE_NO_CLIP)
    return _NativeColorMask == 0;
#else
    return _NativeColorMask == 0 &&
        (_NativeAlphaTest == 0 || (_NativeAlphaTest > 0 && (int)_NativeAlphaFunction == 1));
#endif
}
void NativeCharacterClip(float3 worldPosition)
{
#if !defined(_NATIVE_NO_CLIP)
    if (_NativeCharacterClipRange.z == 0) return;
    float depth = dot(_NativeCharacterClipPlane, float4(worldPosition, 1));
    clip(float2(depth - _NativeCharacterClipRange.x, _NativeCharacterClipRange.y - depth));
#endif
}
void NativeAlphaTest(float alpha, float legacyCutoff)
{
#if !defined(_NATIVE_NO_CLIP)
    // Negative enable is reserved for non-native/UI users of the shader.
    if (_NativeAlphaTest < 0) { clip(alpha - legacyCutoff); return; }
    if (_NativeAlphaTest == 0) return;
    float value = floor(saturate(alpha) * 255.0 + 0.5);
    int function = (int)_NativeAlphaFunction;
    bool accepted = function == 1 || (function == 2 && value == _NativeAlphaReference) ||
        (function == 3 && value != _NativeAlphaReference) ||
        (function == 4 && value < _NativeAlphaReference) ||
        (function == 5 && value <= _NativeAlphaReference) ||
        (function == 6 && value > _NativeAlphaReference) ||
        (function == 7 && value >= _NativeAlphaReference);
    clip(accepted ? 1.0 : -1.0);
#endif
}
#endif
