using System;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using LovePlus.Scenario;
using Newtonsoft.Json.Linq;
using UnityEngine;
using UnityEngine.UI;
using Context = LovePlus.Scenario.LovePlusCompanionContext;
using Api = LovePlus.Scenario.LovePlusCompanionChat;
using Journal = LovePlus.Scenario.LovePlusCompanionJournal;
using Persona = LovePlus.Scenario.LovePlusCompanionPersona;

namespace LovePlus.Demo.Editor
{
    public static class LovePlusCompanionSmoke
    {
        const BindingFlags Flags = BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public;
        const string Endpoint = "https://example.invalid/v1";
        static void Require(bool ok, string label)
        {
            if (!ok) throw new InvalidOperationException("Companion: " + label);
        }

        sealed class Stub : HttpMessageHandler
        {
            public HttpStatusCode Code = HttpStatusCode.OK;
            public string Reply = "{\"choices\":[{\"message\":{\"content\":\"收到\"}}],\"usage\":{\"total_tokens\":18,\"prompt_tokens\":13,\"completion_tokens\":5}}";
            public int Calls;
            public bool Valid, Offline, TimeoutFirst;
            public readonly System.Collections.Generic.List<string> Requests = new();
            public JObject Posted;
            protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancel)
            {
                ++Calls;
                Requests.Add(request.Method + " " + request.RequestUri.AbsoluteUri);
                if (TimeoutFirst && Calls == 1) throw new TaskCanceledException();
                if (Offline) throw new HttpRequestException("private transport failure");
                if (request.Method == HttpMethod.Get)
                {
                    Valid = request.RequestUri.AbsoluteUri == Endpoint + "/models" && request.Content == null &&
                        request.Headers.Accept.ToString() == "application/json" &&
                        request.Headers.Authorization?.Scheme == "Bearer" && request.Headers.Authorization.Parameter == "fixture";
                    return new HttpResponseMessage(Code) { Content = new StringContent(Reply) };
                }
                var body = JObject.Parse(await request.Content.ReadAsStringAsync().ConfigureAwait(false));
                Posted = body;
                Valid = request.Method == HttpMethod.Post && request.RequestUri.AbsoluteUri == Endpoint + "/chat/completions" &&
                    request.Headers.Authorization?.Scheme == "Bearer" && (string)body["model"] == "demo" &&
                    !(bool)body["stream"] && body["messages"] is JArray;
                return new HttpResponseMessage(Code) { Content = new StringContent(Reply) };
            }
        }

        static void Credentials()
        {
            var type = typeof(LovePlusCompanionPanel).Assembly.GetType("LovePlus.Demo.LovePlusCompanionOptions", true);
            string bound = null, stored = null;
            bool broken = false;
            int writes = 0;
            Func<string, string> read = url => !broken && url == bound ? stored : throw new InvalidOperationException();
            Action<string, string> write = (url, value) =>
            {
                if (broken) throw new InvalidOperationException();
                writes++;
                bound = url;
                stored = value;
            };
            object Start(string url, bool present)
            {
                var settings = Activator.CreateInstance(type);
                type.GetField("readCredential", Flags).SetValue(settings, read);
                type.GetField("writeCredential", Flags).SetValue(settings, write);
                type.GetField("Online").SetValue(settings, true);
                type.GetField("Url").SetValue(settings, url);
                type.GetField("HasSavedKey", Flags).SetValue(settings, present);
                type.GetMethod("RestoreCredential", Flags).Invoke(settings, null);
                return settings;
            }
            string Key(object o) => (string)type.GetField("Key").GetValue(o);
            bool Save(object o, bool online, bool remember, string value)
            {
                type.GetField("Online").SetValue(o, online);
                return (bool)type.GetMethod("TrySaveCredential", Flags).Invoke(o, new object[] { remember, Endpoint, value });
            }
            var first = Start(Endpoint, false);
            Require(Key(first) == "" && Save(first, true, true, "fixture") && writes == 1, "save device credential");
            var restored = Start(Endpoint, true);
            Require(Key(restored) == "fixture" && Save(restored, true, true, "fixture") && writes == 1, "restart and reuse");
            Require(Key(Start(Endpoint + "/other", true)) == "" && Key(Start("https://other.invalid", true)) == "",
                "credential scoped to exact destination");
            broken = true;
            Require(Key(Start(Endpoint, true)) == "" && !Save(restored, true, true, "replacement") &&
                Key(restored) == "fixture" && !Save(restored, true, false, "fixture"), "no plaintext fallback or false deletion");
            broken = false;
            Require(Save(restored, true, true, "replacement") && Key(Start(Endpoint, true)) == "replacement", "rotation");
            Require(Save(restored, true, false, "replacement") && stored == null && Key(restored) == "replacement" &&
                Key(Start(Endpoint, false)) == "", "session only");
            Require(Save(restored, true, true, "fixture") && Save(restored, false, true, "fixture") &&
                Key(restored) == "fixture" && stored == "fixture", "disabling chat preserves credential");
            type.GetMethod("RestoreCredential", Flags).Invoke(restored, null);
            Require(Key(restored) == "fixture", "credential available with SMS disabled");
            Debug.Log("COMPANION_CREDENTIAL_OK");
            // Round-trip only the non-secret portion. No PlayerPrefs writes in editor tests.
            var prefs = Start(Endpoint, true);
            object Pref(string method, object arg) => type.GetMethod(method, Flags).Invoke(prefs, new[] { arg });
            var source = Pref("ProfileFor", "save01/0");
            var json = JsonUtility.ToJson(source);
            Require(!json.Contains("fixture") && !json.Contains(Endpoint), "profile contains no connection");
            object Profile(string sender, bool enabled)
            {
                var p = JsonUtility.FromJson(json, source.GetType());
                p.GetType().GetField("sender").SetValue(p, sender);
                p.GetType().GetField("enabled").SetValue(p, enabled);
                p.GetType().GetField("pace").SetValue(p, 2);
                return JsonUtility.FromJson(JsonUtility.ToJson(p), source.GetType());
            }
            Pref("SetProfile", Profile("save01/0", false));
            Pref("Activate", "save01/0");
            bool Online() => (bool)type.GetField("Online").GetValue(prefs);
            Require(!Online() && Key(prefs) == "fixture", "master pauses slot without clearing credential");
            Pref("Activate", "save02/0");
            Require(Online() && (int)type.GetField("ReplyPace").GetValue(prefs) == 1, "other slot unaffected");
            Pref("Activate", "save01/1");
            Require(Online(), "other heroine unaffected");
            Pref("Activate", "save01/0");
            Pref("SetProfile", Profile("save01/0", true));
            Require(Online() && (int)type.GetField("ReplyPace").GetValue(prefs) == 2, "active profile resumes");
            Debug.Log("COMPANION_PROFILES_OK");

            const string extra = "自定义第一行\n第二行";
            var profileType = source.GetType();
            string Compose(string sender, bool recall = false)
            {
                var messages = new JArray(new JObject { ["role"] = "system", ["content"] = "内置" },
                    new JObject { ["role"] = "user", ["content"] = "你好" });
                var trace = new LovePlusContextTrace();
                if (recall)
                    typeof(LovePlusContextTrace).GetField("prepare", Flags).SetValue(trace,
                        (Func<CancellationToken, Task>)(_ => {
                            Require((string)messages[0]["content"] == "内置", "recall uses undecorated prompt");
                            messages[0]["content"] = "内置及记忆";
                            return Task.CompletedTask;
                        }));
                profileType.GetMethod("ApplyPrompt", Flags).Invoke(Pref("ProfileFor", sender), new object[] { messages, trace });
                ((Task)typeof(LovePlusContextTrace).GetMethod("Prepare", Flags).Invoke(trace,
                    new object[] { CancellationToken.None })).GetAwaiter().GetResult();
                Require(messages.Count == 2 && (string)messages[1]["content"] == "你好", "prompt is not chat history");
                return (string)messages[0]["content"];
            }
            var edited = Profile("save01/0", true);
            void SavePrompt(string text, bool first)
            {
                profileType.GetField("promptText").SetValue(edited, text);
                profileType.GetField("promptFirst").SetValue(edited, first);
                Pref("SetProfile", JsonUtility.FromJson(JsonUtility.ToJson(edited), profileType));
            }
            SavePrompt(extra, false);
            Require(Compose("save01/0") == "内置\n\n" + extra &&
                Compose("save01/0", true) == "内置及记忆\n\n" + extra, "multiline prompt follows recall");
            Require(Compose("save02/0") == "内置" && Compose("save01/1") == "内置", "no prompt across slots or partners");
            SavePrompt(extra, true);
            Require(Compose("save01/0", true) == extra + "\n\n内置及记忆", "multiline prompt precedes recall");
            SavePrompt(" \n ", true);
            Require(Compose("save01/0") == "内置", "blank prompt has no effect");
            Debug.Log("COMPANION_PROMPT_OK");
        }

        static void Personas(string root)
        {
            var names = new[] { "高岭爱花（高嶺 愛花）", "小早川凛子（小早川 凛子）", "姐崎宁宁（姉ヶ崎 寧々）" };
            var places = new[] { "网球部", "图书委员", "家庭餐厅" };
            var types = new[,] { { 3, 2, 0 }, { 3, 1, 0 }, { 2, 1, 0 } };
            var labels = new[] { "开朗主动", "知性强势", "温柔文静", "冷静文静" };
            var variants = new System.Collections.Generic.HashSet<string>();
            var history = new Journal.History();
            history.events.Add("一起去过书店");
            history.turns.Add(new Journal.Turn { sent = "先前的私信", received = "私密回复", personal = true });
            for (int girl = 0; girl < 3; girl++)
            {
                string Prompt(int? type, bool share, bool expanded = false) =>
                    (string)Api.Compose(girl, "心情平稳", "今天有点累。", history, share, true, expanded, type)[0]["content"];
                var baseline = Prompt(null, false);
                Require(baseline.Contains("NEW LOVE PLUS+") && baseline.Contains(names[girl]) &&
                    baseline.Contains("十羽野高中") && baseline.Contains(places[girl]) && baseline.Contains("【称呼】") &&
                    names.Count(baseline.Contains) == 1 && places.Count(baseline.Contains) == 1, "identity and shared setting");
                foreach (int? unknown in new int?[] { null, -1, girl + 1, 4 })
                    Require(Prompt(unknown, true, true) == baseline, "no fabricated personality");
                for (int variant = 0; variant < 3; variant++)
                {
                    int raw = types[girl, variant];
                    var style = LovePlusCompanionPersona.Style(girl, raw);
                    Require(style != null && style.StartsWith(labels[raw], StringComparison.Ordinal) && variants.Add(style),
                        "distinct native personality");
                    var full = Prompt(raw, true);
                    Require(full.Contains(style) && full.Contains("心情平稳") && full.Contains("一起去过书店") &&
                        Prompt(raw, true, true).Contains(style), "personality with or without tools");
                    Require(Prompt(raw, false) == baseline && !baseline.Contains("心情平稳") && !baseline.Contains("书店") &&
                        Api.Compose(girl, "心情平稳", "今天有点累。", history, false, true, false, raw).Count == 2,
                        "world permission cannot unlock private state");
                }
            }
            Debug.Log("COMPANION_PERSONAS_OK variants=" + variants.Count);
            PersonaChannels();
            PersonaContact();
            PersonaMood(root);
            ImpressionProtocol();
        }

        static void PersonaChannels()
        {
            var at = new DateTime(2026, 12, 21, 18, 0, 0);
            var cards = new System.Collections.Generic.List<string>();
            int checkedTypes = 0;
            for (int girl = 0; girl < 3; ++girl)
            {
                var state = new AI.LovePlusAiTurnState { Interaction = "单向视频", PhoneContext = new[] { "答应明晚才给照片" } };
                var call = new AI.LovePlusAiContext(girl, 0, "恋人", null, stateProvider: () => state);
                var types = Enumerable.Range(0, 4).Where(t => t != girl + 1).ToArray();
                foreach (var type in types)
                {
                    var close = new Persona.Bond(girl, type, 255, 100000);
                    var distant = new Persona.Bond(girl, type, 0, 0);
                    var core = Persona.Portrait(girl, type);
                    var sms = Persona.Prompt(girl, type);
                    var alp = Persona.Spoken(girl, close.Type, close.Tone, true);
                    state.Bond = close;
                    state.Interaction = "单向视频";
                    state.VoiceOnly = false;
                    var video = call.Prompt(at);
                    state.VoiceOnly = true;
                    state.Interaction = "语音电话";
                    var voice = call.Prompt(at);
                    state.VoiceOnly = false;
                    state.Interaction = "约会途中";
                    state.Bond = distant;
                    var date = call.Prompt(at);
                    foreach (var prompt in new[] { sms, video, voice, date, alp })
                    {
                        Require(prompt.StartsWith(core, StringComparison.Ordinal) &&
                            prompt.IndexOf(core, StringComparison.Ordinal) == prompt.LastIndexOf(core, StringComparison.Ordinal) &&
                            types.Count(t => prompt.Contains(Persona.Style(girl, t))) == 1, "one active personality per channel");
                        Require(!prompt.Contains("打卤面") && !prompt.Contains("native_personality"), "no sample event or raw score");
                    }
                    Require(video.StartsWith(alp, StringComparison.Ordinal) && video.Contains("单向视频") && video.Contains("答应明晚才给照片") &&
                        !voice.StartsWith(alp, StringComparison.Ordinal) && voice.Contains("语音电话") && !voice.Contains("【称呼】") &&
                        date.Contains("约会途中") && date.Contains(distant.Tone) && !date.Contains(close.Tone) &&
                        close.Feeling == 4 && distant.Feeling == 0 && close.Familiarity > distant.Familiarity,
                        "same character across channels with distinct presence and relationship state");
                    checkedTypes++;
                }
                state.Bond = new Persona.Bond(girl, girl + 1, 255, null);
                Require(state.Bond.Value.Tone == null && !call.Prompt(at).Contains("现在的表达倾向"),
                    "missing live personality never reuses a previous one");
                var title = new AI.LovePlusAiContext(girl, null, "独立房间", null).Prompt(at);
                Require(title.Contains(Persona.Portrait(girl, null)) && !title.Contains("答应明晚才给照片") &&
                    !title.Contains("相处分寸") && !title.Contains("【称呼】"), "title keeps independent context");
                cards.Add("## " + Persona.Identity(girl) + "\n\n" + Persona.Prompt(girl, null).Replace("\n", "\n\n") +
                    "\n\n### 存档性格（每次最多使用一项）\n\n" +
                    string.Join("\n\n", types.Select(t => "- " + Persona.Style(girl, t))));
            }
            if (Environment.GetCommandLineArgs().Contains("-personaPreview"))
                File.WriteAllText("Builds/tmp/companion-personas.md", "# AI 陪伴 2.0 · 人格重构\n\n" +
                    "以下是 L TALK 实际使用的基础提示词和各自可用的性格段。角色状态、经历、个人补充和场景规则按每次请求另行组装。\n\n" +
                    string.Join("\n\n", cards));
            Debug.Log("COMPANION_PERSONA_CHANNELS_OK variants=" + checkedTypes + " channels=5");
        }

        static void PersonaContact()
        {
            var greetings = new System.Collections.Generic.HashSet<string>();
            var concerns = new System.Collections.Generic.HashSet<string>();
            for (int girl = 0; girl < 3; ++girl)
            {
                var w = new LovePlusCompanionWorld { girl = girl, now = new DateTime(2026,12,21,15,0,0), weather = "雪", intimacy = 15 };
                var h = new Journal.History();
                w.Daily(h.life, true);
                var first = h.life.greeting;
                w.weather = "雨";
                w.Daily(h.life, true);
                Require(greetings.Add(first) && h.life.greeting == first && first.Contains("雪"), "one distinct daily greeting");
                h = new Journal.History();
                var turn = new Journal.Turn { id = "tired", expanded = true, world = true, personal = true,
                    sent = "我今天好累", received = "嗯", repliedAt = "2026-12-21 13:00:00.000" };
                h.turns.Add(turn);
                var pending = new Journal.Pending();
                string ContextFor(bool share) => new LovePlusCompanionTools(w, h, pending, "你好", true, share, 40, true).Context(true);
                var reaction = ContextFor(true).Split('\n').Single(s => s.StartsWith("最近相处留下的感受"));
                Require(concerns.Add(reaction) && !ContextFor(false).Contains(reaction), "subjective reaction with separate consent");
                turn.sent = "昨天没去，对不起";
                Require(new LovePlusCompanionMind(w, h, 40, true).joy == 0, "an apology alone does not imply joy");
                bool Visit() => new LovePlusCompanionMind(w, h, 40, true).Visit(_ => 31, false);
                turn.sent = "我今天想一个人待一会儿";
                Require(!Visit() && h.life.letters.Count == 0, "space suppresses proactive contact");
                turn.sent = new[] { "我今天不想一个人待着", "别让我一个人待着", "我不想独处" }[girl];
                Require(Visit() && !Visit() && h.life.letters.Count == 1 && h.life.Valid(), "negation and contact cooldown");
            }
            Debug.Log("COMPANION_PERSONA_CONTACT_OK");
        }

        static void PersonaMood(string root)
        {
            var at = new DateTime(2026, 12, 21, 15, 0, 0);
            var world = new LovePlusCompanionWorld { now = at, intimacy = 15 };
            var history = new Journal.History();
            history.life.autonomy = true;
            var room = new LovePlus.AI.LovePlusAiHeroineMemory();
            LovePlusCompanionMind Think(int limit = 40) => new LovePlusCompanionMind(world, history, limit, true, room);
            Journal.Turn Message(string id, string sent, DateTime time, string impression = null) =>
                new Journal.Turn { id = id, sent = sent, received = "嗯",
                    personal = true, expanded = true, world = true, impression = impression,
                    repliedAt = time.ToString("yyyy-MM-dd HH:mm:ss.fff", System.Globalization.CultureInfo.InvariantCulture) };

            var baseline = Think();
            history.turns.Add(Message("illness", "我妈发烧了，不过我没事", at));
            var family = Think();
            Require(family.familyConcern > baseline.familyConcern && family.concern == baseline.concern &&
                family.joy == baseline.joy && family.energy == baseline.energy && family.confidence == baseline.confidence &&
                family.anticipation == baseline.anticipation && family.shy == baseline.shy && family.missing == baseline.missing,
                "legacy family illness affects family concern only");
            foreach (var sent in new[] { "我没有发烧", "要是我发烧了怎么办" })
            {
                history.turns[0].sent = sent;
                var mind = Think();
                Require(mind.concern == baseline.concern && mind.familyConcern == baseline.familyConcern,
                    "negated or hypothetical illness leaves concern unchanged");
            }
            history.turns[0].sent = "我发烧了";
            var illness = Think();
            Require(illness.concern > baseline.concern && illness.familyConcern == baseline.familyConcern,
                "legacy player illness affects player concern");
            history.turns.Clear();

            var journal = new Journal(Path.Combine(root, "PersonaMood"));
            const string slot = "save01";
            var before = Journal.Fingerprint("before missed message");
            var after = Journal.Fingerprint("after missed message");
            Require(journal.AddTurn(slot, 0, before, Message("earlier", "你好", at.AddMinutes(-1), "none")),
                "seed the earlier save snapshot");
            var sms = Message("missed-sms", "有件事想说", at, "missed");
            var pending = new Journal.Pending();
            pending.Stage(sms);
            journal.Advance(slot, 0, before, after, pending);
            history = journal.Read(slot, 0, after);
            var smsOnly = Think();
            Require(smsOnly.confidence < baseline.confidence, "saved SMS impression lowers confidence");
            world.girl = 1;
            Require(Think().confidence != smsOnly.confidence, "same missed promise has distinct heroine reactions");
            world.girl = 0;

            var call = new LovePlus.AI.LovePlusAiFloor { id = "missed-call", channel = "视频", atTicks = at.Ticks,
                sent = "还有一件事", received = "嗯", impression = "missed" };
            room.floors.Add(call);
            Require(Think().confidence < smsOnly.confidence && Think(0).confidence == baseline.confidence,
                "video and SMS contribute separately and zero history disables both");
            call.channel = "通信";
            Require(Think().confidence == smsOnly.confidence, "title communication leaves save mood unchanged");
            call.channel = "视频";

            world.now = at.AddDays(1);
            var nextDay = Think();
            var sorry = Message("apology", "昨天那件事我想说清楚", world.now, "sorry");
            history.turns.Add(sorry);
            var repaired = Think();
            Require(nextDay.confidence < baseline.confidence && repaired.confidence > nextDay.confidence &&
                repaired.confidence < baseline.confidence, "next-day apology softens both missed promises");
            history.turns.Remove(sorry);
            history.life.ResetMind(world.now);
            Require(Think().confidence == baseline.confidence, "reset clears both scene impressions");

            world.now = at.AddDays(8);
            history = journal.Read(slot, 0, after);
            history.turns.Add(sorry);
            Require(Think().confidence == baseline.confidence, "missed promises and apology expire");
            world.now = at.AddDays(1);
            history.turns.Remove(sorry);
            room.floors.Remove(call);
            var remaining = Think();
            Require(remaining.confidence > nextDay.confidence && remaining.confidence < baseline.confidence,
                "deleting video removes its impression and preserves the SMS impression");
            history = journal.Read(slot, 0, before);
            Require(Think().confidence == baseline.confidence, "rollback excludes the newer SMS impression");
            journal.ForgetTurn(slot, 0, after, sms.id);
            history = journal.Read(slot, 0, after);
            Require(Think().confidence == baseline.confidence, "deleting SMS clears the remaining impression");
            Debug.Log("COMPANION_PERSONA_MOOD_OK");
        }

