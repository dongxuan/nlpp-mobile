using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using LovePlus.AI;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using UnityEngine.Networking;

namespace LovePlus.Demo
{
    public sealed class LovePlusAiServiceException : Exception
    {
        internal long? StatusCode { get; }
        public LovePlusAiServiceException(string safeMessage, long? statusCode = null) : base(safeMessage) => StatusCode = statusCode;
    }

    // The page consumes capabilities, never provider names, URLs or authentication formats.
    public sealed class LovePlusAiServices : ILovePlusAiChat, ILovePlusAiSpeech
    {
        private readonly ILovePlusAiChat chat;
        private readonly ILovePlusAiSpeech speech;
        private readonly LovePlusAiSpeechSettings speechSettings;
        private readonly LovePlusAiDiagnostics diagnostics;
        public LovePlusAiServices(LovePlusAiSettings settings, LovePlusAiDiagnostics diagnostics = null)
        {
            this.diagnostics = diagnostics; speechSettings = settings.speech;
            chat = settings.mode == "offline" ? (ILovePlusAiChat)new LovePlusAiOfflineChat() :
                settings.chat.protocol == "openai-chat-completions" ? new LovePlusOpenAiChat(settings.chat, diagnostics) :
                throw new InvalidOperationException("尚未安装该文字服务的协议适配器。");
            if (settings.mode != "live" || !settings.speech.enabled) return;
            switch (settings.speech.protocol)
            {
                case "tencent-mps-tc3":
                case "tencent-mps": speech = new LovePlusTencentMpsSpeech(settings.speech, diagnostics); break;
                case "volcengine-http-pcm": speech = new LovePlusVolcengineSpeech(settings.speech); break;
                case "openai-speech": speech = new LovePlusOpenAiSpeech(settings.speech, diagnostics); break;
                default: throw new InvalidOperationException("尚未安装该语音服务的协议适配器。");
            }
        }
        public Task<LovePlusAiReply> ReplyAsync(IReadOnlyList<LovePlusAiMessage> messages, CancellationToken cancellation) =>
            chat.ReplyAsync(messages, cancellation);
        public async Task<LovePlusAiSpeechAudio> SynthesizeAsync(int girl, string text, CancellationToken cancellation)
        {
            if (speech == null) throw new InvalidOperationException("未启用语音服务。");
            var timer = System.Diagnostics.Stopwatch.StartNew();
            string fingerprint;
            using (var sha = System.Security.Cryptography.SHA256.Create())
                fingerprint = BitConverter.ToString(sha.ComputeHash(Encoding.UTF8.GetBytes(text))).Replace("-", "").ToLowerInvariant();
            diagnostics?.Add("语音请求", new { protocol = speechSettings.protocol, model = speechSettings.model,
                engine = speechSettings.engine, language = speechSettings.language, girl, characters = text.Length, text_sha256 = fingerprint });
            try
            {
                var samples = await speech.SynthesizeAsync(girl, text, cancellation);
                cancellation.ThrowIfCancellationRequested();
                diagnostics?.Add("语音合成完成", new { samples = samples.Samples.Length, sample_rate = samples.SampleRate, channels = samples.Channels,
                    duration_seconds = samples.Duration, elapsed_ms = timer.ElapsedMilliseconds });
                if (speechSettings.speed == 1f && speechSettings.semitones == 0f) return samples;
                var tuned = await Task.Run(() => LovePlusSpeechTuning.Apply(samples, speechSettings.speed, speechSettings.semitones), cancellation);
                cancellation.ThrowIfCancellationRequested();
                return tuned;
            }
            catch (OperationCanceledException) { diagnostics?.Add("语音取消", new { elapsed_ms = timer.ElapsedMilliseconds }); throw; }
            catch (LovePlusAiServiceException error) { diagnostics?.Add("语音失败", new { error = error.Message, elapsed_ms = timer.ElapsedMilliseconds }); throw; }
            catch (Exception error)
            {
                diagnostics?.Add("语音失败", new { error_type = error.GetType().Name, elapsed_ms = timer.ElapsedMilliseconds });
                throw new LovePlusAiServiceException("语音合成未完成，文字回复已保留。");
            }
        }

