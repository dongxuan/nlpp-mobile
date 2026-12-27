using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace LovePlus.Scenario
{
    public static partial class LovePlusCompanionChat
    {
        public sealed class ModelInfo
        {
            public int ContextWindow;
            public string[] Efforts;
        }

        static Result ReadModels(JObject body)
        {
            if (!(body["data"] is JArray entries))
                return new Result { Error = "服务不支持标准模型列表，可手动填写。" };
            var details = new Dictionary<string, ModelInfo>(StringComparer.Ordinal);
            foreach (var item in entries.OfType<JObject>())
            {
                if (item["id"]?.Type != JTokenType.String) continue;
                var id = ((string)item["id"]).Trim();
                if (id.Length == 0 || id.Length > 300 || id.Any(char.IsControl) || details.ContainsKey(id)) continue;
                var info = new ModelInfo();
                if (item["context_window"]?.Type == JTokenType.Integer &&
                    int.TryParse(item["context_window"].ToString(), out var capacity) && capacity > 0)
                    info.ContextWindow = capacity;
                if (item["effort"] is JObject effort && effort["supported_levels"] is JArray levels)
                    info.Efforts = levels.Where(t => t.Type == JTokenType.String).Select(t => (string)t)
                        .Where(v => v is "low" or "medium" or "high" or "max").Distinct().ToArray();
                details.Add(id, info);
            }
            return details.Count == 0 ? new Result { Error = "没有可选模型，请检查权限或手动填写。" }
                : new Result { Models = details.Keys.OrderBy(x => x, StringComparer.Ordinal).ToArray(), Details = details };
        }

        // Never move credentials to a different origin or strip custom gateway prefixes.
        static bool OfficialList(Uri endpoint) => endpoint.IsDefaultPort &&
            endpoint.Host.Equals("api.deepseek.com", StringComparison.OrdinalIgnoreCase) &&
            (endpoint.AbsolutePath == "/models" || endpoint.AbsolutePath == "/v1/models");

        public static async Task<Result> ListModelsAsync(string address, string key, CancellationToken token,
            HttpMessageHandler testHandler = null, Action<string> progress = null)
        {
            if (!TryEndpoint(address, "/models", out var original) || string.IsNullOrWhiteSpace(key) || key.Any(char.IsControl))
                return new Result { Error = "请检查 HTTPS 地址和密钥。" };
            var official = OfficialList(original);
            var log = new StringBuilder();
            for (int attempt = 1; ; attempt++)
            {
                if (token.IsCancellationRequested) return new Result { Error = "请求已取消。" };
                var target = official ? new Uri(original, attempt == 1 ? "/models" : "/v1/models") : original;
                string prefix = attempt == 1 ? "" : "重试 · ";
                progress?.Invoke(prefix + "正在拉取模型");
                var timer = Stopwatch.StartNew();
                var result = await RequestAsync(address, key, null, token, testHandler,
                    phase => progress?.Invoke(prefix + phase), target);
                if (token.IsCancellationRequested) return new Result { Error = "请求已取消。" };
                int code = result.HttpCode;
                result.Transient |= code is 408 or 500 or 502 or 503 or 504;
                bool retry = attempt == 1 && (result.Transient || official && (code == 404 || code == 405));
                if (attempt > 1) log.Append('\n');
                // Do not log the configured base path, credentials, exception messages or server responses.
                log.Append($"第 {attempt} 次 GET {(official ? target.AbsolutePath : "模型列表")} · {timer.ElapsedMilliseconds} ms\n");
                log.Append(code > 0 ? $"HTTP {code}" : "未收到状态码");
                log.Append(" · " + (result.Models != null ? $"已获取 {result.Models.Length} 个模型" : result.Error));
                if (!string.IsNullOrEmpty(result.Phase)) log.Append(" (" + result.Phase + ")");
                if (retry) continue;
                result.ListDiagnostic = log.ToString();
                return result;
            }
        }

        // A single disposable snapshot. Only parsed IDs and known capabilities are retained.
        public sealed class ModelCache
        {
            const int MaxBytes = 512 * 1024;
            readonly string path;
            string scope;
            Result last;
            bool loaded;
            public ModelCache(string path) => this.path = path;

            static string Scope(string address, string key)
            {
                if (!TryEndpoint(address, "/models", out var uri) || string.IsNullOrWhiteSpace(key)) return null;
                return LovePlusCompanionJournal.Fingerprint(uri.AbsoluteUri + "\n" + key.Trim());
            }

            public Result Find(string address, string key)
            {
                var id = Scope(address, key);
                if (id == null) return null;
                if (loaded || path == null) return id == scope ? last : null;
                loaded = true;
                try
                {
                    var file = new FileInfo(path);
                    if (!file.Exists || file.Length > MaxBytes) return null;
                    var saved = JObject.Parse(File.ReadAllText(path));
                    var parsed = ReadModels(saved);
                    if (parsed.Models == null) return null;
                    scope = (string)saved["scope"];
                    last = parsed;
                    return scope == id ? last : null;
                }
                catch (Exception) { return null; } // Eviction or a torn cache must not block settings.
            }

            public void Remember(string address, string key, Result result)
            {
                var id = Scope(address, key);
                if (id == null || result.Models == null || result.Models.Any(m => m.Contains(key.Trim()))) return;
                loaded = true;
                scope = id;
                last = result;
                if (path == null) return;
                try
                {
                    var entries = new JArray();
                    foreach (var model in result.Models)
                    {
                        var entry = new JObject { ["id"] = model };
                        if (result.Details != null && result.Details.TryGetValue(model, out var info))
                        {
                            if (info.ContextWindow > 0) entry["context_window"] = info.ContextWindow;
                            if (info.Efforts != null)
                                entry["effort"] = new JObject { ["supported_levels"] = new JArray(info.Efforts) };
                        }
                        entries.Add(entry);
                    }
                    var text = new JObject { ["scope"] = id, ["data"] = entries }.ToString(Formatting.None);
                    if (Encoding.UTF8.GetByteCount(text) <= MaxBytes) File.WriteAllText(path, text);
                    else File.Delete(path);
                }
                catch (Exception) { /* A live list still works without a writable cache. */ }
            }
        }
    }
}
