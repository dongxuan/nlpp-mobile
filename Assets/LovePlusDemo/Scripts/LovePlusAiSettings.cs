using System;
using System.IO;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using UnityEngine;
using UnityEngine.Scripting;

namespace LovePlus.Demo
{
    [Preserve]
    public sealed class LovePlusAiChatSettings
    {
        public string protocol = "openai-chat-completions";
        public string base_url, model, api_key;
        public bool json_output = true;
        public JObject extra_body;
    }

    [Preserve]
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
        public string[] reference_ids;
    }

    [Preserve]
    public sealed class LovePlusOpenAiSpeechDraft
    {
        public bool Enabled;
        public string Endpoint;
        public string Model;
        public string NewApiKey;
        public bool ClearSavedApiKey;
        public string[] ReferenceIds;
        public int TimeoutSeconds = 120;
    }
    // Runtime-only configuration. Never a Unity asset, PlayerPref, save field or log value.
    [Preserve]
    public sealed class LovePlusAiSettings
    {
        public string mode = "live";
        public LovePlusAiChatSettings chat = new LovePlusAiChatSettings();
        public LovePlusAiSpeechSettings speech = new LovePlusAiSpeechSettings();
        public bool HasSpeech(int girl) => mode == "live" && speech.enabled &&
            speech.voice_ids != null && speech.voice_ids.Length == 3 && !string.IsNullOrWhiteSpace(speech.voice_ids[girl]);

        public static string ResolveConfigPath(out bool explicitPath)
        {
            var path = Environment.GetEnvironmentVariable("LOVEPLUS_AI_CONFIG");
            explicitPath = !string.IsNullOrWhiteSpace(path);
            if (!explicitPath)
            {
                path = Path.Combine(Application.persistentDataPath, "config.local.json");
#if UNITY_EDITOR || UNITY_STANDALONE
                var project = Path.GetFullPath(Path.Combine(Application.dataPath, "..", "config.local.json"));
                if (!File.Exists(path) && File.Exists(project)) path = project;
                var homeCfg = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
                    ".config", "loveplus", "config.local.json");
                if (!File.Exists(path) && File.Exists(homeCfg)) path = homeCfg;
#endif
            }
            return path;
        }

        public static string ResolveAppFallbackConfigPath() =>
            Path.Combine(Application.persistentDataPath, "config.app.json");

        public static LovePlusAiSettings Load()
        {
            var path = ResolveConfigPath(out var explicitPath);
            if (!explicitPath)
            {
                var fallback = ResolveAppFallbackConfigPath();
                if (File.Exists(fallback) && (!File.Exists(path) || SafeLastWriteUtc(fallback) >= SafeLastWriteUtc(path)))
                    path = fallback;
            }
            if (!File.Exists(path) && !explicitPath) return new LovePlusAiSettings { mode = "offline" };
            try
            {
                var raw = ReadTextStripBom(path);
                var settings = ParseFromJson(raw);
                settings.Validate();
                return settings;
            }
            catch { throw new InvalidOperationException("AI 本地配置无法读取，请检查配置后重新进入。"); }
        }

        /// <summary>
        /// Resilient loader for entering the AI room: never throws or leaves the 3D scene black.
        /// Automatically falls back to app-owned config.app.json when Android FUSE/MTP permissions
        /// lock config.local.json (EACCES), and salvages valid chat or speech sections independently.
        /// </summary>
        public static LovePlusAiSettings LoadForRuntime(out string warningMessage, out string diagnosticReason) =>
            LoadForRuntime(out warningMessage, out diagnosticReason, out _);

        internal static LovePlusAiSettings LoadForRuntime(out string warningMessage, out string diagnosticReason,
            out bool configured)
        {
            warningMessage = null;
            diagnosticReason = null;
            var primary = ResolveConfigPath(out var explicitPath);
            var candidates = new System.Collections.Generic.List<string>();
            if (explicitPath)
            {
                candidates.Add(primary);
            }
            else
            {
                var appOwned = ResolveAppFallbackConfigPath();
                if (File.Exists(appOwned) && File.Exists(primary))
                {
                    if (SafeLastWriteUtc(appOwned) >= SafeLastWriteUtc(primary))
                    {
                        candidates.Add(appOwned);
                        candidates.Add(primary);
                    }
                    else
                    {
                        candidates.Add(primary);
                        candidates.Add(appOwned);
                    }
                }
                else
                {
                    if (File.Exists(primary)) candidates.Add(primary);
                    if (File.Exists(appOwned) && !string.Equals(appOwned, primary, StringComparison.Ordinal))
                        candidates.Add(appOwned);
                }
            }

            // A broken private config must not silently switch to another model.
            configured = candidates.Count != 0;
            if (!configured)
                return new LovePlusAiSettings { mode = "offline" };

            var sawAccessDenied = false;
            string rawJson = null;
            foreach (var candidate in candidates)
            {
                try
                {
                    if (!File.Exists(candidate)) continue;
                    rawJson = ReadTextStripBom(candidate);
                    break;
                }
                catch (UnauthorizedAccessException)
                {
                    sawAccessDenied = true;
                }
                catch (IOException)
                {
                    sawAccessDenied = true;
                }
            }

            if (rawJson == null)
            {
                warningMessage = sawAccessDenied
                    ? "配置文件无读取权限，已进入离线安全模式（可在「配置 → 语音服务设置」重新保存修复）"
                    : "本地配置无法读取，已回退离线演示模式";
                diagnosticReason = sawAccessDenied ? "config_permission_denied" : "config_io_unreadable";
                return new LovePlusAiSettings { mode = "offline" };
            }

            return ParseForRuntimeFromJson(rawJson, out warningMessage, out diagnosticReason);
        }

        public static LovePlusAiSettings ParseForRuntimeFromJson(string rawJson, out string warningMessage, out string diagnosticReason)
        {
            warningMessage = null;
            diagnosticReason = null;
            LovePlusAiSettings parsed;
            try
            {
                parsed = ParseFromJson(rawJson);
            }
            catch
            {
                warningMessage = "本地配置 JSON 格式有误，已回退离线模式（可在配置中重新保存）";
                diagnosticReason = "config_invalid_json";
                return new LovePlusAiSettings { mode = "offline" };
            }

            try
            {
                parsed.Validate();
                return parsed;
            }
            catch
            {
                // Salvage valid chat even if speech section has an incomplete/legacy field, or vice versa.
                if (parsed.mode == "live" && parsed.speech != null && parsed.speech.enabled)
                {
                    var chatOnly = ParseFromJson(rawJson);
                    chatOnly.speech.enabled = false;
                    try
                    {
                        chatOnly.Validate();
                        warningMessage = "语音配置待完善，已保留文字对话（可在「配置 → 语音服务设置」修正）";
                        diagnosticReason = "speech_invalid_salvaged_chat";
                        return chatOnly;
                    }
                    catch { }
                }

                parsed.mode = "offline";
                if (parsed.speech != null) parsed.speech.enabled = false;
                warningMessage = "本地聊天配置待完善，已进入离线模式（可在「配置 → 语音服务设置」试听与保存语音）";
                diagnosticReason = "chat_invalid_fallback_offline";
                return parsed;
            }
        }

        public static LovePlusAiSettings ParseFromJson(string rawJson)
        {
            if (string.IsNullOrWhiteSpace(rawJson)) throw new FormatException();
            var root = JObject.Parse(rawJson);
            var s = new LovePlusAiSettings
            {
                mode = ((string)root["mode"] ?? "live").Trim()
            };
            if (root["chat"] is JObject c)
            {
                s.chat = new LovePlusAiChatSettings
                {
                    protocol = ((string)c["protocol"] ?? "openai-chat-completions").Trim(),
                    base_url = ((string)c["base_url"])?.Trim(),
                    model = ((string)c["model"])?.Trim(),
                    api_key = ((string)c["api_key"])?.Trim(),
                    json_output = c["json_output"] == null || (bool)c["json_output"],
                    extra_body = c["extra_body"] as JObject
                };
            }
            if (root["speech"] is JObject sp)
            {
                if (!string.IsNullOrWhiteSpace((string)sp["endpoint"]) &&
                    string.Equals((string)sp["protocol"], "openai-speech", StringComparison.Ordinal))
                {
                    // Normalize trailing slash on openai-speech endpoint gracefully.
                    try { sp["endpoint"] = LovePlusOpenAiSpeech.NormalizeEndpoint((string)sp["endpoint"]); } catch { }
                }
                s.speech = new LovePlusAiSpeechSettings
                {
                    enabled = sp["enabled"] != null && (bool)sp["enabled"],
                    protocol = ((string)sp["protocol"])?.Trim(),
                    endpoint = ((string)sp["endpoint"])?.Trim(),
                    model = ((string)sp["model"])?.Trim(),
                    api_key = ((string)sp["api_key"])?.Trim(),
                    resource_id = ((string)sp["resource_id"])?.Trim(),
                    secret_id = ((string)sp["secret_id"])?.Trim(),
                    secret_key = ((string)sp["secret_key"])?.Trim(),
                    session_token = ((string)sp["session_token"])?.Trim(),
                    engine = ((string)sp["engine"])?.Trim(),
                    language = ((string)sp["language"])?.Trim(),
                    timeout_seconds = (int?)sp["timeout_seconds"] ?? 90,
                    extra_body = sp["extra_body"] as JObject,
                    voice_ids = ReadStringArray(sp["voice_ids"] as JArray, 3, applyDefaultVoices: (string)sp["protocol"] == "openai-speech"),
                    reference_ids = sp["reference_ids"] is JArray rArr ? ReadStringArray(rArr, 3, applyDefaultVoices: false) : null
                };
            }
            return s;
        }

        private static string[] ReadStringArray(JArray arr, int expectedLen, bool applyDefaultVoices)
        {
            if (arr == null || arr.Count == 0)
                return applyDefaultVoices ? (string[])LovePlusOpenAiSpeech.DefaultVoiceIds.Clone() : new string[expectedLen];
            var res = new string[arr.Count];
            for (var i = 0; i < arr.Count; i++)
                res[i] = ((string)arr[i])?.Trim() ?? string.Empty;
            return res;
        }

        private static string ReadTextStripBom(string path)
        {
            var text = File.ReadAllText(path, System.Text.Encoding.UTF8);
            return text.Length > 0 && text[0] == '\uFEFF' ? text.Substring(1) : text;
        }

        private static DateTime SafeLastWriteUtc(string path)
        {
            try { return File.GetLastWriteTimeUtc(path); }
            catch { return DateTime.MinValue; }
        }

        public static string MergeOpenAiSpeechConfigJson(string existingJsonOrNull, LovePlusOpenAiSpeechDraft draft)
        {
            if (draft == null) throw new ArgumentNullException(nameof(draft));
            JObject root;
            if (string.IsNullOrWhiteSpace(existingJsonOrNull))
            {
                root = new JObject();
            }
            else
            {
                try { root = JObject.Parse(existingJsonOrNull); }
                catch { throw new LovePlusAiServiceException("现有本地配置文件 JSON 格式异常，为避免损坏原配置已取消写入。"); }
            }

            var existingSpeech = root["speech"] as JObject;
            var speech = existingSpeech != null ? (JObject)existingSpeech.DeepClone() : new JObject();

            string endpoint = null;
            if (!string.IsNullOrWhiteSpace(draft.Endpoint))
            {
                try { endpoint = LovePlusOpenAiSpeech.NormalizeEndpoint(draft.Endpoint); }
                catch (FormatException e) { throw new LovePlusAiServiceException(e.Message); }
            }
            else if (!draft.Enabled && string.Equals((string)existingSpeech?["protocol"], "openai-speech", StringComparison.Ordinal))
            {
                var prevEp = (string)existingSpeech["endpoint"];
                if (!string.IsNullOrWhiteSpace(prevEp))
                {
                    try { endpoint = LovePlusOpenAiSpeech.NormalizeEndpoint(prevEp); } catch { endpoint = null; }
                }
            }

            var model = string.IsNullOrWhiteSpace(draft.Model)
                ? LovePlusOpenAiSpeech.DefaultModel
                : draft.Model.Trim();

            string typedKey;
            try { typedKey = LovePlusOpenAiSpeech.NormalizeApiKey(draft.NewApiKey); }
            catch (FormatException e) { throw new LovePlusAiServiceException(e.Message); }

            string effectiveKey;
            if (draft.ClearSavedApiKey)
            {
                effectiveKey = string.Empty;
            }
            else if (!string.IsNullOrEmpty(typedKey))
            {
                effectiveKey = typedKey;
            }
            else
            {
                // Preserve existing key ONLY if existing speech was already openai-speech pointing to the same host.
                // Never copy chat.api_key, ASR secret_key, or another TTS provider's key.
                var prevProto = (string)existingSpeech?["protocol"];
                var prevEp = (string)existingSpeech?["endpoint"];
                var prevKey = (string)existingSpeech?["api_key"];
                if (string.Equals(prevProto, "openai-speech", StringComparison.Ordinal) &&
                    !string.IsNullOrWhiteSpace(prevKey) &&
                    SameEndpointAuthority(prevEp, endpoint))
                {
                    effectiveKey = LovePlusOpenAiSpeech.NormalizeApiKey(prevKey);
                }
                else
                {
                    effectiveKey = string.Empty;
                }
            }

            if (draft.Enabled)
            {
                if (string.IsNullOrEmpty(endpoint))
                    throw new LovePlusAiServiceException("启用语音合成前，请先填写有效的 HTTPS 语音地址。");
                var uri = new Uri(endpoint);
                if (!LovePlusOpenAiSpeech.IsLocalOrPrivateNetwork(uri) && string.IsNullOrEmpty(effectiveKey))
                    throw new LovePlusAiServiceException("请粘贴当前语音端点的 API 密钥。");
            }

            speech["enabled"] = draft.Enabled;
            speech["protocol"] = "openai-speech";
            if (!string.IsNullOrEmpty(endpoint))
                speech["endpoint"] = endpoint;
            else
                speech.Remove("endpoint");
            speech["model"] = model;
            speech["api_key"] = effectiveKey;
            speech["voice_ids"] = new JArray(LovePlusOpenAiSpeech.DefaultVoiceIds);
            speech["timeout_seconds"] = Mathf.Clamp(draft.TimeoutSeconds, 15, 180);

            if (draft.ReferenceIds != null && draft.ReferenceIds.Length == 3 &&
                Array.Exists(draft.ReferenceIds, r => !string.IsNullOrWhiteSpace(r)))
            {
                speech["reference_ids"] = new JArray(
                    draft.ReferenceIds[0]?.Trim() ?? string.Empty,
                    draft.ReferenceIds[1]?.Trim() ?? string.Empty,
                    draft.ReferenceIds[2]?.Trim() ?? string.Empty);
            }
            else
            {
                speech.Remove("reference_ids");
            }

            root["speech"] = speech;

            // Keep live mode when a valid chat configuration exists; otherwise stay in offline mode
            // so the app loads cleanly on startup while retaining saved TTS settings for independent audition.
            var hasValidChat = IsValidLiveChat(root["chat"] as JObject);
            if (hasValidChat)
            {
                if (string.IsNullOrWhiteSpace((string)root["mode"]))
                    root["mode"] = "live";
            }
            else
            {
                root["mode"] = "offline";
            }

            var serialized = root.ToString(Formatting.Indented);
            var check = ParseFromJson(serialized);
            check.Validate();
            return serialized;
        }

        public static LovePlusAiSettings SaveOpenAiSpeechConfig(LovePlusOpenAiSpeechDraft draft)
        {
            var path = ResolveConfigPath(out var explicitPath);
            var appFallback = ResolveAppFallbackConfigPath();
            string existing = null;
            var candidates = explicitPath ? new[] { path } :
                SafeLastWriteUtc(appFallback) >= SafeLastWriteUtc(path) ? new[] { appFallback, path } : new[] { path, appFallback };
            foreach (var candidate in candidates)
            {
                try
                {
                    if (File.Exists(candidate))
                    {
                        existing = ReadTextStripBom(candidate);
                        break;
                    }
                }
                catch (UnauthorizedAccessException) { }
                catch (IOException) { }
            }

            var merged = MergeOpenAiSpeechConfigJson(existing, draft);
            var dir = Path.GetDirectoryName(path);
            if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);

            var wrotePrimary = false;
            var tmp = path + ".tmp-" + Guid.NewGuid().ToString("N");
            try
            {
                File.WriteAllText(tmp, merged, new System.Text.UTF8Encoding(false));
                if (File.Exists(path)) File.Delete(path);
                File.Move(tmp, path);
                wrotePrimary = true;
            }
            catch (UnauthorizedAccessException) when (!explicitPath)
            {
                // Primary config.local.json is locked by Android FUSE MediaProvider (u0_a451:media_rw);
                // write to app-owned config.app.json (u0_a756:ext_data_rw) instead.
            }
            catch (IOException) when (!explicitPath)
            {
            }
            finally
            {
                if (File.Exists(tmp)) { try { File.Delete(tmp); } catch { } }
            }

            if (wrotePrimary)
            {
                if (!explicitPath && !string.Equals(path, appFallback, StringComparison.Ordinal) && File.Exists(appFallback))
                {
                    try { File.Delete(appFallback); } catch { }
                }
            }
            else
            {
                var tmpFallback = appFallback + ".tmp-" + Guid.NewGuid().ToString("N");
                try
                {
                    File.WriteAllText(tmpFallback, merged, new System.Text.UTF8Encoding(false));
                    if (File.Exists(appFallback)) File.Delete(appFallback);
                    File.Move(tmpFallback, appFallback);
                }
                finally
                {
                    if (File.Exists(tmpFallback)) { try { File.Delete(tmpFallback); } catch { } }
                }
            }

            var reloaded = ParseFromJson(merged);
            reloaded.Validate();
            return reloaded;
        }

        private static bool IsValidLiveChat(JObject chatObj)
        {
            if (chatObj == null) return false;
            var proto = (string)chatObj["protocol"] ?? "openai-chat-completions";
            var model = (string)chatObj["model"];
            var baseUrl = (string)chatObj["base_url"];
            var key = (string)chatObj["api_key"];
            if (proto != "openai-chat-completions" || string.IsNullOrWhiteSpace(model) || string.IsNullOrWhiteSpace(baseUrl))
                return false;
            try
            {
                var uri = ValidateUrl(baseUrl);
                return uri.IsLoopback || !string.IsNullOrWhiteSpace(key);
            }
            catch { return false; }
        }

        private static bool SameEndpointAuthority(string previousEndpoint, string nextEndpoint)
        {
            if (string.IsNullOrWhiteSpace(previousEndpoint) || string.IsNullOrWhiteSpace(nextEndpoint))
                return string.IsNullOrWhiteSpace(nextEndpoint) && !string.IsNullOrWhiteSpace(previousEndpoint);
            if (!Uri.TryCreate(previousEndpoint.Trim(), UriKind.Absolute, out var a) ||
                !Uri.TryCreate(nextEndpoint.Trim(), UriKind.Absolute, out var b))
                return false;
            return string.Equals(a.Scheme, b.Scheme, StringComparison.OrdinalIgnoreCase) &&
                   string.Equals(a.Authority, b.Authority, StringComparison.OrdinalIgnoreCase);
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
                    if ((!LovePlusOpenAiSpeech.IsLocalOrPrivateNetwork(speechUrl) && string.IsNullOrWhiteSpace(speech.api_key)) ||
                        string.IsNullOrWhiteSpace(speech.model)) throw new FormatException();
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
                !(uri.Scheme == "https" || (uri.Scheme == "http" && LovePlusOpenAiSpeech.IsLocalOrPrivateNetwork(uri))) ||
                uri.UserInfo.Length > 0 || uri.Query.Length > 0 || uri.Fragment.Length > 0) throw new FormatException();
            return uri;
        }
    }
}