        static void ImpressionProtocol()
        {
            var sms = new JObject { ["sms"] = "慢慢说\n我在听", ["impression"] = "family, family" };
            Require(LovePlusCompanionImpression.TrySms(sms.ToString(), out var body, out var tags) &&
                body == "慢慢说\n我在听" && tags == "family", "only speech enters a bubble");
            sms["impression"] = "warm,change_save";
            Require(LovePlusCompanionImpression.TrySms(sms.ToString(), out body, out tags) &&
                tags == null && !body.Contains("change_save"), "untrusted event rejected");
            Require(!LovePlusCompanionImpression.TrySms("{\"sms\":\"嗯\",\"impression\":", out _, out _) &&
                !LovePlusCompanionImpression.TrySms("你好\nimpression: warm", out _, out _) &&
                LovePlusCompanionImpression.TrySms("早点休息呀", out body, out tags) && tags == null, "malformed envelope and plain text");
            Require(LovePlusCompanionImpression.Resolve("我妈发烧了，不过我没事", "worry") == "family" &&
                LovePlusCompanionImpression.Resolve("我没有发烧", "worry") == "none" &&
                LovePlusCompanionImpression.Resolve("我发烧了", "none") == "none", "subject and explicit none");
            Require(LovePlusCompanionImpression.Resolve("对不起，这两次我都没去。下回你还愿意跟我见面吗？", null) == "sorry" &&
                LovePlusCompanionImpression.Resolve("你有空吗? 我妈发烧了，我没事。", null) == "family" &&
                LovePlusCompanionImpression.Resolve("我发烧了？", null) == "none" &&
                LovePlusCompanionImpression.Resolve("如果我放了你鸽子，你会生气吗？", null) == "none" &&
                LovePlusCompanionImpression.Resolve("我说过「对不起」吗？", null) == "none", "plain replies preserve statements before and after questions");
            var sample = typeof(LovePlusCompanionPanel).GetMethod("SampleRequest", BindingFlags.Static | BindingFlags.NonPublic);
            for (int i = 0; i < 3; i++)
                for (int j = 0; j < 3; j++)
                {
                    var wire = (JArray)sample.Invoke(null, new object[] { i, j });
                    var header = LovePlusCompanionImpression.SmsHeader;
                    Require(((string)wire.Last["content"]).StartsWith(header, StringComparison.Ordinal) == (j == 2) &&
                        !wire.Take(wire.Count - 1).Any(m => ((string)m["content"]).Contains(header)) &&
                        (j != 2 || (string)wire.Last["content"] == header + "对不起，这两次我都没去。下回你还愿意跟我见面吗？"),
                        "only the live SMS with plain history receives a format reminder");
                    Require(Context.Turns(wire) == (j == 2 ? 2 : 0) &&
                        ((string)wire[0]["content"]).Contains(LovePlusCompanionImpression.SmsRule.Trim()) &&
                        (j != 2 || ((string)wire[0]["content"]).Contains("反复落空")), "isolated synthetic request");
                }
            var at = new DateTime(2026, 12, 21, 16, 0, 0);
            var w = new LovePlusCompanionWorld { now = at, girl = 1, intimacy = 15 };
            var h = new Journal.History();
            void Add(string signal, int hours) => h.Append(new Journal.Turn { sent = "和你说一件事", received = "嗯",
                id = Guid.NewGuid().ToString("N"), impression = signal, expanded = true, world = true,
                repliedAt = at.AddHours(hours).ToString("yyyy-MM-dd HH:mm:ss.fff", System.Globalization.CultureInfo.InvariantCulture) });
            LovePlusCompanionMind Think() => new LovePlusCompanionMind(w,h,200,true);
            Add("missed",-48); Add("missed",-24); Add("sorry",-4);
            var noWorld = Api.Compose(1, "", "还好吗", h, true, false, true, structuredSms: true);
            var noPermission = Api.Compose(1, "", "还好吗", h, true, true, true);
            Require((string)noWorld.Last["content"] == "还好吗" && (string)noPermission.Last["content"] == "还好吗",
                "unstructured and unshared messages carry no channel reminder");
            var before = Think();
            Add("sorry",-2);
            Require(Think().confidence == before.confidence && before.ApologyHeard && before.Repeated &&
                before.ReplyTempo > 1 && !before.Visit(_ => 31, false), "repeated apology is not follow-through");
            h.events.Add("2026-12-21 15:00 和你完成了一次约会");
            Require(Think().confidence > before.confidence && !Think().Hesitant, "actual later date helps repair");
            h = new Journal.History();
            Add("family",-3);
            Require(Think().PerformanceHint("后来呢", "none") == LovePlus.AI.LovePlusAiMoodState.Worried &&
                Think().ReplyTempo < 1 && Think().Visit(_ => 31,false) && h.life.reason == "牵挂他的亲友", "correct family follow-up");
            Add("family_ok",-2);
            Require(Think().familyConcern == 0, "concern resolves for the right person");
            h.life.autonomy = false;
            Require(Think().turns.Count == 0 && !new LovePlusCompanionTools(w,h,new Journal.Pending(),"你好",true,true,40)
                .Context(false).Contains("impression"), "no classifier after opt-out");
            Debug.Log("COMPANION_IMPRESSION_OK");
        }

        static void Transport()
        {
            Require(!Api.TryEndpoint("http://example.invalid", out _) &&
                !Api.TryEndpoint(Endpoint + "?key=x", out _) &&
                !Api.TryEndpoint("https://a:b@example.invalid", out _), "endpoint validation");
            var data = new Journal.History();
            data.events.Add("约会记录");
            for (var i = 0; i < 4; i++)
                data.turns.Add(new Journal.Turn { sent = "消息" + i, received = "回复" });
            var request = Api.Compose(0, "状态", "你好", data, false);
            Require(request.Count == 10 && !request.ToString().Contains("约会记录") && request.ToString().Contains("消息0"),
                "default outbound context");
            Require(Api.Compose(0, "状态", "你好", data, true).ToString().Contains("约会记录"), "opt-in");
            Api.Result Run(Stub stub) => Api.SendAsync(Endpoint + "/chat/completions", "demo", "fixture",
                request, CancellationToken.None, stub).GetAwaiter().GetResult();
            var ok = new Stub();
            var result = Run(ok);
            Require(ok.Valid && ok.Calls == 1 && result.Text == "收到" && result.Tokens == 18 && result.InputTokens == 13 && result.OutputTokens == 5, "mock transport");
            foreach (var code in new[] { 302, 401, 402, 429, 500, 200 })
            {
                var bad = new Stub { Code = (HttpStatusCode)code, Reply = "private body" };
                var error = Run(bad);
                Require(!string.IsNullOrEmpty(error.Error) && !error.Error.Contains("private") && bad.Calls == 1, "safe error " + code);
            }
            var offline = Run(new Stub { Offline = true });
            Require(offline.Error.Contains("网络") && !offline.Error.Contains("private"), "offline");
            Api.Result List(string address, Stub stub, bool cancel = false) =>
                Api.ListModelsAsync(address, "fixture", new CancellationToken(cancel), stub).GetAwaiter().GetResult();
            foreach (var suffix in new[] { "", "/", "/chat/completions", "/chat/completions/" })
            {
                var stub = new Stub { Reply = "{\"data\":[{\"id\":\"vendor/B\"},{\"id\":\"A\"},{\"id\":\" A \"}," +
                    "null,{},42,{\"id\":1},{\"id\":\"\"},{\"id\":\"bad\\nid\"}]}" };
                var found = List(Endpoint + suffix, stub);
                Require(stub.Valid && stub.Calls == 1 && found.Models.SequenceEqual(new[] { "A", "vendor/B" }),
                    "model path, GET without chat payload, unique ids");
            }
            var unused = new Stub();
            Require(List(Endpoint + "?key=x", unused).Error != null && List(Endpoint, unused, true).Error != null &&
                unused.Calls == 0, "invalid and cancelled discovery");
            foreach (var code in new[] { 302, 401, 404, 405, 429, 500, 200 })
            {
                var failure = List(Endpoint, new Stub { Code = (HttpStatusCode)code, Reply = "private body" });
                Require(failure.Models == null && !string.IsNullOrEmpty(failure.Error) &&
                    !failure.Error.Contains("private"), "safe discovery error " + code);
            }
            Require(List(Endpoint, new Stub { Reply = "{\"data\":[]}" }).Error.Contains("手动") &&
                List(Endpoint, new Stub { Reply = "{}" }).Error.Contains("手动"), "fallback to manual id");
            Debug.Log("COMPANION_MODEL_LIST_OK");
            var facts = new[] { "2026-10-01 09:00 和你约会去过公园、书店", "2026-10-02 10:00 和你约会去过车站",
                "2026-10-03 12:00 和你完成了一次见面", "2026-10-04 13:00 和你约会去过餐厅" };
            Require(Api.Recall(facts, "书店那次").SequenceEqual(facts) &&
                Api.Recall(facts, "2026-10-01").First() == facts[0] &&
                Api.Recall(facts, "刚才呢").SequenceEqual(facts), "bounded recall");
            Debug.Log("COMPANION_TRANSPORT_OK");
        }

