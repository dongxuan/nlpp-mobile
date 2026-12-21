using System;
using System.IO;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using UnityEngine;

namespace LovePlus.Demo
{
    public sealed class LovePlusAiChatSettings
    {
        public string protocol = "openai-chat-completions";
        public string base_url, model, api_key;
        public bool json_output = true;
        public JObject extra_body;
    }
    public sealed class LovePlusAiSpeechSettings
    {
        public bool enabled;
        public string protocol, endpoint, model, api_key, resource_id;
        public string secret_id, secret_key, session_token, engine, language;
        public int timeout_seconds = 90;
        public float speed = 1f, semitones;
        // Null preserves legacy private-file ASR. UI profiles use separate credentials.
        [JsonIgnore] internal LovePlusAiSpeechSettings recognition;
        [JsonIgnore] internal LovePlusAiSpeechSettings Recognition => recognition ?? this;
        public JObject extra_body;
        public string[] voice_ids = new string[3];
    }
    // Runtime-only configuration. Never a Unity asset, PlayerPref, save field or log value.
    public sealed class LovePlusAiSettings
    {
        public string mode = "live";
        public LovePlusAiChatSettings chat = new LovePlusAiChatSettings();
        public LovePlusAiSpeechSettings speech = new LovePlusAiSpeechSettings();
        public bool HasSpeech(int girl) => mode == "live" && speech.enabled &&
            speech.voice_ids != null && speech.voice_ids.Length == 3 && !string.IsNullOrWhiteSpace(speech.voice_ids[girl]);

        public static LovePlusAiSettings Load() => Load(out _);

        internal static LovePlusAiSettings Load(out bool configured)
        {
            var path = Environment.GetEnvironmentVariable("LOVEPLUS_AI_CONFIG");
            var explicitPath = !string.IsNullOrWhiteSpace(path);
            if (!explicitPath)
            {
                path = Path.Combine(Application.persistentDataPath, "config.local.json");
#if UNITY_EDITOR || UNITY_STANDALONE
                var project = Path.GetFullPath(Path.Combine(Application.dataPath, "..", "config.local.json"));
                if (!File.Exists(path)) path = project;
                if (!File.Exists(path)) path = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
                    ".config", "loveplus", "config.local.json");
#endif
            }
            configured = explicitPath || File.Exists(path);
            if (!configured) return new LovePlusAiSettings { mode = "offline" };
            try
            {
                var settings = JsonConvert.DeserializeObject<LovePlusAiSettings>(File.ReadAllText(path));
                settings.Validate(); return settings;
            }
            catch { throw new InvalidOperationException("AI 本地配置无法读取，请检查配置后重新进入。"); }
        }
        public void Validate()
        {
            if (mode != "live" && mode != "offline" || chat == null || speech == null) throw new FormatException();
            if (mode == "offline") return;
            if (chat.protocol != "openai-chat-completions" || string.IsNullOrWhiteSpace(chat.model)) throw new FormatException();
            var url = ValidateUrl(chat.base_url);
            if (!url.IsLoopback && string.IsNullOrWhiteSpace(chat.api_key)) throw new FormatException();
            if (!speech.enabled) return;
            ValidateSpeech(speech);
        }

        internal static void ValidateSpeech(LovePlusAiSpeechSettings speech)
        {
            var speechUrl = ValidateUrl(speech.endpoint);
            if (speech.voice_ids == null || speech.voice_ids.Length != 3 || speech.timeout_seconds < 5 || speech.timeout_seconds > 180) throw new FormatException();
            switch (speech.protocol)
            {
                case "tencent-mps-tc3":
                case "tencent-mps":
                    if (speechUrl.AbsolutePath != "/" || string.IsNullOrWhiteSpace(speech.secret_id) ||
                        string.IsNullOrWhiteSpace(speech.secret_key) || string.IsNullOrWhiteSpace(speech.engine)) throw new FormatException();
                    break;
                case "openai-speech":
                    if (string.IsNullOrWhiteSpace(speech.api_key) || string.IsNullOrWhiteSpace(speech.model)) throw new FormatException();
                    break;
                case "volcengine-http-pcm":
                    if (string.IsNullOrWhiteSpace(speech.api_key) || string.IsNullOrWhiteSpace(speech.resource_id)) throw new FormatException();
                    break;
                default: throw new FormatException();
            }
        }
        private static Uri ValidateUrl(string value)
        {
            if (!Uri.TryCreate(value, UriKind.Absolute, out var uri) ||
                !(uri.Scheme == "https" || uri.Scheme == "http" && uri.IsLoopback) ||
                uri.UserInfo.Length > 0 || uri.Query.Length > 0 || uri.Fragment.Length > 0) throw new FormatException();
            return uri;
        }
    }
}
