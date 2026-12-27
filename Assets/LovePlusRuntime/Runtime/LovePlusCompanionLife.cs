using System;
using System.Collections.Generic;
using System.Linq;

namespace LovePlus.Scenario
{
    // Deliberately independent of WEB unread flags and the game's mail slots.
    public sealed class LovePlusCompanionLife
    {
        public const string Memory = "记忆", Promise = "约定", Preference = "偏好", Game = "游戏";
        public sealed class Note
        {
            public string kind, text, date;
            // date is the creation day, never the intended outing. Old notes have no target.
            public string target, id;
            public bool done, tentative, reminded;
            public bool Dated => kind == Promise && !string.IsNullOrEmpty(target);
            public string Display => (Dated ? target : date) + " · " +
                (done ? "已完成 " : tentative ? "商量中 " : "") + kind + " · " + text;
            public static bool ParseDay(string value, out DateTime day) =>
                DateTime.TryParseExact(value, "yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture,
                    System.Globalization.DateTimeStyles.None, out day);
        }

        public List<Note> notes = new List<Note>();
        public List<string> reading = new List<string>();
        public string greetingDay = "", greeting = "";
        public bool unread;
        // Per save/heroine. Missing fields use the new default, explicit false survives reload.
        public bool autonomy = true;
        [Newtonsoft.Json.JsonProperty(NullValueHandling = Newtonsoft.Json.NullValueHandling.Ignore)]
        public LovePlusCompanionSelf self;
        public bool HasUnread(string day) => unread && (greetingDay == day ||
            greeting.Length == 0 && letters.Count > 0 && string.CompareOrdinal(greetingDay, day) < 0);
        public long resetAt, lastContact;
        public string answered, lastWeather, invitation, reason;
        public sealed class Letter
        {
            public string at, text, source;
        }
        public List<Letter> letters = new List<Letter>();
        public void ResetMind(DateTime now)
        {
            resetAt = now.Ticks;
            self = null;
            answered = lastWeather = invitation = reason = null;
            lastContact = 0;
            if (greeting.Length == 0) unread = false;
            letters.Clear();
        }
        public void ForgetSource(string id)
        {
            if (string.IsNullOrEmpty(id)) return;
            self?.Forget(LovePlusCompanionSelf.Source("t", id), this);
            ForgetLetter(id);
        }
        internal void ForgetLetter(string id)
        {
            if (letters.LastOrDefault()?.source == id)
            {
                invitation = reason = null;
                unread = false;
            }
            letters.RemoveAll(l => l.source == id);
        }
        public bool Valid() => (self == null || self.Valid()) && resetAt >= 0 && resetAt <= DateTime.MaxValue.Ticks &&
            lastContact >= 0 && lastContact <= DateTime.MaxValue.Ticks &&
            letters != null && letters.Count <= 8 && letters.All(l => l != null && l.at?.Length == 23 &&
            !string.IsNullOrWhiteSpace(l.text) && l.text.Length <= 240 && (l.source == null || l.source.Length <= 64)) &&
            (answered == null || answered.Length <= 64) && (reason == null || reason.Length <= 100) &&
            (lastWeather == null || lastWeather.Length <= 16) && (invitation == null || invitation.Length <= 12) &&
            notes != null && notes.Count <= 32 && notes.All(n => n != null &&
            (n.kind == Memory || n.kind == Promise || n.kind == Preference || n.kind == Game) &&
            !string.IsNullOrWhiteSpace(n.text) && n.text.Length <= 120 && n.date?.Length == 10 &&
            (string.IsNullOrEmpty(n.target) || n.kind == Promise && Note.ParseDay(n.target, out _)) &&
            (n.id == null || Guid.TryParseExact(n.id, "N", out _)))
            && reading != null && reading.Count <= 16 && reading.All(r => r != null && r.Length <= 180)
            && greetingDay != null && greetingDay.Length <= 10 && greeting != null && greeting.Length <= 240;

        public bool Remember(string kind, string text, string day, string target = null,
            bool tentative = false, Note replace = null)
        {
            text = text?.Trim();
            if (string.IsNullOrEmpty(text) || text.Length > 120 || text.Any(char.IsControl) ||
                (replace == null && notes.Count >= 32) || (replace != null && !notes.Contains(replace)) ||
                notes.Any(n => n != replace && n.kind == kind && n.text == text && (n.target ?? "") == (target ?? ""))) return false;
            var next = new Note { kind = kind, text = text, date = replace?.date ?? day,
                target = target, tentative = tentative, id = replace?.id ?? Guid.NewGuid().ToString("N") };
            var index = notes.IndexOf(replace);
            if (index >= 0) notes[index] = next;
            else notes.Add(next);
            if (Valid()) return true;
            if (index >= 0) notes[index] = replace;
            else notes.RemoveAt(notes.Count - 1);
            return false;
        }

        public static string[] Interests(int girl) => girl switch
        {
            0 => new[] { "网球", "运动", "公园", "甜点", "水族" },
            1 => new[] { "音乐", "书", "演出", "猫", "游戏" },
            _ => new[] { "电影", "咖啡", "动物", "散步", "海" }
        };

        public string Browse(int girl, string day, IEnumerable<string> titles)
        {
            var chosen = reading.LastOrDefault(r => r.StartsWith(day + " ", StringComparison.Ordinal));
            if (chosen != null) return chosen;
            var interests = Interests(girl);
            var title = titles.Where(t => !string.IsNullOrWhiteSpace(t) && t.Length <= 150)
                .Where(t => !reading.Any(r => r.EndsWith(" " + t, StringComparison.Ordinal)))
                .OrderByDescending(t => interests.Count(t.Contains)).FirstOrDefault();
            if (title == null) return null;
            reading.Add(day + " " + title);
            if (reading.Count > 16) reading.RemoveAt(0);
            return reading.Last();
        }

        public void Greet(int girl, string day, string topic)
        {
            if (greetingDay == day || string.IsNullOrWhiteSpace(topic)) return;
            greetingDay = day;
            greeting = topic;
            unread = true;
        }
    }
}
