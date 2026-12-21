using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using LovePlus.AI;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using UnityEngine;
using UnityEngine.EventSystems;
#if UNITY_ANDROID && !UNITY_EDITOR
using UnityEngine.Android;
#endif

namespace LovePlus.Demo
{
    public enum LovePlusAiVoiceCaptureOutcomeKind
    {
        None = 0,
        PermissionRequested = 1,
        TooShort = 2,
        BlowDetected = 3,
        SpeechRecorded = 4,
        Unavailable = 5
    }

    public readonly struct LovePlusAiVoiceCaptureResult
    {
        public readonly LovePlusAiVoiceCaptureOutcomeKind Kind;
        public readonly float[] Samples;
        public readonly int SampleRate;
        public readonly float DurationSeconds;
        public readonly string Message;

        public LovePlusAiVoiceCaptureResult(LovePlusAiVoiceCaptureOutcomeKind kind, float[] samples,
            int sampleRate, float durationSeconds, string message = null)
        {
            Kind = kind;
            Samples = samples;
            SampleRate = sampleRate;
            DurationSeconds = durationSeconds;
            Message = message;
        }
    }

    /// <summary>
    /// Pointer hold listener attached to the Push-to-Talk UI button.
    /// </summary>
    public sealed class LovePlusAiHoldButtonTrigger : MonoBehaviour, IPointerDownHandler, IPointerUpHandler, IPointerExitHandler
    {
        public Action Pressed;
        public Action Released;
        private bool holding;

        public void OnPointerDown(PointerEventData eventData)
        {
            if (holding) return;
            holding = true;
            Pressed?.Invoke();
        }

        public void OnPointerUp(PointerEventData eventData)
        {
            if (!holding) return;
            holding = false;
            Released?.Invoke();
        }

        public void OnPointerExit(PointerEventData eventData)
        {
            // Keep recording even if the finger drifts slightly, until OnPointerUp fires.
        }

        private void OnDisable()
        {
            if (!holding) return;
            holding = false;
            Released?.Invoke();
        }
    }

    /// <summary>
    /// Isolated Push-to-Talk microphone capture, 3DS breath/blow detector,
    /// and cloud Speech-to-Text client for the AI Girlfriend Demo.
    /// </summary>
    public sealed class LovePlusAiVoiceInput : IDisposable
    {
        public const int CaptureSampleRate = 16000;
        public const int MaxRecordSeconds = 22;

        private AudioClip recordingClip;
        private string activeDevice;
        private double startedAt;
        private bool recording;
#if UNITY_ANDROID && !UNITY_EDITOR
        private bool requestedAndroidMic;
#endif

        public bool IsRecording => recording;

        public bool TryStartRecording(out string statusMessage)
        {
            statusMessage = null;
            if (recording) return true;

#if UNITY_ANDROID && !UNITY_EDITOR
            if (!Permission.HasUserAuthorizedPermission(Permission.Microphone))
            {
                if (!requestedAndroidMic)
                {
                    requestedAndroidMic = true;
                    Permission.RequestUserPermission(Permission.Microphone);
                }
                else
                {
                    Permission.RequestUserPermission(Permission.Microphone);
                }
                statusMessage = "请先允许麦克风权限，再按住语音键说话或吹气";
                return false;
            }
#endif
            string[] devices;
            try { devices = Microphone.devices; }
            catch { devices = Array.Empty<string>(); }
            if (devices == null || devices.Length == 0)
            {
                statusMessage = "当前设备未检测到可用麦克风";
                return false;
            }

            activeDevice = null;
            recordingClip = Microphone.Start(activeDevice, false, MaxRecordSeconds, CaptureSampleRate);
            if (recordingClip == null)
            {
                statusMessage = "麦克风启动失败，请重试";
                return false;
            }

            recording = true;
            startedAt = Time.realtimeSinceStartupAsDouble;
            statusMessage = "正在聆听……松开发送（也可对着麦克风轻吹一口气）";
            return true;
        }

