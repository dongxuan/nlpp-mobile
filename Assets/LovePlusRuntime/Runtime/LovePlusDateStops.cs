using System;
using System.Collections.Generic;
using System.Linq;
using Place = LovePlus.Scenario.LovePlusCompanionWorld.Place;

namespace LovePlus.Scenario
{
    // The note can name an activity, but only a native location can get a pin.
    // In particular, seasonal lights do not identify a unique place.
    internal sealed class LovePlusDateStops
    {
        static readonly char[] Punctuation = { '，', ',', '。', '！', '？', '、', '；', ';', '!', '?' };
        static readonly string[] Negative = { "不去", "不想", "别去", "不看", "没约", "取消", "改天", "不打算",
            "不要", "不逛", "不再", "别看", "门口", "路过", "附近", "改去别处", "暂缓" };
        static readonly string[] Indoors = { "电影院", "天象馆", "水族馆", "画廊", "美术馆", "购物中心", "保龄球", "游戏厅", "卡拉OK", "室内泳池" };

        // An activity isn't a map location. These terms are only used to
        // search dated material or ask what happened, never to invent an event.
        static readonly string[] Activities = { "灯饰", "彩灯", "灯展", "灯光秀", "点灯", "灯会", "烟花", "花火",
            "演唱会", "音乐会", "展览", "庙会", "祭典", "花展", "游行", "看电影" };
        internal static string Activity(string text) => string.IsNullOrWhiteSpace(text) ? null :
            text.Split(Punctuation).Where(p => !Negative.Any(p.Contains))
                .Select(p => Activities.FirstOrDefault(p.Contains)).FirstOrDefault(t => t != null);

        internal static bool Mentions(string text, string name)
        {
            if (string.IsNullOrEmpty(text) || string.IsNullOrWhiteSpace(name)) return false;
            return text.Split(Punctuation).Any(part => !Negative.Any(part.Contains) && Names(part, name));
        }

        static bool Names(string part, string name) =>
            name.Length > 1 && part.IndexOf(name, StringComparison.OrdinalIgnoreCase) >= 0 ||
            name switch
            {
                "山上动物园" => part.Contains("动物园"),
                "电影院" => part.Contains("看电影") || part.Contains("看场电影") || part.Contains("看一场电影"),
                "山上美术馆" => part.Contains("美术馆"),
                "奥十羽野温泉" => part.Contains("泡温泉"),
                "海水浴场" => part.Contains("去海滩"),
                "湖" => part.Contains("去湖边") || part == "湖",
                _ => false
            };
        static readonly string[] Refusals = { "不去", "不想去", "不想看", "不要去", "别去", "不看", "不逛",
            "不再去", "不喜欢", "讨厌", "别再提", "改天", "取消" };
        internal static bool Declines(string line, string name) => !string.IsNullOrWhiteSpace(line) &&
            line.Split(Punctuation).Any(s => Refusals.Any(s.Contains) && Names(s, name));

        static readonly char[] Reserved = { '「', '」', '、', '<', '>' };
        internal static bool CanWishFor(Place p) => p.accessible && !p.avoid && !p.meal && p.spot >= 0 &&
            !string.IsNullOrWhiteSpace(p.name) && p.name.Length <= 12 && p.name.IndexOfAny(Reserved) < 0;

        readonly Place[] places;
        readonly Place[] goals;
        Place[] pending;
        readonly bool autonomous;
        Place proposed;
        string question;
        bool later, choosing, accepted, expired;
        int cinemaTaste;
        string filmLabel;
        int visitsAtPreview;
        bool mapOpened;
        int? selection;
        internal bool Personal { get; private set; }
        internal static bool CanStage(string cue) => cue is "shy" or "bright" or "quiet";
        internal Place[] Candidates { get; private set; } = Array.Empty<Place>();

        internal LovePlusDateStops(IEnumerable<string> notes, IEnumerable<Place> places, bool autonomous)
        {
            this.autonomous = autonomous;
            this.places = places.Where(p => !p.meal && !string.IsNullOrWhiteSpace(p.name)).ToArray();
            goals = notes.SelectMany(n => this.places.Where(p => Mentions(n, p.name))).Distinct().ToArray();
            pending = goals;
        }

