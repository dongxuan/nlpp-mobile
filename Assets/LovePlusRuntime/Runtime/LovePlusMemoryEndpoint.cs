using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace LovePlus.Scenario
{
    // Only ephemeral transport settings. Never serialized with the local index.
    [JsonObject(MemberSerialization.OptIn)]
    public sealed class LovePlusMemoryEndpoint
    {
        public string Url, Key, Model;
        public bool Ready => LovePlusCompanionChat.TryEndpoint(Url, out _) &&
            !string.IsNullOrWhiteSpace(Key) && !Key.Any(char.IsControl) &&
            !string.IsNullOrWhiteSpace(Model) && !Model.Any(char.IsControl);
        internal string Fingerprint => LovePlusCompanionJournal.Fingerprint(Url.TrimEnd('/') + "\n" + Model);
        public Func<string, JObject, CancellationToken, Task<JObject>> TestTransport;

        async Task<JObject> Send(string path, JObject body, CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            if (!Ready) throw new InvalidOperationException();
            body["model"] = Model.Trim();
            var result = TestTransport == null ? await LovePlusCompanionChat.MemoryRequest(Url, Key, path, body, token) :
                await TestTransport(path, body, token);
            token.ThrowIfCancellationRequested();
            return result ?? throw new FormatException();
        }

        internal async Task<JObject> Generate(string rule, string data, CancellationToken token)
        {
            var result = await Send("/chat/completions", new JObject {
                ["stream"] = false, ["messages"] = new JArray(LovePlusCompanionChat.Message("system", rule),
                    LovePlusCompanionChat.Message("user", data))
            }, token);
            var choice = result["choices"]?[0];
            if (choice?["finish_reason"]?.Type == JTokenType.String && (string)choice["finish_reason"] != "stop")
                throw new FormatException();
            var text = ((string)choice?["message"]?["content"] ?? "").Trim();
            if (text.StartsWith("```json") && text.EndsWith("```")) text = text.Substring(7, text.Length - 10);
            return JObject.Parse(text);
        }

        internal async Task<float[]> Vector(string text, CancellationToken token)
        {
            var result = await Send("/embeddings", new JObject { ["input"]=text }, token);
            if (!(result["data"]?[0]?["embedding"] is JArray a) || a.Count < 1 || a.Count > 8192 ||
                a.Any(v => v.Type != JTokenType.Float && v.Type != JTokenType.Integer)) throw new FormatException();
            var vector = a.Values<float>().ToArray();
            var length = Math.Sqrt(vector.Sum(v => (double)v * v));
            if (!(length > 0) || double.IsInfinity(length)) throw new FormatException();
            return vector.Select(v => (float)(v / length)).ToArray();
        }

        internal async Task<int[]> Rerank(string text, string[] docs, CancellationToken token)
        {
            var result = await Send("/rerank", new JObject { ["query"]=text, ["documents"]=new JArray(docs),
                ["top_n"]=docs.Length, ["return_documents"]=false }, token);
            if (!(result["results"] is JArray rows) || rows.Count == 0 || rows.Count > docs.Length ||
                rows.Any(x => x["index"]?.Type != JTokenType.Integer)) throw new FormatException();
            var order = rows.Select(x => (int)x["index"]).ToArray();
            if (order.Distinct().Count() != order.Length || order.Any(i => i < 0 || i >= docs.Length))
                throw new FormatException();
            return order;
        }
    }

    public static partial class LovePlusCompanionChat
    {
        public const int MemoryTimeoutSeconds = 60;

        // Only client-authored diagnostics may reach the settings panel.
        internal sealed class MemoryServiceError : Exception
        {
            internal MemoryServiceError(string message) : base(message) { }
        }

        internal static async Task<JObject> MemoryRequest(string url, string key, string path, JObject body, CancellationToken token)
        {
            if (!TryEndpoint(url, path, out var endpoint)) throw new ArgumentException();
            var response = await RequestAsync(url, key, body, token, null, null, endpoint, true);
            token.ThrowIfCancellationRequested();
            if (response.Error != null)
                throw new MemoryServiceError(response.HttpCode switch
                {
                    400 or 422 => $"HTTP {response.HttpCode} · 请确认模型名及模型用途。",
                    404 or 405 => $"HTTP {response.HttpCode} · 请检查模型名和 {path} 接口。",
                    _ => response.Error
                });
            var bodyResult = JObject.Parse(response.Raw ?? "");
            if (bodyResult["error"] != null && bodyResult["error"].Type != JTokenType.Null)
                throw new MemoryServiceError("服务拒绝了请求，请检查模型名、权限和额度。");
            return bodyResult;
        }
    }
}
