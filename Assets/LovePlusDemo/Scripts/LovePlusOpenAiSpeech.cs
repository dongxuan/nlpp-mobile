using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using LovePlus.AI;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace LovePlus.Demo
{
    public sealed class LovePlusTtsHealthStatus
    {
        public string Status;
        public int Pending;
        public bool IsReady => string.Equals(Status, "ready", StringComparison.OrdinalIgnoreCase);
    }

    public sealed class LovePlusTtsVoicesStatus
    {
        public bool HasTargetModel;
        public bool HasAllHeroineVoices;
        public string[] Models = Array.Empty<string>();
        public string[] HeroineVoices = Array.Empty<string>();
    }

    public sealed class LovePlusTtsReferenceEntry
    {
        public string Id;
        public string Text;
        public float Seconds;
    }

    public sealed class LovePlusTtsAuditionResult
    {
        public LovePlusAiSpeechAudio Audio;
        public string CacheStatus;
        public string GptEpoch;
        public string SovitsEpoch;
        public long ElapsedMilliseconds;
    }

    /// <summary>
    /// OpenAI-compatible / self-hosted GPT-SoVITS 3-heroine Japanese TTS adapter (openai-speech).
    /// Enforces HTTPS / loopback-only endpoints, zero redirect credential forwarding,
    /// single-Bearer normalization, 1..160 char speakable input validation, 429 single-retry backoff,
    /// and strict HTTP-first PCM16LE / WAV decoding.
    /// </summary>
    public sealed class LovePlusOpenAiSpeech : ILovePlusAiSpeech
    {
        public const string DefaultModel = "gpt-sovits-v2proplus-ja-90m";
        public const int MaxInputChars = 160;
        public const int MaxRequestJsonBytes = 4096;
        public const int MaxPcmBytes = 24000 * 2 * 60; // 2,880,000 bytes (60s @ 24kHz mono s16le)
        public static readonly string[] DefaultVoiceIds = { "manaka", "rinko", "nene" };

        private readonly LovePlusAiSpeechSettings settings;
        private readonly LovePlusAiDiagnostics diagnostics;

        public LovePlusOpenAiSpeech(LovePlusAiSpeechSettings settings, LovePlusAiDiagnostics diagnostics = null)
        {
            this.settings = settings ?? throw new ArgumentNullException(nameof(settings));
            this.diagnostics = diagnostics;
        }

        public static string NormalizeApiKey(string rawKey)
        {
            if (string.IsNullOrWhiteSpace(rawKey)) return string.Empty;
            var trimmed = rawKey.Trim();
            while (trimmed.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase) ||
                   string.Equals(trimmed, "Bearer", StringComparison.OrdinalIgnoreCase))
            {
                trimmed = trimmed.Length <= 6 ? string.Empty : trimmed.Substring(6).Trim();
            }
            foreach (var ch in trimmed)
            {
                if (char.IsControl(ch))
                    throw new FormatException("语音密钥包含非法控制字符。");
            }
            return trimmed;
        }

        public static Dictionary<string, string> BuildBearerHeaders(string rawKey) =>
            LovePlusAiHttp.Bearer(rawKey);

        public static bool IsLocalOrPrivateNetwork(Uri uri)
        {
            if (uri == null) return false;
            if (uri.IsLoopback) return true;
            var host = uri.DnsSafeHost;
            if (string.IsNullOrEmpty(host)) return false;
            if (host.EndsWith(".local", StringComparison.OrdinalIgnoreCase)) return true;
            if (!IPAddress.TryParse(host, out var ip)) return false;
            if (ip.IsIPv4MappedToIPv6) ip = ip.MapToIPv4();
            if (IPAddress.IsLoopback(ip)) return true;
            if (ip.AddressFamily == AddressFamily.InterNetwork)
            {
                var b = ip.GetAddressBytes();
                // RFC 1918 private LAN (10/8, 172.16/12, 192.168/16), RFC 6598 Tailscale (100.64/10), Link-local (169.254/16)
                return b[0] == 10 ||
                       (b[0] == 172 && b[1] >= 16 && b[1] <= 31) ||
                       (b[0] == 192 && b[1] == 168) ||
                       (b[0] == 100 && b[1] >= 64 && b[1] <= 127) ||
                       (b[0] == 169 && b[1] == 254);
            }
            if (ip.AddressFamily == AddressFamily.InterNetworkV6)
            {
                if (ip.IsIPv6LinkLocal) return true;
                var b = ip.GetAddressBytes();
                return (b[0] & 0xfe) == 0xfc; // fc00::/7 Unique Local Address
            }
            return false;
        }

        public static Uri ValidateEndpointUri(string value)
        {
            if (!Uri.TryCreate(value?.Trim(), UriKind.Absolute, out var uri) ||
                !(uri.Scheme == "https" || (uri.Scheme == "http" && IsLocalOrPrivateNetwork(uri))) ||
                uri.UserInfo.Length > 0 || uri.Query.Length > 0 || uri.Fragment.Length > 0)
            {
                throw new FormatException("语音服务地址必须是 HTTPS 或局域网/私网 HTTP 地址（不含查询参数或账号信息）。");
            }
            return uri;
        }

        public static string NormalizeEndpoint(string rawEndpoint)
        {
            var uri = ValidateEndpointUri(rawEndpoint);
            var authority = uri.GetLeftPart(UriPartial.Authority);
            var path = uri.AbsolutePath;
            if (string.IsNullOrEmpty(path) || path == "/")
                return authority + "/v1/audio/speech";
            return authority + path.TrimEnd('/');
        }

        public static string DeriveServiceBaseUrl(string rawEndpoint)
        {
            var normalized = NormalizeEndpoint(rawEndpoint);
            const string speechSuffix = "/v1/audio/speech";
            if (normalized.EndsWith(speechSuffix, StringComparison.OrdinalIgnoreCase))
                return normalized.Substring(0, normalized.Length - speechSuffix.Length);
            var uri = new Uri(normalized);
            return uri.GetLeftPart(UriPartial.Authority);
        }

        public static bool HasSpeakableCharacter(string text)
        {
            if (string.IsNullOrEmpty(text)) return false;
            foreach (var ch in text)
            {
                if (char.IsLetterOrDigit(ch)) return true;
                // Explicit Hiragana, Katakana, CJK Unified Ideographs, Halfwidth Katakana
                if ((ch >= '\u3041' && ch <= '\u3096') ||
                    (ch >= '\u30A1' && ch <= '\u30FA') ||
                    (ch >= '\u4E00' && ch <= '\u9FFF') ||
                    (ch >= '\uFF66' && ch <= '\uFF9D'))
                    return true;
            }
            return false;
        }

        public static bool HasInvalidSurrogate(string text)
        {
            if (string.IsNullOrEmpty(text)) return false;
            for (var i = 0; i < text.Length; i++)
            {
                if (char.IsHighSurrogate(text[i]))
                {
                    if (i + 1 >= text.Length || !char.IsLowSurrogate(text[i + 1])) return true;
                    i++;
                }
                else if (char.IsLowSurrogate(text[i]))
                {
                    return true;
                }
            }
            return false;
        }

        public static JObject BuildRequest(LovePlusAiSpeechSettings settings, int girl, string text,
            string responseFormat = "pcm", int? seed = null, bool? fresh = null)
        {
            if (settings == null || girl < 0 || girl > 2 ||
                settings.voice_ids == null || settings.voice_ids.Length != 3 ||
                string.IsNullOrWhiteSpace(settings.voice_ids[girl]) ||
                string.IsNullOrWhiteSpace(settings.model))
                throw new FormatException("语音角色或模型配置不完整。");

            var trimmed = text?.Trim() ?? string.Empty;
            if (trimmed.Length < 1 || trimmed.Length > MaxInputChars)
                throw new FormatException("单段日语语音长度需在 1～160 字符之间。");
            if (!HasSpeakableCharacter(trimmed))
                throw new FormatException("语音文本不能仅包含标点或空白。");
            if (HasInvalidSurrogate(trimmed) || trimmed.Contains("<|"))
                throw new FormatException("语音文本包含不受支持的特殊序列。");

            var fmt = string.IsNullOrWhiteSpace(responseFormat) ? "pcm" : responseFormat.Trim().ToLowerInvariant();
            if (fmt != "pcm" && fmt != "wav")
                throw new FormatException("不受支持的音频响应格式。");

            var body = settings.extra_body == null ? new JObject() : (JObject)settings.extra_body.DeepClone();
            body["model"] = settings.model.Trim();
            body["voice"] = settings.voice_ids[girl].Trim();
            body["input"] = trimmed;
            body["response_format"] = fmt;

            var refId = settings.reference_ids != null && girl < settings.reference_ids.Length
                ? settings.reference_ids[girl]?.Trim()
                : null;
            if (!string.IsNullOrEmpty(refId))
                body["reference_id"] = refId;
            else
                body.Remove("reference_id");

            if (seed.HasValue)
            {
                if (seed.Value < 0) throw new FormatException("seed 取值超出范围。");
                body["seed"] = seed.Value;
            }
            if (fresh.HasValue)
                body["fresh"] = fresh.Value;

            var payloadBytes = Encoding.UTF8.GetByteCount(body.ToString(Formatting.None));
            if (payloadBytes > MaxRequestJsonBytes)
                throw new FormatException("语音请求 JSON 超过 4096 字节上限。");
            return body;
        }

        public async Task<LovePlusAiSpeechAudio> SynthesizeAsync(int girl, string text, CancellationToken cancellation)
        {
            var res = await SynthesizeWithMetadataAsync(girl, text, cancellation);
            return res.Audio;
        }

        public async Task<LovePlusTtsAuditionResult> SynthesizeWithMetadataAsync(int girl, string text,
            CancellationToken cancellation, int? seed = null, bool? fresh = null)
        {
            cancellation.ThrowIfCancellationRequested();
            var endpoint = NormalizeEndpoint(settings.endpoint);
            var body = BuildRequest(settings, girl, text, "pcm", seed, fresh);
            var payload = Encoding.UTF8.GetBytes(body.ToString(Formatting.None));
            var headers = LovePlusAiHttp.Bearer(NormalizeApiKey(settings.api_key));
            var timeout = Math.Max(10, Math.Min(180, settings.timeout_seconds));
            var timer = System.Diagnostics.Stopwatch.StartNew();

            var response = await LovePlusAiHttp.SendRawAsync("POST", endpoint, payload, headers, cancellation, timeout);
            if (response.StatusCode == 429)
            {
                diagnostics?.Add("语音队列繁忙退避重试", new { girl, delay_ms = 750 });
                await Task.Delay(750, cancellation);
                response = await LovePlusAiHttp.SendRawAsync("POST", endpoint, payload, headers, cancellation, timeout);
            }

            var audio = DecodeResponse(response.StatusCode, response.Body, response.Headers,
                response.IsNetworkError, "pcm", diagnostics);
            return new LovePlusTtsAuditionResult
            {
                Audio = audio,
                CacheStatus = GetHeader(response.Headers, "x-tts-cache"),
                GptEpoch = GetHeader(response.Headers, "x-gpt-epoch"),
                SovitsEpoch = GetHeader(response.Headers, "x-sovits-epoch"),
                ElapsedMilliseconds = timer.ElapsedMilliseconds
            };
        }

        public static LovePlusAiSpeechAudio DecodeResponse(
            long statusCode,
            byte[] body,
            IDictionary<string, string> headers,
            bool isNetworkError = false,
            string expectedFormat = "pcm",
            LovePlusAiDiagnostics diagnostics = null)
        {
            if (isNetworkError || statusCode != 200)
                throw MapHttpError(statusCode, isNetworkError);

            var contentType = (GetHeader(headers, "content-type") ?? string.Empty).ToLowerInvariant();
            var audioFormat = GetHeader(headers, "x-audio-format");
            var cacheHeader = GetHeader(headers, "x-tts-cache");
            var gptEpoch = GetHeader(headers, "x-gpt-epoch");
            var sovitsEpoch = GetHeader(headers, "x-sovits-epoch");
            if (diagnostics != null && (cacheHeader != null || gptEpoch != null || sovitsEpoch != null || audioFormat != null))
            {
                diagnostics.Add("语音响应元数据", new
                {
                    cache = cacheHeader,
                    audio_format = audioFormat,
                    gpt_epoch = gptEpoch,
                    sovits_epoch = sovitsEpoch
                });
            }

            if (body == null || body.Length == 0)
                throw new LovePlusAiServiceException("语音服务返回了空音频，文字回复已保留。");

            // Never send JSON/HTML error text to any audio decoder.
            if (contentType.Contains("json") || contentType.StartsWith("text/") || contentType.Contains("html"))
                throw new LovePlusAiServiceException("语音服务返回了非音频文本响应，文字回复已保留。");

            var expectWav = string.Equals(expectedFormat, "wav", StringComparison.OrdinalIgnoreCase) ||
                            contentType.StartsWith("audio/wav") || contentType.StartsWith("audio/x-wav") ||
                            contentType.StartsWith("audio/wave");
            if (expectWav)
            {
                try { return LovePlusAiSpeechAudio.FromWave(body); }
                catch { throw new LovePlusAiServiceException("WAV 语音格式解析失败，文字回复已保留。"); }
            }

            // Strict PCM16LE validation: reject WAV headers or JSON/HTML masquerading as octet-stream!
            if (body.Length >= 4 &&
                body[0] == (byte)'R' && body[1] == (byte)'I' && body[2] == (byte)'F' && body[3] == (byte)'F')
            {
                throw new LovePlusAiServiceException("收到 WAV 容器而非原始 PCM 流，已拒绝播放杂音；文字回复已保留。");
            }
            if (LooksLikeTextErrorPayload(body))
                throw new LovePlusAiServiceException("收到文本错误而非原始 PCM 流，文字回复已保留。");

            var sampleRate = 24000;
            var channels = 1;
            if (!string.IsNullOrWhiteSpace(audioFormat))
                ParseAudioFormatHeader(audioFormat, out sampleRate, out channels);

            var maxBytes = Math.Min(MaxPcmBytes, sampleRate * channels * 2 * 60);
            if (body.Length % (channels * 2) != 0 || body.Length > maxBytes)
                throw new LovePlusAiServiceException("PCM 采样长度无效或超过 60 秒上限，文字回复已保留。");

            var samples = new float[body.Length / 2];
            for (var i = 0; i < samples.Length; i++)
                samples[i] = unchecked((short)(body[i * 2] | (body[i * 2 + 1] << 8))) / 32768f;
            return new LovePlusAiSpeechAudio(samples, sampleRate, channels);
        }

        public static LovePlusAiServiceException MapHttpError(long statusCode, bool isNetworkError = false)
        {
            if (isNetworkError || statusCode <= 0)
                return new LovePlusAiServiceException("无法连接语音服务，请检查手机 Tailscale、Mac 远程语音及 HTTPS 域名。");
            switch (statusCode)
            {
                case 400:
                    return new LovePlusAiServiceException("语音参数有误（400），请检查模型名、角色、参考 ID 或日语文本。");
                case 401:
                    return new LovePlusAiServiceException("语音密钥缺失或无效（401），请检查语音 API 密钥（勿重复加 Bearer）。");
                case 403:
                    return new LovePlusAiServiceException("访问被拒绝（403），请确认手机与 Mac 登录同一 Tailscale 账号。");
                case 404:
                case 405:
                    return new LovePlusAiServiceException("语音接口路径或方法错误（" + statusCode + "），请确认地址以 /v1/audio/speech 结尾。");
                case 413:
                case 415:
                    return new LovePlusAiServiceException("请求体超限或类型不符（" + statusCode + "），请缩短单句长度。");
                case 422:
                    return new LovePlusAiServiceException("合成音频无效或超过 60 秒（422），请缩短台词。");
                case 429:
                    return new LovePlusAiServiceException("语音服务队列繁忙（429），已保留文字回复。");
                case 502:
                case 503:
                case 504:
                    return new LovePlusAiServiceException("Mac 端转接或语音模型服务异常（" + statusCode + "），文字回复已保留。");
                default:
                    return new LovePlusAiServiceException("语音服务请求失败（HTTP " + statusCode + "），请检查网络及语音配置。");
            }
        }

        public static async Task<LovePlusTtsHealthStatus> CheckHealthAsync(string endpointOrBase, CancellationToken cancellation)
        {
            var baseUrl = DeriveServiceBaseUrl(endpointOrBase);
            // GET /health explicitly sends NO Authorization header.
            var resp = await LovePlusAiHttp.SendRawAsync("GET", baseUrl + "/health", null,
                new Dictionary<string, string>(), cancellation, timeoutSeconds: 10);
            if (resp.IsNetworkError || resp.StatusCode != 200)
                throw MapHttpError(resp.StatusCode, resp.IsNetworkError);
            try
            {
                var obj = JObject.Parse(Encoding.UTF8.GetString(resp.Body));
                return new LovePlusTtsHealthStatus
                {
                    Status = (string)obj["status"] ?? string.Empty,
                    Pending = (int?)obj["pending"] ?? 0
                };
            }
            catch
            {
                throw new LovePlusAiServiceException("/health 返回格式不是预期 JSON，请检查语音网关地址。");
            }
        }

        public static async Task<LovePlusTtsVoicesStatus> CheckVoicesAsync(string endpointOrBase, string apiKey,
            string targetModel, CancellationToken cancellation)
        {
            var baseUrl = DeriveServiceBaseUrl(endpointOrBase);
            var cleanKey = NormalizeApiKey(apiKey);
            var resp = await LovePlusAiHttp.SendRawAsync("GET", baseUrl + "/voices", null,
                LovePlusAiHttp.Bearer(cleanKey), cancellation, timeoutSeconds: 15);
            if (resp.IsNetworkError || resp.StatusCode != 200)
                throw MapHttpError(resp.StatusCode, resp.IsNetworkError);
            return ParseVoicesJson(Encoding.UTF8.GetString(resp.Body), targetModel);
        }

        public static LovePlusTtsVoicesStatus ParseVoicesJson(string json, string targetModel)
        {
            try
            {
                var obj = JObject.Parse(json);
                var models = (obj["models"] as JArray)?.Select(t => (string)t).Where(s => !string.IsNullOrEmpty(s)).ToArray()
                             ?? Array.Empty<string>();
                var voicesObj = obj["gpt_sovits_90m_voices"] as JObject;
                var voiceKeys = voicesObj != null
                    ? voicesObj.Properties().Select(p => p.Name).ToArray()
                    : Array.Empty<string>();
                var wantedModel = string.IsNullOrWhiteSpace(targetModel) ? DefaultModel : targetModel.Trim();
                var hasModel = models.Any(m => string.Equals(m, wantedModel, StringComparison.Ordinal));
                var hasAllThree = DefaultVoiceIds.All(v => voiceKeys.Contains(v, StringComparer.Ordinal));
                return new LovePlusTtsVoicesStatus
                {
                    HasTargetModel = hasModel,
                    HasAllHeroineVoices = hasAllThree,
                    Models = models,
                    HeroineVoices = voiceKeys
                };
            }
            catch
            {
                throw new LovePlusAiServiceException("/voices 返回格式异常，请确认连接到音色工作室网关。");
            }
        }

        public static async Task<Dictionary<string, List<LovePlusTtsReferenceEntry>>> FetchReferencesAsync(
            string endpointOrBase, string apiKey, CancellationToken cancellation)
        {
            var baseUrl = DeriveServiceBaseUrl(endpointOrBase);
            var cleanKey = NormalizeApiKey(apiKey);
            var resp = await LovePlusAiHttp.SendRawAsync("GET", baseUrl + "/references", null,
                LovePlusAiHttp.Bearer(cleanKey), cancellation, timeoutSeconds: 15);
            if (resp.IsNetworkError || resp.StatusCode != 200)
                throw MapHttpError(resp.StatusCode, resp.IsNetworkError);
            return ParseReferencesJson(Encoding.UTF8.GetString(resp.Body));
        }

        public static Dictionary<string, List<LovePlusTtsReferenceEntry>> ParseReferencesJson(string json)
        {
            try
            {
                var root = JObject.Parse(json);
                var map = new Dictionary<string, List<LovePlusTtsReferenceEntry>>(StringComparer.Ordinal);
                foreach (var prop in root.Properties())
                {
                    if (prop.Value is not JArray arr) continue;
                    var list = new List<LovePlusTtsReferenceEntry>();
                    foreach (var item in arr)
                    {
                        if (item is not JObject entryObj) continue;
                        var idToken = entryObj["id"];
                        var id = idToken == null ? null : idToken.Type == JTokenType.String
                            ? ((string)idToken).Trim()
                            : idToken.ToString(Formatting.None).Trim('"');
                        if (string.IsNullOrEmpty(id)) continue;
                        list.Add(new LovePlusTtsReferenceEntry
                        {
                            Id = id,
                            Text = ((string)entryObj["text"] ?? string.Empty).Trim(),
                            Seconds = (float?)entryObj["seconds"] ?? 0f
                        });
                    }
                    map[prop.Name] = list;
                }
                return map;
            }
            catch
            {
                throw new LovePlusAiServiceException("/references 返回格式异常。");
            }
        }

        private static void ParseAudioFormatHeader(string header, out int sampleRate, out int channels)
        {
            sampleRate = 24000;
            channels = 1;
            var parts = header.Split(';');
            var codec = parts[0].Trim().ToLowerInvariant();
            if (codec.Length > 0 && codec != "s16le" && codec != "pcm_s16le")
                throw new LovePlusAiServiceException("不受支持的 PCM 编码格式（" + codec + "），仅支持 s16le。");
            for (var i = 1; i < parts.Length; i++)
            {
                var kv = parts[i].Split('=');
                if (kv.Length != 2) continue;
                var k = kv[0].Trim().ToLowerInvariant();
                var v = kv[1].Trim();
                if (k == "rate" && int.TryParse(v, NumberStyles.Integer, CultureInfo.InvariantCulture, out var r))
                    sampleRate = r;
                else if (k == "channels" && int.TryParse(v, NumberStyles.Integer, CultureInfo.InvariantCulture, out var c))
                    channels = c;
            }
            if (sampleRate < 8000 || sampleRate > 96000 || channels < 1 || channels > 2)
                throw new LovePlusAiServiceException("音频采样率或声道参数超出有效范围。");
        }

        private static bool LooksLikeTextErrorPayload(byte[] body)
        {
            if (body.Length < 6 || body.Length > 4096) return false;
            var i = 0;
            while (i < body.Length && (body[i] == (byte)' ' || body[i] == (byte)'\t' || body[i] == (byte)'\r' || body[i] == (byte)'\n'))
                i++;
            if (i >= body.Length) return false;
            if (body[i] == (byte)'{' && body[body.Length - 1] == (byte)'}')
            {
                var preview = Encoding.UTF8.GetString(body, i, Math.Min(64, body.Length - i));
                if (preview.Contains("\"error\"") || preview.Contains("\"detail\"") || preview.Contains("\"message\""))
                    return true;
            }
            if (body[i] == (byte)'<')
            {
                var preview = Encoding.ASCII.GetString(body, i, Math.Min(32, body.Length - i)).ToLowerInvariant();
                if (preview.StartsWith("<!doctype") || preview.StartsWith("<html"))
                    return true;
            }
            return false;
        }

        private static string GetHeader(IDictionary<string, string> headers, string name)
        {
            if (headers == null) return null;
            foreach (var kv in headers)
            {
                if (string.Equals(kv.Key, name, StringComparison.OrdinalIgnoreCase))
                    return kv.Value;
            }
            return null;
        }
    }
}
