using System;
using System.Collections.Generic;
using System.Linq;
using LovePlus.Scenario;
using UnityEngine;
using ChatApi = LovePlus.Scenario.LovePlusCompanionChat;

namespace LovePlus.Demo
{
    internal sealed partial class LovePlusCompanionOptions
    {
        internal enum MemoryModelMode { Disabled, Independent, ConversationConnection, ConversationModel, Provider }

        internal static readonly string[] MemoryModelTitles = { "剧情总结", "锚点提取", "向量", "重排", "自主思考" };
        internal const int ReflectionModelIndex = 4;
        const int MemoryModelCount = 5;

        internal static bool CanReuseConversationModel(int index) => index == 0 || index == ReflectionModelIndex;

        [Serializable]
        internal sealed class MemoryProvider
        {
            public string Id, Name, Url, Key;
        }

        [Serializable]
        sealed class MemoryModelCredential
        {
            public string Url;
            public string Key;
            public string ProviderId;
            // These two values still live in the original per-purpose preferences.
            [NonSerialized] public MemoryModelMode Mode;
            [NonSerialized] public string Model;
        }

        [Serializable]
        sealed class MemoryModelCredentialSet
        {
            public MemoryModelCredential[] Entries = new MemoryModelCredential[MemoryModelCount];
            public MemoryProvider[] Providers = Array.Empty<MemoryProvider>();

            public MemoryModelCredentialSet Copy() => new MemoryModelCredentialSet
            {
                Entries = (MemoryModelCredential[])Entries.Clone(),
                Providers = Providers
            };
        }

        MemoryModelCredentialSet memoryModelCredentials;

#if UNITY_ANDROID && !UNITY_EDITOR
        internal bool CanRememberMemoryKeys => true;

        static string MemoryCredentialBridge(string method, string payload = null)
        {
            using var unity = new AndroidJavaClass("com.unity3d.player.UnityPlayer");
            using var activity = unity.GetStatic<AndroidJavaObject>("currentActivity");
            using var bridge = new AndroidJavaClass(Bridge);
            if (method == "readMemoryModels") return bridge.CallStatic<string>(method, activity);
            if (payload == null) bridge.CallStatic(method, activity);
            else bridge.CallStatic(method, activity, payload);
            return null;
        }
#else
        internal bool CanRememberMemoryKeys => false;
#endif

        static string MemoryModelPref(int index) => Prefix + "memoryModel." + index + ".";

        MemoryModelCredentialSet LoadMemoryCredentials()
        {
            if (memoryModelCredentials != null) return memoryModelCredentials;
            try
            {
                string json = null;
#if UNITY_ANDROID && !UNITY_EDITOR
                json = MemoryCredentialBridge("readMemoryModels");
#endif
                return memoryModelCredentials = DecodeMemoryCredentials(json,
                    key => Application.isPlaying ? PlayerPrefs.GetInt(key) : 0,
                    key => Application.isPlaying ? PlayerPrefs.GetString(key, "") : "");
            }
            catch (Exception) { return null; } // Never replace unreadable credentials.
        }

        MemoryModelCredentialSet DecodeMemoryCredentials(string json, Func<string, int> mode, Func<string, string> text)
        {
            var saved = string.IsNullOrEmpty(json) ? new MemoryModelCredentialSet() :
                JsonUtility.FromJson<MemoryModelCredentialSet>(json);
            if (saved?.Entries?.Length == ReflectionModelIndex)
                Array.Resize(ref saved.Entries, MemoryModelCount);
            if (saved?.Entries?.Length != MemoryModelCount) return null;
            saved.Providers ??= Array.Empty<MemoryProvider>(); // Pre-provider installs.
            if (saved.Providers.Any(p => string.IsNullOrEmpty(p?.Id) || string.IsNullOrWhiteSpace(p.Name) ||
                !ChatApi.TryEndpoint(p.Url, out _) || string.IsNullOrWhiteSpace(p.Key) || p.Key.Any(char.IsControl)) ||
                saved.Providers.Select(p => p.Id).Distinct().Count() != saved.Providers.Length) return null;
            for (int i = 0; i < MemoryModelCount; i++)
            {
                var entry = saved.Entries[i] ??= new MemoryModelCredential();
                var pref = MemoryModelPref(i);
                entry.Mode = (MemoryModelMode)mode(pref + "mode");
                entry.Model = text(pref + "model");
                if (entry.Mode == MemoryModelMode.Independent)
                {
                    var url = text(pref + "url");
                    if (entry.Url != url) entry.Key = "";
                    entry.Url = url;
                }
            }
            return saved;
        }