        internal bool HasGoals => goals.Length != 0;
        internal bool HasPending => pending.Length != 0;
        internal bool CanAsk => autonomous && question == null && !choosing && !later;
        internal string Label { get; private set; }

        // A free-time preview can change by the time the map opens. Only the
        // map's retained choices are allowed to produce pins.
        internal Dictionary<int, string> Pins(IEnumerable<int> spots, bool extra = true)
        {
            var offered = new HashSet<int>(spots);
            var result = pending.Where(p => offered.Contains(p.spot)).ToDictionary(p => p.spot, _ => "约定");
            if ((!Personal || extra && !expired && !selection.HasValue) && result.Count == 0 &&
                question != null && !later && proposed != null && offered.Contains(proposed.spot))
                result[proposed.spot] = "她提议";
            return result;
        }

        internal void ClearPreview()
        {
            // Stage 14 may recur. The next free-time menu cannot answer the last one.
            if (Personal) expired = true;
            Label = null;
            pending = goals;
            Candidates = Array.Empty<Place>();
        }

        internal void Preview(IEnumerable<int> visited, IEnumerable<int> available, uint weather, int hour,
            int cinema = -1, string film = null)
        {
            ClearPreview();
            cinemaTaste = cinema;
            filmLabel = !string.IsNullOrWhiteSpace(film) && film.Length <= 12 &&
                film.IndexOfAny(Reserved) < 0 && !film.Any(char.IsControl) ? film : null;
            if (CanAsk) proposed = null;
            var roots = visited.Where(s => s >= 0).Select(LovePlusLoverDateLocationVisits.RootMap).ToArray();
            var past = new HashSet<int>(roots);
            var choices = new HashSet<int>(available);
            pending = goals.Where(p => !past.Contains(p.spot)).ToArray();
            bool Suitable(Place p) => p.spot != 3 || cinema is 1 or 2;
            if (!HasPending && CanAsk && roots.Length < 4)
            {
                visitsAtPreview = roots.Length;
                Candidates = places.Where(p => CanWishFor(p) && Suitable(p) && choices.Contains(p.spot) &&
                    !past.Contains(LovePlusLoverDateLocationVisits.RootMap(p.spot)))
                    .Select(p => p.spot != 3 ? p : new Place { spot = p.spot, name = p.name,
                        accessible = true, favorite = cinema == 2, area = p.area, info = p.info }).ToArray();
            }
            if (!HasPending) return;
            var pick = pending.Where(p => choices.Contains(p.spot)).OrderBy(p => p.avoid)
                .ThenByDescending(p => p.favorite).FirstOrDefault();
            if (pick != null) Label = pending.Length > 1 ? "还有约定" : "约定 · " + pick.name;
            if (!CanAsk) return;
            proposed = pick;
            if (pick != null || choices.Count == 0) return;
            // An unavailable stop is not proof of a closure or its cause.
            // Suggest a real, liked alternative, preferring shelter in bad weather.
            proposed = places.Where(p => choices.Contains(p.spot) && Suitable(p) && !past.Contains(p.spot) && !p.avoid)
                .Where(p => weather is 2 or 3 ? Indoors.Any(p.name.Contains) : p.favorite)
                .OrderByDescending(p => p.favorite).ThenBy(p => p.spot).FirstOrDefault();
            if (proposed == null) return;
            Label = "换个地方？";
            reason = weather == 2 ? "下雨了" : weather == 3 ? "下雪了" : hour >= 18 ? "天晚了" : "想换个去处的话";
        }

        string reason;
        internal string AskPersonal(uint girl, int spot)
        {
            if (!CanAsk || HasPending || girl > 2) return null;
            var place = Candidates.FirstOrDefault(p => p.spot == spot);
            if (place == null) return null;
            proposed = place;
            Personal = true;
            Label = place.name.Length <= 5 ? "她想去 · " + place.name : "她想去";
            if (spot == 3 && cinemaTaste == 2 && filmLabel != null)
            {
                question = girl switch
                {
                    0 => $"我有点想看「{filmLabel}」……去电影院看看，好吗？",
                    1 => $"「{filmLabel}」好像挺有意思。去电影院吧？",
                    _ => $"陪姐姐去电影院好吗？我想看「{filmLabel}」呢。"
                };
                return question;
            }
            question = spot == 3 && cinemaTaste == 2 ? girl switch
            {
                0 => $"有部电影我挺想看的……一起去{place.name}看看，好吗？",
                1 => $"喂，去{place.name}吧？有部片子我有点在意。",
                _ => $"姐姐发现一部想看的电影呢。陪我去{place.name}好吗？"
            } : girl switch
            {
                0 => $"那个……我有点想去{place.name}。下一站陪我去，好吗？",
                1 => $"下一站去{place.name}怎么样？……这回是我想去。",
                _ => $"接下来让姐姐选一次吧？我有点想去{place.name}呢。"
            };
            return question;
        }