        public static float[] DecodeSpeech(string response) => LovePlusVolcengineSpeech.Decode(response);
        internal static float[] DecodePcm(byte[] buffer)
        {
            if (buffer.Length == 0 || buffer.Length % 2 != 0 || buffer.Length > 24000 * 2 * 60) throw new FormatException();
            var samples = new float[buffer.Length / 2];
            for (var i = 0; i < samples.Length; i++)
                samples[i] = unchecked((short)(buffer[i * 2] | buffer[i * 2 + 1] << 8)) / 32768f;
            return samples;
        }
    }

    public sealed class LovePlusOpenAiChat : ILovePlusAiChat
    {
        private readonly LovePlusAiChatSettings settings;
        private readonly LovePlusAiDiagnostics diagnostics;
        public LovePlusOpenAiChat(LovePlusAiChatSettings settings, LovePlusAiDiagnostics diagnostics = null)
        { this.settings = settings; this.diagnostics = diagnostics; }
        public static JObject BuildRequest(LovePlusAiChatSettings settings, IReadOnlyList<LovePlusAiMessage> messages)
        {
            var body = settings.extra_body == null ? new JObject() : (JObject)settings.extra_body.DeepClone();
            // Configurable provider extensions cannot replace the authoritative current turn.
            body["model"] = settings.model; body["messages"] = JArray.FromObject(messages); body["stream"] = false;
            if (!body.ContainsKey("max_tokens") && !body.ContainsKey("max_completion_tokens")) body["max_tokens"] = 1200;
            if (settings.json_output) body["response_format"] = new JObject { ["type"] = "json_object" };
            return body;
        }
        public async Task<LovePlusAiReply> ReplyAsync(IReadOnlyList<LovePlusAiMessage> messages, CancellationToken cancellation)
        {
            var body = BuildRequest(settings, messages);
            diagnostics?.Add("模型请求", new { endpoint = settings.base_url, body });
            var started = System.Diagnostics.Stopwatch.StartNew();
            byte[] response;
            try { response = await LovePlusAiHttp.Post(settings.base_url.TrimEnd('/') + "/chat/completions",
                body, LovePlusAiHttp.Bearer(settings.api_key), cancellation); }
            catch (OperationCanceledException) { diagnostics?.Add("请求取消", new { elapsed_ms = started.ElapsedMilliseconds }); throw; }
            catch (LovePlusAiServiceException error) { diagnostics?.Add("请求失败", new { elapsed_ms = started.ElapsedMilliseconds, error = error.Message }); throw; }
            try
            {
                var envelope = JObject.Parse(Encoding.UTF8.GetString(response));
                var choice = envelope["choices"]?[0];
                diagnostics?.Add("模型响应", new { elapsed_ms = started.ElapsedMilliseconds, http = "success",
                    model = envelope["model"], usage = envelope["usage"], choices = envelope["choices"] });
                if ((string)choice?["finish_reason"] != "stop") throw new FormatException();
                return LovePlusAiReply.Parse((string)choice?["message"]?["content"]);
            }
            catch { throw new LovePlusAiServiceException("模型回复格式不正确，请重试。"); }
        }
    }

    internal sealed class LovePlusVolcengineSpeech : ILovePlusAiSpeech
    {
        private readonly LovePlusAiSpeechSettings settings;
        public LovePlusVolcengineSpeech(LovePlusAiSpeechSettings settings) { this.settings = settings; }
        public async Task<LovePlusAiSpeechAudio> SynthesizeAsync(int girl, string text, CancellationToken cancellation)
        {
            var body = JObject.FromObject(new { user = new { uid = "loveplus-ai-demo" },
                req_params = new { text, speaker = settings.voice_ids[girl],
                    audio_params = new { format = "pcm", sample_rate = 24000 } } });
            var response = await LovePlusAiHttp.Post(settings.endpoint, body,
                new Dictionary<string, string> {
                    ["X-Api-Key"] = settings.api_key, ["X-Api-Resource-Id"] = settings.resource_id,
                    ["X-Api-Request-Id"] = Guid.NewGuid().ToString()
                }, cancellation, settings.timeout_seconds);
            try { return new LovePlusAiSpeechAudio(Decode(Encoding.UTF8.GetString(response))); }
            catch { throw new LovePlusAiServiceException("语音合成未完成，文字回复已保留。"); }
        }
        // Newline-delimited JSON, base64 PCM16 LE and an explicit terminal code.
        public static float[] Decode(string response)
        {
            using var pcm = new MemoryStream();
            var complete = false;
            foreach (var line in response.Split('\n'))
            {
                if (string.IsNullOrWhiteSpace(line)) continue;
                var part = JObject.Parse(line); var code = (int?)part["code"] ?? throw new FormatException();
                if (code != 0 && code != 20000000) throw new FormatException();
                var data = (string)part["data"];
                if (!string.IsNullOrEmpty(data))
                {
                    var bytes = Convert.FromBase64String(data); pcm.Write(bytes, 0, bytes.Length);
                    if (pcm.Length > 24000 * 2 * 60) throw new FormatException();
                }
                if (code == 20000000) { complete = true; break; }
            }
            if (!complete) throw new FormatException();
            return LovePlusAiServices.DecodePcm(pcm.ToArray());
        }
    }

