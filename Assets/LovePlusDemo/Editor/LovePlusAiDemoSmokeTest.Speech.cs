using System;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using LovePlus.AI;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace LovePlus.Demo.Editor
{
    public static partial class LovePlusAiDemoSmokeTest
    {
        private static byte[] SpeechWave(int rate = 16000, int channels = 2)
        {
            using var stream = new MemoryStream(); using var writer = new BinaryWriter(stream);
            void Id(string value) => writer.Write(Encoding.ASCII.GetBytes(value));
            Id("RIFF"); writer.Write(0); Id("WAVE");
            Id("JUNK"); writer.Write(1); writer.Write((byte)7); writer.Write((byte)0);
            Id("fmt "); writer.Write(16); writer.Write((short)1); writer.Write((short)channels);
            writer.Write(rate); writer.Write(rate * channels * 2); writer.Write((short)(channels * 2)); writer.Write((short)16);
            Id("data"); writer.Write(8); writer.Write(short.MinValue); writer.Write(short.MaxValue); writer.Write((short)0); writer.Write((short)4096);
            writer.Flush(); stream.Position = 4; writer.Write((int)stream.Length - 8); writer.Flush(); return stream.ToArray();
        }
        private static void SpeechContracts()
        {
            LipSyncContracts();
            var settings = new LovePlusAiSpeechSettings { enabled = true, protocol = "tencent-mps", endpoint = "https://mps.tencentcloudapi.com/",
                engine = "another-engine", model = "another-speech-model", secret_id = "fixture-id", secret_key = "fixture-secret-key",
                voice_ids = new[] { "fixture-manaka", "fixture-rinko", "fixture-nene" },
                extra_body = JObject.Parse("{\"Text\":\"stale\",\"VoiceId\":\"wrong\",\"ExtParam\":{\"engine\":\"wrong\",\"synExt\":{\"model\":\"wrong\",\"speed\":0.8}}}") };
            var config = new LovePlusAiSettings { chat = new LovePlusAiChatSettings { base_url = "http://localhost:1234/v1", model = "test" }, speech = settings };
            config.Validate();
            for (var girl = 0; girl < 3; girl++)
            {
                var body = LovePlusTencentMpsSpeech.BuildRequest(settings, girl, "你好");
                var ext = JObject.Parse((string)body["ExtParam"]);
                Need((string)body["Text"] == "你好" && (string)body["VoiceId"] == settings.voice_ids[girl] &&
                    (string)body["Output"]?["Type"] == "data" && (string)ext["engine"] == settings.engine &&
                    (string)ext["synExt"]?["model"] == settings.model && (double)ext["synExt"]["speed"] == .8,
                    "Speech provider configuration or girl mapping was not authoritative.");
            }
            var headers = LovePlusTencentMpsSpeech.Sign(settings.endpoint, "{\"Text\":\"你好\"}", settings.secret_id, settings.secret_key, null, 1551113065);
            // Independently calculated using Python's hmac/hashlib and Tencent's TC3 canonical request rules.
            Need(headers["Authorization"].EndsWith("Signature=7db53c59f15b439642ed34cae2b1a7017f479961767d816d2a5538495aacbdc7") &&
                headers["Authorization"].Contains("/2019-02-25/mps/tc3_request") && !headers.ContainsKey("X-TC-Token"), "TC3 signature or UTC day is wrong.");
            Need(LovePlusTencentMpsSpeech.Sign(settings.endpoint, "{}", "id", "key", "fixture-token", 1551113065)["X-TC-Token"] == "fixture-token", "Temporary credentials unsupported.");
            var wave = SpeechWave(); var audio = LovePlusAiSpeechAudio.FromWave(wave);
            Need(audio.SampleRate == 16000 && audio.Channels == 2 && audio.Samples[0] == -1 && audio.Samples[1] > .99f &&
                Math.Abs(audio.Duration - .000125) < .000001, "WAV channels, sample rate or PCM sign were lost.");
            var json = JsonConvert.SerializeObject(new { Response = new { ErrorCode = 0, AudioData = Convert.ToBase64String(wave) } });
            Need(LovePlusTencentMpsSpeech.Decode(json).Samples.Length == 4, "Tencent base64 WAV did not decode.");
            Reject(() => LovePlusAiSpeechAudio.FromWave(new byte[44]));
            var truncated = (byte[])wave.Clone(); Array.Resize(ref truncated, truncated.Length - 1);
            Reject(() => LovePlusAiSpeechAudio.FromWave(truncated));
            var malformed = (byte[])wave.Clone(); malformed[30] = 3;
            Reject(() => LovePlusAiSpeechAudio.FromWave(malformed));
            Reject(() => new LovePlusAiSpeechAudio(new[] { float.NaN }));
            Reject(() => new LovePlusAiSpeechAudio(new float[8000 * 61], 8000));
            Reject(() => LovePlusTencentMpsSpeech.Decode("{\"Response\":{\"ErrorCode\":0,\"AudioUrl\":\"https://example.invalid/audio.wav\"}}"));
            try { LovePlusTencentMpsSpeech.Decode("{\"Response\":{\"Error\":{\"Code\":\"AuthFailure\",\"Message\":\"fixture-secret-key\"}}}"); throw new Exception("Provider error accepted."); }
            catch (LovePlusAiServiceException error) { Need(!error.Message.Contains(settings.secret_key), "Provider error echoed credentials."); }
            var diagnostic = new LovePlusAiDiagnostics(settings.secret_id, settings.secret_key, "fixture-token");
            diagnostic.Add("request", new { SecretId = settings.secret_id, SecretKey = settings.secret_key, session_token = "fixture-token" });
            Need(!diagnostic.Text.Contains(settings.secret_id) && !diagnostic.Text.Contains(settings.secret_key) && !diagnostic.Text.Contains("fixture-token"), "Speech credentials leaked in diagnostics.");
            OpenAiSpeechContracts();
        }

        private static async Task SpeechContractsAsync()
        {
            SpeechContracts();
            await OpenAiSpeechLoopbackHttpContractsAsync();
        }

        private static void OpenAiSpeechContracts()
        {
            // 1. Endpoint normalization, base URL derivation, private-LAN HTTP support & single-Bearer normalization.
            Need(LovePlusOpenAiSpeech.NormalizeEndpoint("https://tts.example.invalid") == "https://tts.example.invalid/v1/audio/speech" &&
                LovePlusOpenAiSpeech.NormalizeEndpoint("https://tts.example.invalid/") == "https://tts.example.invalid/v1/audio/speech" &&
                LovePlusOpenAiSpeech.NormalizeEndpoint("https://tts.example.invalid/v1/audio/speech") == "https://tts.example.invalid/v1/audio/speech" &&
                LovePlusOpenAiSpeech.NormalizeEndpoint("http://192.168.1.10:9880") == "http://192.168.1.10:9880/v1/audio/speech" &&
                LovePlusOpenAiSpeech.NormalizeEndpoint("http://10.0.0.5:9880/v1/audio/speech") == "http://10.0.0.5:9880/v1/audio/speech" &&
                LovePlusOpenAiSpeech.NormalizeEndpoint("http://172.16.0.8:9880/v1/audio/speech") == "http://172.16.0.8:9880/v1/audio/speech" &&
                LovePlusOpenAiSpeech.NormalizeEndpoint("http://100.64.0.1:9880/v1/audio/speech") == "http://100.64.0.1:9880/v1/audio/speech" &&
                LovePlusOpenAiSpeech.NormalizeEndpoint("http://macbook.local:9880") == "http://macbook.local:9880/v1/audio/speech" &&
                LovePlusOpenAiSpeech.DeriveServiceBaseUrl("https://tts.example.invalid/v1/audio/speech") == "https://tts.example.invalid",
                "OpenAI speech endpoint, private-LAN HTTP, or service base URL normalization failed.");
            Reject(() => LovePlusOpenAiSpeech.NormalizeEndpoint("http://tts.example.invalid/v1/audio/speech"));
            Reject(() => LovePlusOpenAiSpeech.NormalizeEndpoint("http://8.8.8.8:9880/v1/audio/speech"));
            Reject(() => LovePlusOpenAiSpeech.NormalizeEndpoint("https://tts.example.invalid/v1/audio/speech?key=leak"));
            Need(LovePlusOpenAiSpeech.NormalizeApiKey("  Bearer   Bearer fixture-tts-key  ") == "fixture-tts-key" &&
                LovePlusOpenAiSpeech.BuildBearerHeaders("Bearer fixture-tts-key")["Authorization"] == "Bearer fixture-tts-key",
                "Duplicate Bearer prefix was not stripped.");

            // 2. Request payload schema, reference_id forwarding & 1..160 speakable input validation.
            var tts = new LovePlusAiSpeechSettings
            {
                enabled = true,
                protocol = "openai-speech",
                endpoint = "https://tts.example.invalid/v1/audio/speech",
                model = LovePlusOpenAiSpeech.DefaultModel,
                api_key = "fixture-tts-key",
                voice_ids = new[] { "manaka", "rinko", "nene" },
                reference_ids = new[] { "", "", "73676" }
            };
            var reqManaka = LovePlusOpenAiSpeech.BuildRequest(tts, 0, "  おかえり。今日はどうだった？  ");
            Need((string)reqManaka["model"] == "gpt-sovits-v2proplus-ja-90m" &&
                (string)reqManaka["voice"] == "manaka" &&
                (string)reqManaka["input"] == "おかえり。今日はどうだった？" &&
                (string)reqManaka["response_format"] == "pcm" &&
                reqManaka["reference_id"] == null,
                "Default heroine TTS request schema mismatch.");
            var reqNene = LovePlusOpenAiSpeech.BuildRequest(tts, 2, "おかえり。", seed: 2026);
            Need((string)reqNene["voice"] == "nene" &&
                reqNene["reference_id"]?.Type == JTokenType.String &&
                (string)reqNene["reference_id"] == "73676" &&
                (int)reqNene["seed"] == 2026,
                "String reference_id or seed was not forwarded.");
            Reject(() => LovePlusOpenAiSpeech.BuildRequest(tts, 0, "   "));
            Reject(() => LovePlusOpenAiSpeech.BuildRequest(tts, 0, "……！？。"));
            Reject(() => LovePlusOpenAiSpeech.BuildRequest(tts, 0, "こんにちは<|endoftext|>"));
            Reject(() => LovePlusOpenAiSpeech.BuildRequest(tts, 0, "あ\uD800い"));
            Reject(() => LovePlusOpenAiSpeech.BuildRequest(tts, 0, new string('あ', 161)));

            // 3. Over-160-character Japanese splitting & sanitization in SplitJapaneseSentences.
            var longSentence = new string('あ', 95) + "、" + new string('い', 95) + "。";
            var splitLong = LovePlusAiLipSyncTrack.SplitJapaneseSentences(longSentence);
            Need(splitLong.Count == 2 && splitLong[0].Length <= 160 && splitLong[1].Length <= 160,
                "Over-160-character Japanese sentence was not split along punctuation.");
            Need(LovePlusAiLipSyncTrack.SplitJapaneseSentences("……！？").Count == 0,
                "Pure-punctuation Japanese line produced an invalid speakable chunk.");
            var sanitizedChunks = LovePlusAiLipSyncTrack.SplitJapaneseSentences("おはよう<|test");
            Need(sanitizedChunks.Count == 1 && !sanitizedChunks[0].Contains("<|"),
                "Prompt-token marker <| escaped sentence sanitization.");

            // 4. PCM16LE & WAV decoding and anti-noise guards.
            var pcmHeaders = new Dictionary<string, string>
            {
                ["Content-Type"] = "application/octet-stream",
                ["X-Audio-Format"] = "s16le; rate=24000; channels=1",
                ["X-TTS-Cache"] = "hit"
            };
            var diag = new LovePlusAiDiagnostics("fixture-tts-key");
            var pcmAudio = LovePlusOpenAiSpeech.DecodeResponse(200, new byte[] { 0x00, 0x80, 0xff, 0x7f }, pcmHeaders, false, "pcm", diag);
            Need(pcmAudio.SampleRate == 24000 && pcmAudio.Channels == 1 && pcmAudio.Samples.Length == 2 &&
                pcmAudio.Samples[0] == -1f && pcmAudio.Samples[1] > 0.99f && diag.Text.Contains("\"hit\""),
                "Raw 24kHz s16le PCM or X-TTS-Cache header failed decoding.");

            var wav44k = SpeechWave(44100, 1);
            var wavAudio = LovePlusOpenAiSpeech.DecodeResponse(200, wav44k,
                new Dictionary<string, string> { ["Content-Type"] = "audio/wav" }, false, "wav");
            Need(wavAudio.SampleRate == 44100 && wavAudio.Channels == 1, "44.1kHz WAV preview failed decoding.");

            // Reject WAV header or JSON error masquerading as raw PCM!
            try
            {
                LovePlusOpenAiSpeech.DecodeResponse(200, wav44k, pcmHeaders, false, "pcm");
                throw new Exception("WAV bytes accepted as raw PCM.");
            }
            catch (LovePlusAiServiceException) { }
            try
            {
                LovePlusOpenAiSpeech.DecodeResponse(200, Encoding.UTF8.GetBytes("{\"error\":\"fixture-tts-key\"}"),
                    new Dictionary<string, string> { ["Content-Type"] = "application/json" }, false, "pcm");
                throw new Exception("JSON error accepted as PCM.");
            }
            catch (LovePlusAiServiceException e) { Need(!e.Message.Contains("fixture-tts-key"), "Error leaked secret."); }
            try
            {
                LovePlusOpenAiSpeech.DecodeResponse(401, Encoding.UTF8.GetBytes("{\"error\":\"Bearer token required\"}"), pcmHeaders, false, "pcm");
                throw new Exception("HTTP 401 accepted.");
            }
            catch (LovePlusAiServiceException e) { Need(e.Message.Contains("401"), "HTTP 401 mapping failed."); }

            // 5. /voices and /references parsers.
            var voices = LovePlusOpenAiSpeech.ParseVoicesJson(
                "{\"models\":[\"gpt-sovits-v2proplus-ja-90m\"],\"gpt_sovits_90m_voices\":{\"manaka\":{},\"rinko\":{},\"nene\":{}}}",
                LovePlusOpenAiSpeech.DefaultModel);
            Need(voices.HasTargetModel && voices.HasAllHeroineVoices, "/voices parser failed.");
            var refs = LovePlusOpenAiSpeech.ParseReferencesJson(
                "{\"manaka\":[{\"id\":\"21243\",\"text\":\"おはよう\",\"seconds\":3.5}],\"nene\":[{\"id\":73676,\"text\":\"おかえり\",\"seconds\":4.2}]}");
            Need(refs["manaka"][0].Id == "21243" && refs["nene"][0].Id == "73676", "/references parser lost string ID.");

            // 6. Non-destructive config.local.json merge & key isolation rules.
            var existingLive = "{\"mode\":\"live\",\"custom_flag\":true," +
                "\"chat\":{\"protocol\":\"openai-chat-completions\",\"base_url\":\"https://chat.example.invalid/v1\",\"model\":\"chat-m\",\"api_key\":\"chat-secret-only\"}," +
                "\"speech\":{\"enabled\":true,\"protocol\":\"tencent-mps\",\"endpoint\":\"https://mps.tencentcloudapi.com/\",\"engine\":\"minimax\"," +
                "\"api_key\":\"old-other-provider-key\",\"secret_id\":\"asr-sid\",\"secret_key\":\"asr-skey\",\"session_token\":\"asr-tok\"}}";

            // Switching from tencent-mps without entering a new TTS key MUST fail rather than reusing chat.api_key or old provider's api_key!
            try
            {
                LovePlusAiSettings.MergeOpenAiSpeechConfigJson(existingLive, new LovePlusOpenAiSpeechDraft
                {
                    Enabled = true,
                    Endpoint = "https://tts.example.invalid",
                    Model = LovePlusOpenAiSpeech.DefaultModel,
                    NewApiKey = ""
                });
                throw new Exception("Reused foreign service key for new TTS endpoint.");
            }
            catch (LovePlusAiServiceException) { }

            var merged1 = LovePlusAiSettings.MergeOpenAiSpeechConfigJson(existingLive, new LovePlusOpenAiSpeechDraft
            {
                Enabled = true,
                Endpoint = "https://tts.example.invalid",
                Model = LovePlusOpenAiSpeech.DefaultModel,
                NewApiKey = "Bearer fresh-tts-key-123",
                ReferenceIds = new[] { "", "", "73676" }
            });
            var m1Obj = JObject.Parse(merged1);
            Need((string)m1Obj["mode"] == "live" && (bool)m1Obj["custom_flag"] &&
                (string)m1Obj["chat"]?["api_key"] == "chat-secret-only" &&
                (string)m1Obj["speech"]?["endpoint"] == "https://tts.example.invalid/v1/audio/speech" &&
                (string)m1Obj["speech"]?["api_key"] == "fresh-tts-key-123" &&
                (string)m1Obj["speech"]?["secret_id"] == "asr-sid" &&
                (string)m1Obj["speech"]?["secret_key"] == "asr-skey" &&
                (string)m1Obj["speech"]?["reference_ids"]?[2] == "73676",
                "Config merge lost chat/ASR fields or failed to normalize endpoint/Bearer.");

            // Leaving NewApiKey empty on the SAME openai-speech host MUST preserve fresh-tts-key-123!
            var merged2 = LovePlusAiSettings.MergeOpenAiSpeechConfigJson(merged1, new LovePlusOpenAiSpeechDraft
            {
                Enabled = true,
                Endpoint = "https://tts.example.invalid/v1/audio/speech",
                Model = LovePlusOpenAiSpeech.DefaultModel,
                NewApiKey = ""
            });
            Need((string)JObject.Parse(merged2)["speech"]?["api_key"] == "fresh-tts-key-123",
                "Blank password input overwrote existing same-host TTS key.");

            // Fresh device with NO chat configured yet saves TTS settings cleanly in offline mode for independent audition.
            var ttsOnly = LovePlusAiSettings.MergeOpenAiSpeechConfigJson(null, new LovePlusOpenAiSpeechDraft
            {
                Enabled = true,
                Endpoint = "https://tts.example.invalid",
                Model = LovePlusOpenAiSpeech.DefaultModel,
                NewApiKey = "tts-only-key"
            });
            var ttsOnlySettings = LovePlusAiSettings.ParseFromJson(ttsOnly);
            ttsOnlySettings.Validate();
            Need(ttsOnlySettings.mode == "offline" && ttsOnlySettings.speech.enabled &&
                ttsOnlySettings.speech.api_key == "tts-only-key",
                "TTS-only config without chat failed validation or lost TTS fields.");

            // 7. Resilient runtime loader never throws/black-screens on corrupt JSON or incomplete speech/chat.
            var salvagedChat = LovePlusAiSettings.ParseForRuntimeFromJson(
                "{\"mode\":\"live\",\"chat\":{\"protocol\":\"openai-chat-completions\",\"base_url\":\"https://chat.example.invalid/v1\",\"model\":\"m\",\"api_key\":\"k\"}," +
                "\"speech\":{\"enabled\":true,\"protocol\":\"openai-speech\",\"endpoint\":\"not-a-valid-url\"}}",
                out var warn1, out var reason1);
            Need(salvagedChat.mode == "live" && !salvagedChat.speech.enabled &&
                reason1 == "speech_invalid_salvaged_chat" && !string.IsNullOrEmpty(warn1),
                "Runtime loader failed to salvage valid chat when speech URL was invalid.");

            var salvagedOffline = LovePlusAiSettings.ParseForRuntimeFromJson("{broken json", out var warn2, out var reason2);
            Need(salvagedOffline.mode == "offline" && reason2 == "config_invalid_json" && !string.IsNullOrEmpty(warn2),
                "Runtime loader threw instead of falling back cleanly on malformed JSON.");
        }

        private static async Task OpenAiSpeechLoopbackHttpContractsAsync()
        {
            if (!HttpListener.IsSupported) return;
            int port;
            var sock = new TcpListener(IPAddress.Loopback, 0);
            try
            {
                sock.Start();
                port = ((IPEndPoint)sock.LocalEndpoint).Port;
            }
            finally
            {
                sock.Stop();
            }
            var prefix = "http://127.0.0.1:" + port + "/";
            using var listener = new HttpListener();
            listener.Prefixes.Add(prefix);
            listener.Start();

            var healthSawAuth = false;
            var voicesAuth = "";
            var speechAttempts = 0;

            var serverTask = Task.Run(async () =>
            {
                while (listener.IsListening)
                {
                    HttpListenerContext ctx;
                    try { ctx = await listener.GetContextAsync(); }
                    catch { break; }
                    var path = ctx.Request.Url.AbsolutePath;
                    var auth = ctx.Request.Headers["Authorization"];
                    byte[] respBytes;
                    if (path == "/health")
                    {
                        healthSawAuth = !string.IsNullOrEmpty(auth);
                        ctx.Response.StatusCode = 200;
                        ctx.Response.ContentType = "application/json";
                        respBytes = Encoding.UTF8.GetBytes("{\"status\":\"ready\",\"pending\":1}");
                    }
                    else if (path == "/voices")
                    {
                        voicesAuth = auth ?? "";
                        ctx.Response.StatusCode = 200;
                        ctx.Response.ContentType = "application/json";
                        respBytes = Encoding.UTF8.GetBytes("{\"models\":[\"gpt-sovits-v2proplus-ja-90m\"],\"gpt_sovits_90m_voices\":{\"manaka\":{},\"rinko\":{},\"nene\":{}}}");
                    }
                    else if (path == "/references")
                    {
                        ctx.Response.StatusCode = 200;
                        ctx.Response.ContentType = "application/json";
                        respBytes = Encoding.UTF8.GetBytes("{\"nene\":[{\"id\":\"73676\",\"text\":\"おかえり\",\"seconds\":2.5}]}");
                    }
                    else if (path == "/v1/audio/speech")
                    {
                        var attempt = Interlocked.Increment(ref speechAttempts);
                        if (attempt == 1)
                        {
                            ctx.Response.StatusCode = 429;
                            ctx.Response.ContentType = "application/json";
                            respBytes = Encoding.UTF8.GetBytes("{\"error\":\"Queue busy\"}");
                        }
                        else
                        {
                            ctx.Response.StatusCode = 200;
                            ctx.Response.ContentType = "application/octet-stream";
                            ctx.Response.Headers["X-Audio-Format"] = "s16le; rate=24000; channels=1";
                            ctx.Response.Headers["X-TTS-Cache"] = "miss";
                            respBytes = new byte[4800]; // 0.1s @ 24kHz mono s16le
                            for (var i = 0; i < 2400; i++)
                            {
                                short s = (short)(Math.Sin(i * 0.1) * 8000);
                                respBytes[i * 2] = (byte)(s & 0xff);
                                respBytes[i * 2 + 1] = (byte)((s >> 8) & 0xff);
                            }
                        }
                    }
                    else
                    {
                        ctx.Response.StatusCode = 404;
                        respBytes = Encoding.UTF8.GetBytes("{\"error\":\"Unknown\"}");
                    }
                    ctx.Response.ContentLength64 = respBytes.Length;
                    await ctx.Response.OutputStream.WriteAsync(respBytes, 0, respBytes.Length);
                    ctx.Response.Close();
                }
            });

            try
            {
                var endpoint = prefix + "v1/audio/speech";
                var health = await LovePlusOpenAiSpeech.CheckHealthAsync(endpoint, CancellationToken.None);
                Need(health.IsReady && health.Pending == 1 && !healthSawAuth,
                    "GET /health sent an unexpected Authorization header or failed parsing.");

                var voices = await LovePlusOpenAiSpeech.CheckVoicesAsync(endpoint, "Bearer loop-key", LovePlusOpenAiSpeech.DefaultModel, CancellationToken.None);
                Need(voices.HasTargetModel && voices.HasAllHeroineVoices && voicesAuth == "Bearer loop-key",
                    "GET /voices failed single-Bearer header or payload check.");

                var refs = await LovePlusOpenAiSpeech.FetchReferencesAsync(endpoint, "loop-key", CancellationToken.None);
                Need(refs.ContainsKey("nene") && refs["nene"][0].Id == "73676",
                    "GET /references loopback fetch failed.");

                var client = new LovePlusOpenAiSpeech(new LovePlusAiSpeechSettings
                {
                    enabled = true,
                    protocol = "openai-speech",
                    endpoint = endpoint,
                    model = LovePlusOpenAiSpeech.DefaultModel,
                    api_key = "loop-key",
                    voice_ids = (string[])LovePlusOpenAiSpeech.DefaultVoiceIds.Clone(),
                    reference_ids = new[] { "", "", "73676" },
                    timeout_seconds = 15
                });
                var audition = await client.SynthesizeWithMetadataAsync(2, "おかえり。今日はどうだった？", CancellationToken.None);
                Need(speechAttempts == 2 && audition.Audio.SampleRate == 24000 && audition.Audio.Channels == 1 &&
                    Math.Abs(audition.Audio.Duration - 0.1) < 0.005 && audition.CacheStatus == "miss",
                    "HTTP 429 single-retry backoff or 24kHz PCM synthesis failed.");
            }
            finally
            {
                listener.Stop();
                try { await serverTask; } catch { }
            }
        }
    }
}