        internal string Ask(uint girl)
        {
            if (!CanAsk || proposed == null || Label == null) return null;
            var name = proposed.name;
            var alternate = !goals.Contains(proposed);
            question = (girl, alternate) switch
            {
                (0, false) => $"那个……说好要去的{name}，我们接下来去看看吗？",
                (1, false) => $"喂，还记得{name}吧？下一站就去那儿，怎么样？",
                (2, false) => $"之前说起的{name}，姐姐还记着呢。一起去看看？",
                (0, true) => $"{reason}，我们去{name}看看，之前说的改天再去，好吗？",
                (1, true) => $"{reason}，要不改去{name}？之前那站下次补上？",
                (2, true) => $"{reason}，今天先去{name}怎么样？之前说的改天再去？",
                _ => null
            };
            return question;
        }

        internal void Defer() { if (!choosing && !expired) later = true; }
        internal void Choose(bool agreed = false)
        {
            if (question == null || later || expired || choosing) return;
            choosing = true;
            accepted = agreed;
        }
        internal void OpenMap(IEnumerable<int> retained)
        {
            if (!choosing || later || expired || mapOpened) return;
            mapOpened = true;
            missing = !retained.Contains(proposed.spot);
        }
        bool missing;
        internal void Select(int spot)
        {
            if (mapOpened && !expired && !selection.HasValue && !(missing && spot == proposed.spot)) selection = spot;
        }

        internal const string ProposalPrefix = "约会时她提议下一站去「";
        const string Arrived = "，后来一起到了这里";
        static string Proposal(string name) => ProposalPrefix + name + "」";
        internal static bool RecentlyProposed(IEnumerable<string> events, string name, DateTime now, long resetAt) =>
            LovePlusDateReview.RecentFact(events, Proposal(name), now, resetAt);
        internal static string VisitedSuggestion(string fact)
        {
            if (!fact.StartsWith(ProposalPrefix, StringComparison.Ordinal) || !fact.EndsWith(Arrived, StringComparison.Ordinal))
                return null;
            int length = fact.IndexOf('」', ProposalPrefix.Length) - ProposalPrefix.Length;
            return length > 0 && length <= 12 ? fact.Substring(ProposalPrefix.Length, length) : null;
        }

        // A menu or map choice is never a visit. Count only native visit slots
        // appended after she asked, even if the script redirected the date.
        string Response => (accepted ? "，他答应了" : "") + (missing ? "，这次地图上没有这里" : "") +
            (selection == proposed.spot ? "，他在地图上选了这里" :
            selection < 0 ? "，地图没有选定地点" : selection.HasValue ? "，他在地图上选了别处" :
            mapOpened ? "，打开了地图" : accepted ? "，没打开地图" : choosing ? "，他想先看看地图" : "");

        internal string ProposalFact(LovePlusLoverDateLocationVisits.Snapshot visits)
        {
            if (!Personal) return null;
            var fact = Proposal(proposed.name);
            if (later) return fact + "，他说想再逛逛";
            fact += Response;
            if (visits != null)
                for (int i = visitsAtPreview; i < visits.count && i < visits.roots.Length; i++)
                    if (visits.roots[i] == proposed.spot || visits.submaps[i] == proposed.spot) return fact + Arrived;
            return fact;
        }

        internal string Conversation => question == null ? null : "你刚提过「" + question + "」" +
            (later ? "他想先逛逛，不再催他。" :
             choosing ? Response.TrimStart('，') + "。到访只认实际记录。" :
             "他还没答应，别当作已经去了或已经改期。");
    }
}
