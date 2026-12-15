using System.IO;

namespace LovePlus.Content
{
    /// <summary>Compile-time target is safe to read on importer worker threads.</summary>
    public static class LovePlusContentPlatform
    {
#if UNITY_OPENHARMONY
        public const string CurrentTarget = "OpenHarmony";
#elif UNITY_IOS
        public const string CurrentTarget = "iOS";
#else
        public const string CurrentTarget = "Android";
#endif

        public static void ValidateIndex(LovePlusUnityIndex index, string target = CurrentTarget)
        {
            if (index?.schema != "loveplus-unity-index-v1" ||
                index.bundles == null || index.assets == null)
                throw new InvalidDataException("Unity resource index is missing or incompatible.");
            if ((target != "Android" && target != "iOS" && target != "OpenHarmony") || index.target != target)
                throw new InvalidDataException($"资源包平台不匹配：需要 {target}，所选资源包为 {index.target}。");
        }
    }
}