        public LovePlusAiVoiceCaptureResult StopAndClassify()
        {
            if (!recording)
                return new LovePlusAiVoiceCaptureResult(LovePlusAiVoiceCaptureOutcomeKind.None, null, CaptureSampleRate, 0f);

            recording = false;
            var wallDuration = (float)(Time.realtimeSinceStartupAsDouble - startedAt);
            var samplePos = 0;
            try { samplePos = Microphone.GetPosition(activeDevice); } catch { samplePos = 0; }
            try { Microphone.End(activeDevice); } catch { }

            var clip = recordingClip;
            recordingClip = null;
            if (clip == null)
                return new LovePlusAiVoiceCaptureResult(LovePlusAiVoiceCaptureOutcomeKind.Unavailable, null, CaptureSampleRate, 0f, "未采集到音频");

            var rate = clip.frequency > 0 ? clip.frequency : CaptureSampleRate;
            var count = samplePos > 0
                ? Math.Min(samplePos, clip.samples)
                : Mathf.Clamp(Mathf.RoundToInt(wallDuration * rate), 0, clip.samples);

            if (count < rate / 5) // < 0.20s
            {
                UnityEngine.Object.Destroy(clip);
                return new LovePlusAiVoiceCaptureResult(LovePlusAiVoiceCaptureOutcomeKind.TooShort, null, rate,
                    (float)count / rate, "按住时间太短啦，按住说话松开发送");
            }

            var raw = new float[count * clip.channels];
            clip.GetData(raw, 0);
            UnityEngine.Object.Destroy(clip);

            float[] mono;
            if (clip.channels <= 1)
            {
                mono = raw;
            }
            else
            {
                mono = new float[count];
                var ch = clip.channels;
                for (var i = 0; i < count; i++)
                {
                    var sum = 0f;
                    for (var c = 0; c < ch; c++) sum += raw[i * ch + c];
                    mono[i] = sum / ch;
                }
            }

            var duration = (float)mono.Length / rate;
            if (IsMicrophoneBlow(mono, rate))
                return new LovePlusAiVoiceCaptureResult(LovePlusAiVoiceCaptureOutcomeKind.BlowDetected, mono, rate, duration);

            return new LovePlusAiVoiceCaptureResult(LovePlusAiVoiceCaptureOutcomeKind.SpeechRecorded, mono, rate, duration);
        }

        /// <summary>
        /// Distinguishes a broadband turbulent breath puff ("blowing into the 3DS mic")
        /// from tonal human speech or room silence.
        /// </summary>
        public static bool IsMicrophoneBlow(float[] monoSamples, int sampleRate)
        {
            if (monoSamples == null || sampleRate <= 0) return false;
            var duration = (float)monoSamples.Length / sampleRate;
            if (duration < 0.22f || duration > 4.8f) return false;

            var frameSize = Math.Max(128, sampleRate * 16 / 1000); // ~16ms frames
            var activeFrames = 0;
            var turbulentFrames = 0;
            var tonalVoicedFrames = 0;

            for (var offset = 0; offset + frameSize <= monoSamples.Length; offset += frameSize)
            {
                double energy = 0.0;
                double diffEnergy = 0.0;
                var zc = 0;
                var prev = monoSamples[offset];
                for (var i = 0; i < frameSize; i++)
                {
                    var s = monoSamples[offset + i];
                    energy += s * s;
                    if (i > 0)
                    {
                        if ((s >= 0f && prev < 0f) || (s < 0f && prev >= 0f)) zc++;
                        var d = s - prev;
                        diffEnergy += d * d;
                    }
                    prev = s;
                }

                var rms = Math.Sqrt(energy / frameSize);
                if (rms < 0.022) continue;
                activeFrames++;

                var zcr = (float)zc / (frameSize - 1);
                var hfRatio = energy > 1e-8 ? (float)(diffEnergy / energy) : 0f;
                if (zcr >= 0.12f && zcr <= 0.68f && hfRatio >= 0.18f)
                    turbulentFrames++;
                else if (zcr < 0.09f && hfRatio < 0.11f)
                    tonalVoicedFrames++;
            }

            // Require at least ~140ms of turbulent airflow and strong dominance over periodic vowel formants.
            return activeFrames >= 8 &&
                   turbulentFrames >= 8 &&
                   turbulentFrames >= activeFrames * 0.62f &&
                   tonalVoicedFrames <= activeFrames * 0.22f;
        }

        public static byte[] EncodeMonoPcm16Wav(float[] monoSamples, int sampleRate)
        {
            if (monoSamples == null || monoSamples.Length == 0 || sampleRate <= 0)
                throw new ArgumentException("Invalid PCM samples for WAV encoding.");
            var dataBytes = monoSamples.Length * 2;
            var buffer = new byte[44 + dataBytes];
            using var ms = new MemoryStream(buffer);
            using var bw = new BinaryWriter(ms, Encoding.ASCII);
            bw.Write(Encoding.ASCII.GetBytes("RIFF"));
            bw.Write(36 + dataBytes);
            bw.Write(Encoding.ASCII.GetBytes("WAVE"));
            bw.Write(Encoding.ASCII.GetBytes("fmt "));
            bw.Write(16);
            bw.Write((short)1); // PCM
            bw.Write((short)1); // Mono
            bw.Write(sampleRate);
            bw.Write(sampleRate * 2);
            bw.Write((short)2);
            bw.Write((short)16);
            bw.Write(Encoding.ASCII.GetBytes("data"));
            bw.Write(dataBytes);
            for (var i = 0; i < monoSamples.Length; i++)
            {
                var clamped = Mathf.Clamp(monoSamples[i], -1f, 1f);
                var pcm = (short)Mathf.RoundToInt(clamped * 32767f);
                bw.Write(pcm);
            }
            return buffer;
        }

