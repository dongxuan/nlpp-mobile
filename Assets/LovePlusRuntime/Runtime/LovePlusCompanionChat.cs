using System;
using System.Collections.Generic;
using System.Linq;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace LovePlus.Scenario
{
    // Only reviewed messages and explicit tool schemas cross the provider boundary. No Unity or gameplay objects.
    public static partial class LovePlusCompanionChat
    {
        public sealed class Result
        {
            public string Text, Error;
            public string[] Models;
            public Dictionary<string, ModelInfo> Details;
            public string ListDiagnostic;
            internal bool Transient;
            internal int HttpCode;
            internal string Raw;
            internal string Phase;
            public JObject Calls;
            public int? Tokens, InputTokens, OutputTokens;
            public string Usage => InputTokens.HasValue || OutputTokens.HasValue
                ? $"输入 {InputTokens?.ToString() ?? "未知"} · 输出 {OutputTokens?.ToString() ?? "未知"} · 总计 {Tokens?.ToString() ?? "未知"} Token"
                : Tokens.HasValue ? Tokens + " Token" : "服务未返回用量";
        }

        const string ChatPath = "/chat/completions";
        public const int ListTimeoutSeconds = 30, ChatTimeoutSeconds = 120;

        public static bool TryEndpoint(string address, out Uri endpoint) =>
            TryEndpoint(address, ChatPath, out endpoint);

        static bool TryEndpoint(string address, string path, out Uri endpoint)
        {
            endpoint = null;
            if (string.IsNullOrWhiteSpace(address) || address.Length > 300 ||
                !Uri.TryCreate(address.Trim(), UriKind.Absolute, out var uri) ||
                uri.Scheme != Uri.UriSchemeHttps || string.IsNullOrEmpty(uri.Host) ||
                !string.IsNullOrEmpty(uri.UserInfo) || !string.IsNullOrEmpty(uri.Query) ||
                !string.IsNullOrEmpty(uri.Fragment)) return false;
            var url = uri.AbsoluteUri.TrimEnd('/');
            if (url.EndsWith(ChatPath, StringComparison.OrdinalIgnoreCase))
            {
                if (path == ChatPath) return Uri.TryCreate(url, UriKind.Absolute, out endpoint);
                url = url.Substring(0, url.Length - ChatPath.Length);
            }
            return Uri.TryCreate(url + path, UriKind.Absolute, out endpoint);
        }

        public static JObject Message(string role, string text) =>
            new JObject { ["role"] = role, ["content"] = text };

        // A small selection from the full event archive. A named place or exact date may bring
        // back an older visit. Keep the latest event for "刚才" and show dates.
        public static IEnumerable<string> Recall(IReadOnlyList<string> events, string query)
        {
            if (events.Count == 0) return Array.Empty<string>();
            var selected = new SortedSet<int> { events.Count - 1 };
            const string marker = "约会去过";
            for (var i = events.Count - 2; i >= 0 && selected.Count < 8; --i)
            {
                var entry = events[i];
                var at = entry.IndexOf(marker, StringComparison.Ordinal);
                if ((entry.Length >= 10 && query.Contains(entry.Substring(0, 10))) ||
                    (at >= 0 && entry.Substring(at + marker.Length).Split('、')
                        .Any(place => place.Length >= 2 && query.Contains(place))))
                    selected.Add(i);
            }
            for (var i = events.Count - 2; i >= 0 && selected.Count < 8; --i) selected.Add(i);
            return selected.Select(i => events[i]);
        }

        public static JArray Compose(int girl, string context, string text,
            LovePlusCompanionJournal.History history, bool share, bool world = false, bool expanded = false,
            int? characterType = null, string topic = null, int turns = LovePlusCompanionContext.DefaultTurns,
            int budgetK = LovePlusCompanionContext.DefaultK, bool recall = true, string extra = null, JArray tools = null, DateTime? gameTime = null,
            LovePlusContextTrace trace = null, AI.LovePlusAiHeroineMemory room = null, bool structuredSms = false)
        {
            var prompt = LovePlusCompanionPersona.Prompt(girl, share ? characterType : null);
            if (share && !expanded)
                prompt += "\n当前状态只供参考，不念数值。\n" + context +
                    "\n已确认的共同经历（按时间区分，不确定地点就问对方）\n" + string.Join("\n", Recall(history.events, text));
            if (!string.IsNullOrEmpty(extra)) prompt += "\n" + extra;
            if (share) prompt += LovePlusCompanionContext.Continuity(room, turns, expanded, trace);
            var messages = new JArray(Message("system", prompt));
            LovePlusCompanionContext.Append(messages, history.turns, text, share, world, expanded, topic,
                turns, budgetK, recall, tools, share && world && expanded && history.life.autonomy, history.life.resetAt, gameTime, trace, room, history);
            // History stores spoken text only. A channel header on the current
            // request keeps a plain conversation from overriding the reply format.
            // The journal, vector query, recalled turns and other channels use the original text.
            var header = structuredSms && share && world && expanded && history.life.autonomy &&
                turns > 0 && messages.Count > 1 ? LovePlusCompanionImpression.SmsHeader : "";
            messages.Add(Message("user", header + text));
            return messages;
        }

        public static bool DeepSeek(string address) => TryEndpoint(address, out var uri) &&
            uri.Host.Equals("api.deepseek.com", StringComparison.OrdinalIgnoreCase);

        public static JObject Payload(string address, string model, JArray messages, JArray tools, string effort)
        {
            var payload = new JObject { ["model"] = model.Trim(), ["messages"] = messages, ["stream"] = false };
            if (tools?.Count > 0)
            {
                payload["tools"] = tools;
                payload["tool_choice"] = "auto";
            }
            bool deepSeek = DeepSeek(address);
            if (effort == "low" || effort == "high" || effort == (deepSeek ? "max" : "medium"))
            {
                payload["reasoning_effort"] = effort;
                if (deepSeek) payload["thinking"] = new JObject { ["type"] = "enabled" };
            }
            return payload;
        }

        public static Task<Result> SendAsync(string address, string model, string key, JArray messages,
            CancellationToken token, HttpMessageHandler testHandler = null, Action<string> progress = null,
            JArray tools = null, string effort = null)
        {
            if (string.IsNullOrWhiteSpace(model) || model.Any(char.IsControl))
                return Task.FromResult(new Result { Error = "请选择或填写对话模型。" });
            var wire = DeepSeek(address) ? LovePlusCompanionTools.ForTransport(messages) : messages;
            var payload = Payload(address, model, wire, tools, effort);
            return RequestAsync(address, key, payload, token, testHandler, progress);
        }

        static async Task<Result> RequestAsync(string address, string key, JObject payload,
            CancellationToken token, HttpMessageHandler testHandler, Action<string> progress, Uri listEndpoint = null, bool raw = false)
        {
            var listing = payload == null;
            var endpoint = listEndpoint;
            if ((endpoint == null && !TryEndpoint(address, ChatPath, out endpoint)) ||
                string.IsNullOrWhiteSpace(key) || key.Any(char.IsControl))
                return new Result { Error = "请检查 HTTPS 地址和密钥。" };
            try
            {
                token.ThrowIfCancellationRequested();
                var limit = listing ? 4 * 1024 * 1024 : 512 * 1024;
                var seconds = raw ? MemoryTimeoutSeconds : listing ? ListTimeoutSeconds / 2 : ChatTimeoutSeconds;
#if UNITY_ANDROID && !UNITY_EDITOR
                if (testHandler == null)
                    return await AndroidRequestAsync(endpoint, key.Trim(), payload, seconds, limit, token, progress, raw);
#endif
                using var client = new HttpClient(testHandler ?? new HttpClientHandler
                    { AllowAutoRedirect = false, UseCookies = false }, disposeHandler: testHandler == null)
                {
                    Timeout = TimeSpan.FromSeconds(seconds),
                    MaxResponseContentBufferSize = limit
                };
                using var request = new HttpRequestMessage(listing ? HttpMethod.Get : HttpMethod.Post, endpoint);
                request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", key.Trim());
                if (listing) request.Headers.Accept.ParseAdd("application/json");
                else request.Content = new StringContent(payload.ToString(Formatting.None), Encoding.UTF8, "application/json");
                using var response = await client.SendAsync(request, token).ConfigureAwait(false);
                token.ThrowIfCancellationRequested();
                if (raw && response.IsSuccessStatusCode)
                    return new Result { Raw = await response.Content.ReadAsStringAsync().ConfigureAwait(false) };
                var result = ReadResponse((int)response.StatusCode, listing,
                    response.IsSuccessStatusCode ? await response.Content.ReadAsStringAsync().ConfigureAwait(false) : null);
                result.HttpCode = (int)response.StatusCode;
                return result;
            }
            catch (OperationCanceledException)
            {
                return new Result { Transient = listing && !token.IsCancellationRequested, Error = token.IsCancellationRequested ? "请求已取消。" :
                    raw ? $"记忆服务超时（{MemoryTimeoutSeconds} 秒），未自动重发。" :
                    listing ? "拉取模型超时，请检查网络。" :
                    $"回复超时（{ChatTimeoutSeconds} 秒），可换模型再试。未自动重发。" };
            }
            catch (HttpRequestException) { return new Result { Transient = listing, Error = "连接失败，请检查网络和服务地址。" }; }
            catch (Exception) { return new Result { Error = "网络请求失败，未自动重发。" }; }
        }

        public const string UnreadableReply = "收到的回复无法显示，可以稍后重试。";

        // Some endpoints put their private tool syntax in message.content.
        // Treat it as untrusted text. Only structured tool_calls can request a tool.
        static readonly Regex ToolTag = new Regex(
            @"[<＜]\s*(?<end>[/／]?)\s*(?:(?:[|｜∣][|｜∣\s]*)?DSML[|｜∣\s]*(?<tag>[a-z_]+)|(?<tag>tool_calls?)\b)[^>＞]*[>＞]",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

        internal static string SmsText(string text)
        {
            if (string.IsNullOrEmpty(text)) return "";
            if (text.IndexOf('<') >= 0 || text.IndexOf('＜') >= 0)
            {
                StringBuilder clean = null;
                string block = null;
                int start = 0;
                foreach (Match m in ToolTag.Matches(text))
                {
                    var tag = m.Groups["tag"].Value;
                    if (m.Groups["end"].Length == 0)
                    {
                        if (block != null) continue;
                        clean ??= new StringBuilder();
                        clean.Append(text, start, m.Index - start);
                        block = tag;
                    }
                    else
                    {
                        if (block == null) return ""; // missing opener: parameters may precede this tag
                        if (!tag.Equals(block, StringComparison.OrdinalIgnoreCase)) continue;
                        block = null;
                        start = m.Index + m.Length;
                    }
                }
                if (clean != null)
                {
                    if (block == null) clean.Append(text, start, text.Length - start);
                    text = clean.ToString().Trim().Trim('`').Trim();
                }
                // Do not let a truncated marker turn into the next round's example.
                if (text.IndexOf("DSML", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    text.IndexOf("<tool_call", StringComparison.OrdinalIgnoreCase) >= 0) return "";
            }
            if (text.Contains("tool_calls") || (text.Contains("\"arguments\"") && text.Contains("\"name\"")))
                return "";
            return text;
        }

        static Result ReadResponse(int status, bool listing, string json)
        {
            if (status < 200 || status >= 300)
                return new Result { Error = status switch
                {
                    400 or 422 when !listing => $"HTTP {status} · 请检查模型、思考档位和工具支持，可改用模型默认与本机查询。",
                    401 or 403 => $"HTTP {status} · 密钥无效或没有权限。",
                    402 => "HTTP 402 · 账户余额不足，请检查服务商账户。",
                    404 or 405 when listing => $"HTTP {status} · 无模型列表，可手动填写。",
                    404 => "HTTP 404 · 请检查地址和模型名。",
                    429 => "HTTP 429 · 服务限流或额度不足。",
                    >= 300 and < 400 => "服务要求跳转，已停止。请填写最终地址。",
                    _ => "服务请求失败（HTTP " + status + "）。"
                }};
            try
            {
                var body = JObject.Parse(json);
                if (listing) return ReadModels(body);
                int? Usage(string field) => int.TryParse(body["usage"]?[field]?.ToString(), out var n) && n >= 0 ? n : (int?)null;
                var response = new Result { Tokens = Usage("total_tokens"), InputTokens = Usage("prompt_tokens"),
                    OutputTokens = Usage("completion_tokens") };
                response.Tokens ??= response.InputTokens + response.OutputTokens;
                if (body["choices"] is JArray c && c.Count > 0 && c[0]?["message"] is JObject assistant &&
                    assistant["tool_calls"] is JArray calls && calls.Count > 0)
                {
                    if (calls.Count > 3 || (string)c[0]["finish_reason"] == "length")
                        return new Result { Error = "查询过多或不完整，请改用本机查询。" };
                    response.Calls = assistant;
                    return response;
                }
                if (body["choices"] is JArray choices && choices.Count > 0 &&
                    choices[0]?["message"]?["content"] is JValue value && value.Type == JTokenType.String)
                {
                    var text = ((string)value)?.Trim();
                    if (!string.IsNullOrEmpty(text) && text.Length <= 2000)
                    {
                        var sms = SmsText(text);
                        if (string.IsNullOrWhiteSpace(sms)) response.Error = UnreadableReply;
                        else response.Text = sms;
                        return response;
                    }
                }
                return new Result { Error = "回复为空、过长或格式不支持。" };
            }
            catch (Exception) { return new Result { Error = listing ? "无法读取模型列表，可手动填写。" : "无法读取服务回复，请检查接口兼容性。" }; }
        }

#if UNITY_ANDROID && !UNITY_EDITOR
        // The panel calls this on Unity's thread. Keep JNI there; only Java performs network I/O.
        static async Task<Result> AndroidRequestAsync(Uri endpoint, string key, JObject payload, int seconds,
            int limit, CancellationToken token, Action<string> progress, bool raw = false)
        {
            using var request = new UnityEngine.AndroidJavaObject("dev.loveplus.content.CompanionHttp",
                endpoint.AbsoluteUri, key, payload?.ToString(Formatting.None) ?? "", seconds * 1000, limit);
            var timer = System.Diagnostics.Stopwatch.StartNew();
            var finished = false;
            string last = null;
            try
            {
                while (true)
                {
                    token.ThrowIfCancellationRequested();
                    var state = request.Call<string>("state");
                    if (state == "done")
                    {
                        finished = true;
                        var status = request.Call<int>("code");
                        if (raw && status >= 200 && status < 300)
                            return new Result { Raw = request.Call<string>("response") };
                        var result = ReadResponse(status, payload == null, status >= 200 && status < 300
                            ? request.Call<string>("response") : null);
                        result.HttpCode = status;
                        return result;
                    }
                    var phase = state switch
                    {
                        "connect" => "正在连接服务",
                        "send" => "正在发送请求",
                        "wait" => "正在等待服务回复",
                        "read" => "正在接收数据",
                        _ => null
                    };
                    if (phase == null)
                    {
                        finished = true;
                        if (payload == null)
                            return new Result {
                                HttpCode = request.Call<int>("code"),
                                Phase = state,
                                Transient = state is "dns" or "connect-timeout" or "connect-failed" or
                                    "wait-timeout" or "wait-failed" or "read-timeout" or "read-failed",
                                Error = state switch
                                {
                                    "dns" => "域名解析失败。", "tls" => "HTTPS 握手失败。",
                                    "denied" => "系统拒绝联网。", "large" => "模型列表过大。",
                                    "connect-timeout" => "建立连接超时。", "wait-timeout" => "等待模型列表超时。",
                                    "read-timeout" => "读取模型列表超时。", "read-failed" => "模型列表接收中断。",
                                    _ => "模型列表连接失败。"
                                }
                            };
                        return new Result { Error = state switch
                        {
                            "dns" => "域名解析失败，请检查地址和网络。",
                            "tls" => "HTTPS 握手失败，请检查证书和设备时间。",
                            "denied" => "系统拒绝联网，请检查应用网络权限。",
                            "connect-timeout" => "建立连接超时，请检查应用联网权限和网络。",
                            "connect-failed" => "无法连接服务器，请检查网络和地址。",
                            "send-timeout" or "send-failed" => "请求未能发完，未自动重发。",
                            "wait-timeout" => "等待服务回复超时，未自动重发。",
                            "read-timeout" or "read-failed" => "接收中断，未自动重发。",
                            "large" => "服务返回的数据过大。",
                            _ => "网络连接中断，未自动重发。"
                        }};
                    }
                    if (timer.Elapsed.TotalSeconds >= seconds)
                        return payload == null
                            ? new Result { Transient = true, Phase = state + "-timeout", HttpCode = request.Call<int>("code"),
                                Error = phase.Substring(2) + "超时。" }
                            : new Result { Error = phase + "时超时，未自动重发。" };
                    if (state != last) progress?.Invoke(phase);
                    last = state;
                    await Task.Delay(100, token);
                }
            }
            finally
            {
                if (!finished) request.Call("cancel");
            }
        }
#endif
    }
}
