using System;
using System.Collections.Generic;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using LovePlus.AI;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace LovePlus.Demo
{
    // Tencent MPS protocol only. The configured engine/model are not game logic.
    public sealed class LovePlusTencentMpsSpeech : ILovePlusAiSpeech
    {
        private readonly LovePlusAiSpeechSettings settings;
        private readonly LovePlusAiDiagnostics diagnostics;
        public LovePlusTencentMpsSpeech(LovePlusAiSpeechSettings settings, LovePlusAiDiagnostics diagnostics = null)
        { this.settings = settings; this.diagnostics = diagnostics; }
        public static JObject BuildRequest(LovePlusAiSpeechSettings settings, int girl, string text)
        {
            if (girl < 0 || girl > 2 || settings.voice_ids == null || settings.voice_ids.Length != 3 ||
                string.IsNullOrWhiteSpace(settings.voice_ids[girl]) || string.IsNullOrWhiteSpace(text) || text.Length > 400) throw new FormatException();
            var body = settings.extra_body == null ? new JObject() : (JObject)settings.extra_body.DeepClone();
            var ext = body["ExtParam"] == null ? new JObject() : body["ExtParam"] is JObject obj ? (JObject)obj.DeepClone() : JObject.Parse((string)body["ExtParam"]);
            var syn = ext["synExt"] as JObject;
            if (syn == null) { syn = new JObject(); ext["synExt"] = syn; }
            ext["engine"] = settings.engine;
            if (!string.IsNullOrWhiteSpace(settings.model)) syn["model"] = settings.model;
            else syn.Remove("model");
            // Playback currently decodes PCM16 WAV. Engine extensions cannot silently change the wire encoding.
            syn["format"] = "wav"; if (syn["sampleRate"] == null) syn["sampleRate"] = 24000;
            body["Text"] = text; body["VoiceId"] = settings.voice_ids[girl];
            if (!string.IsNullOrWhiteSpace(settings.language)) body["TextLang"] = settings.language;
            body["Output"] = new JObject { ["Type"] = "data" };
            body["ExtParam"] = ext.ToString(Formatting.None);
            return body;
        }
        public async Task<LovePlusAiSpeechAudio> SynthesizeAsync(int girl, string text, CancellationToken cancellation)
        {
            cancellation.ThrowIfCancellationRequested();
            var body = BuildRequest(settings, girl, text);
            var payload = body.ToString(Formatting.None);
            var headers = Sign(settings.endpoint, payload, settings.secret_id, settings.secret_key,
                settings.session_token, DateTimeOffset.UtcNow.ToUnixTimeSeconds());
            var started = System.Diagnostics.Stopwatch.StartNew();
            // No credentials, signed headers, signed URLs, voice IDs or base64 audio are recorded.
            diagnostics?.Add("语音合成请求", new { protocol = settings.protocol, engine = settings.engine, model = settings.model,
                girl, characters = text.Length });
            try
            {
                var response = await LovePlusAiHttp.PostBytes(settings.endpoint, Encoding.UTF8.GetBytes(payload), headers, cancellation, settings.timeout_seconds, direct: true);
                var audio = Decode(Encoding.UTF8.GetString(response), diagnostics); cancellation.ThrowIfCancellationRequested();
                diagnostics?.Add("语音合成完成", new { elapsed_ms = started.ElapsedMilliseconds, duration = audio.Duration,
                    sample_rate = audio.SampleRate, channels = audio.Channels });
                return audio;
            }
            catch (OperationCanceledException) { diagnostics?.Add("语音合成取消", new { elapsed_ms = started.ElapsedMilliseconds }); throw; }
            catch (LovePlusAiServiceException error) { diagnostics?.Add("语音合成失败", new { error = error.Message }); throw; }
            catch { diagnostics?.Add("语音解码失败", "响应不是受支持的 PCM16 WAV；文字回复已保留。"); throw new LovePlusAiServiceException("语音合成结果无法播放，文字回复已保留。"); }
        }
        public static LovePlusAiSpeechAudio Decode(string json, LovePlusAiDiagnostics diagnostics = null)
        {
            var response = JObject.Parse(json)["Response"] as JObject;
            if (response == null) throw new FormatException();
            diagnostics?.Add("语音服务响应", new { request_id = (string)response["RequestId"],
                error_code = response["Error"]?["Code"], result_code = response["ErrorCode"] });
            if (response["Error"] != null || (int?)response["ErrorCode"] != 0)
                throw new LovePlusAiServiceException("语音服务返回错误，请检查凭据、音色所属平台及服务权限；文字回复已保留。");
            var encoded = (string)response["AudioData"];
            if (string.IsNullOrWhiteSpace(encoded) || encoded.Length > 12 * 1024 * 1024) throw new FormatException();
            return LovePlusAiSpeechAudio.FromWave(Convert.FromBase64String(encoded));
        }
        public static Dictionary<string, string> Sign(string endpoint, string payload, string secretId, string secretKey,
            string token, long timestamp)
        {
            var uri = new Uri(endpoint); const string action = "TextToSpeech", service = "mps";
            const string signed = "content-type;host;x-tc-action";
            var date = DateTimeOffset.FromUnixTimeSeconds(timestamp).UtcDateTime.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
            var scope = date + "/" + service + "/tc3_request";
            var canonical = "POST\n/\n\ncontent-type:application/json\nhost:" + uri.Authority.ToLowerInvariant() +
                "\nx-tc-action:" + action.ToLowerInvariant() + "\n\n" + signed + "\n" + Hash(payload);
            var toSign = "TC3-HMAC-SHA256\n" + timestamp.ToString(CultureInfo.InvariantCulture) + "\n" + scope + "\n" + Hash(canonical);
            var key = Hmac(Encoding.UTF8.GetBytes("TC3" + secretKey), date);
            key = Hmac(key, service); key = Hmac(key, "tc3_request");
            var headers = new Dictionary<string, string> {
                ["Authorization"] = "TC3-HMAC-SHA256 Credential=" + secretId + "/" + scope + ", SignedHeaders=" + signed + ", Signature=" + Hex(Hmac(key, toSign)),
                ["X-TC-Action"] = action, ["X-TC-Version"] = "2019-06-12", ["X-TC-Timestamp"] = timestamp.ToString(CultureInfo.InvariantCulture)
            };
            if (!string.IsNullOrWhiteSpace(token)) headers["X-TC-Token"] = token;
            return headers;
        }
        private static byte[] Hmac(byte[] key, string value) { using var hmac = new HMACSHA256(key); return hmac.ComputeHash(Encoding.UTF8.GetBytes(value)); }
        private static string Hash(string value) { using var sha = SHA256.Create(); return Hex(sha.ComputeHash(Encoding.UTF8.GetBytes(value))); }
        private static string Hex(byte[] value) => BitConverter.ToString(value).Replace("-", "").ToLowerInvariant();
    }
}
