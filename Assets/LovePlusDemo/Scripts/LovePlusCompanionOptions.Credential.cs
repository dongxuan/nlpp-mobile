using System;
using UnityEngine;
using ChatApi = LovePlus.Scenario.LovePlusCompanionChat;

namespace LovePlus.Demo
{
    internal sealed partial class LovePlusCompanionOptions
    {
        // Preferences contain only the user's choice and a presence flag.
        // The credential never goes into PlayerPrefs, the journal or a save.
        public bool RememberKey = true;
        internal bool HasSavedKey;
        internal bool CanRemember => writeCredential != null;
        internal bool UnlockFailed => HasSavedKey && string.IsNullOrEmpty(Key);

#if UNITY_ANDROID && !UNITY_EDITOR
        readonly Func<string, string> readCredential = ReadAndroid;
        readonly Action<string, string> writeCredential = WriteAndroid;

        const string Bridge = "dev.loveplus.content.CompanionCredential";

        static string ReadAndroid(string endpoint)
        {
            using var unity = new AndroidJavaClass("com.unity3d.player.UnityPlayer");
            using var activity = unity.GetStatic<AndroidJavaObject>("currentActivity");
            using var bridge = new AndroidJavaClass(Bridge);
            return bridge.CallStatic<string>("read", activity, endpoint);
        }

        static void WriteAndroid(string endpoint, string value)
        {
            using var unity = new AndroidJavaClass("com.unity3d.player.UnityPlayer");
            using var activity = unity.GetStatic<AndroidJavaObject>("currentActivity");
            using var bridge = new AndroidJavaClass(Bridge);
            if (value == null) bridge.CallStatic("clear", activity);
            else bridge.CallStatic("write", activity, endpoint, value);
        }
#else
        // Other platforms remain session-only. Editor smoke tests supply a memory store.
        Func<string, string> readCredential = null;
        Action<string, string> writeCredential = null;
#endif

        internal void RestoreCredential()
        {
            Key = "";
            if (!CanRemember || !RememberKey || !HasSavedKey ||
                !ChatApi.TryEndpoint(Url, out var endpoint)) return;
            try { Key = readCredential(endpoint.AbsoluteUri) ?? ""; }
            catch (Exception) { Key = ""; } // Never log bridge errors or fall back to plaintext.
        }

        // Only called by Save and return. Testing, picking a model and backing
        // out of the form must not replace a working credential.
        internal bool TrySaveCredential(bool remember, string address, string value)
        {
            var persist = CanRemember && remember && !string.IsNullOrWhiteSpace(value);
            try
            {
                if (persist)
                {
                    if (!ChatApi.TryEndpoint(address, out var endpoint)) return false;
                    if (!HasSavedKey || Url != address || Key != value)
                        writeCredential(endpoint.AbsoluteUri, value);
                }
                else if (CanRemember && HasSavedKey)
                    writeCredential(null, null);
            }
            catch (Exception) { return false; }
            HasSavedKey = persist;
            RememberKey = remember;
            Key = value;
            return true;
        }
    }
}
