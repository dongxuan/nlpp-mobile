using System;
using System.Linq;
using Newtonsoft.Json;
using UnityEngine;

namespace LovePlus.Demo
{
    // A separate device-wide profile. No credentials in PlayerPrefs, saves or exports.
    internal sealed class LovePlusSpeechProfile
    {
        public LovePlusAiSpeechSettings voice = new() { protocol = "openai-speech" };
        public string asrId, asrKey;
        public bool title, date;

        internal string Error(int previewGirl = -1)
        {
            if (voice?.voice_ids == null || voice.voice_ids.Length != 3) return "音色设置无效。";
            if (!Uri.TryCreate(voice.endpoint, UriKind.Absolute, out var uri) ||
                uri.Scheme != "https" || uri.UserInfo.Length + uri.Query.Length + uri.Fragment.Length != 0 ||
                voice.endpoint.Any(char.IsControl))
                return "请填写完整 HTTPS 地址，不含参数、账号或片段。";
            if (voice.protocol == "openai-speech" && (uri.AbsolutePath == "/" || uri.AbsolutePath.TrimEnd('/').EndsWith("/v1")))
                return "请填写语音合成的完整路径，例如 /v1/audio/speech。";
            if (voice.protocol == "tencent-mps" && uri.AbsolutePath != "/")
                return "腾讯云 MPS 请只填 HTTPS 服务根地址。";
            if (new[]{voice.api_key, voice.resource_id, voice.secret_key, voice.secret_id, voice.session_token, asrId, asrKey}
                .Any(v => v != null && v.Any(char.IsControl))) return "凭据中不能含换行或控制字符。";
            if (string.IsNullOrWhiteSpace(asrId) != string.IsNullOrWhiteSpace(asrKey))
                return "语音识别的两项凭据请同时填写或同时留空。";
            try { LovePlusAiSettings.ValidateSpeech(voice); }
            catch (FormatException) { return "请检查配音密钥及所选服务的必填项。"; }
            if (previewGirl >= 0 && string.IsNullOrWhiteSpace(voice.voice_ids[previewGirl]))
                return "请先填写要试听的角色音色。";
            if (voice.voice_ids.All(string.IsNullOrWhiteSpace)) return "请至少填写一个角色的音色。";
            return null;
        }

        internal static LovePlusSpeechProfile Read()
        {
#if UNITY_ANDROID && !UNITY_EDITOR
            using var unity = new AndroidJavaClass("com.unity3d.player.UnityPlayer");
            using var activity = unity.GetStatic<AndroidJavaObject>("currentActivity");
            using var bridge = new AndroidJavaClass("dev.loveplus.content.CompanionCredential");
            string data = bridge.CallStatic<string>("readSpeech", activity);
#else
            string data = session;
#endif
            if (string.IsNullOrEmpty(data)) return null;
            var profile = JsonConvert.DeserializeObject<LovePlusSpeechProfile>(data);
            if (profile == null || profile.Error() != null) throw new FormatException();
            return profile;
        }

#if !UNITY_ANDROID || UNITY_EDITOR
        static string session;
#endif
        internal static void Save(LovePlusSpeechProfile profile)
        {
            if (profile?.Error() != null) throw new FormatException();
            string data = profile == null ? null : JsonConvert.SerializeObject(profile);
#if UNITY_ANDROID && !UNITY_EDITOR
            using var unity = new AndroidJavaClass("com.unity3d.player.UnityPlayer");
            using var activity = unity.GetStatic<AndroidJavaObject>("currentActivity");
            using var bridge = new AndroidJavaClass("dev.loveplus.content.CompanionCredential");
            if (data == null) bridge.CallStatic("clearSpeech", activity);
            else bridge.CallStatic("writeSpeech", activity, data);
#else
            session = data;
#endif
        }

        // Only callers entering explicitly authorized voice modes get ASR.
        internal static LovePlusAiSpeechSettings ForScene(int girl, string scene)
        {
            var saved = Read();
            if (saved == null)
            {
                if (scene == "标题" || scene == "约会") return null;
                var legacy = LovePlusAiSettings.Load();
                return legacy.HasSpeech(girl) ? legacy.speech : null;
            }
            if (!saved.voice.enabled || scene == "标题" && !saved.title || scene == "约会" && !saved.date ||
                string.IsNullOrWhiteSpace(saved.voice.voice_ids[girl])) return null;
            saved.voice.recognition = scene == "通话" || scene == "标题"
                ? new LovePlusAiSpeechSettings { secret_id = saved.asrId, secret_key = saved.asrKey }
                : new LovePlusAiSpeechSettings();
            return saved.voice;
        }
    }
}