    internal readonly struct LovePlusAiHttpResponse
    {
        public readonly long StatusCode;
        public readonly byte[] Body;
        public readonly Dictionary<string, string> Headers;
        public readonly bool IsNetworkError;

        public LovePlusAiHttpResponse(long statusCode, byte[] body, Dictionary<string, string> headers, bool isNetworkError)
        {
            StatusCode = statusCode;
            Body = body;
            Headers = headers;
            IsNetworkError = isNetworkError;
        }
    }

    internal static class LovePlusAiHttp
    {
        public static Dictionary<string, string> Bearer(string key)
        {
            var headers = new Dictionary<string, string>();
            var normalized = LovePlusOpenAiSpeech.NormalizeApiKey(key);
            if (!string.IsNullOrWhiteSpace(normalized)) headers["Authorization"] = "Bearer " + normalized;
            return headers;
        }
        public static Task<byte[]> Post(string url, JObject body, Dictionary<string, string> headers, CancellationToken cancellation,
            int timeoutSeconds = 45) => PostBytes(url, Encoding.UTF8.GetBytes(body.ToString(Formatting.None)), headers, cancellation, timeoutSeconds);
        public static async Task<byte[]> PostBytes(string url, byte[] payload, Dictionary<string, string> headers, CancellationToken cancellation,
            int timeoutSeconds = 45)
        {
            var resp = await SendRawAsync("POST", url, payload, headers, cancellation, timeoutSeconds);
            // Never include remote bodies/errors: they may echo credentials or private text.
            if (resp.IsNetworkError || resp.StatusCode < 200 || resp.StatusCode >= 300)
                throw new LovePlusAiServiceException("请求失败（HTTP " + resp.StatusCode + "），请检查网络及本地配置。", resp.StatusCode);
            return resp.Body;
        }
        public static async Task<LovePlusAiHttpResponse> SendRawAsync(string method, string url, byte[] payload,
            Dictionary<string, string> headers, CancellationToken cancellation, int timeoutSeconds = 45)
        {
            cancellation.ThrowIfCancellationRequested();
            // Defense-in-depth: even with Android cleartext enabled for LAN TTS, public internet hosts remain HTTPS-only.
            LovePlusOpenAiSpeech.ValidateEndpointUri(url);
            using var request = new UnityWebRequest(url, method)
            {
                uploadHandler = payload != null ? new UploadHandlerRaw(payload) : null,
                downloadHandler = new DownloadHandlerBuffer(),
                timeout = timeoutSeconds,
                // Never forward Authorization headers across cross-host redirects.
                redirectLimit = 0
            };
            if (payload != null)
                request.SetRequestHeader("Content-Type", "application/json");
            if (headers != null)
                foreach (var header in headers) request.SetRequestHeader(header.Key, header.Value);
            var operation = request.SendWebRequest();
            while (!operation.isDone)
            {
                if (cancellation.IsCancellationRequested) { request.Abort(); cancellation.ThrowIfCancellationRequested(); }
                if (request.downloadedBytes > 12 * 1024 * 1024) { request.Abort(); throw new LovePlusAiServiceException("服务返回内容过大，请重试。"); }
                await Task.Yield();
            }
            cancellation.ThrowIfCancellationRequested();
            if (request.downloadedBytes > 12 * 1024 * 1024) throw new LovePlusAiServiceException("服务返回内容过大，请重试。");
            var isNetError = request.result == UnityWebRequest.Result.ConnectionError;
            var respHeaders = request.GetResponseHeaders() ?? new Dictionary<string, string>();
            return new LovePlusAiHttpResponse(request.responseCode, request.downloadHandler?.data ?? Array.Empty<byte>(), respHeaders, isNetError);
        }
    }
}