        const string ModelsFixture = @"{""data"":[{""id"":""test-model"",""context_window"":1048576,
            ""effort"":{""supported_levels"":[""high"",""max"",""unknown""]},""extra"":""private body""}]}";

        static void Discovery(string root)
        {
            const string deep = "https://api.deepseek.com";
            Api.Result List(string address, Stub stub, CancellationToken token = default) =>
                Api.ListModelsAsync(address, "fixture", token, stub).GetAwaiter().GetResult();
            var transport = new Stub { TimeoutFirst = true, Reply = ModelsFixture };
            var result = List(deep + "/v1/chat/completions", transport);
            Require(transport.Requests.SequenceEqual(new[] { "GET " + deep + "/models", "GET " + deep + "/v1/models" }) &&
                result.ListDiagnostic.Contains("超时") && result.ListDiagnostic.Contains("HTTP 200") &&
                !result.ListDiagnostic.Contains("fixture") && !result.ListDiagnostic.Contains("private"), "DeepSeek discovery retry");
            var info = result.Details["test-model"];
            Require(info.ContextWindow == 1048576 && info.Efforts.SequenceEqual(new[] { "high", "max" }), "model capabilities");
            foreach (var address in new[] { deep + "/custom", deep + ":8443/v1", deep + ".example.invalid/v1", Endpoint })
            {
                var offline = new Stub { Offline = true };
                var error = List(address, offline);
                Require(offline.Calls == 2 && offline.Requests.All(x => x == "GET " + address + "/models") &&
                    !error.ListDiagnostic.Contains(address) && !error.ListDiagnostic.Contains("private"), "keep gateway origin and path");
            }
            foreach (int code in new[] { 302, 400, 401, 403, 404, 405, 429, 500, 503 })
            {
                var stub = new Stub { Code = (HttpStatusCode)code };
                var failure = List(deep, stub);
                Require(stub.Calls == (code is 404 or 405 or 500 or 503 ? 2 : 1) &&
                    failure.ListDiagnostic.Contains("HTTP " + code), "retry policy " + code);
            }
            var cancelled = new Stub { TimeoutFirst = true };
            using var source = new CancellationTokenSource();
            Api.ListModelsAsync(deep, "fixture", source.Token, cancelled,
                phase => { if (phase.Contains("重试")) source.Cancel(); }).GetAwaiter().GetResult();
            Require(cancelled.Calls == 1, "cancel before retry");
            var path = Path.Combine(root, "model-cache.json");
            new Api.ModelCache(path).Remember(deep, "fixture", result);
            string stored = File.ReadAllText(path);
            Require(!stored.Contains("fixture") && !stored.Contains("private") && !stored.Contains(deep), "minimal model cache");
            var cache = new Api.ModelCache(path);
            Require(cache.Find(deep, "other") == null && cache.Find(Endpoint, "fixture") == null &&
                cache.Find(deep, "fixture").Details["test-model"].ContextWindow == 1048576, "cache survives restart, isolates provider and key");
            File.WriteAllText(path, "broken");
            Require(new Api.ModelCache(path).Find(deep, "fixture") == null, "ignore broken cache");
            Debug.Log("COMPANION_DISCOVERY_OK");
        }

        static void ProtocolText()
        {
            const string markup = "<｜｜DSML｜｜calls>\n<｜｜DSML｜｜invoke name=\"suggest_promise\">\n" +
                "<｜｜DSML｜｜parameter name=\"date\" string=\"true\">2026-12-25</｜｜DSML｜｜parameter>\n" +
                "<｜｜DSML｜｜parameter name=\"content\" string=\"true\">一起看灯饰</｜｜DSML｜｜parameter>\n" +
                "</｜｜DSML｜｜invoke>\n</｜｜DSML｜｜calls>";
            var history = new Journal.History();
            const string question = "圣诞节去吃炸鸡，怎么样？";
            var plan = new LovePlusCompanionTools(new LovePlusCompanionWorld { now = new DateTime(2026, 12, 20) },
                history, new Journal.Pending(), question, false, true);
            var request = Api.Compose(0, "", question, history, true);
            Require(!plan.Schema().ToString().Contains("suggest_promise") &&
                !plan.TryFollowUp(request, Calls(Function("p", "suggest_promise", "{\"text\":\"吃炸鸡\"}")), out _) &&
                plan.PromiseDraft == null, "a question is not a promise");
            Api.Result Reply(string text, bool tools)
            {
                var stub = new Stub { Reply = new JObject { ["choices"] = new JArray(new JObject {
                    ["message"] = Api.Message("assistant", text) }) }.ToString() };
                var value = Api.SendAsync(Endpoint, "demo", "fixture", request, CancellationToken.None, stub,
                    tools: tools ? plan.Schema() : null).GetAwaiter().GetResult();
                Require(stub.Calls == 1 && value.Calls == null, "plain content never runs tools or retries");
                return value;
            }
            foreach (var body in new[] { markup, markup.Replace('｜','|'), markup.Replace("｜｜","｜").Replace("calls","function_calls"),
                markup.Replace("｜｜"," | | "), "<||DSML||invoke name=\"suggest_promise\">secret", "<｜｜DSML｜｜para",
                "<tool_call>secret</tool_call>", "{\"name\":\"suggest_promise\",\"arguments\":{}}" })
            {
                var result = Reply(body, true);
                Require(result.Text == null && result.Error == Api.UnreadableReply, "protocol-only response");
            }
            Require(Reply("好呀！" + markup + "想吃什么？", false).Text == "好呀！想吃什么？" &&
                Reply("好呀！\n" + markup.Substring(0, 90), true).Text == "好呀！" &&
                Reply("2 < 3，今天聊聊 DS 吧。", false).Text == "2 < 3，今天聊聊 DS 吧。", "mixed and ordinary text");
            history.turns.Add(new Journal.Turn { id = "bad", sent = question, received = markup });
            history.turns.Add(new Journal.Turn { id = "mixed", sent = "下雪啦", received = markup + "一起看雪吧。" });
            var replay = Api.Compose(0, "", "灯饰", history, true, true, true);
            Require(history.turns[0].Reply == "" && history.turns[0].received == markup &&
                !JObject.FromObject(history.turns[0]).ContainsKey("Reply") &&
                replay.Count == 4 && (string)replay[2]["content"] == "一起看雪吧。" &&
                !replay.ToString().Contains("DSML") && !replay.ToString().Contains("2026-12-25"),
                "legacy turns sanitized without rewriting stored data");
            Debug.Log("COMPANION_PROTOCOL_TEXT_OK");
        }

        static void LongConversation(string root)
        {
            var h = new Journal.History();
            for (int i = 0; i < 260; i++)
                h.turns.Add(new Journal.Turn { id = i.ToString(), sent = "消息" + i, received = "收到" });
            h.turns[0].sent = "第一次学做打卤面";
            h.turns[0].expanded = true;
            h.turns[1].sent = "打卤面的地图信息";
            h.turns[1].world = true;
            var normal = Api.Compose(0, "", "你好", h, true, true, true);
            Require(Context.Turns(normal) == 200 && (string)normal[1]["content"] == "消息60" &&
                (string)normal[399]["content"] == "消息259", "recent 200 ordered");
            Require(Api.Compose(0, "", "你好", h, true, true, true, turns: 0).Count == 2 &&
                Api.Compose(0, "", "你好", h, true, true, true, turns: 3).Count == 8 &&
                Api.Compose(0, "", "你好", h, true, true, true, turns: int.MaxValue, budgetK: 1024).Count == 522,
                "zero, three and budget only");
            const string query = "还记得打卤面吗";
            var trace = new LovePlusContextTrace();
            var recalled = Api.Compose(0, "", query, h, true, false, true, trace: trace);
            Require(trace.ordered.Count == 200 && LovePlusContextTrace.Label(trace, "0") == "原文已传" &&
                LovePlusContextTrace.Label(trace, "1") == "未进入上下文" &&
                LovePlusContextTrace.Label(trace, "259") == "原文已传", "floor trace of actual recall");
            Require(Context.Turns(recalled) == 200 && ((string)recalled[1]["content"]).Contains("早前对话") &&
                !recalled.ToString().Contains("地图信息") && !Api.Compose(0, "", query, h, true, false, false).ToString().Contains("早前对话") &&
                !Api.Compose(0, "", query, h, true, true, true, recall: false).ToString().Contains("早前对话"), "recall permissions");
            var longText = new string('面', 1100);
            foreach (var turn in h.turns) turn.received = longText;
            trace = new LovePlusContextTrace();
            var bounded = Api.Compose(0, "", query, h, true, true, true, budgetK: 16, trace: trace);
            int before = Context.Turns(bounded);
            Require(before > 2 && before < 20 && Context.Fit(bounded, null, 16, false, trace), "long replies bounded");
            bounded.Add(new JObject { ["role"] = "assistant", ["tool_calls"] = new JArray() });
            bounded.Add(Api.Message("tool", longText + longText));
            var firstId = trace.ordered.First();
            Require(Context.Fit(bounded, null, 16, false, trace) && Context.Turns(bounded) < before &&
                trace.ordered.Count == Context.Turns(bounded) && !trace.ordered.Contains(firstId) &&
                LovePlusContextTrace.Label(trace, firstId).Contains("仅首次请求已传") &&
                (string)bounded[bounded.Count - 3]["content"] == query && (string)bounded.Last["role"] == "tool" &&
                Context.Estimate(bounded, null) <= 13952, "trim intact pairs after tool call");
            Require(!Context.Fit(new JArray(Api.Message("system", new string('测', 12000)), Api.Message("user", "你好")),
                null, 16, false), "oversized fixed context");
            const string slot = "save02";
            string a = Journal.Fingerprint("legacy"), b = Journal.Fingerprint("next");
            var journal = new Journal(root);
            var dir = Path.Combine(root, "LovePlusCompanion", "v1", slot);
            Directory.CreateDirectory(dir);
            var legacy = new Journal.History { key = a };
            legacy.turns.Add(new Journal.Turn { id = "old", sent = "你好", received = "你好", repliedAt = "then" });
            File.WriteAllText(Path.Combine(dir, "0-" + a + ".json"), JObject.FromObject(legacy).ToString());
            var pending = new Journal.Pending();
            for (int i = 0; i < 400; i++) pending.Stage(new Journal.Turn { id = i.ToString(), sent = "对话" + i, received = longText });
            for (int i = 0; i < 80; i++) pending.Stage("经历" + i);
            journal.Advance(slot, 0, a, b, pending);
            var read = journal.Read(slot, 0, b);
            Require(read.turns.Count == 401 && read.events.Count == 80 && read.turns[0].id == "old" &&
                read.turns.Last().sent == "对话399" && Directory.GetFiles(dir, "*.page").Length == 3 &&
                journal.Read(slot, 0, a).turns.Count == 1, "legacy migration, >1MB, rollback");
            journal = new Journal(root);
            Require(!journal.AddTurn(slot, 0, b, read.turns[1]), "dedup archived");
            journal.MarkSeen(slot, 0, b, new[] { "old" }, "now");
            Require(journal.Read(slot, 0, b).turns[0].seenAt == "now" && journal.Read(slot, 0, a).turns[0].seenAt == null,
                "seen only in active snapshot");
            journal.ForgetTurn(slot, 0, b, "old");
            journal.ForgetTurn(slot, 0, b, "399");
            Require(journal.Read(slot, 0, a).turns.Count == 0 && journal.Read(slot, 0, b).turns.Count == 399 &&
                Directory.GetFiles(dir, "*.page").Length == 3, "delete archived and latest, prune stale pages");
            var c = Journal.Fingerprint("latest");
            journal.Advance(slot, 0, b, c, new Journal.Pending());
            journal.ForgetTurn(slot, 0, c, "10");
            Require(journal.Read(slot, 0, c).turns.Count == 398 && journal.Read(slot, 0, b).turns.Count == 398 &&
                Directory.GetFiles(dir, "*.page").Length == 3, "shared pages survive save and rollback deletion");
            var saved = journal.Read(slot, 0, c);
            Require(saved.turns.Last().floor == 400 && saved.context == null, "legacy floors renumbered");
            saved.turns[0].repliedAt = "2026-12-19 12:30:00.000";
            var receipt = new LovePlusContextTrace();
            LovePlusCompanionMemory.Digest(saved.turns.Take(1), receipt).ToArray();
            string source = saved.turns[0].id;
            Require(LovePlusContextTrace.Label(receipt, source).Contains("只传摘要 · 2026年12月19日摘要"), "digest source");
            journal.AddTurn(slot, 0, c, new Journal.Turn { id = "new", sent = "你好", received = "好", trace = receipt });
            var copy = journal.Read(slot, 0, c);
            Require(copy.turns.Last().floor == 402 && copy.context.current == "new" &&
                copy.context.summaries.ContainsKey(source), "restore persisted receipt and stable floor");
            journal.AddTurn(slot, 0, c, new Journal.Turn { id = "next", sent = "再见", received = "嗯", trace = new LovePlusContextTrace() });
            Require(LovePlusContextTrace.Label(journal.Read(slot, 0, c).context, source).Contains("曾归入"), "digest membership lost");
            journal.ForgetTurn(slot, 0, c, source);
            Require(!journal.Read(slot, 0, c).context.archived.ContainsKey(source), "forgotten source retained");
            journal.Clear(slot);
            Debug.Log("COMPANION_LONG_CONTEXT_OK");
        }

        static void RoomLink(string root)
        {
            var journal = new Journal(Path.Combine(root, "linked"));
            const string slot = "save02";
            var key = Journal.Fingerprint("linked-a");
            var next = Journal.Fingerprint("linked-b");
            var type = typeof(LovePlusCompanionPanel).Assembly.GetType("LovePlus.Demo.LovePlusCompanionOptions", true);
            var link = type.Assembly.GetType("LovePlus.Demo.LovePlusAiRoomLink", true);
            var options = Activator.CreateInstance(type);
            void Set(string field, object value) => type.GetField(field, Flags).SetValue(options, value);
            var grants = (System.Collections.Generic.HashSet<string>)type.GetField("RoomLinks", Flags).GetValue(options);
            Set("Record", true); Set("Share", true); Set("Online", true);
            Set("Model", "demo"); Set("Url", Endpoint + "/chat/completions"); Set("Key", "fixture");
            const BindingFlags methods = BindingFlags.Static | BindingFlags.NonPublic;
            object Open(int girl = 1, string file = slot) => link.GetMethod("Open", methods).Invoke(null,
                new object[] { options, journal, file, key, 1, girl, null });
            LovePlus.AI.LovePlusAiHeroineMemory Calls() =>
                (LovePlus.AI.LovePlusAiHeroineMemory)link.GetMethod("ForPhone", methods).Invoke(null,
                    new object[] { options, journal, slot, 1, journal.Read(slot, 1, key) });
            JArray Call(object instance, LovePlusContextTrace trace) => (JArray)link.GetMethod("Messages", Flags)
                .Invoke(instance, new object[] { "提示", "然后呢", DateTime.Now, trace });
            var id = journal.EnsureRoomId(slot, 1, key);
            Require(Open() == null && Calls() == null, "link requires separate permission");
            var modelGrants = (System.Collections.Generic.HashSet<string>)type.GetField("RoomModels", Flags).GetValue(options);
            object Title(int girl = 1) => link.GetMethod("TitleModel", methods).Invoke(null,
                new object[] { options, journal, slot, key, 1, girl });
            Require(Title() == null, "standalone defaults to offline");
            modelGrants.Add(id);
            Require(Title() is LovePlusAiSettings && Title(0) == null && Open() == null && Calls() == null,
                "model only, no shared history or other heroine");
            modelGrants.Clear();
            grants.Add(id);
            Require(Title() == null, "call grant never authorizes title");
            grants.Clear();
            var lovePlus = (System.Collections.Generic.HashSet<string>)type.GetField("AiLplus", Flags).GetValue(options);
            var dates = (System.Collections.Generic.HashSet<string>)type.GetField("DateChats", Flags).GetValue(options);
            Set("Online", false);
            lovePlus.Add(id);
            Require(Open() != null && !dates.Contains(id) && !grants.Contains(id), "LOVE PLUS independent of SMS, calls and dates");
            lovePlus.Clear();
            dates.Add(id);
            Require(Open() != null && !lovePlus.Contains(id), "independent date grant");
            Set("Enabled", false);
            Require(Open() == null, "paused room cannot send");
            Set("Enabled", true); Set("Online", true);
            dates.Clear();
            grants.Add(id);
            var bootstrap = typeof(LovePlusDemoBootstrap);
            string Busy(int label) => (string)bootstrap.GetMethod("CallUnavailable", methods).Invoke(null, new object[] { label });
            foreach (var label in new[] { -1, 25, 29, 30, 32, 33, 34, 36, 37, 38, 39, 40, 46 })
                Require(Busy(label) != null, "unavailable " + label);
            foreach (var label in new[] { 31, 35, 43, 48 })
                Require(Busy(label) == null, "available " + label);
            journal.Advance(slot, 1, key, next, null);
            key = next;
            Require(Open(2) == null && Open(file: "save03") == null, "wrong heroine or save slot");
            journal.AddTurn(slot, 1, key, new Journal.Turn { id = "1", sent = "想看双马尾", received = "好呀" });
            journal.AddTurn(slot, 1, key, new Journal.Turn { id = "2", sent = "private-world", received = "嗯", world = true });
            var room = Open();
            T Get<T>(string field) => (T)link.GetField(field, Flags).GetValue(room);
            var settings = Get<LovePlusAiSettings>("Settings");
            Require(settings.mode == "live" && settings.chat.base_url == Endpoint && settings.chat.model == "demo" &&
                settings.chat.api_key == "fixture" && !settings.speech.enabled, "room endpoint and speech isolation");
            RoomServiceBinding(root, room, settings);
            var facts = Call(room, new LovePlusContextTrace()).ToString();
            Require(facts.Contains("双马尾") && !facts.Contains("private-world"), "granted SMS only");
            var profile = Get<object>("Profile");
            var prompt = profile.GetType().GetField("promptText");
            prompt.SetValue(profile, "通话补充");
            Require(((string)Call(room, new LovePlusContextTrace())[0]["content"]).EndsWith("\n\n通话补充"),
                "room link decorates the final system message");
            prompt.SetValue(profile, null);
            var memory = Get<LovePlus.AI.LovePlusAiMemoryStore>("Memory");
            Require(Path.GetFileName(memory.FilePath).StartsWith("calls-"), "do not adopt old linked title history");
            memory.RecordTurn(1, "好看", "谢谢", null, "happy", channel: "视频");
            memory.UpdateAppearanceMemory(1, (1, 1), null, "便服", "便服 / 双马尾");
            var sms = Api.Compose(1, "", "嗯", journal.Read(slot, 1, key), true, room: Calls());
            Require(sms.ToString().Contains("好看") && !sms[0].ToString().Contains("双马尾") && sms[0].ToString().Contains("happy") &&
                !File.ReadAllText(memory.FilePath).Contains("fixture"), "room to phone without credential");
            Set("Turns", 0);
            room = Open();
            Require(Context.Turns(Call(room, new LovePlusContextTrace())) == 0 && Calls() == null, "no conversation history");
            Set("Turns", 200);
            Set("Share", false);
            Require(Open() == null && Calls() == null, "revoke sharing");
            Set("Share", true);
            journal.BackupSlot(slot, 1, key);
            Require(journal.HasBackup(slot, 1, key) && !journal.HasBackup("save03", 1, key) &&
                !journal.HasBackup(slot, 0, key), "local backup isolation");
            journal.ClearSlot(slot);
            journal.RestoreSlot(slot, 1, key);
            var copy = journal.Read(slot, 1, key);
            Require(copy.turns.Count == 2 && copy.roomId != id && Open() == null &&
                File.Exists(journal.RoomFile(slot, 1, copy.roomId)), "restored data requires new grant");
            journal.Detach(slot);
            Require(!journal.HasBackup(slot, 1, key), "import detaches manual backup");
            Require(Open() == null && Calls() == null && !File.Exists(memory.FilePath), "replacement detaches linked room");
            Debug.Log("COMPANION_ROOM_LINK_OK");

            key = Journal.Fingerprint("full-history");
            grants.Add(journal.EnsureRoomId(slot, 1, key));
            var batch = new Journal.Pending();
            var at = new DateTime(2026,12,21,18,10,0);
            string Stamp(DateTime d) => d.ToString("yyyy-MM-dd HH:mm:ss.fff", System.Globalization.CultureInfo.InvariantCulture);
            for (int i = 0; i < 135; i++)
                batch.Stage(new Journal.Turn { id = "msg"+i, sent = "短信正文"+i, received = new string('雪', 156)+"末尾"+i,
                    sentAt = new[] { Stamp(at.AddMinutes(i-133)) } });
            journal.Advance(slot, 1, key, key, batch);
            Set("BudgetK",128);
            room = Open();
            memory = Get<LovePlus.AI.LovePlusAiMemoryStore>("Memory");
            var channels = new[] { "视频", "语音", "约会", "爱相随" };
            string answer = new string('好', 125) + "我现在就去吃饭，今天吃打卤面。";
            for (int i = 0; i < 20; ++i)
                memory.RecordTurn(1, new string('啊',65)+"催吃饭"+i, i == 0 ? "（点头）" + answer : "答复"+i,
                    null, "happy", channel: channels[i % 4], at: at.AddSeconds(10 + i * 10));
            room = Open(); // Simulate hanging up and redialling from disk.
            var receipt = new LovePlusContextTrace();
            var body = Call(room, receipt);
            var first = Calls().floors[0];
            var back = Api.Compose(1, "", "然后呢", journal.Read(slot, 1, key), true, budgetK:128, room: Calls());
            Require(Context.Turns(body) == 155 && Context.Estimate(body, null) < 115200 &&
                body.Skip(1).Select(x => (string)x["content"]).SequenceEqual(back.Skip(1).Select(x => (string)x["content"])) &&
                body.Any(m => (string)m["content"] == answer) && body.ToString().Contains("末尾0") &&
                ((string)body[269]["content"]).Contains("18:10 视频") && ((string)body[279]["content"]).Contains("18:11 短信") &&
                receipt.ordered.Count == 155 && receipt.ordered.Distinct().Count() == 155 &&
                LovePlusContextTrace.Label(receipt, first.id) == "原文已传", "full shared history, order, old SMS page and long reply");
            var toolReceipt = new LovePlusContextTrace();
            var snapshot = journal.Read(slot, 1, key);
            var savedCalls = Calls();
            var world = new LovePlusCompanionWorld { girl = 1, now = at.AddMinutes(5) };
            var lookup = new LovePlusCompanionTools(world, snapshot, new Journal.Pending(),
                "打卤面", true, true, 200, true, toolReceipt, savedCalls);
            Require(savedCalls.recent_topics.Count == 0 && lookup.TryFollowUp(new JArray(),
                LovePlusCompanionSmoke.Calls(Function("q","search_memory","{\"keyword\":\"打卤面\"}")), out var answerBody) &&
                answerBody.ToString().Contains(answer) && LovePlusContextTrace.Label(toolReceipt, first.id).Contains("原文已传"),
                "search tool can return a full uncut video floor");
            Set("BudgetK",16);
            var tight = Call(room, new LovePlusContextTrace());
            Require(Context.Turns(tight) < 155 && Context.Estimate(tight, null) <= 13952 &&
                tight.Any(m => (string)m["content"] == "答复19") && ((string)tight.Last["content"]) == "然后呢",
                "budget trims old pairs before current input");
            Set("Turns",3);
            Require(Context.Turns(Call(room, new LovePlusContextTrace())) == 3, "one combined count");
            Set("Turns",200); Set("BudgetK",128);
            Require(Get<LovePlus.AI.LovePlusAiMemoryStore>("Memory").DeleteFloor(1, first.id) &&
                !Call(room, new LovePlusContextTrace()).ToString().Contains(answer) && Calls().floors.Count == 19, "forgotten across channels");
            Debug.Log("COMPANION_SHARED_HISTORY_OK floors=155 channels=5");

            const string summaryFact = "一起在图书馆查过星图";
            var summaryMode = type.GetNestedType("MemoryModelMode", BindingFlags.NonPublic);
            var conversationModel = Convert.ToInt32(Enum.Parse(summaryMode, "ConversationModel"));
            var summaryPref = (string)type.GetMethod("MemoryModelPref", methods).Invoke(null, new object[] { 0 });
            Func<string, int> mode = pref => pref == summaryPref + "mode" ? conversationModel : 0;
            Func<string, string> preference = _ => "";
            Set("memoryModelCredentials", type.GetMethod("DecodeMemoryCredentials", Flags)
                .Invoke(options, new object[] { null, mode, preference }));
            Set("Personal", true);
            Set("Turns", 1);
            var access = type.Assembly.GetType("LovePlus.Demo.LovePlusMemoryAccess", true);
            var endpoints = (LovePlusMemoryEndpoint[])access.GetMethod("Endpoints", methods)
                .Invoke(null, new[] { options });
            Require(endpoints[0]?.Ready == true, "room summary fixture endpoint");
            endpoints[0].TestTransport = (path, _, token) => {
                token.ThrowIfCancellationRequested();
                Require(path == "/chat/completions", "room summary fixture path");
                return Task.FromResult(new JObject {
                    ["choices"] = new JArray(new JObject { ["message"] = new JObject {
                        ["content"] = new JObject { ["facts"] = summaryFact, ["feeling"] = "开心",
                            ["plans"] = "回去画星座", ["emotion"] = 66 }.ToString()
                    } })
                });
            };
            var index = new LovePlusLongMemory(memory.FilePath + ".memory", endpoints);
            index.Config.Enabled = true;
            index.Config.Interval = 2;
            index.Config.Permission = LovePlusLongMemory.Grant(endpoints);
            index.SaveSettings();
            snapshot = journal.Read(slot, 1, key);
            var view = (LovePlusLongMemory.View)access.GetMethod("Inspect", methods)
                .Invoke(null, new object[] { index, snapshot, Calls(), false, true });
            Require(index.Step(view, 1, at.AddHours(1), () => true, CancellationToken.None)
                .GetAwaiter().GetResult(), "room summary saved");

            var roomId = snapshot.roomId;
            var voice = (System.Collections.Generic.HashSet<string>)type.GetField("VoiceCalls", Flags).GetValue(options);
            var channelGrants = new[] { grants, voice, lovePlus, dates };
            foreach (var grant in channelGrants)
            {
                foreach (var other in channelGrants) other.Remove(roomId);
                grant.Add(roomId);
                room = Open();
                Require(room != null, "room opens for granted channel");
                var summaryTrace = new LovePlusContextTrace();
                var messages = Call(room, summaryTrace);
                Require((string)messages[0]["role"] == "system" &&
                    ((string)messages[0]["content"]).Contains(summaryFact) &&
                    summaryTrace.summaries.Count == 2, "shared summary reaches room system message");
            }
            Set("Personal", false);
            Require(!Call(room, new LovePlusContextTrace()).ToString().Contains(summaryFact),
                "room system message excludes summary without personal context");
            Set("Personal", true);
            Set("Share", false);
            Require(Open() == null && Calls() == null, "room summary blocked after revoking sharing");
            try
            {
                Call(room, new LovePlusContextTrace());
                throw new Exception("Revoked room retained access to shared summary");
            }
            catch (TargetInvocationException e) when (e.InnerException is InvalidOperationException) { }
            Debug.Log("COMPANION_ROOM_SUMMARY_OK");
        }

        static void RoomServiceBinding(string root, object room, LovePlusAiSettings callSettings)
        {
            var previous = Environment.GetEnvironmentVariable("LOVEPLUS_AI_CONFIG");
            var go = new GameObject("Isolated room services");
            go.SetActive(false);
            try
            {
                var path = Path.Combine(root, "invalid-room.json");
                File.WriteAllText(path, "{");
                Environment.SetEnvironmentVariable("LOVEPLUS_AI_CONFIG", path);
                var owner = new LovePlusPersistentSession(new LovePlusJsonSaveStore(Path.Combine(root, "RoomSaves")), "save02");
                owner.StartNewGame();
                var host = go.AddComponent<LovePlusDemoBootstrap>();
                var type = host.GetType();
                void Set(string name, object value) => type.GetField(name, Flags).SetValue(host, value);
                object Get(string name) => type.GetField(name, Flags).GetValue(host);
                void Bind() => type.GetMethod("BindAiRoomServices", Flags).Invoke(host, null);
                Set("aiSnapshot", LovePlusSaveCodec.Restore(LovePlusSaveCodec.Capture(
                    owner.Progression, owner.ScenarioState, owner.Revision, storyMode: owner.StoryMode)));
                Set("aiRoomLink", room);
                Bind();
                Require(ReferenceEquals(Get("aiSettings"), callSettings) && Get("aiStandaloneSettings") == null &&
                    Get("aiDiagnostics") == null && Get("aiStartupConfigWarning") == null, "call bypasses title config and diagnostics");

                Set("aiRoomLink", null);
                Bind();
                Require((bool)Get("aiHasPrivateConfig") && ((LovePlusAiSettings)Get("aiSettings")).mode == "offline" &&
                    ((LovePlusAiDiagnostics)Get("aiDiagnostics")).Text.Contains("config_invalid_json"),
                    "broken title config stays private and reports the offline fallback");
            }
            finally
            {
                Environment.SetEnvironmentVariable("LOVEPLUS_AI_CONFIG", previous);
                UnityEngine.Object.DestroyImmediate(go);
            }
        }

        static void Storage(string root)
        {
            var journal = new Journal(root);
            var a = Journal.Fingerprint("A");
            var b = Journal.Fingerprint("B");
            var turn = new Journal.Turn { id = "one", sent = "你好", received = "收到" };
            Require(journal.AddTurn("save01", 0, a, turn) && !journal.AddTurn("save01", 0, a, turn), "dedup");
            Require(journal.Read("save02", 0, a).turns.Count == 0 && journal.Read("save01", 2, a).turns.Count == 0, "isolation");
            var first = new Journal.Pending();
            first.Stage("约会结束");
            journal.Advance("save01", 0, a, b, first);
            Require(journal.Read("save01", 0, a).events.Count == 0 && journal.Read("save01", 0, b).events.Count == 1, "rollback");
            var c = Journal.Fingerprint("C");
            var second = new Journal.Pending();
            second.Stage("第二次约会");
            journal.Advance("save01", 0, b, c, second);
            journal.ForgetEvent("save01", 0, c, "约会结束");
            Require(journal.Read("save01", 0, b).events.Count == 0 &&
                journal.Read("save01", 0, c).events.SequenceEqual(new[] { "第二次约会" }), "forget across snapshots");
            journal.Detach("save01");
            Require(journal.Read("save01", 0, b).turns.Count == 0, "reimport");

            var path = Path.Combine(root, "LovePlusSaves");
            var store = new LovePlusJsonSaveStore(path);
            var written = 0;
            var loaded = 0;
            Action<LovePlusPersistentSession,string,bool> observer = (_, __, load) =>
            {
                if (load) loaded++; else written++;
            };
            typeof(LovePlusJsonSaveStore).GetField("SessionBoundary", Flags).SetValue(store, observer);
            var owner = new LovePlusPersistentSession(store, "save01");
            owner.StartNewGame();
            string Identity() => (string)owner.GetType().GetProperty("LocalContentId", Flags).GetValue(owner);
            owner.Save();
            var primary = Path.Combine(path, "save01.json");
            var json = File.ReadAllText(primary);
            Require(!json.Contains("localContentId") && Identity() == Journal.Fingerprint(json), "primary identity");
            owner.Save();
            File.WriteAllText(primary, "{");
            Require(owner.TryLoad() && Identity() == Journal.Fingerprint(json) && loaded == 1 && written == 2, "actual fallback");
            Debug.Log("COMPANION_STORAGE_OK");
        }

        static JObject Function(string id, string name, string args) => new JObject
        {
            ["id"] = id, ["type"] = "function",
            ["function"] = new JObject { ["name"] = name, ["arguments"] = args }
        };

        static JObject Calls(params JObject[] calls) => new JObject
            { ["role"] = "assistant", ["content"] = null, ["tool_calls"] = new JArray(calls) };

        static void OutingConversation()
        {
            const string provider = "https://api.deepseek.com/v1";
            const string request = "那个天象馆的优惠券，你有想法了吗？";
            var day = new DateTime(2026, 12, 20, 15, 30, 0);
            var w = new LovePlusCompanionWorld { now = day, reserve = true };
            for (int i = 0; i < 8; i++)
                w.days.Add(new LovePlusCompanionWorld.Day { date = day.Date.AddDays(i), bands = 60 });
            w.places.Add(new LovePlusCompanionWorld.Place { name = "天象馆", spot = 101, accessible = true });
            w.places.Add(new LovePlusCompanionWorld.Place { name = "书店", spot = 102, accessible = true });
            w.stories.Add("天象馆 · 持券可以入场");
            Require(w.Relevant("23号").Single().date == day.Date.AddDays(3) && !w.Relevant("28日").Any() &&
                w.Relevant("2026-12-21").Single().date.Day == 21, "specific dates never silently shift");
            var ideas = w.Ideas("明天下午去天象馆");
            Require(ideas.Count == 1 && ideas[0].when.Day == 21 && ideas[0].when.Hour >= 12 &&
                ideas[0].when.Hour < 18 && ideas[0].spot == 101, "honor time and destination");
            w.booking = "2026-12-23 09:00 山上动物园";
            w.days[3].appointment = w.booking;
            var h = new Journal.History();
            foreach (var line in new[] { "天象馆进不去就散步", "天象馆的私人记录", "晚饭", "饺子", "打卤面" })
                h.turns.Add(new Journal.Turn { sent = line, received = "嗯", personal = true,
                    sentAt = new[] { "2026-12-20 14:47:00.000" }, expanded = line.Contains("私人") });
            var pending = new Journal.Pending();
            var plan = new LovePlusCompanionTools(w, h, pending, request, true, true);
            var prompt = plan.Context(true);
            Require(prompt.Contains(w.booking) && prompt.Contains(w.stories[0]) && !plan.Ideas.Any(i => i.route == "date"),
                "booking and source visible before tool selection");
            var original = Api.Compose(0, "", request, h, true, true, true, 3, plan.Topic, turns: 3);
            Require(original.Count == 8 && original.ToString().Contains("14:47") &&
                original.ToString().Contains("天象馆的私人记录") && !original.ToString().Contains("晚饭"), "return to topic within budget");
            var revoked = Api.Compose(0, "", request, h, true, true, false, 3, plan.Topic);
            Require(!revoked.ToString().Contains("私人记录"), "no recall across grants");
            var publicPlan = new LovePlusCompanionTools(w, h, pending, request, true, false);
            var check = Function("a", "check_plans", "{}");
            var draft = Function("b", "suggest_promise", "{\"text\":\"明天下午一起散步\"}");
            var calls = Calls(check, draft);
            calls["reasoning_content"] = "opaque-test-data";
            Require(!publicPlan.TryFollowUp(original, calls, out _) && !publicPlan.Schema().ToString().Contains("check_plans"),
                "no plans tool without grant");
            Require(plan.TryFollowUp(original, calls, out var next) && next.ToString().Contains(w.booking) &&
                plan.PromiseDraft == "明天下午一起散步" && h.life.notes.Count == 0 && !next.ToString().Contains("opaque-test-data"),
                "read-only plans and private continuation");
            Require(!plan.TryFollowUp(original, Calls(draft, Function("c", "suggest_promise", "{\"text\":\"重复\"}")), out _) &&
                !plan.TryFollowUp(original, Calls(Function("c", "suggest_promise", "{\"text\":\" \"}")), out _),
                "reject duplicate or empty promises");
            var stub = new Stub();
            Api.SendAsync(provider, "demo", "fixture", next, CancellationToken.None, stub, effort: "max").GetAwaiter().GetResult();
            Require((string)stub.Posted["reasoning_effort"] == "max" && (string)stub.Posted["thinking"]["type"] == "enabled" &&
                stub.Posted.ToString().Contains("opaque-test-data") && !next.ToString().Contains("opaque-test-data"),
                "provider-specific second request only");
            Require(Api.Payload(Endpoint, "demo", original, null, "")["reasoning_effort"] == null &&
                (string)Api.Payload(Endpoint, "demo", original, null, "medium")["reasoning_effort"] == "medium" &&
                Api.Payload(Endpoint, "demo", original, null, "low")["thinking"] == null, "provider defaults and compatible effort");
            Debug.Log("COMPANION_OUTING_CHAT_OK");
        }

        static void MindAndMemory(string root)
        {
            var at = new DateTime(2026, 12, 21, 10, 0, 0);
            var w = new LovePlusCompanionWorld { now = at.AddMinutes(40), intimacy = 14, games = true, outfit = "长发" };
            w.belongings.Add(42, "星星发夹");
            w.gifts.Add("2026-12-19 星星发夹");
            w.presents.Add("手表");
            var h = new Journal.History();
            Journal.Turn Add(string sent, string reply, DateTime time)
            {
                var stamp = time.ToString("yyyy-MM-dd HH:mm:ss.fff", System.Globalization.CultureInfo.InvariantCulture);
                var t = new Journal.Turn { id = Guid.NewGuid().ToString("N"), sent = sent, received = reply,
                    expanded = true, world = true, personal = true, repliedAt = stamp, sentAt = new[] { stamp } };
                h.turns.Add(t);
                return t;
            }
            LovePlusCompanionMind Think() => new LovePlusCompanionMind(w, h, 200, true);
            var pending = new Journal.Pending();
            var gift = Add("我想要手表，约会时你穿可爱的衣服，戴星星发夹，头发扎起来好吗？", "我想想看", at.AddHours(-2));
            var task = Add("想你啦", "那我下课再找你。", at);
            Add("好呀", "嗯", at.AddMinutes(1));
            Require(h.life.autonomy, "new history plans by default");
            h.life.autonomy = false;
            var plan = new LovePlusCompanionTools(w,h,pending,"你收到什么礼物？",true,true,200,true);
            Require(!plan.Schema().ToString().Contains("get_gifts") && !Think().Visit(_ => 31,false), "explicit opt-out disables private tools and visits");
            h.life.autonomy = true;
            var mind = Think();
            Require(mind.look.style == 1 && mind.look.hair == 1 && mind.look.accessory == 42 &&
                mind.thoughts.Any(s => s.Contains("手表")) && mind.shy > .35, "owned accessory, gift intention and emotion");
            Require(!mind.Visit(_ => 30,false) && !mind.Visit(_ => 25,false) && !mind.Visit(_ => 31,true), "quiet in class, sleep or pending reply");
            int Class(DateTime t) => t < at.AddMinutes(35) ? 30 : 31;
            Require(mind.Visit(Class,false) && h.life.answered == task.id && h.life.letters.Count == 1 &&
                h.life.letters[0].source == task.id && h.life.Valid(), "promised class follow-up survives acknowledgement");
            h.life.unread = false;
            Require(!Think().Visit(Class,false), "cannot repeat by reopening");
            var own = new LovePlusCompanionTools(w,h,pending,"礼物",true,true,200,true);
            Require(own.TryFollowUp(new JArray(), Calls(Function("w","get_wardrobe","{}"), Function("g","get_gifts","{}"),
                Function("p","get_private_plans","{}")),out var follow) && follow.ToString().Contains("星星发夹") &&
                follow.ToString().Contains("长发") && follow.ToString().Contains("手表"), "private tools");
            var no = new LovePlusCompanionTools(w,h,pending,"礼物",true,false,200,true);
            Require(!no.TryFollowUp(new JArray(),Calls(Function("g","get_gifts","{}")),out _) &&
                !no.Context(true).Contains("手表"), "revoked personal grant");
            Require(!new LovePlusCompanionTools(w,h,pending,"礼物",true,true,200,false).Schema().ToString().Contains("search_memory"),
                "no old messages tool if recall disabled");
            var j = new Journal(Path.Combine(root, "Mind"));
            var key = Journal.Fingerprint("mind");
            pending.StageLife(h.life);
            foreach (var t in h.turns) pending.Stage(t);
            j.Advance("save01",0,null,key,pending);
            var copy = j.Read("save01",0,key);
            var otherLife = j.Read("save01",1,key).life;
            Require(copy.life.letters.Count == 1 && otherLife.autonomy && otherLife.letters.Count == 0 &&
                !new LovePlusCompanionMind(w,copy,200,true).Visit(Class,false), "scope and reload");
            otherLife.autonomy = false;
            j.SaveLife("save01",1,key,otherLife);
            var nextKey = Journal.Fingerprint("disabled");
            j.Advance("save01",1,key,nextKey,new Journal.Pending());
            Require(!j.Read("save01",1,nextKey).life.autonomy, "disabled even with no other history");
            j.ForgetTurn("save01",0,key,task.id);
            j.ForgetTurn("save01",0,key,gift.id);
            copy = j.Read("save01",0,key);
            Require(copy.life.letters.Count == 0 && new LovePlusCompanionMind(w,copy,200,true).look.style == -1, "forget source");
            w.now = at.AddDays(1);
            h.events.Add("2026-12-21 15:00 和你约会去过书店");
            Require(Think().look.style == -1 && !Think().thoughts.Any(s => s.Contains("下课")) && Think().shy < mind.shy, "expiry, date and decay");
            Add("我们一起玩五子棋吧", "好呀", w.now.AddHours(-2));
            Require(Think().Visit(_ => 31,false) && h.life.invitation == "game", "game suggestion without launching");
            h.life.ResetMind(w.now);
            Require(Think().turns.Count == 0 && h.life.letters.Count == 0 && h.life.invitation == null, "reset");
            w.now = w.now.AddDays(1);
            Add("我喜欢吃炸鸡", "我记得了", w.now.AddHours(-2));
            Add("今天不想吃蛋糕", "知道啦", w.now.AddHours(-1));
            Require(LovePlusCompanionMemory.Rank(Think().turns,2,"去快餐店吗",null,w.now).Single() == 0 &&
                !LovePlusCompanionMemory.Rank(Think().turns,2,"吃蛋糕",null,w.now.AddDays(1)).Any() &&
                LovePlusCompanionMemory.Digest(Think().turns).Single().Contains("快餐"), "semantic anchor, transient preference and digest");
            var a = LovePlusLoverAppearanceState.CreateNew();
            a.EnsureInitializedForFashion(0,0);
            a.hair_213 = 0;
            Require(LovePlusLoverDateHair.Resolve(0, a.hair_210, 0, 0, 0, a, _ => 0, 1) ==
                LovePlusLoverDateHair.Selector(0,a.hair_210,0), "native hair request wins");
            LovePlusLoverDateClothing.Result Dress(int nativeRequest, int hint)
            {
                var owner = a.Copy();
                owner.preference_264 = (sbyte)nativeRequest;
                return LovePlusLoverDateClothing.Resolve(0, 12, 0, 180, false, owner,
                    _ => false, _ => 0, null, 3, hint);
            }
            Require(Dress(0, 2).Selectors.SequenceEqual(Dress(0, -1).Selectors), "explicit native style takes priority");
            Require(Enumerable.Range(0,3).Select(i => Dress(-1,i).BodyStyle).Distinct().Count() > 1, "ordinary outfit responds to the suggestion");
            Add("我一直喜欢奶油", "好", w.now.AddMinutes(-50));
            Add("我现在不吃奶油了", "记住了", w.now.AddMinutes(-40));
            Require(LovePlusCompanionMemory.Rank(Think().turns,4,"奶油",null,w.now).SequenceEqual(new[] { 3 }),
                "current preference takes priority");
            Require(!LovePlusCompanionMemory.Rank(Think().turns,3,"奶油",null,w.now).Contains(2),
                "correction in recent history overrides earlier preference");
            Add("以后早上联系我吧", "好呀", w.now.AddMinutes(-30));
            Require(Think().Preferences == "早上", "explicit preference outranks inferred hour");
            Add("以后改到晚上聊吧", "嗯", w.now.AddMinutes(-24));
            Require(Think().Preferences == "晚上", "correct contact hour");
            Add("不想见你了", "怎么啦", w.now.AddMinutes(-20));
            double upset = Think().confidence;
            Add("对不起，误会了", "没事啦", w.now.AddMinutes(-15));
            Require(upset < 0 && Think().confidence > upset, "apology softens worry");
            Add("今天想静静", "好的", w.now.AddMinutes(-10));
            w.now = w.now.Date.AddHours(19);
            Require(!Think().Visit(_ => 31,false), "explicit quiet");
            Add("可以发消息了", "那我明早再找你", w.now);
            w.now = w.now.Date.AddDays(1).AddHours(8);
            Require(Think().Visit(_ => 31,false), "promise outranks usual hour");
            w.now = w.now.AddDays(2);
            Require(h.life.HasUnread(w.Date) && !Think().Visit(_ => 31,false), "unread still visible, no nagging");
            h.turns.Last().insight = true;
            h.life.autonomy = false;
            Require(!Api.Compose(0,"","早呀",h,true,true,true).ToString().Contains("明早再找你"), "no replay after disabling private plans");
            Debug.Log("COMPANION_MIND_MEMORY_OK");
        }

        static void DateEvidence(string root)
        {
            var w = new LovePlusCompanionWorld { now = new DateTime(2026, 12, 20, 16, 0, 0), reserve = true };
            for (var i = 0; i < 8; i++)
                w.days.Add(new LovePlusCompanionWorld.Day { date = w.now.Date.AddDays(i), bands = 60, calendar = "休息日" });
            w.days[5].calendar = "休息日 圣诞节";
            w.days[4].programmes.Add("冬日音乐会");
            w.stories.Add("报道 圣诞夜将有音乐会");
            w.places.Add(new LovePlusCompanionWorld.Place { name = "电影院", spot = 3, accessible = true });
            var data = new Journal.History();
            var pending = new Journal.Pending();
            LovePlusCompanionTools Tools(string line, bool share = true) =>
                new LovePlusCompanionTools(w, data, pending, line, share, true);
            var lights = Tools("圣诞节有什么灯饰呀？");
            Require(lights.Context(true).Contains("2026-12-25 日历与已公布节目（灯饰）未查到") &&
                lights.MeetingContext().Contains("不能确认举办") &&
                !LovePlusCompanionMemory.Anchors("圣诞节").Intersect(LovePlusCompanionMemory.Anchors("看灯饰")).Any() &&
                w.Ideas("去看灯饰", "2026-12-25").Count == 0, "no invented festival or venue");
            var args = Calls(Function("a", "check_activities", "{\"date\":\"2026-12-24\",\"keyword\":\"音乐会\"}"));
            Require(lights.TryFollowUp(new JArray(), args, out var answer) && answer.ToString().Contains("2026-12-24 冬日音乐会") &&
                !w.Activities("圣诞节", "音乐会").Contains("冬日音乐会") &&
                !w.Activities("圣诞夜", "音乐会").Contains("2026-12-25"), "announced programme only on its date");
            Require(!Tools("活动", false).TryFollowUp(new JArray(), args, out _) &&
                !lights.TryFollowUp(new JArray(), Calls(Function("a", "check_activities", "{\"date\":\"2026-12-32\"}")), out _) &&
                !lights.TryFollowUp(new JArray(), Calls(Function("a", "check_activities", "{\"force\":true}")), out _) &&
                w.Activities("", "音乐会", "2027-02-01").Contains("没有可核实"), "activity grant and date bounds");
            const string target = "2026-12-25";
            const string note = "去看灯饰，吃汉堡";
            Require(data.life.Remember("约定", note, w.Date, target), "combined promise");
            Require(w.PlansFor(data.life, data.events).Single().Details.Contains("还没在当天日历") &&
                !w.PlansFor(data.life, data.events).Single().note.tentative, "real promise, unknown event");
            w.days[5].programmes.Add("冬日灯饰展");
            Require(w.PlansFor(data.life, data.events).Single().Details.Contains("当天节目表 · 冬日灯饰展"), "dated listing");
            w.days[5].programmes.Clear();
            w.now = new DateTime(2026,12,25,17,15,0);
            const string stop = "2026-12-25 16:00 和你约会去过快餐";
            const string paid = "2026-12-25 16:00 约会时点了鸡肉汉堡";
            data.events.Add(stop);
            data.events.Add("2026-12-25 09:00 约会时点了蛋糕");
            data.events.Add("2026-12-25 19:00 和你约会去过电影院");
            data.events.Add(paid);
            var plan = w.PlansFor(data.life, data.events).Single();
            Require(plan.visit.EndsWith("鸡肉汉堡") && plan.outstanding == "灯饰" && !plan.note.done &&
                Tools("昨天的约定").Context(true).Contains("尚待确认 · 灯饰") &&
                Tools("刚才的约会").MeetingContext().Contains("约会时点了鸡肉汉堡"), "shared evidence without completion");
            bool Visit() => new LovePlusCompanionMind(w, data, 64, true).Visit(_ => 31, false);
            Require(Visit() && !Visit() && data.life.letters.Count == 1, "one date follow-up");
            var text = data.life.letters.Single().text;
            Require(text.Contains("鸡肉汉堡") && text.Contains("灯饰") && !text.Contains("蛋糕") &&
                !text.Contains("没看") && !text.Contains("好吃") && !text.Contains("电影院"), "only what happened on that date");
            pending.StageLife(data.life);
            pending.Stage(stop);
            pending.Stage(paid);
            var journal = new Journal(Path.Combine(root, "AfterDate"));
            var key = Journal.Fingerprint("after");
            journal.Advance("save01", 0, null, key, pending);
            var loaded = journal.Read("save01", 0, key);
            Require(loaded.life.letters.Single().text == text && !new LovePlusCompanionMind(w, loaded, 64, true)
                .Visit(_ => 31, false), "stable after reload");
            journal.Advance("save02", 0, null, key, pending);
            journal.ForgetNote("save02", 0, key, data.life.notes[0]);
            Require(!journal.Read("save02", 0, key).life.letters.Any() &&
                journal.Read("save01", 0, key).life.letters.Count == 1, "forget wish and letter only in this slot");
            journal.ForgetEvent("save01", 0, key, paid);
            loaded = journal.Read("save01", 0, key);
            Require(loaded.life.letters.Count == 0 && !loaded.life.unread && !loaded.events.Contains(paid), "erase sourced letter");
            pending.Forget(stop);
            Require(data.life.letters.Count == 0, "forget pending source");
            var delayed = new[] { "2026-12-26 12:00 " + LovePlusDateReview.ForDay("和你约会去过电影院", w.now, w.now.AddDays(1)) };
            w.now = w.now.AddDays(1);
            Require(data.life.Remember("约定", "看电影", target, target) &&
                w.PlansFor(data.life, delayed).Single(p => p.note.text == "看电影").visit.Contains("电影院") &&
                w.PlansFor(data.life, delayed).Single(p => p.note.text == note).visit == null, "delayed date matched to scheduled day");
            Debug.Log("COMPANION_DATE_EVIDENCE_OK");
        }

        static void PlanQueue(string root)
        {
            var now = new DateTime(2026, 12, 20, 16, 30, 0);
            var w = new LovePlusCompanionWorld { now = now, reserve = true };
            for (var i = 0; i < 8; ++i)
                w.days.Add(new LovePlusCompanionWorld.Day { date = now.Date.AddDays(i), bands = 60 });
            w.places.Add(new LovePlusCompanionWorld.Place { name = "山上动物园", area = "山上", spot = 403, accessible = true });
            w.places.Add(new LovePlusCompanionWorld.Place { name = "电影院", area = "车站", spot = 3, accessible = true });
            w.places.Add(new LovePlusCompanionWorld.Place { name = "快餐", area = "车站", spot = 11, meal = true });
            var data = new Journal.History();
            var life = data.life;
            var pending = new Journal.Pending();
            var tools = new LovePlusCompanionTools(w, data, pending, "好呀！约定了哦！", true, true);
            var proposal = Function("p", "suggest_promise", "{\"date\":\"2026-12-25\",\"text\":\"15:00 看灯饰，吃快餐\"}");
            Require(tools.TryFollowUp(new JArray(), Calls(proposal), out _) && tools.PromiseDay == "2026-12-25"
                && life.notes.Count == 0, "plan is a proposal only");
            Require(!tools.TryFollowUp(new JArray(), Calls(Function("q","suggest_promise",
                "{\"text\":\"见面\",\"date\":\"2026-12-32\"}")), out _), "invalid day rejected");
            Require(LovePlusCompanionWorld.SuggestedDay("1月1日一起去",now) == "2027-01-01" &&
                LovePlusCompanionWorld.SuggestedDay("明天下午",now) == "2026-12-21", "calendar rollover");
            Require(life.Remember("约定","跨年",w.Date,"2026-12-31") &&
                life.Remember("约定",tools.PromiseDraft,w.Date,tools.PromiseDay) &&
                life.Remember("约定","散步",w.Date,"2026-12-22",true) &&
                life.Remember("约定","有空一起打球",w.Date), "independent dates and undated notes");
            var journal = new Journal(root);
            var key = Journal.Fingerprint("plans");
            journal.SaveLife("save05", 0, key, life);
            life = data.life = journal.Read("save05", 0, key).life;
            Require(life.notes.Count == 4 && !life.notes.Last().Dated && journal.Read("save05",1,key).life.notes.Count == 0,
                "plans isolated by girl and persisted");
            LovePlusCompanionWorld.Plan Christmas() => w.PlansFor(life, data.events).Single(x => x.note.target == "2026-12-25");
            Require(w.Ideas("下午三点半去电影院","2026-12-25").Single().when.TimeOfDay == new TimeSpan(15,30,0),
                "spoken hour stays in band");
            w.booking = "2026-12-23 09:00 山上动物园";
            w.bookedTime = now.Date.AddDays(3).AddHours(9);
            w.bookedSpot = 403;
            Require(!w.PlansFor(life, data.events).Any(x => x.choices.Count > 0) && Christmas().status.Contains("等已有"), "wait for zoo date");
            w.booking = null;
            w.bookedTime = null;
            w.now = now.AddDays(3);
            var first = Christmas().choices.First();
            Require(first.spot == 3 && first.when == new DateTime(2026,12,25,15,0,0) &&
                !Christmas().choices.Any(x => x.route != "date" || x.spot == 11), "suggest nearby eligible dates only");
            w.Daily(life,true,data.events);
            Require(life.unread && life.greeting.Contains("25日"), "local follow-up for next plan");
            life.unread = false;
            w.Daily(life,true,data.events);
            Require(!life.unread, "no repeat nudge");
            w.days[5].appointment = "旅行";
            Require(Christmas().choices.Count == 0, "conflicting trip");
            w.days[5].appointment = null;
            w.days[5].bands = 4;
            Require(Christmas().choices.Count == 0, "do not shift an agreed hour");
            w.days[5].bands = 60;
            var meal = Function("m","find_restaurants","{\"keyword\":\"电影院\"}");
            Require(tools.TryFollowUp(new JArray(),Calls(meal),out var follow) && follow.ToString().Contains("车站 · 快餐"),
                "ground meals in map");
            var restricted = new LovePlusCompanionTools(w, data, pending, "约会",true,false);
            Require(!restricted.TryFollowUp(new JArray(),Calls(meal),out _) &&
                !restricted.Context(true).Contains("灯饰"), "private plans and meals stay private");
            w.bookedTime = first.when.AddHours(1);
            w.booking = "2026-12-25 16:00 电影院";
            w.bookedSpot = 3;
            Require(Christmas().status.Contains("出入") && Christmas().choices.Count == 0, "detect changed hour");
            w.bookedTime = first.when;
            w.booking = first.label;
            Require(Christmas().status.Contains("当天已预约") && !Christmas().note.done, "booking does not prove attendance");
            w.booking = null;
            w.bookedTime = null;
            Require(Christmas().choices.Any(), "cancelled appointment reopens plan");
            data.events.Add("2026-12-23 09:00 和你约会去过山上动物园");
            Require(Christmas().visit == null, "unrelated date not counted");
            w.now = now.AddDays(6);
            Require(Christmas().status.Contains("已过"), "past date is never silently moved");
            data.events.Add("2026-12-25 15:00 和你约会去过电影院");
            Require(Christmas().visit.EndsWith("电影院") && !Christmas().note.done && !Christmas().choices.Any(), "partial visit for review");
            var old = Christmas().note;
            Require(life.Remember("约定", "改天再看灯饰",w.Date,"2026-12-30",false,old) &&
                life.notes.Count == 4 && !life.notes.Contains(old), "edit in place");
            journal.SaveLife("save05",0,key,life);
            journal.ForgetNote("save05",0,key,life.notes.Single(n => n.id == old.id));
            Require(journal.Read("save05",0,key).life.notes.Count == 3, "forget just one plan");
            Debug.Log("COMPANION_PLAN_QUEUE_OK");
        }

        static void Tools(string root)
        {
            var day = new DateTime(2026, 12, 18, 10, 0, 0);
            var w = new LovePlusCompanionWorld { now = day, reserve = true, games = true, meet = true, weather = "晴" };
            for (int i = 0; i < 8; ++i)
                w.days.Add(new LovePlusCompanionWorld.Day { date = day.AddDays(i),
                    forecast = i == 2 ? "周日有雨" : "阴", bands = (byte)(i == 2 ? 0x3c : 0) });
            w.places.Add(new LovePlusCompanionWorld.Place { name = "书店", area = "车站", spot = 101, accessible = true });
            w.news.AddRange(new[] { "音乐会", "网球赛" });
            w.stories.Add("音乐会消息");
            var data = new Journal.History();
            var life = data.life;
            w.Daily(life, true);
            w.Daily(life, true);
            Require(life.reading.Single().Contains("网球赛") && life.unread && life.greetingDay == w.Date, "daily once");
            var other = new LovePlusCompanionLife();
            Require(other.Browse(1, w.Date, w.news).Contains("音乐会"), "independent reading");
            Require(life.Remember("约定", "借伞", w.Date) && !life.Remember("约定", "借伞", w.Date), "pin once");
            var journal = new Journal(root);
            var key = Journal.Fingerprint("life");
            journal.SaveLife("save01", 0, key, life);
            var pending = new Journal.Pending();
            var modified = journal.Read("save01", 0, key).life;
            modified.notes[0].done = true;
            pending.StageLife(modified);
            pending.Stage("临时去过书店");
            pending.MergeInto(data);
            Require(!journal.Read("save01", 0, key).life.notes[0].done && journal.Read("save01", 1, key).life.notes.Count == 0,
                "pending notes isolated by girl and save");
            var next = Journal.Fingerprint("newer");
            journal.Advance("save01", 0, key, next, pending);
            Require(journal.Read("save01", 0, next).life.notes[0].done, "commit note");
            journal.ForgetNote("save01", 0, next, modified.notes[0]);
            Require(journal.Read("save01", 0, key).life.notes.Count == 0 &&
                journal.Read("save01", 0, next).life.notes.Count == 0, "forget in backup");
            journal.Clear("save01");

            LovePlusCompanionTools Plan(bool world, bool personal) =>
                new LovePlusCompanionTools(w, data, pending, "周末去哪玩", world, personal);
            var publicOnly = Plan(true, false);
            var query = publicOnly.Context(false);
            Require(query.Contains("周日有雨") && query.Contains("音乐会消息") && !query.Contains("借伞") &&
                !query.Contains("临时去过") && !publicOnly.Schema().ToString().Contains("get_promises"), "public-only");
            var plan = Plan(true, true);
            var local = plan.Context(false);
            Require(local.Contains("借伞") && local.Contains("临时去过") && plan.Suggestion?.when.Date == day.Date.AddDays(2),
                "Sunday suggestion, no Saturday booking");
            w.booking = "已有约会";
            Require(!w.Ideas("周末去哪玩").Any(i => i.route == "date"), "revalidate conflicts");
            w.booking = null;
            data.turns.Add(new Journal.Turn { id = "scope", sent = "上次", received = "旧私密记录", expanded = true });
            var original = Api.Compose(0, "", "周末去哪玩", data, true, true, false);
            Require(!original.ToString().Contains("旧私密记录"), "revoked grants");
            var one = Function("first", "check_days", "{\"offset\":2}");
            var calls = Calls(one, Function("second", "get_promises", "{}"), Function("third", "propose_date", "{\"id\":\"D1\"}"));
            var stub = new Stub { Reply = new JObject { ["choices"] = new JArray(new JObject { ["message"] = calls }) }.ToString() };
            var response = Api.SendAsync(Endpoint, "demo", "fixture", original, CancellationToken.None, stub,
                tools: plan.Schema()).GetAwaiter().GetResult();
            Require(response.Calls != null && response.Text == null && stub.Posted["tools"].Count() > 3 &&
                stub.Calls == 1 && stub.Valid, "tools-only reply");
            Require(plan.TryFollowUp(original, response.Calls, out var follow) &&
                follow.Count == original.Count + 4 && (string)follow[original.Count+1]["tool_call_id"] == "first" &&
                follow.ToString().Contains("借伞") && plan.Suggestion?.id == "D1", "linked evidence and tentative idea");
            var final = new Stub();
            Require(Api.SendAsync(Endpoint, "demo", "fixture", follow, CancellationToken.None, final)
                .GetAwaiter().GetResult().Text == "收到" && final.Posted["tools"] == null, "one final text request");
            foreach (var invalid in new[] { Calls(one, one), Calls(Function("x", "check_days", "{\"offset\":8}")),
                Calls(Function("x", "check_days", "{\"offset\":1,\"offset\":0}")),
                Calls(Function("x", "propose_date", "{\"id\":\"D99\"}")), Calls(Function("x", "execute", "{}")),
                Calls(Function("x", "find_outings", "{\"url\":\"https://example.invalid\"}")) })
                Require(!plan.TryFollowUp(original, invalid, out _), "reject untrusted arguments");
            Require(!publicOnly.TryFollowUp(original, calls, out _) && Plan(false, false).Schema().Count == 0,
                "no private tools without grant");
            Debug.Log("COMPANION_WORLD_TOOLS_OK");
        }

        static void Home(string root)
        {
            var go = new GameObject("Companion isolated home");
            go.SetActive(false); // Never initialize a live bootstrap.
            try
            {
                var host = go.AddComponent<LovePlusDemoBootstrap>();
                var type = host.GetType();
                void Set(string field, object value) => type.GetField(field, Flags).SetValue(host, value);
                object Call(string method, params object[] args) => type.GetMethod(method, Flags).Invoke(host, args);
                var options = Activator.CreateInstance(type.GetField("companionOptions", Flags).FieldType);
                Require((bool)options.GetType().GetField("Tools").GetValue(options) &&
                    !(bool)options.GetType().GetField("Online").GetValue(options), "prefer tools without online permission");
                var store = new LovePlusJsonSaveStore(Path.Combine(root, "HomeSaves"));
                var clock = new DateTime(2026, 11, 12, 8, 0, 0);
                var owner = new LovePlusPersistentSession(store, "save03", localNowProvider: () => clock);
                var journal = new Journal(root);
                Set("saveStore", store);
                Set("companionOptions", options);
                Set("companionJournal", journal);
                Set("persistentSession", owner);
                Call("BindCompanion");
                Require(typeof(LovePlusJsonSaveStore).GetField("SessionBoundary", Flags).GetValue(store) == null, "off by default");
                options.GetType().GetField("Record").SetValue(options, true);
                Call("BindCompanion");
                owner.StartNewGame();
                Require(!(bool)Call("CanUseCompanion", owner), "not lover");
                owner.StoryMode.BeginOpening();
                owner.StoryMode.CompleteOpening();
                owner.Progression.FriendMode.Complete(0);
                owner.Progression.LoverMode.CompleteConfession(0, owner.Progression.Relationship(0),
                    new LovePlusOriginalCalendarDate(2026, 1, 1, LovePlusOriginalCalendarDateSeed.Id));
                owner.StoryMode.CompleteFriendMode();
                owner.StoryMode.GetType().GetMethod("EnterLoverHome", Flags).Invoke(owner.StoryMode, null);
                Require((bool)Call("CanUseCompanion", owner), "RT home");
                Set("loverEditorClock", (Func<DateTime>)(() => clock));
                options.GetType().GetField("Share").SetValue(options, true);
                options.GetType().GetField("Personal").SetValue(options, true);
                string Capture() => LovePlusSaveCodec.Serialize(LovePlusSaveCodec.Capture(owner.Progression,
                    owner.ScenarioState, owner.Revision, DateTimeOffset.UnixEpoch, owner.StoryMode));
                var trb = Environment.GetEnvironmentVariable("LOVEPLUS_COMPANION_TEST_TRB");
                if (!string.IsNullOrEmpty(trb)) LovePlusFriendMailTextCatalog.PrepareResourceData(File.ReadAllBytes(trb));
                var native = Capture();
                options.GetType().GetField("World").SetValue(options, true);
                var world = (LovePlusCompanionWorld)Call("ReadCompanionWorld", true);
                Require(world.characterType == LovePlusCompanionPersona.ActiveType(0, owner.Progression.LoverMode.CharacterType),
                    "use active saved personality");
                if (!string.IsNullOrEmpty(trb)) Require(world.presents.Contains("手表"), "gift name from player catalogue");
                options.GetType().GetField("World").SetValue(options, false);
                options.GetType().GetField("Share").SetValue(options, false);
                var restricted = (LovePlusCompanionWorld)Call("ReadCompanionWorld", true);
                Require(restricted.characterType == null && restricted.mood == null, "do not project private state");
                options.GetType().GetField("Share").SetValue(options, true);
                Require(world.days.Count == 8 && world.days[0].date == world.now.Date, "RT calendar window");
                if (!string.IsNullOrEmpty(trb))
                {
                    Require(world.news.Count > 0 && world.stories.Count > 0 && world.places.Count > 0, "player text catalogue");
                    if (Resources.Load<TextAsset>("LovePlusDemo/TitleNative") != null)
                        Require(world.weather != null && world.days.Any(day => !string.IsNullOrEmpty(day.forecast)), "native forecast");
                    Debug.Log($"COMPANION_WORLD_CATALOG_OK news={world.news.Count} places={world.places.Count}");
                }
                world.Ideas("周末去哪儿");
                Call("CompanionDaily");
                Require(native == Capture(), "read-only snapshot including WEB flags, map history, RNG and appointments");
                Debug.Log("COMPANION_WORLD_OWNER_OK");
                var visits = new LovePlusLoverDateLocationVisits();
                visits.Append(101);
                visits.Append(101);
                visits.Append(102);
                var label = (string)type.GetMethod("DescribeVisits", BindingFlags.Static | BindingFlags.NonPublic)
                    .Invoke(null, new object[] { visits.CaptureSnapshot(), (Func<int, string>)(i => i == 101 ? "书店" : null) });
                Require(label == "和你约会去过书店", "confirmed place only");
                owner.Save();
                string Identity() => (string)owner.GetType().GetProperty("LocalContentId", Flags).GetValue(owner);
                var first = Identity();
                Call("StageCompanionDate", owner, clock, label);
                Call("StageCompanionDate", owner, clock, label);
                Journal.Pending Live() => (Journal.Pending)Call("PendingFor", owner, 0);
                var staged = Live();
                var beforeSave = journal.Read("save03", 0, first);
                staged.MergeInto(beforeSave);
                Require(beforeSave.events.Single().EndsWith(label) &&
                    Api.Compose(0, "状态", "去哪了", beforeSave, true).ToString().Contains("书店") &&
                    !Api.Compose(0, "状态", "去哪了", beforeSave, false).ToString().Contains("书店"),
                    "available before save, opt-in only");
                staged.Stage(new Journal.Turn { id = "temporary", sent = "去哪了", received = "书店" });
                var blocker = Path.Combine(root, "HomeSaves", "save03.tmp");
                Directory.CreateDirectory(blocker);
                var failed = false;
                try { owner.Save(); }
                catch (IOException) { failed = true; }
                finally { Directory.Delete(blocker); }
                Require(failed && Identity() == first && Live() == staged && staged.Any &&
                    journal.Read("save03", 0, first).turns.Count == 0, "failed save preserves temporary state");
                var pending = owner.BeginIdleHomeSave();
                pending.Write.GetAwaiter().GetResult();
                Require(!(bool)Call("CanUseCompanion", owner) && journal.Read("save03", 0, first).events.Count == 0, "no early publish");
                owner.CompleteIdleHomeSave(pending);
                var committed = journal.Read("save03", 0, Identity());
                Require(committed.events.Single().EndsWith(label) && committed.turns.Single().id == "temporary" &&
                    journal.Read("save03", 0, first).events.Count == 0 && journal.Read("save03", 0, first).turns.Count == 0 &&
                    !Live().Any, "commit once, leave old snapshot intact");
                Call("StageCompanionDate", owner, clock.AddDays(1), "未保存");
                Live().Stage(new Journal.Turn { id = "discard", sent = "未保存", received = "忘掉" });
                Require(owner.TryLoad() && !Live().Any, "reload");
                owner.Save();
                var restored = journal.Read("save03", 0, Identity());
                Require(restored.events.Single().EndsWith(label) && restored.turns.Single().id == "temporary",
                    "pending discarded on reload");
                Debug.Log("COMPANION_TEMPORARY_OK");
                var backupKey = Journal.Fingerprint(File.ReadAllText(Path.Combine(root, "HomeSaves", "save03.bak")));
                for (int entry = 0; entry < 2; ++entry)
                {
                    var prior = Identity();
                    owner.ContinueStorySession(owner.ReviewStorySession(DateTimeOffset.UtcNow, false));
                    var next = Identity();
                    Require(next != prior && next == Journal.Fingerprint(File.ReadAllText(Path.Combine(root, "HomeSaves", "save03.json"))) &&
                        owner.TryLoad() && Identity() == next && journal.Read("save03", 0, next).turns.Single().id == "temporary" &&
                        journal.Read("save03", 0, backupKey).turns.Single().id == "temporary",
                        "re-entry preserves primary and gameplay backup histories");
                }
                Debug.Log("COMPANION_REENTRY_OK");
                Debug.Log("COMPANION_HOME_OK");
                Phone(host, options, owner, journal, Identity, value => clock = value, root);
            }
            finally { UnityEngine.Object.DestroyImmediate(go); }
        }

        // Optional visual inspection on machines with a graphics device. Only
        // synthetic messages from this isolated test session enter the preview.
        static void RenderPhone(GameObject room, string name)
        {
            if (!Environment.GetCommandLineArgs().Contains("-phonePreview")) return;
            var canvas = room.GetComponent<Canvas>();
            canvas.renderMode = RenderMode.WorldSpace;
            canvas.scaleFactor = 3;
            var camera = new GameObject("Phone Preview", typeof(Camera)).GetComponent<Camera>();
            var source = RenderTexture.active;
            var target = RenderTexture.GetTemporary(720, 1380, 24);
            var capture = new Texture2D(720, 1380, TextureFormat.RGB24, false);
            try
            {
                camera.clearFlags = CameraClearFlags.SolidColor;
                camera.transform.position = room.transform.position + Vector3.back * 50;
                camera.orthographic = true;
                camera.orthographicSize = 230;
                camera.targetTexture = target;
                camera.aspect = 240f / 460;
                Canvas.ForceUpdateCanvases();
                camera.Render();
                RenderTexture.active = target;
                capture.ReadPixels(new Rect(0, 0, 720, 1380), 0, 0);
                capture.Apply();
                File.WriteAllBytes("Builds/tmp/phone-" + name + ".png", capture.EncodeToPNG());
            }
            finally
            {
                RenderTexture.active = source;
                camera.targetTexture = null;
                RenderTexture.ReleaseTemporary(target);
                UnityEngine.Object.DestroyImmediate(capture);
                UnityEngine.Object.DestroyImmediate(camera.gameObject);
            }
        }

        static void CheckKeyboard(LovePlusCompanionPanel panel, GameObject room)
        {
            var pt = panel.GetType();
            T Field<T>(string name) => (T)pt.GetField(name, Flags).GetValue(panel);
            var scroll = Field<ScrollRect>("scroll");
            var safe = Field<RectTransform>("safe");
            var frame = Field<RectTransform>("frame");
            var composer = Field<RectTransform>("composeBar");
            var input = Field<InputField>("input");
            var original = input.text;
            var originalSize = scroll.content.sizeDelta;
            var originalScale = frame.localScale.x;
            var full = safe.rect.height;
            float gap() => scroll.content.rect.height - scroll.content.anchoredPosition.y - scroll.viewport.rect.height;
            void Simulate(float bottom, float keyboard)
            {
                // Screenshot: 1080 x 2460, top cutout 122 px, keyboard starts at y=1531.
                pt.GetMethod("LayoutTalk", Flags).Invoke(panel, new object[] { originalScale, 2338f, bottom, keyboard });
                Canvas.ForceUpdateCanvases();
                float expected = full * (2338 - Mathf.Max(bottom, keyboard)) / (2338 - bottom);
                Require(Mathf.Abs(frame.rect.height * frame.localScale.x - expected) < .1f, "actual keyboard intersection");
                Require(Mathf.Abs(scroll.viewport.offsetMin.y - composer.rect.height - 4) < .1f, "composer clears chat");
            }
            Simulate(0, 929);
            var sendTrigger = composer.GetComponentInChildren<UnityEngine.EventSystems.EventTrigger>();
            var pressedSize = frame.sizeDelta;
            sendTrigger.OnPointerDown(null);
            pt.GetMethod("FitTalk", Flags).Invoke(panel, new object[] { originalScale, 0f });
            Require(frame.sizeDelta == pressedSize && Field<bool>("sendPressed"), "IME dismissal holds send target");
            sendTrigger.OnPointerUp(null);
            Require(!Field<bool>("sendPressed"), "release unfreezes composer");
            Require(input.shouldHideMobileInput && Mathf.Abs(gap()) < .2f, "follow newest message when keyboard appears");
            input.text = "第一行\n第二行\n第三行\n第四行\n第五行";
            Require(composer.rect.height > 46 && composer.rect.height <= 88 && Mathf.Abs(gap()) < .2f,
                "grow multiline draft above keyboard");
            RenderPhone(room, "keyboard");
            input.text = original;
            scroll.content.sizeDelta = new Vector2(220, 1000);
            scroll.verticalNormalizedPosition = 0;
            Simulate(50, 1093);
            Require(Mathf.Abs(gap()) < .2f, "keyboard height change follows bottom");
            scroll.verticalNormalizedPosition = 1;
            Simulate(50, 929);
            Require(Mathf.Abs(scroll.content.anchoredPosition.y) < .2f, "manual scroll stays put");
            scroll.verticalNormalizedPosition = 0;
            Simulate(50, 0);
            Require(Mathf.Abs(gap()) < .2f && composer.rect.height == 46, "restore after dismissal");
            scroll.content.sizeDelta = originalSize;
            scroll.verticalNormalizedPosition = 0;
            Debug.Log("COMPANION_KEYBOARD_OK");
        }

        // Exercise the settings page against persisted, incomplete data and inspect the serialized HTTP body.
        static void RecallPanel(string root)
        {
            const string slot = "save05";
            var journal = new Journal(Path.Combine(root,"recall-panel"));
            var key = Journal.Fingerprint("recall");
            var id = journal.EnsureRoomId(slot,0,key);
            var pt = typeof(LovePlusCompanionPanel);
            var type = pt.Assembly.GetType("LovePlus.Demo.LovePlusCompanionOptions", true);
            var config = Activator.CreateInstance(type);
            void Set(string field, object value) => type.GetField(field, Flags).SetValue(config,value);
            Set("Record",true); Set("Share",true); Set("Personal",true); Set("Online",true);
            Set("Url",Endpoint); Set("Key","fixture"); Set("Model","demo"); Set("Turns",2);
            Func<string,int> mode = _ => 2; // Share the conversation connection.
            Func<string,string> model = _ => "demo";
            Set("memoryModelCredentials",type.GetMethod("DecodeMemoryCredentials",Flags)
                .Invoke(config,new object[] { null,mode,model }));
            var endpoints = Enumerable.Range(0,4).Select(i => (LovePlusMemoryEndpoint)type.GetMethod("MemoryEndpoint",Flags)
                .Invoke(config,new object[] { i })).ToArray();
            string fact = "和他去过图书馆";
            for (int i=0;i<4;i++)
            {
                int purpose=i;
                endpoints[i].TestTransport = (_,body,token) => Task.FromResult(purpose switch
                {
                    2 => JObject.Parse(@"{""data"":[{""embedding"":[1,2]}]}"),
                    3 => JObject.Parse(@"{""results"":[{""index"":1},{""index"":0}]}"),
                    _ => new JObject { ["choices"]=new JArray(new JObject { ["message"]=new JObject {
                        ["content"] = (purpose==0 ? new JObject { ["facts"]=fact,["feeling"]="不显示的私人感受",
                            ["plans"]="还想去看书" } : new JObject { ["tags"]=new JArray("图书馆") }).ToString() } }) }
                });
            }
            var index = new LovePlusLongMemory(LovePlusLongMemory.Location(journal,slot,0,id),endpoints);
            index.Config.Enabled=true; index.Config.Interval=2; index.Config.Permission=LovePlusLongMemory.Grant(endpoints);
            index.SaveSettings();
            var now = new DateTime(2026,12,22,10,0,0);
            for (int i=0;i<14;i++)
                journal.AddTurn(slot,0,key,new Journal.Turn {id="t"+i,sent="去图书馆吗",received="好呀",
                    sentAt=new[]{now.AddMinutes(i-20).ToString("yyyy-MM-dd HH:mm:ss.fff")}});
            var h = journal.Read(slot,0,key);
            void Fill(LovePlusLongMemory.Repair stage, int count)
            {
                for (int i=0;i<count;i++)
                    Require(index.Step(index.Inspect(h.turns,h.events),0,now,()=>true,CancellationToken.None,
                        mode:stage).GetAwaiter().GetResult(),"partial index");
            }
            Fill(LovePlusLongMemory.Repair.Summaries,6);
            Fill(LovePlusLongMemory.Repair.Anchors,5);
            Fill(LovePlusLongMemory.Repair.Vectors,4);
            typeof(Journal.History).GetField("memory",Flags).SetValue(h,index);
            var trace = new LovePlusContextTrace();
            var body = Api.Compose(0,"","图书馆",h,true,true,true,turns:2,budgetK:128,recall:true,gameTime:now,trace:trace);
            ((Task)typeof(LovePlusContextTrace).GetMethod("Prepare",Flags).Invoke(trace,new object[]{CancellationToken.None}))
                .GetAwaiter().GetResult();
            var stub = new Stub();
            var response = Api.SendAsync(Endpoint,"demo","fixture",body,CancellationToken.None,stub).GetAwaiter().GetResult();
            var wire = stub.Posted["messages"][0];
            Require(stub.Valid && stub.Calls==1 && response.Text=="收到" && (string)wire["role"]=="system" &&
                ((string)wire["content"]).Contains(fact) && trace.memoryRoute.Contains("已重排") &&
                trace.memoryCandidates==4 && trace.injected.Length==4 && trace.memoryRecent==2 &&
                trace.memoryQuotes==2, "wire memory after vector and rerank");
            journal.AddTurn(slot,0,key,new Journal.Turn {id="latest",sent="图书馆",received=response.Text,trace=trace});
            var room = new GameObject("Recall test",typeof(RectTransform),typeof(Canvas));
            try
            {
                ((RectTransform)room.transform).sizeDelta=new Vector2(240,460);
                var panel = (LovePlusCompanionPanel)pt.GetMethod("Create",BindingFlags.Static|BindingFlags.NonPublic)
                    .Invoke(null,new object[]{room.transform,Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf"),config,null});
                pt.GetMethod("GameSettings",Flags).Invoke(panel,new object[]{"测试",(Func<bool>)(()=>true),journal,
                    slot,0,key,new Journal.Pending(),false,null,null,null});
                void Click(string name) => panel.GetComponentsInChildren<Button>().Single(b=>b.name==name).onClick.Invoke();
                bool Visible(string text) => panel.GetComponentsInChildren<Text>().Any(t=>t.text.Contains(text));
                Click("记忆与经历"); Click("向量召回");
                Require(Visible("12 / 15") && Visible("5 / 6") && Visible("4 / 6") && Visible("补齐全部缺漏") &&
                    Visible("已发送 4 份摘要") && Visible("已重排") && !Visible("不显示的私人感受"), "recall panel and receipt");
                RenderPhone(room,"memory-progress");
                Canvas.ForceUpdateCanvases();
                panel.GetComponentInChildren<ScrollRect>().verticalNormalizedPosition=0;
                RenderPhone(room,"memory-injection");
                Click("后台自动整理");
                Require(Visible("自动补齐范围") && Visible("仅 Wi-Fi 自动整理") &&
                    Visible("切出后完成当前请求") && !Visible("不显示的私人感受"),"automatic options");
                Click("后台自动整理");
                Require(new LovePlusLongMemory(index.Path,endpoints).Config.ManualOnly &&
                    !Visible("次日再整理"),"pause auto separately");
                Click("后台自动整理"); Click("仅 Wi-Fi 自动整理");
                var policy=new LovePlusLongMemory(index.Path,endpoints);
                Require(policy.Automatic && policy.Config.WifiOnly && !policy.Config.FinishOnPause,
                    "automatic switches and background default");
                Click("仅 Wi-Fi 自动整理");
                RenderPhone(room,"memory-automatic");
                panel.Back();
                Require(Visible("补齐全部缺漏"),"back to recall");
                Click("重建全部向量"); Require(Visible("确认重建"),"rebuild confirmation"); Click("取消");
                var reopened = new LovePlusLongMemory(index.Path,endpoints);
                Require(reopened.Inspect(h.turns,h.events).Cards.Count(reopened.HasVector)==4,"cancelled rebuild intact");
                Debug.Log("LONG_MEMORY_RECALL_PANEL_OK http=system recent=2 recalled=2 original=2 vectors=4/6");
            }
            finally { UnityEngine.Object.DestroyImmediate(room); }
        }

        static void MemoryProviders(LovePlusCompanionPanel panel, GameObject room, object config)
        {
            var type = config.GetType();
            object Call(string method, params object[] args) => type.GetMethod(method, Flags).Invoke(config, args);
            LovePlusMemoryEndpoint EndpointFor(int i) => (LovePlusMemoryEndpoint)Call("MemoryEndpoint", i);
            void Click(string name) => panel.GetComponentsInChildren<Button>().Single(b => b.name == name).onClick.Invoke();
            void Open(string title) => panel.GetComponentsInChildren<Button>().Single(b =>
                b.name.StartsWith(title + " · ")).onClick.Invoke();
            InputField Field(string name) => panel.GetComponentsInChildren<InputField>().Single(x => x.name == name);
            InputField Key() => panel.GetComponentsInChildren<InputField>().Single(x => x.contentType == InputField.ContentType.Password);
            const string memory = "https://memory.invalid/v1";
            const string url = "接口地址 · HTTPS";
            var cache = type.GetField("memoryModelCredentials", Flags);
            var original = cache.GetValue(config);
            try
            {
                const string old = @"{""Entries"":[{},{""Url"":""https://memory.invalid/v1"",""Key"":""old-fixture""},{},{}]}";
                Func<string, int> oldMode = k => k.EndsWith(".1.mode") ? 1 : 0;
                Func<string, string> oldText = k => k.EndsWith(".1.url") ? memory : "old-model";
                cache.SetValue(config, Call("DecodeMemoryCredentials", old, oldMode, oldText));
                Require(EndpointFor(1)?.Key == "old-fixture" && EndpointFor(1).Model == "old-model",
                    "load legacy independent connection without a providers array");
                Require(EndpointFor(4) == null, "reflection defaults to disabled in a legacy credential payload");
                Func<string, string> changed = k => k.EndsWith(".1.url") ? Endpoint : "old-model";
                cache.SetValue(config, Call("DecodeMemoryCredentials", old, oldMode, changed));
                Require(EndpointFor(1) == null, "do not reuse old credentials for a replaced address");
                cache.SetValue(config, null);
                Click("记忆模型与服务商");
                Click("服务商管理"); Click("添加服务商");
                Field("服务商名称").text = "记忆服务";
                Field(url).text = memory;
                Key().text = "memory-fixture";
                Click("确定"); panel.Back();
                Open("剧情总结"); Click("○ 与正文连接和模型完全相同");
                Require(panel.GetComponentsInChildren<Button>().Any(b => b.name == "测试模型"),
                    "summary can test even when inheriting the exact conversation model");
                Click("确定");
                Open("自主思考"); Click("○ 与正文连接和模型完全相同");
                Require(panel.GetComponentsInChildren<Button>().Any(b => b.name == "测试模型"),
                    "reflection can test the exact conversation model");
                Click("确定");
                Require(EndpointFor(4)?.Model == "demo" && EndpointFor(4).Key == "fixture",
                    "reflection reuses the current conversation connection and model");
                var grants = (System.Collections.Generic.HashSet<string>)type.GetField("ReflectionRooms",Flags).GetValue(config);
                var mobile = (System.Collections.Generic.HashSet<string>)type.GetField("ReflectionMobile",Flags).GetValue(config);
                string fixtureRoom = Guid.NewGuid().ToString("N");
                grants.Add(fixtureRoom);
                mobile.Add(fixtureRoom);
                Open("自主思考"); Click("○ 不使用"); Click("确定");
                Require(!grants.Contains(fixtureRoom) && !mobile.Contains(fixtureRoom),
                    "changing the reflection service requires a fresh per-room grant");
                var models = new[] { "demo", "anchor-model", "vector-model", "rank-model", "reflection-model" };
                int i = 0;
                foreach (var purpose in new[] { "锚点提取", "向量", "重排", "自主思考" })
                {
                    i++;
                    Open(purpose); Click("○ 复用 · 记忆服务");
                    Click("测试模型");
                    Require(panel.GetComponentsInChildren<Text>().Any(t => t.text.Contains("请先拉取或填写模型")),
                        "empty model stays offline");
                    var chosen = (LovePlusMemoryEndpoint)panel.GetType().GetMethod("SelectedMemoryConnection", Flags)
                        .Invoke(panel, null);
                    Require(chosen.Url == memory && chosen.Key == "memory-fixture" &&
                        panel.GetComponentsInChildren<InputField>().Length == 1, "provider list uses selected credentials");
                    panel.GetType().GetMethod("FinishMemoryModelListing", Flags).Invoke(panel,
                        new object[] { new Api.Result { Models = new[] { models[i] } } });
                    Click("Model");
                    if (i == 2) RenderPhone(room, "memory-reuse");
                    Click("确定");
                    Require(EndpointFor(i)?.Model == models[i] && EndpointFor(i).Key == "memory-fixture",
                        "independent model for " + purpose);
                }
                // Run the real button and completion handler with a synthetic response. Never touch a live gateway.
                Open("向量"); Click("○ 独立连接"); Field(url).text = memory; Key().text = "memory-fixture";
                var pt = panel.GetType();
                var draft = (LovePlusMemoryEndpoint)pt.GetField("memoryModelDraft", Flags).GetValue(panel);
                string Feedback() => ((Text)pt.GetField("status", Flags).GetValue(panel)).text;
                void Tick() => pt.GetMethod("Update", Flags).Invoke(panel, null);
                var reply = new JObject { ["data"] = new JArray(new JObject { ["embedding"] = new JArray(1, 2, 3) }) };
                var delayed = new TaskCompletionSource<JObject>();
                int calls = 0;
                draft.TestTransport = (_, _, _) => { calls++; return delayed.Task; };
                Click("测试模型"); Click("测试模型");
                Require(calls == 1 && !Field("模型").interactable, "model probe prevents concurrent requests");
                panel.Back(); delayed.SetResult(reply); Tick();
                Require(Field("模型").interactable && Feedback().Contains("取消"), "ignore late result after cancel");
                draft.TestTransport = (_, _, _) => Task.FromResult(reply);
                Click("测试模型"); Tick();
                Require(Feedback().Contains("测试通过") && Feedback().Contains("3 维") &&
                    (string)Call("MemoryProviderId", 2) != null, "probe reads draft without rebinding");
                Field("模型").text = "other";
                Require(!Feedback().Contains("测试通过"), "editing invalidates visible feedback");
                panel.Back();
                Require(panel.GetComponentsInChildren<Button>().Any(b => b.name == "向量 · 测试通过"),
                    "verified connection shown for the exact configuration");
                RenderPhone(room, "memory-models");
                Debug.Log("LONG_MEMORY_TEST_PANEL_OK");
                var id = (string)Call("MemoryProviderId", 1);
                Require(id != null && id == (string)Call("MemoryProviderId", 3) &&
                    !(bool)Call("DeleteMemoryProvider", id), "refuse in-use provider deletion");
                var encryptedPayload = JsonUtility.ToJson(cache.GetValue(config));
                Require(encryptedPayload.Split(new[] { "memory-fixture" }, StringSplitOptions.None).Length == 2 &&
                    !encryptedPayload.Contains("example.invalid"), "shared credential stored once, separate from body");
                Func<string, int> savedMode = k => k.EndsWith(".0.mode") ? 3 : 4;
                Func<string, string> savedText = k => k.EndsWith(".model") ? models[int.Parse(k.Split('.')[3])] : "";
                cache.SetValue(config, Call("DecodeMemoryCredentials", encryptedPayload, savedMode, savedText));
                Require(EndpointFor(2)?.Model == models[2] && EndpointFor(2).Key == "memory-fixture" &&
                    (string)Call("MemoryProviderId", 2) == id, "reload provider bindings");
                Require(EndpointFor(4)?.Model == models[4] && (string)Call("MemoryProviderId", 4) == id,
                    "reload reflection provider binding");
                var legacy = JObject.Parse(encryptedPayload);
                ((JArray)legacy["Entries"]).RemoveAt(4);
                Func<string, int> legacyMode = k => k.EndsWith(".4.mode") ? 0 : savedMode(k);
                cache.SetValue(config, Call("DecodeMemoryCredentials", legacy.ToString(), legacyMode, savedText));
                Require(EndpointFor(2)?.Key == "memory-fixture" && EndpointFor(4) == null,
                    "preserve legacy shared providers without enabling reflection");
                cache.SetValue(config, Call("DecodeMemoryCredentials", encryptedPayload, savedMode, savedText));
                Click("服务商管理"); Click("记忆服务");
                Field(url).text = "https://other.invalid/v1";
                Require(Key().text == "", "new host clears shared key");
                Click("确定"); panel.Back();
                Require(EndpointFor(2).Url == memory && EndpointFor(2).Key == "memory-fixture", "cancel does not change shared key");
                Click("记忆服务"); Field("服务商名称").text = "新名称"; Key().text = "rotation-fixture"; Click("确定");
                panel.Back();
                Require(!panel.GetComponentsInChildren<Button>().Any(b => b.name.EndsWith("测试通过")),
                    "rotating shared credentials invalidates prior test results");
                for (i = 1; i <= 4; i++) Require(EndpointFor(i)?.Key == "rotation-fixture" &&
                    EndpointFor(i).Model == models[i], "key rotates across all bindings without changing models");
                Require(EndpointFor(0)?.Url == Endpoint && EndpointFor(0).Key == "fixture" &&
                    EndpointFor(0).Model == "demo", "conversation and summary isolated");

                Open("锚点提取"); Click("○ 独立连接");
                Field(url).text = "https://separate.invalid/v1";
                Key().text = "separate-fixture"; Click("确定");
                Open("向量"); Click("○ 复用锚点提取的连接"); panel.Back();
                Require(EndpointFor(2).Key == "rotation-fixture", "cancel independent reuse");
                Open("向量"); Click("○ 复用锚点提取的连接"); Click("确定");
                Require(EndpointFor(1).Key == "separate-fixture" && EndpointFor(2).Key == "separate-fixture" &&
                    EndpointFor(2).Model == models[2] && EndpointFor(3).Key == "rotation-fixture", "promote independent");
                Open("锚点提取"); Click("○ 不使用"); Click("确定");
                Require(EndpointFor(1) == null && EndpointFor(2).Key == "separate-fixture", "no dependency on source role");
                Open("重排"); Click("○ 不使用"); Click("确定");
                Open("自主思考"); Click("○ 不使用"); Click("确定");
                Click("服务商管理"); Click("新名称"); Click("删除服务商"); Click("确定");
                Require(Call("FindMemoryProvider", id) == null && EndpointFor(2).Key == "separate-fixture",
                    "remove only unused provider");
                panel.Back();
                Open("重排"); Click("添加服务商"); panel.Back();
                Click("添加服务商"); Field("服务商名称").text = "其他服务"; Field(url).text = "https://rank.invalid/v1";
                Key().text = "other-fixture"; Click("确定");
                Field("模型").text = "other-rank"; Click("确定");
                Require(EndpointFor(3)?.Key == "other-fixture" && EndpointFor(2).Key == "separate-fixture",
                    "inline add keeps form and selects the new connection only for this role");
                panel.Back();
                Debug.Log("LONG_MEMORY_PROVIDERS_OK");
            }
            finally { cache.SetValue(config, original); }
        }

        static void Phone(LovePlusDemoBootstrap host, object config, LovePlusPersistentSession owner,
            Journal journal, Func<string> key, Action<DateTime> clock, string root)
        {
            var room = new GameObject("RT room", typeof(RectTransform), typeof(Canvas));
            try
            {
                var type = host.GetType();
                void Set(string field, object value) => type.GetField(field, Flags).SetValue(host, value);
                object Call(string method, params object[] args) => type.GetMethod(method, Flags).Invoke(host, args);
                void Option(string name, object value) => config.GetType().GetField(name).SetValue(config, value);
                Option("Online", true);
                Option("Url", Endpoint);
                Option("Key", "fixture");
                Option("Model", "demo");
                Set("canvas", room.GetComponent<Canvas>());
                Set("loverHomeRoot", room);
                Set("uiFont", Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf"));
                ((RectTransform)room.transform).sizeDelta = new Vector2(240, 460);
                var now = new DateTime(2026, 11, 12, 9, 19, 0);
                clock(now);
                Require((int)Call("PhoneActivity", now.AddDays(3)) != 30 &&
                    (int)Call("PhoneActivity", now.Date.AddHours(12).AddMinutes(20)) == 35 &&
                    (int)Call("PhoneActivity", now.Date.AddHours(3)) == 25, "Sunday, lunch and sleep");
                LovePlusCompanionPanel Panel() => (LovePlusCompanionPanel)type.GetField("companionPanel", Flags).GetValue(host);
                var pt = typeof(LovePlusCompanionPanel);
                void Click(string name) => Panel().GetComponentsInChildren<Button>().Single(b => b.name == name).onClick.Invoke();
                void Page(string expected) => Require(pt.GetField("page", Flags).GetValue(Panel()).ToString() == expected, expected);
                void Send(string value)
                {
                    ((InputField)pt.GetField("input", Flags).GetValue(Panel())).text = value;
                    Click("Send");
                }
                bool Visible(string value) => Panel().GetComponentsInChildren<Text>().Any(t => t.text.Contains(value));
                Option("World", true); Option("Share", true); Option("Personal", true);
                var debug = new LovePlusGameSettingsState { DebugModeOverride = false };
                Set("gameSettings", debug);
                Set("gameDebugHost", LovePlusGameSettingsHost.Myroom);
                Call("OpenCompanionMindDebug");
                Require(Panel() == null, "hidden when debug disabled");
                Call("OpenCompanionSettings");
                Require(Panel() == null, "no settings outside title");
                Set("titleOptionsMenu", room);
                var actualStore = type.GetField("saveStore", Flags).GetValue(host);
                var testStore = new LovePlusJsonSaveStore(Path.Combine(root, "CompanionSlots"));
                Set("saveStore", testStore);
                Call("OpenCompanionSettings"); Page("Options");
                Require(Visible("模型与连接") &&
                    !Panel().GetComponentsInChildren<Button>().Any(b => b.name == "直接发送" || b.name == "通话与见面"),
                    "connection before first save");
                Panel().Back();
                var sampleSave = LovePlusSaveCodec.Capture(owner.Progression, owner.ScenarioState, owner.Revision, storyMode: owner.StoryMode);
                testStore.Save("save01", sampleSave);
                testStore.Save("save02", sampleSave);
                Call("OpenCompanionSettings"); Page("SettingsSlot");
                Click("存档 02 · 爱花"); Page("Options");
                Require(Visible("存档 02 · 爱花") && (string)pt.GetField("settingsSender", Flags).GetValue(Panel()) == "save02/0" &&
                    type.GetField("persistentSession", Flags).GetValue(host) == owner, "settings selection without changing session");
                Panel().Back();
                Set("saveStore", actualStore);
                Call("OpenCompanionSettings"); Page("Options");
                Require(type.GetField("phone", Flags).GetValue(host) == null && Visible("模型与连接") && Visible("存档 03 · 爱花"),
                    "release game settings without starting the phone");
                Panel().Back();
                debug.DebugModeOverride = true;
                Set("loverSettingsFromSkip", true);
                Call("OpenCompanionMindDebug");
                Require(Panel() == null, "no private switch in SKIP");
                Set("loverSettingsFromSkip", false);
                var letter = journal.Read(owner.SlotName, 0, key()).life;
                letter.greetingDay = "2026-11-12"; letter.greeting = "午安"; letter.unread = true;
                journal.SaveLife(owner.SlotName, 0, key(), letter);
                Call("OpenCompanionMindDebug"); Page("Mind");
                Require(letter.autonomy, "private planning enabled on new history");
                Click("私人计划与相处习惯"); Page("Mind");
                Click("查看相处数据"); Page("PrivateDetails");
                Require(Visible("已关闭") && !Visible("悄悄记下的事"), "no planning when disabled");
                Panel().Back(); Page("Mind");
                Click("私人计划与相处习惯"); Page("Mind");
                // Seed only the open panel's in-memory view. No phone, model request or journal writes.
                var sample = ((Journal.History)pt.GetField("history", Flags).GetValue(Panel())).turns;
                var stamp = now.AddMinutes(-6).ToString("yyyy-MM-dd HH:mm:ss.fff", System.Globalization.CultureInfo.InvariantCulture);
                sample.Add(new Journal.Turn { id = Guid.NewGuid().ToString("N"), sent = "想你啦，以后尽量晚上发消息给我",
                    received = "那我晚上再找你。", expanded = true, world = true, personal = true,
                    repliedAt = stamp, sentAt = new[] { stamp } });
                Click("查看相处数据"); Page("PrivateDetails");
                Require(Visible("主动联系偏好 · 晚上") && Visible("悄悄记下的事") && Visible("答应过晚上联系他") &&
                    Visible("听到了亲昵的话"), "debug shows preference, plan and mood from real game clock");
                RenderPhone(room, "mind");
                sample.RemoveAt(sample.Count - 1);
                Panel().Interrupt(); Page("Mind");
                Require(!Visible("悄悄记下的事") && !Visible("此刻 ·") && !Visible("最近收到的礼物"), "switch does not disclose data");
                Click("重置私人计划与相处习惯"); Page("ResetMind"); Panel().Back(); Page("Mind");
                Panel().Back();
                var updated = journal.Read(owner.SlotName, 0, key()).life;
                Require(Panel() == null && updated.autonomy && updated.unread && updated.greeting == "午安" &&
                    type.GetField("phone", Flags).GetValue(host) == null, "debug does not start phone or read messages");
                Call("OpenPhone", false);
                Page("Desktop");
                RenderPhone(room, "desktop");
                var desktop = Panel().GetComponentsInChildren<Button>();
                Rect Bounds(string id)
                {
                    var rect = (RectTransform)desktop.Single(b => b.name == id).transform;
                    var corners = new Vector3[4];
                    rect.GetWorldCorners(corners);
                    return Rect.MinMaxRect(corners[0].x, corners[0].y, corners[2].x, corners[2].y);
                }
                Require(!desktop.Any(b => b.name == "设置"), "no preferences on phone desktop");
                var tiles = new[] { "Contact", "Call", "Planner", "L TALK", "共同回忆", "Fold" };
                foreach (var name in tiles)
                    Require(Bounds(name).width > 0 && tiles.All(other => other == name ||
                        !Bounds(name).Overlaps(Bounds(other))), "separate desktop hit areas " + name);
                Click("Call"); Page("Call");
                Require(Visible("语音通话") && Visible("视频通话"), "call types");
                Click("视频通话"); Page("Call");
                Require(Visible("语音与视频通话"), "no call before opt-in");
                RenderPhone(room, "calls");
                Panel().Back(); Page("Desktop");
                Click("Planner"); Page("Notebook");
                var diary = ((Journal.History)pt.GetField("history", Flags).GetValue(Panel())).life;
                var noteCount = diary.notes.Count;
                Require(diary.Remember(LovePlusCompanionLife.Promise, "一起去街上看灯饰", "2026-11-12",
                    "2026-11-15", true, null), "sample dated note");
                pt.GetMethod("Notebook", Flags).Invoke(Panel(), null);
                Require(Visible("一起去街上看灯饰"), "plans shown before note shortcuts");
                RenderPhone(room, "notebook");
                diary.notes.RemoveAt(noteCount);
                Require(!Visible("记一条偏好") && !Visible("用我上次发的短信"), "notebook opens on content");
                Click("确定"); Page("AddNote"); Panel().Back(); Page("Notebook");
                Require(!Visible("私人计划") && !Visible("目前性格") && !Visible("她读过的") &&
                    !Visible(LovePlusCompanionPersona.Voice(0)), "shared notebook has no internal profile");
                Panel().Back(); Page("Desktop");
                Click("Fold");
                Call("OpenCompanionSettings"); Page("Options");
                Require(!Panel().GetComponentsInChildren<Button>().Any(b => b.name.Contains("相处习惯") ||
                    b.name.Contains("重置私人计划")) && !Visible("悄悄记下的事"), "no private settings in phone");
                RenderPhone(room, "settings");
                Click("补充提示词"); Page("Preferences");
                InputField PromptField() => Panel().GetComponentsInChildren<InputField>().Single();
                var editor = PromptField();
                Require(editor.lineType == InputField.LineType.MultiLineNewline && editor.characterLimit >= 2000,
                    "one multiline prompt editor");
                editor.text = "多用短句。\n聊天时偶尔说说你今天的感受。";
                var dismissed = typeof(InputField).GetField("m_WasCanceled", Flags);
                dismissed.SetValue(editor, true);
                editor.text = "";
                editor.onEndEdit.Invoke("");
                dismissed.SetValue(editor, false);
                Require(editor.text.Contains("\n聊天"), "IME Back keeps the multiline prompt");
                Click("插入位置 0");
                Require(PromptField() == editor && editor.text.Contains("\n聊天"), "switching placement keeps the draft");
                RenderPhone(room, "prompt");
                Panel().Back(); Page("Options");
                Require(Visible("提示词前"), "menu shows placement");
                Click("补充提示词");
                Require(PromptField().text.Contains("\n聊天"), "draft survives navigating back");
                Click("插入位置 1");
                PromptField().text = "";
                Panel().Back();
                Require(Visible("未填写"), "empty prompt disabled");
                Click("体验预设");
                Click("沉浸陪伴");
                RenderPhone(room, "immersive");
                Click("体验预设");
                RenderPhone(room, "presets");
                Click("原作体验");
                Require(Visible("已暂停") && (bool)pt.GetField("aiLplus", Flags).GetValue(Panel()),
                    "master pauses without resetting scene choices");
                Click("本档 AI 陪伴");
                Require(Visible("沉浸陪伴"), "master restores scene choices");
                Click("体验预设"); Click("日常陪伴");
                Require(!(bool)pt.GetField("dateChat", Flags).GetValue(Panel()) &&
                    !(bool)pt.GetField("voiceCall", Flags).GetValue(Panel()) && Visible("日常陪伴"),
                    "daily is text only");
                Panel().Back();
                Call("OpenCompanionSettings");
                Click("数据管理"); RenderPhone(room, "data"); Panel().Back();
                Click("语音服务"); Page("Speech");
                Require(Visible("未测试，效果未知") && Visible("试听"), "speech notice and preview");
                InputField VoiceField(string name) => Panel().GetComponentsInChildren<InputField>().Single(x => x.name == name);
                var speechEndpoint = VoiceField("合成接口 · 填完整路径");
                var speechSecret = VoiceField("API Key");
                Require(speechSecret.contentType == InputField.ContentType.Password, "speech credential masked");
                speechEndpoint.text = Endpoint + "/audio/speech";
                speechSecret.text = "fixture";
                speechEndpoint.text = "https://other.invalid/audio/speech";
                Require(speechSecret.text == "", "rebind clears speech key");
                Click("爱花"); Require(Visible("请检查配音密钥"), "invalid preview stays local");
                Click("服务商 1"); Require(Visible("资源 ID"), "volcengine fields");
                Click("服务商 2"); Require(Visible("SecretKey") && Visible("引擎"), "mps fields");
                Click("服务商 0");
                VoiceField("合成接口 · 填完整路径").text = Endpoint + "/audio/speech";
                VoiceField("API Key").text = "fixture";
                VoiceField("配音模型").text = "offline";
                VoiceField("爱花 · 音色 ID").text = "fixture";
                Click("启用日语配音服务");
                Click("确定"); Page("Options");
                Click("语音服务"); Page("Speech");
                Require(VoiceField("API Key").text == "fixture" && VoiceField("爱花 · 音色 ID").text == "fixture",
                    "speech settings reload");
                Click("清除本机语音设置"); Click("确定"); Page("Options");
                Click("语音服务"); Require(VoiceField("API Key").text == "", "speech settings cleared");
                Panel().Back();
                Debug.Log("COMPANION_SPEECH_FORM_OK");
                Click("语音与视频通话"); RenderPhone(room, "callsettings"); Panel().Back();
                Click("记忆与经历"); RenderPhone(room, "memorysettings");
                Click("向量召回"); Page("MemoryRecall"); RenderPhone(room, "memory-recall");
                Panel().Back(); Page("Preferences");
                Click("长期记忆"); Page("LongMemory");
                Click("向量召回"); Page("MemoryRecall"); Panel().Back(); Page("LongMemory");
                Require(!Panel().GetComponentsInChildren<Button>().Any(b => b.name == "记忆管理"), "no private editor in settings");
                Click("记忆模型连接"); Page("MemoryModels");
                foreach (string model in new[] { "剧情总结", "锚点提取", "向量", "重排" })
                {
                    Panel().GetComponentsInChildren<Button>().Single(b => b.name.StartsWith(model + " · ")).onClick.Invoke();
                    Page("MemoryModelConnection"); Panel().Back(); Page("MemoryModels");
                }
                Panel().Back(); Click("总结与召回参数"); Page("MemoryParams");
                Panel().Back(); Panel().Back(); Panel().Back(); Page("Options");
                MemoryProviders(Panel(), room, config); Page("Options");
                Debug.Log("LONG_MEMORY_PANEL_OK");
                Click("世界与日常生活"); RenderPhone(room, "worldsettings"); Panel().Back();
                Click("LOVE PLUS"); Page("Preferences");
                Click("AI LOVE PLUS");
                Require((bool)pt.GetField("aiLplus", Flags).GetValue(Panel()) &&
                    !(bool)pt.GetField("dateChat", Flags).GetValue(Panel()) &&
                    !(bool)pt.GetField("linkRoom", Flags).GetValue(Panel()), "independent AI LOVE PLUS");
                RenderPhone(room, "loveplus");
                foreach (var explanation in Panel().GetComponentsInChildren<RectTransform>().Where(r => r.name == "Explanation"))
                    Require(explanation.rect.yMin + explanation.anchoredPosition.y >= -explanation.parent.GetComponent<RectTransform>().rect.height &&
                        explanation.GetComponentInChildren<Text>().rectTransform.sizeDelta == Vector2.zero, "choice text fits card");
                Click("原版 LOVE PLUS"); Panel().Back();
                Click("约会互动"); Click("AI 增强约会");
                Require(!(bool)pt.GetField("aiLplus", Flags).GetValue(Panel()) &&
                    (bool)pt.GetField("dateChat", Flags).GetValue(Panel()), "independent date");
                Click("原版约会"); Panel().Back();
                Click("短信聊天");
                RenderPhone(room, "messages");
                Require((int)pt.GetField("editPace", Flags).GetValue(Panel()) == 1, "default natural reply pace");
                Click("回复节奏 2");
                Require(Visible("有未保存的修改") && (int)pt.GetField("editPace", Flags).GetValue(Panel()) == 2,
                    "choose slower replies without saving");
                Click("回复节奏 1");
                pt.GetMethod("ContextSettings", Flags).Invoke(Panel(), null);
                var initialTurns = (int)pt.GetField("editTurns", Flags).GetValue(Panel());
                Click("历史轮数 0");
                Require((int)pt.GetField("editTurns", Flags).GetValue(Panel()) == 0, "choose history limit");
                Click("历史轮数 " + Array.IndexOf(LovePlusCompanionContext.TurnChoices, initialTurns));
                RenderPhone(room, "context");
                Panel().Back(); Page("Preferences"); Panel().Back(); Click("世界与日常生活");
                Click("查询方式 0");
                Require(Visible("有未保存的修改") && !(bool)pt.GetField("useTools", Flags).GetValue(Panel()), "local query pending");
                Click("查询方式 1");
                Require((bool)pt.GetField("useTools", Flags).GetValue(Panel()), "model query selected");
                Panel().Back(); Click("模型与连接");
                Click("思考强度 1");
                Require((string)pt.GetField("draftEffort", Flags).GetValue(Panel()) == "low", "select effort directly");
                RenderPhone(room, "connection");
                Panel().Back(); Page("Options");
                var testPhone = type.GetField("phone", Flags).GetValue(host);
                var raw = testPhone.GetType().GetField("LastRequest", Flags);
                raw.SetValue(testPhone, "仅供诊断的内容");
                Require(!Visible("开发者诊断"), "diagnostics outside player preferences");
                Panel().Back();
                Call("OpenCompanionMindDebug"); Page("Mind");
                Click("开发者诊断"); Page("Diagnostics");
                Require(!Visible("仅供诊断的内容") && !Visible("悄悄记下的事"), "diagnostics initially folded");
                Click("角色诊断"); Page("ConfirmDetails");
                Require(!Visible("悄悄记下的事"), "spoiler warning contains no information");
                Click("返回诊断"); Page("Diagnostics");
                Click("角色诊断"); Click("我知道了，仍要查看"); Page("PrivateDetails");
                Require(Visible("悄悄记下的事"), "explicit diagnostic access");
                Panel().Back(); Page("Diagnostics");
                Click("上次外发正文"); Page("ConfirmDetails");
                Require(!Visible("仅供诊断的内容") && !Visible("悄悄记下的事"), "independent confirmation");
                Click("我知道了，仍要查看"); Page("RequestDetails");
                Require(Visible("仅供诊断的内容"), "request accessible after confirmation");
                Panel().Interrupt(); Page("Diagnostics");
                Require(!Visible("仅供诊断的内容"), "pause conceals details");
                raw.SetValue(testPhone, null);
                Panel().Back(); Page("Mind");
                Panel().Back();
                Require(Panel() == null, "settings back closes overlay without phone");
                Debug.Log("COMPANION_SPOILER_GUARD_OK");
                Call("OpenCompanionMindDebug"); Page("Mind");
                Click("记忆管理"); Page("MemoryDebug"); Panel().Back(); Page("Mind");
                Click("私人计划与相处习惯"); Panel().Back();
                Require(!journal.Read(owner.SlotName, 0, key()).life.autonomy, "debug switch persisted");
                Debug.Log("COMPANION_MIND_DEBUG_OK");
                Option("World", false);
                Call("OpenPhone", false); Page("Desktop");
                Click("共同回忆"); Page("Memories"); Panel().Back();
                Click("Fold");
                Call("OpenCompanionSettings"); Page("Options");
                Click("短信聊天"); Click("共享上下文"); Page("ContextSettings");
                Click("历史轮数 5"); Click("上下文预算 3"); Panel().Back(); Page("Preferences");
                Click("共享上下文"); Click("恢复默认值"); Panel().Back();
                Panel().Back(); Panel().Back();
                Call("OpenPhone", false);
                Click("L TALK"); Page("Talk");
                var phone = type.GetField("phone", Flags).GetValue(host);
                var ft = phone.GetType();
                T Get<T>(string name) => (T)ft.GetField(name, Flags).GetValue(phone);
                var time = Time.realtimeSinceStartup + 100;
                void Tick(int minutes)
                {
                    now = now.AddMinutes(minutes);
                    clock(now);
                    ft.GetMethod("Tick", Flags).Invoke(phone, new object[] { now, time++ });
                }
                float GlanceAt(int pace) => (float)ft.GetMethod("Glance", Flags).Invoke(phone, new object[] { now, time, pace });
                Require(GlanceAt(0) == 0 && GlanceAt(1) is >= 5 and <= 11 && GlanceAt(2) is >= 10 and <= 22,
                    "class glance delay follows configured pace");
                int calls = 0;
                var answer = new TaskCompletionSource<Api.Result>();
                JArray sent = null;
                Func<JArray, JArray, CancellationToken, Task<Api.Result>> mock = (body, _, token) =>
                {
                    calls++;
                    sent = body;
                    return answer.Task;
                };
                ft.GetField("Transport", Flags).SetValue(phone, mock);
                owner.Progression.LoverMode.SetDebugCharacterType(3);
                Require(Visible("选项 → AI 陪伴") && Visible("直接发送"), "no implicit permission for old data");
                Send("那本书到货了"); Page("Talk");
                Click("Fold");
                Call("OpenCompanionSettings"); Page("Options");
                Require(calls == 0 && Get<string>("Draft") == "那本书到货了", "setup preserves first draft");
                Click("短信聊天"); Click("直接发送"); Panel().Back();
                Panel().Back();
                Require(Panel() == null && !(bool)ft.GetProperty("Authorized", Flags).GetValue(phone), "cancel settings grants nothing");
                Call("OpenCompanionSettings"); Click("短信聊天"); Click("直接发送"); Panel().Back();
                // Apply just this switch, without modifying the developer's real PlayerPrefs.
                pt.GetMethod("ApplySendSettings", Flags).Invoke(Panel(), null);
                Require((bool)ft.GetProperty("Authorized", Flags).GetValue(phone) && calls == 0, "settings enable without sending");
                var sender = Get<string>("Sender");
                ft.GetField("Sender", Flags).SetValue(phone, sender + "-other");
                Require(!(bool)ft.GetProperty("Authorized", Flags).GetValue(phone), "permission is scoped");
                ft.GetField("Sender", Flags).SetValue(phone, sender);
                Panel().Back();
                Call("OpenPhone", false);
                Click("L TALK"); Page("Talk");
                var composerInput = (InputField)pt.GetField("input", Flags).GetValue(Panel());
                var canceled = typeof(InputField).GetField("m_WasCanceled", Flags);
                canceled.SetValue(composerInput, true);
                composerInput.text = ""; // Unity's rollback on Android Back.
                composerInput.onEndEdit.Invoke(composerInput.text);
                Require(composerInput.text == "那本书到货了" && Get<string>("Draft") == composerInput.text &&
                    Get<System.Collections.IList>("Outbox").Count == 0, "IME Back retains draft without sending");
                Click("Send"); Page("Talk");
                Click("Send");
                Require(Get<System.Collections.IList>("Outbox").Count == 1 && composerInput.text == "",
                    "second tap cannot repeat a submitted draft");
                canceled.SetValue(composerInput, false);
                Require(calls == 0 && Visible("那本书到货了") && Get<string>("Draft") == "", "first tap queues locally");
                Debug.Log("COMPANION_PHONE_SEND_OK");
                Send("放学去看吗"); Send("还是周末？");
                Require(Panel().GetComponentsInChildren<Text>().Any(t => t.text == "还是周末？") &&
                    !Panel().GetComponentsInChildren<Text>().Any(t => t.text.Contains("预览短信")), "direct bubbles");
                Click("Fold");
                Tick(0);
                Require(calls == 0 && Get<bool>("Waiting") && Get<int>("ReadCount") == 3, "class ack without network");
                var smsProfile = config.GetType().GetMethod("ProfileFor", Flags).Invoke(config, new object[] { sender });
                smsProfile = JsonUtility.FromJson(JsonUtility.ToJson(smsProfile), smsProfile.GetType());
                smsProfile.GetType().GetField("sender").SetValue(smsProfile, sender);
                smsProfile.GetType().GetField("promptText").SetValue(smsProfile, "短信前置\n补充");
                smsProfile.GetType().GetField("promptFirst").SetValue(smsProfile, true);
                config.GetType().GetMethod("SetProfile", Flags).Invoke(config, new[] { smsProfile });
                owner.Progression.LoverMode.SetDebugCharacterType(2);
                Tick(1);
                Require(calls == 1 && (string)sent.Last["content"] == "那本书到货了\n放学去看吗\n还是周末？", "one merged request at recess");
                Require(((string)sent[0]["content"]).StartsWith("短信前置\n补充\n\n" + LovePlusCompanionPersona.Prompt(0, 2)),
                    "L TALK applies the selected profile at dispatch");
                Require(((string)sent[0]["content"]).Contains(LovePlusCompanionPersona.Prompt(0, 2)) &&
                    !sent.ToString().Contains(LovePlusCompanionPersona.Style(0, 3)), "live personality at dispatch");
                Call("OpenPhone", false);
                Page("Desktop");
                Require(Get<bool>("Unread"), "desktop doesn't mark seen");
                Click("L TALK");
                Require(!Get<bool>("Unread"), "chat marks seen");
                Send("第四条");
                Click("Fold");
                answer.SetResult(new Api.Result { Text = "好呀\n周末吧" });
                int before = Get<Journal.History>("History").turns.Count;
                Tick(0);
                Require(!Get<bool>("Unread") && Get<Journal.History>("History").turns.Count == before &&
                    Get<float>("bubbleDue") > time - 1, "instant inference does not instantly mark unread");
                time = Get<float>("bubbleDue") - .3f;
                Tick(0);
                Require(Get<bool>("Typing"), "typing before first bubble");
                Call("OpenPhone", false); Click("L TALK");
                Require(Visible("正在输入") && !Visible("周末吧"), "typing label without future text");
                RenderPhone(room, "typing");
                Tick(0);
                pt.GetMethod("PhoneUpdate", Flags).Invoke(Panel(), null);
                Require(Visible("好呀") && !Visible("周末吧") && calls == 1, "first bubble only");
                now = now.AddSeconds(1);
                clock(now);
                Send("第五条");
                Require(Visible("第五条") && !Visible("周末吧") && calls == 1, "can speak between bubbles");
                Click("Fold");
                Call("OpenPhone", false); Click("L TALK");
                Require(Visible("好呀") && !Visible("周末吧"), "reopen does not reveal unsent bubbles");
                Click("Fold");
                time = Get<float>("bubbleDue") + .1f;
                now = now.AddSeconds(4);
                Tick(0);
                var saved = journal.Read(owner.SlotName, 0, key()).turns.Last();
                Require(saved.bubbleAt?.Length == 2 && saved.bubbleAt[0] == saved.repliedAt &&
                    string.CompareOrdinal(saved.bubbleAt[0], saved.bubbleAt[1]) < 0 && Get<bool>("Unread"),
                    "bubble timestamps and unread after fold");
                time += 4;
                Require(saved.parts.Length == 3 && saved.sentAt.Length == 3 && saved.seenAt == null &&
                    saved.acknowledgement != null && !saved.sent.Contains("第四条"), "delivery after fold, frozen boundary");
                answer = new TaskCompletionSource<Api.Result>();
                Tick(0);
                Require(calls == 2 && (string)sent.Last["content"] == "第四条\n第五条", "separate follow-up");
                answer.SetResult(new Api.Result { Error = "模拟超时" });
                Tick(0); Tick(0);
                Require(calls == 2 && Get<string>("Error") != null, "no hidden retries");
                Call("OpenPhone", false); Click("L TALK");
                Require(journal.Read(owner.SlotName, 0, key()).turns.Last().seenAt != null, "seen persisted");
                var sequence = Panel().GetComponentsInChildren<Text>().Select(t => t.text)
                    .Where(t => t == "好呀" || t == "第五条" || t == "周末吧").ToArray();
                Require(sequence.SequenceEqual(new[] { "好呀", "第五条", "周末吧" }), "chronological replies on reopen");
                Click("查看聊天记录"); Page("History");
                Require(Visible("本轮提问已传") && journal.Read(owner.SlotName, 0, key()).context?.current == saved.id,
                    "failed follow-up replaced latest successful floor");
                RenderPhone(room, "history");
                Panel().GetComponentsInChildren<Button>().First(b => b.name == "从这轮记约定").onClick.Invoke();
                Page("EditNote");
                Require((bool)pt.GetField("tentative",Flags).GetValue(Panel()), "old chat starts tentative");
                Panel().Back(); Page("Notebook"); Panel().Back(); Page("Desktop"); Click("L TALK");
                Click("Send"); Page("Failure");
                answer = new TaskCompletionSource<Api.Result>();
                pt.GetMethod("Submit", Flags).Invoke(Panel(), null);
                Tick(0);
                Require(calls == 3, "manual retry");
                Call("OnApplicationPause", true);
                answer.SetResult(new Api.Result { Text = "late" });
                Tick(0);
                Require(!journal.Read(owner.SlotName, 0, key()).turns.Any(t => t.received == "late"), "ignore interrupted result");
                Click("Fold");
                Call("OnApplicationPause", false);
                Require(owner.TryLoad() && type.GetField("phone", Flags).GetValue(host) == null, "load detaches outbox");
                now = now.Date.AddDays(1).AddHours(9).AddMinutes(19);
                clock(now);
                Call("OpenPhone", false);
                phone = type.GetField("phone", Flags).GetValue(host);
                ft.GetField("Transport", Flags).SetValue(phone, mock);
                Click("L TALK");
                Send("今天中午吃什么？"); Page("Talk");
                Click("Fold");
                answer = new TaskCompletionSource<Api.Result>();
                Tick(0);
                Require(calls == 3 && Get<bool>("Waiting"), "second school morning");
                now = now.Date.AddHours(12).AddMinutes(20);
                clock(now);
                ft.GetField("due", Flags).SetValue(phone, 0f);
                Call("TickPhone");
                Require(calls == 4 && sent.ToString().Contains("午休"), "resume at lunch in RT room");
                answer.SetResult(new Api.Result { Text = "一起吃便当，好吗？" });
                time += 45;
                Tick(0); // A slow request has already used up the reading and typing delay.
                Require(!Get<bool>("Typing") && calls == 4, "no added delay after slow request");
                Debug.Log("COMPANION_PHONE_PACING_OK");
                var lunch = journal.Read(owner.SlotName, 0, key()).turns.Last();
                Require(lunch.repliedAt.Contains("12:20") && lunch.ackAt.Contains("09:19"), "no backdating");
                Call("OpenPhone", false);
                RenderPhone(room, "unread");
                Click("L TALK");
                RenderPhone(room, "talk");
                CheckKeyboard(Panel(), room);
                var liveHistory = Get<Journal.History>("History");
                var suggestion = new LovePlusCompanionTools(new LovePlusCompanionWorld { now = now },
                    liveHistory, Get<Journal.Pending>("Pending"), "那就去散步吧", true, true);
                var promise = Function("p", "suggest_promise", "{\"text\":\"明天一起散步\"}");
                Require(suggestion.TryFollowUp(new JArray(), Calls(promise), out _), "draft created");
                ft.GetField("Suggestion", Flags).SetValue(phone, suggestion);
                ft.GetField("OfferedAt", Flags).SetValue(phone, now);
                pt.GetMethod("Timeline", Flags).Invoke(Panel(), null);
                int notes = liveHistory.life.notes.Count;
                Click("确认口头约定"); Page("EditNote");
                Panel().Back(); Page("Talk");
                Require(liveHistory.life.notes.Count == notes, "dismissal leaves notes untouched");
                Click("确认口头约定");
                pt.GetMethod("Submit", Flags).Invoke(Panel(), null);
                Page("Talk");
                Require(liveHistory.life.notes.Last().target == now.AddDays(1).ToString("yyyy-MM-dd",System.Globalization.CultureInfo.InvariantCulture),
                    "draft resolves the target at confirmation");
                Require(liveHistory.life.notes.Count == notes + 1 && liveHistory.life.notes.Last().text == "明天一起散步" &&
                    Get<LovePlusCompanionTools>("Suggestion") == null, "confirm once from phone");
                Click("Fold");
                now = now.Date.AddDays(1).AddHours(3);
                clock(now);
                Call("OpenPhone", false);
                Click("L TALK");
                Send("早安");
                Click("Fold");
                Tick(0);
                Require(calls == 4 && Get<bool>("Waiting") && Get<int>("ReadCount") == 0, "sleep without read or charge");
                owner.Save();
                Require(ReferenceEquals(phone, type.GetField("phone", Flags).GetValue(host)), "save preserves outbox");
                answer = new TaskCompletionSource<Api.Result>();
                Tick(270);
                Require(calls == 5, "wake dispatch once");
                Require(owner.TryLoad(), "reload pending");
                answer.SetResult(new Api.Result { Text = "stale" });
                Call("TickPhone");
                Require(!journal.Read(owner.SlotName, 0, key()).turns.Any(t => t.received == "stale"), "no stale write");
                Debug.Log("COMPANION_PHONE_OK");
            }
            finally { UnityEngine.Object.DestroyImmediate(room); }
        }

        static void Panel(string root)
        {
            var canvas = new GameObject("Companion test", typeof(RectTransform), typeof(Canvas));
            try
            {
                ((RectTransform)canvas.transform).sizeDelta = new Vector2(240, 460);
                var type = typeof(LovePlusCompanionPanel);
                var settings = type.Assembly.GetType("LovePlus.Demo.LovePlusCompanionOptions", true);
                var options = Activator.CreateInstance(settings);
                settings.GetField("Online").SetValue(options, true);
                settings.GetField("Record").SetValue(options, true);
                settings.GetField("Url").SetValue(options, Endpoint);
                settings.GetField("Model").SetValue(options, "demo");
                settings.GetField("Key").SetValue(options, "fixture");
                var panel = (LovePlusCompanionPanel)type.GetMethod("Create", BindingFlags.Static | BindingFlags.NonPublic)
                    .Invoke(null, new object[] { canvas.transform, Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf"), options, null });
                void Call(string method, params object[] args) => type.GetMethod(method, Flags).Invoke(panel, args);
                void Set(string field, object value) => type.GetField(field, Flags).SetValue(panel, value);
                T Get<T>(string field) => (T)type.GetField(field, Flags).GetValue(panel);
                Button FindButton(string name) => panel.GetComponentsInChildren<Button>().Single(b => b.name == name);
                Call("Settings", (Action)(() => { }), (Action)(() => { }), false);
                Call("Connection");
                Require(Get<InputField>("secret").contentType == InputField.ContentType.Password, "masked");
                var stalled = new CancellationTokenSource();
                Set("cancellation", stalled);
                Set("task", new TaskCompletionSource<Api.Result>().Task);
                Call("StartWaiting", false);
                Call("ShowProgress", "正在接收数据");
                Call("Update");
                Require(Get<Text>("status").text.Contains("正在接收数据"), "visible transport phase");
                Set("requestStarted", Time.realtimeSinceStartup - Api.ChatTimeoutSeconds - 4);
                Call("Update");
                Require(stalled.IsCancellationRequested && Get<Task<Api.Result>>("task") == null &&
                    Get<Text>("status").text.Contains("未自动重发"), "recover missing completion without retry");
                Require(Get<InputField>("url").transform.GetSiblingIndex() < Get<InputField>("secret").transform.GetSiblingIndex()
                    && Get<InputField>("secret").transform.GetSiblingIndex() < Get<InputField>("model").transform.GetSiblingIndex(),
                    "address, key, model order");
                void ModelResponse()
                {
                    Set("cancellation", new CancellationTokenSource());
                    Set("task", Task.FromResult(new Api.Result
                        { Models = Enumerable.Range(1, 32).Select(i => "Vendor/Chat-" + i).ToArray() }));
                    Call("Update");
                }
                Get<InputField>("model").text = "";
                ModelResponse();
                Require(panel.GetComponentsInChildren<Button>().Count(b => b.name == "Model") == 20, "bounded model rows");
                FindButton("显示更多").onClick.Invoke();
                Require(panel.GetComponentsInChildren<Button>().Count(b => b.name == "Model") == 32, "load more");
                Get<InputField>("search").text = "CHat-29";
                FindButton("Model").onClick.Invoke();
                Require(Get<InputField>("model").text == "Vendor/Chat-29" &&
                    Get<InputField>("secret").text == "fixture" && Get<InputField>("url").text == Endpoint, "choose model");
                ModelResponse();
                panel.Back();
                Require(Get<InputField>("model").text == "Vendor/Chat-29" && Get<InputField>("secret").text == "fixture",
                    "back retains draft");
                Call("FinishListing", Api.ListModelsAsync(Endpoint, "fixture", default, new Stub { Offline = true }).GetAwaiter().GetResult());
                Require(Get<Text>("header").text.Contains("缓存") && Get<Text>("status").text.Contains("上次"), "visible cache fallback");
                panel.Back();
                Call("FinishListing", Api.ListModelsAsync(Endpoint, "fixture", default,
                    new Stub { Code = HttpStatusCode.Unauthorized }).GetAwaiter().GetResult());
                Require(Get<Text>("status").text.Contains("401") && !Get<InputField>("search").gameObject.activeSelf, "do not mask auth failures");
                Call("FinishListing", Api.ListModelsAsync(Endpoint, "fixture", default,
                    new Stub { Reply = ModelsFixture }).GetAwaiter().GetResult());
                FindButton("Model").onClick.Invoke();
                Require(FindButton("思考强度 1").GetComponentInChildren<Text>().text == "高" &&
                    panel.GetComponentsInChildren<Text>().Any(t => t.text.Contains("模型上下文上限")), "selected capability UI");
                var cancel = new CancellationTokenSource();
                Set("cancellation", cancel);
                Set("task", Task.FromResult(new Api.Result { Models = new[] { "stale" } }));
                Get<InputField>("url").text = "https://other.invalid/v1";
                Call("Update");
                Require(cancel.IsCancellationRequested && Get<InputField>("secret").text.Length == 0 &&
                    Get<InputField>("model").text == "" && !Get<InputField>("search").gameObject.activeSelf, "different provider");
                FindButton("拉取模型").onClick.Invoke();
                Require(Get<Task<Api.Result>>("task") == null, "key required before fetching");
                Get<InputField>("model").text = "manual";
                Call("Submit");
                Require(Get<string>("editModel") == "manual", "manual configuration");
                Debug.Log("COMPANION_MODEL_PICKER_OK");
                var journal = new Journal(root);
                var key = Journal.Fingerprint("UI");
                var current = true;
                var live = new Journal.Pending();
                void Open(string identity) => Call("Chat", "测试", "本机称呼", "状态", (Func<bool>)(() => current),
                    journal, "save02", 1, identity, live, false);
                Open(key);
                Get<InputField>("draft").text = "你好";
                Call("Submit");
                Require(Get<Task<Api.Result>>("task") == null && !Get<JArray>("preview").ToString().Contains("本机称呼"), "preview before send");
                void Fake(string id)
                {
                    Set("requestId", id);
                    Set("cancellation", new CancellationTokenSource());
                    Set("task", Task.FromResult(new Api.Result { Text = "谢谢你，【称呼】" }));
                }
                Fake("cancel");
                panel.Interrupt();
                Call("Update");
                Require(journal.Read("save02", 1, key).turns.Count == 0, "cancel");
                Fake("ok");
                Call("Update");
                Require(journal.Read("save02", 1, key).turns.Count == 1 &&
                    panel.GetComponentsInChildren<Text>().Any(t => t.text.Contains("本机称呼")), "visible reply");
                settings.GetField("World").SetValue(options, true);
                settings.GetField("Tools").SetValue(options, true);
                var now = new DateTime(2026, 12, 18, 11, 50, 0);
                Set("clock", (Func<DateTime>)(() => now));
                Set("snapshot", (Func<bool, LovePlusCompanionWorld>)(_ =>
                {
                    var result = new LovePlusCompanionWorld { now = now, girl = 1, weather = "雨" };
                    result.stories.Add("展览开幕");
                    return result;
                }));
                Open(key);
                Get<InputField>("draft").text = "今天有新闻吗";
                Call("Submit");
                void ToolReply()
                {
                    Set("cancellation", new CancellationTokenSource());
                    Set("task", Task.FromResult(new Api.Result { Tokens = 15,
                        Calls = Calls(Function("abc", "read_web", "{}")) }));
                    Call("Update");
                }
                ToolReply();
                Require(Get<JArray>("preview").ToString().Contains("展览开幕") && Get<bool>("following") &&
                    Get<Task<Api.Result>>("task") == null && journal.Read("save02", 1, key).turns.Count == 1,
                    "second preview without network or persistence");
                bool ShowsArticle() => panel.GetComponentsInChildren<Text>().Any(t => t.text.Contains("展览开幕"));
                Require(!ShowsArticle(), "manual preview defaults to summary");
                FindButton("展开本次外发详情（含剧透）").onClick.Invoke();
                Require(ShowsArticle(), "manual review can inspect full payload");
                FindButton("收起外发详情").onClick.Invoke();
                Require(!ShowsArticle(), "manual preview conceals tool results again");
                panel.Back();
                Require(Get<InputField>("draft").text == "今天有新闻吗", "cancel tools keeps draft");
                Call("Submit");
                ToolReply();
                now = now.AddMinutes(15);
                Fake("expired");
                Call("Update");
                Require(journal.Read("save02", 1, key).turns.Count == 1 &&
                    Get<Text>("status").text.Contains("重新预览"), "cross-band replies ignored");
                Call("Submit");
                ToolReply();
                ToolReply();
                Require(Get<Text>("status").text.Contains("未继续") && journal.Read("save02", 1, key).turns.Count == 1,
                    "no recursive tool calls");
                panel.Back();
                Call("Notebook");
                Call("Submit");
                FindButton("记一条偏好").onClick.Invoke();
                Get<InputField>("noteField").text = "我不爱淋雨";
                Call("Submit");
                Require(journal.Read("save02", 1, key).life.notes.Single().text == "我不爱淋雨", "pin from UI");
                FindButton("忘记这条笔记").onClick.Invoke();
                Call("Submit");
                Require(journal.Read("save02", 1, key).life.notes.Count == 0, "forget from UI");
                panel.Back();
                settings.GetField("World").SetValue(options, false);
                settings.GetField("Tools").SetValue(options, false);
                Debug.Log("COMPANION_WORLD_PANEL_OK");
                settings.GetField("Share").SetValue(options, true);
                live.Stage("今天去过书店");
                Open(key);
                Get<InputField>("draft").text = "去哪了";
                Call("Submit");
                Require(Get<JArray>("preview").ToString().Contains("书店") &&
                    Get<JArray>("preview").ToString().Contains("小早川凛子"), "preview identity and live event");
                Fake("temp");
                Call("Update");
                Open(key);
                Require(Get<Journal.History>("history").turns.Last().id == "temp" &&
                    journal.Read("save02", 1, key).turns.Count == 1, "reopen without writing into old save");
                live = new Journal.Pending();
                live.Stage("临时见面");
                Open(null);
                Call("Memories");
                Require(panel.GetComponentsInChildren<Text>().Any(t => t.text.Contains("临时见面")), "no initial save needed");
                panel.GetComponentsInChildren<Button>().Single(b => b.name == "忘记这条").onClick.Invoke();
                Call("Submit");
                Require(!live.Any && !Get<Journal.History>("history").events.Any(), "forget uncommitted event");
                for (int i = 0; i < 31; i++)
                    live.Stage(new Journal.Turn { id = "stage" + i, sent = "测试" + i, received = "回复" });
                Open(null);
                FindButton("查看聊天记录").onClick.Invoke();
                FindButton("下一页").onClick.Invoke();
                FindButton("下一页").onClick.Invoke();
                FindButton("删除这轮").onClick.Invoke();
                Call("Submit");
                Require(Get<Journal.History>("history").turns.Count == 30 &&
                    Get<int>("historyPage") == 1, "clamp after deleting oldest page");
                Open(null);
                Require(Get<Journal.History>("history").turns.First().id == "stage1", "deleted pending message stays deleted");
                live = new Journal.Pending();
                Open(key);
                Get<InputField>("draft").text = "第二条";
                Call("Submit");
                Fake("stale");
                current = false;
                Call("Update");
                Require(journal.Read("save02", 1, key).turns.Count == 1, "stale reply");
                current = true;
                settings.GetField("Personal").SetValue(options, true);
                settings.GetField("World").SetValue(options, true);
                var route = "";
                var day = now.Date.AddDays(2);
                var sample = new LovePlusCompanionWorld { now = now, reserve = true, girl = 1 };
                sample.days.Add(new LovePlusCompanionWorld.Day { date = day, bands = 0x3c, forecast = "晴" });
                sample.places.Add(new LovePlusCompanionWorld.Place
                    { name = "车站书店", area = "车站", spot = 101, accessible = true });
                panel = (LovePlusCompanionPanel)type.GetMethod("Create", BindingFlags.Static | BindingFlags.NonPublic)
                    .Invoke(null, new object[] { canvas.transform, Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf"), options, null });
                Call("BindWorld", (Func<DateTime>)(() => now), (Func<bool, LovePlusCompanionWorld>)(_ => sample),
                    (Action<LovePlusCompanionWorld.Idea>)(value => route += value.route));
                Open(Journal.Fingerprint("invite"));
                void Offer(string id)
                {
                    Get<InputField>("draft").text = "周末我们一起去书店吧";
                    Call("Submit");
                    Fake(id);
                    Call("Update");
                    panel.GetComponentsInChildren<Button>().Single(b => b.name.StartsWith("商量一下")).onClick.Invoke();
                    Require(route.Length == 0, "proposal cannot trigger phone");
                }
                Offer("one");
                FindButton("暂时不去").onClick.Invoke();
                Require(route.Length == 0, "declined card");
                Offer("two");
                sample.booking = "已经约好";
                Call("Submit");
                Require(route.Length == 0 && Get<Text>("status").text.Contains("失效"), "new booking blocks card");
                sample.booking = null;
                Call("Notebook");
                Call("Submit");
                FindButton("记一条约定").onClick.Invoke();
                FindButton("约定进展 1").onClick.Invoke();
                Get<InputField>("noteField").text = "一起去车站书店";
                Get<InputField>("targetField").text = "2026-02-30";
                Call("Submit");
                Require(Get<Text>("status").text.Contains("有效日期"), "invalid date remains editable");
                Get<InputField>("targetField").text = day.ToString("yyyy-MM-dd",System.Globalization.CultureInfo.InvariantCulture);
                Call("Submit");
                panel.GetComponentsInChildren<Button>().Single(b => b.name.StartsWith("商量一下")).onClick.Invoke();
                sample.booking = "临时有约";
                Call("Submit");
                Require(route.Length == 0 && Get<Text>("status").text.Contains("失效"), "stale notebook offer blocked");
                sample.booking = null;
                Call("Notebook");
                panel.GetComponentsInChildren<Button>().Single(b => b.name.StartsWith("商量一下")).onClick.Invoke();
                Call("Submit");
                Require(route == "date", "only approved current date opens phone once");
                Debug.Log("COMPANION_INVITE_PANEL_OK");
                Debug.Log("COMPANION_PANEL_OK");
            }
            finally { UnityEngine.Object.DestroyImmediate(canvas); }
        }

        public static void Run()
        {
            var root = Path.GetFullPath("Builds/tmp/companion-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(root);
            try
            {
                Credentials();
                Personas(root);
                OutingConversation();
                DateEvidence(root);
                PlanQueue(root);
                MindAndMemory(root);
                ProtocolText();
                LongConversation(root);
                Transport();
                Discovery(root);
                Tools(root);
                Storage(root);
                RoomLink(root);
                LovePlusLongMemorySmoke.Run(root);
                RecallPanel(root);
                Home(root);
                Panel(root);
                LovePlusLocalBackupSmoke.Run();
                LovePlusAlpSmoke.Run();
                LovePlusSpeechTuningSmoke.Run();
                Debug.Log("SPEECH_TUNING_OK");
                Debug.Log("COMPANION_SMOKE_OK");
            }
            finally { Directory.Delete(root, true); }
        }
    }
}