        bool StoreMemoryCredentials(MemoryModelCredentialSet next, params int[] changed)
        {
#if UNITY_ANDROID && !UNITY_EDITOR
            try
            {
                if (next.Providers.Length > 0 || next.Entries.Any(e => !string.IsNullOrEmpty(e.Key)))
                    MemoryCredentialBridge("writeMemoryModels", JsonUtility.ToJson(next));
                else
                    MemoryCredentialBridge("clearMemoryModels");
            }
            catch (Exception) { return false; }
#endif
            memoryModelCredentials = next;
            if (Application.isPlaying && changed.Length > 0)
            {
                foreach (int index in changed)
                {
                    var entry = next.Entries[index];
                    var pref = MemoryModelPref(index);
                    PlayerPrefs.SetString(pref + "url", entry.Url ?? "");
                    PlayerPrefs.SetString(pref + "model", entry.Model ?? "");
                    PlayerPrefs.SetInt(pref + "mode", (int)entry.Mode);
                }
                PlayerPrefs.Save();
            }
            return true;
        }

        internal MemoryModelMode MemoryConnectionMode(int index) =>
            LoadMemoryCredentials()?.Entries[index].Mode ?? MemoryModelMode.Disabled;

        internal string MemoryProviderId(int index) => LoadMemoryCredentials()?.Entries[index].ProviderId;
        internal IReadOnlyList<MemoryProvider> MemoryProviders => LoadMemoryCredentials()?.Providers;

        internal MemoryProvider FindMemoryProvider(string id) =>
            string.IsNullOrEmpty(id) ? null : MemoryProviders?.FirstOrDefault(p => p.Id == id);

        internal bool SaveMemoryProvider(MemoryProvider provider)
        {
            var saved = LoadMemoryCredentials();
            if (saved == null || string.IsNullOrWhiteSpace(provider?.Id) ||
                string.IsNullOrWhiteSpace(provider.Name) || provider.Name.Any(char.IsControl) ||
                !ChatApi.TryEndpoint(provider.Url, out _) || string.IsNullOrWhiteSpace(provider.Key) ||
                provider.Key.Any(char.IsControl) || saved.Providers.Any(p => p.Id != provider.Id &&
                    string.Equals(p.Name, provider.Name, StringComparison.OrdinalIgnoreCase))) return false;

            var next = saved.Copy();
            next.Providers = saved.Providers.Where(p => p.Id != provider.Id).Append(provider).ToArray();
            return StoreMemoryCredentials(next);
        }

        internal bool DeleteMemoryProvider(string id)
        {
            var saved = LoadMemoryCredentials();
            if (FindMemoryProvider(id) == null || saved.Entries.Any(e => e.ProviderId == id)) return false;
            var next = saved.Copy();
            next.Providers = saved.Providers.Where(p => p.Id != id).ToArray();
            return StoreMemoryCredentials(next);
        }

        internal LovePlusMemoryEndpoint MemoryConnectionDraft(int index)
        {
            var entry = LoadMemoryCredentials()?.Entries[index];
            return new LovePlusMemoryEndpoint { Url = entry?.Url ?? "", Key = entry?.Key ?? "", Model = entry?.Model ?? "" };
        }

