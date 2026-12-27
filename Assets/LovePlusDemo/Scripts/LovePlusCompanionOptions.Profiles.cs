using System;
using System.Collections.Generic;
using Newtonsoft.Json.Linq;
using UnityEngine;
using Context = LovePlus.Scenario.LovePlusCompanionContext;

namespace LovePlus.Demo
{
    internal sealed partial class LovePlusCompanionOptions
    {
        // Connection and encrypted credential are device-wide. Only non-secret
        // preferences live here. Scene grants are separately bound to room IDs.
        [Serializable]
        internal sealed class Profile
        {
            public string sender;
            public bool enabled, record, online, share, world, personal, greet, tools, recall, ignoreSchedule;
            public int pace, turns, budget;
            public string promptText;
            public bool promptFirst;

            // Only decorate the conversation's system message. No new chat turn or memory source.
            internal void ApplyPrompt(JArray messages, LovePlus.Scenario.LovePlusContextTrace trace = null)
            {
                if (string.IsNullOrWhiteSpace(promptText)) return;
                var system = messages[0];
                var original = (string)system["content"];
                string Wrap(string text) => promptFirst ? promptText + "\n\n" + text : text + "\n\n" + promptText;
                system["content"] = Wrap(original);

                // Reranking can rebuild the system message from the undecorated local result.
                // Run it against that result, then apply once, before the final budget check.
                var prepare = trace?.prepare;
                if (prepare == null) return;
                trace.prepare = async token =>
                {
                    system["content"] = original;
                    await prepare(token);
                    system["content"] = Wrap((string)system["content"]);
                };
            }
        }

        internal readonly HashSet<string> VoiceCalls = new();
        internal readonly HashSet<string> DateChats = new();
        internal bool Enabled = true;
        internal bool IgnoreSchedule;
        internal bool HasProfiles => profiles.Count > 0;
        readonly Dictionary<string, Profile> profiles = new();
        Profile legacy;
        string activeSender;

        Profile Defaults() => new Profile
        {
            enabled = Enabled && (Online || Record), online = Online, record = Record, share = Share,
            personal = Personal, world = World, greet = Greet, tools = Tools, recall = Recall,
            pace = ReplyPace, turns = Turns, budget = BudgetK, ignoreSchedule = IgnoreSchedule
        };

        internal Profile ProfileFor(string sender) =>
            sender != null && profiles.TryGetValue(sender, out var profile) ? profile : legacy ?? Defaults();

        void LoadProfiles()
        {
            legacy = Defaults();
            foreach (var id in PlayerPrefs.GetString(Prefix + "profiles", "").Split('|'))
            {
                if (id.Length != 8 || !LovePlus.Scenario.LovePlusJsonSaveStore.IsStorySlot(id.Substring(0, 6)) ||
                    id[6] != '/' || id[7] < '0' || id[7] > '2') continue;
                try
                {
                    var p = JsonUtility.FromJson<Profile>(PlayerPrefs.GetString(Prefix + "profile." + id));
                    if (p == null || p.sender != id) throw new ArgumentException();
                    p.pace = Mathf.Clamp(p.pace, 0, 2);
                    if (Array.IndexOf(Context.TurnChoices, p.turns) < 0) p.turns = Context.DefaultTurns;
                    if (Array.IndexOf(Context.BudgetChoices, p.budget) < 0) p.budget = Context.DefaultK;
                    profiles[id] = p;
                }
                catch (ArgumentException)
                {
                    // Never fall back to permissive old global settings for a damaged profile.
                    profiles[id] = new Profile { sender = id, pace = 1, turns = Context.DefaultTurns, budget = Context.DefaultK };
                }
            }
        }

        void SaveProfiles()
        {
            foreach (var pair in profiles)
                PlayerPrefs.SetString(Prefix + "profile." + pair.Key, JsonUtility.ToJson(pair.Value));
            PlayerPrefs.SetString(Prefix + "profiles", string.Join("|", profiles.Keys));
        }

        internal void SetProfile(Profile profile)
        {
            legacy ??= Defaults();
            profiles[profile.sender] = profile;
            if (profile.sender == activeSender) Activate(activeSender);
        }

        internal void Activate(string sender)
        {
            if (!HasProfiles) return;
            activeSender = sender;
            var p = ProfileFor(sender);
            Enabled = p.enabled;
            Record = Enabled && p.record;
            Online = Enabled && p.online;
            Share = Record && p.share;
            Personal = Share && p.personal;
            World = Enabled && p.world;
            Greet = Record && Online && p.greet;
            ReplyPace = p.pace;
            Turns = p.turns;
            BudgetK = p.budget;
            Recall = p.recall;
            Tools = p.tools;
            IgnoreSchedule = p.ignoreSchedule;
        }

        internal bool SharedRoom(string id) => Enabled && Record && Share && id != null &&
            (RoomLinks.Contains(id) || VoiceCalls.Contains(id) || AiLplus.Contains(id) || DateChats.Contains(id));
    }
}