        public static async Task<string> TranscribeAsync(LovePlusAiSettings settings, float[] monoSamples, int sampleRate,
            LovePlusAiDiagnostics diagnostics, CancellationToken token)
        {
            if (settings == null || settings.mode == "offline")
                throw new LovePlusAiServiceException("离线演示模式暂不支持语音转文字（对着麦克风吹气互动可正常使用）");

            var wav = EncodeMonoPcm16Wav(monoSamples, sampleRate);
            if (!string.IsNullOrWhiteSpace(settings.speech?.Recognition.secret_id) &&
                !string.IsNullOrWhiteSpace(settings.speech?.Recognition.secret_key))
            {
                return await TranscribeTencentAsrAsync(settings.speech.Recognition, wav, diagnostics, token);
            }

            throw new LovePlusAiServiceException("当前配置未包含腾讯云语音识别凭据，可继续使用文字输入或吹气互动");
        }

        private static async Task<string> TranscribeTencentAsrAsync(LovePlusAiSpeechSettings speech, byte[] wavBytes,
            LovePlusAiDiagnostics diagnostics, CancellationToken token)
        {
            const string endpoint = "https://asr.tencentcloudapi.com";
            const string service = "asr";
            const string action = "SentenceRecognition";
            const string version = "2019-06-14";
            const string signedHeaders = "content-type;host;x-tc-action";

            var body = new JObject
            {
                ["EngSerViceType"] = "16k_zh",
                ["SourceType"] = 1,
                ["VoiceFormat"] = "wav",
                ["Data"] = Convert.ToBase64String(wavBytes),
                ["DataLen"] = wavBytes.Length
            };
            var payload = body.ToString(Formatting.None);
            var timestamp = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
            var date = DateTimeOffset.FromUnixTimeSeconds(timestamp).UtcDateTime.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
            var scope = date + "/" + service + "/tc3_request";
            var canonical = "POST\n/\n\ncontent-type:application/json\nhost:asr.tencentcloudapi.com\nx-tc-action:" +
                            action.ToLowerInvariant() + "\n\n" + signedHeaders + "\n" + Sha256Hex(payload);
            var toSign = "TC3-HMAC-SHA256\n" + timestamp.ToString(CultureInfo.InvariantCulture) + "\n" + scope + "\n" + Sha256Hex(canonical);
            var key = HmacSha256(Encoding.UTF8.GetBytes("TC3" + speech.secret_key), date);
            key = HmacSha256(key, service);
            key = HmacSha256(key, "tc3_request");
            var headers = new Dictionary<string, string>
            {
                ["Authorization"] = "TC3-HMAC-SHA256 Credential=" + speech.secret_id + "/" + scope +
                                    ", SignedHeaders=" + signedHeaders + ", Signature=" + Hex(HmacSha256(key, toSign)),
                ["X-TC-Action"] = action,
                ["X-TC-Version"] = version,
                ["X-TC-Timestamp"] = timestamp.ToString(CultureInfo.InvariantCulture)
            };
            if (!string.IsNullOrWhiteSpace(speech.session_token))
                headers["X-TC-Token"] = speech.session_token;

            var sw = System.Diagnostics.Stopwatch.StartNew();
            diagnostics?.Add("语音识别请求", new { service = "tencent-asr", wav_bytes = wavBytes.Length });
            var rawResp = await LovePlusAiHttp.PostBytes(endpoint, Encoding.UTF8.GetBytes(payload), headers, token, 25, direct: true);
            var respObj = JObject.Parse(Encoding.UTF8.GetString(rawResp))["Response"] as JObject;
            if (respObj == null)
                throw new LovePlusAiServiceException("语音识别服务返回格式异常");
            if (respObj["Error"] != null)
            {
                var code = (string)respObj["Error"]?["Code"] ?? "Unknown";
                diagnostics?.Add("语音识别错误", new { code, elapsed_ms = sw.ElapsedMilliseconds });
                throw new LovePlusAiServiceException("语音识别未成功（" + code + "），请确认已开通腾讯云一句话识别或改用键盘输入");
            }

            var recognized = ((string)respObj["Result"] ?? "").Trim();
            diagnostics?.Add("语音识别完成", new { length = recognized.Length, elapsed_ms = sw.ElapsedMilliseconds });
            return recognized;
        }

        public void Dispose()
        {
            if (recording)
            {
                recording = false;
                try { Microphone.End(activeDevice); } catch { }
            }
            if (recordingClip != null)
            {
                UnityEngine.Object.Destroy(recordingClip);
                recordingClip = null;
            }
        }

        private static byte[] HmacSha256(byte[] key, string value)
        {
            using var hmac = new HMACSHA256(key);
            return hmac.ComputeHash(Encoding.UTF8.GetBytes(value));
        }

        private static string Sha256Hex(string value)
        {
            using var sha = SHA256.Create();
            return Hex(sha.ComputeHash(Encoding.UTF8.GetBytes(value)));
        }

        private static string Hex(byte[] bytes) => BitConverter.ToString(bytes).Replace("-", "").ToLowerInvariant();
    }
}