        // A shared connection is a leaf, never a reference to another model's mode or model ID.
        // Existing independent connections can be promoted when the first other purpose saves.
        internal LovePlusMemoryEndpoint ResolveMemoryConnection(MemoryModelMode mode,
            LovePlusMemoryEndpoint draft, string providerId, int reuseIndex = -1)
        {
            switch (mode)
            {
                case MemoryModelMode.Independent:
                    return draft;
                case MemoryModelMode.ConversationModel:
                case MemoryModelMode.ConversationConnection:
                    return new LovePlusMemoryEndpoint
                    {
                        Url = Url, Key = Key, Model = mode == MemoryModelMode.ConversationModel ? Model : draft.Model
                    };
                case MemoryModelMode.Provider:
                    if (reuseIndex >= 0)
                    {
                        if (reuseIndex >= MemoryModelCount || MemoryConnectionMode(reuseIndex) != MemoryModelMode.Independent)
                            return null;
                        var source = MemoryConnectionDraft(reuseIndex);
                        source.Model = draft.Model;
                        return source;
                    }
                    var provider = FindMemoryProvider(providerId);
                    if (provider == null) return null;
                    return new LovePlusMemoryEndpoint { Url = provider.Url, Key = provider.Key, Model = draft.Model };
                default:
                    return null;
            }
        }

        internal LovePlusMemoryEndpoint MemoryEndpoint(int index)
        {
            if (index < 0 || index >= MemoryModelCount) return null;
            var mode = MemoryConnectionMode(index);
            if (mode == MemoryModelMode.ConversationModel && !CanReuseConversationModel(index)) return null;
            var endpoint = ResolveMemoryConnection(mode, MemoryConnectionDraft(index), MemoryProviderId(index));
            return endpoint?.Ready == true ? endpoint : null;
        }

        internal bool SaveMemoryConnection(int index, MemoryModelMode mode, LovePlusMemoryEndpoint draft,
            string providerId, int reuseIndex)
        {
            var saved = LoadMemoryCredentials();
            if (saved == null || index < 0 || index >= MemoryModelCount ||
                (mode == MemoryModelMode.ConversationModel && !CanReuseConversationModel(index))) return false;
            var next = saved.Copy();
            var entry = new MemoryModelCredential { Mode = mode };
            if (mode != MemoryModelMode.Disabled && mode != MemoryModelMode.ConversationModel)
            {
                if (string.IsNullOrWhiteSpace(draft?.Model) || draft.Model.Any(char.IsControl)) return false;
                entry.Model = draft.Model;
            }
            switch (mode)
            {
                case MemoryModelMode.Independent:
                    if (!draft.Ready) return false;
                    entry.Url = draft.Url;
                    entry.Key = draft.Key;
                    break;
                case MemoryModelMode.Provider when reuseIndex >= 0:
                    if (reuseIndex >= MemoryModelCount || index == reuseIndex ||
                        MemoryConnectionMode(reuseIndex) != MemoryModelMode.Independent) return false;
                    var source = MemoryEndpoint(reuseIndex);
                    if (source == null) return false;
                    var reuseName = MemoryModelTitles[reuseIndex] + "连接";
                    var name = reuseName;
                    for (int n = 2; next.Providers.Any(p => p.Name == name); n++) name = reuseName + n;
                    var provider = new MemoryProvider
                    {
                        Id = Guid.NewGuid().ToString("N"), Name = name, Url = source.Url, Key = source.Key
                    };
                    next.Providers = next.Providers.Append(provider).ToArray();
                    next.Entries[reuseIndex] = new MemoryModelCredential
                    {
                        Mode = MemoryModelMode.Provider, Model = source.Model, ProviderId = provider.Id
                    };
                    entry.ProviderId = provider.Id;
                    break;
                case MemoryModelMode.Provider:
                    if (FindMemoryProvider(providerId) == null) return false;
                    entry.ProviderId = providerId;
                    break;
                case MemoryModelMode.Disabled:
                case MemoryModelMode.ConversationConnection:
                case MemoryModelMode.ConversationModel:
                    break;
                default:
                    return false;
            }
            next.Entries[index] = entry;
            return mode == MemoryModelMode.Provider && reuseIndex >= 0
                ? StoreMemoryCredentials(next, index, reuseIndex) : StoreMemoryCredentials(next, index);
        }
    }
}
