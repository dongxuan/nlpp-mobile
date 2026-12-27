using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Newtonsoft.Json;
using UnityEngine;

namespace LovePlus.Scenario
{
    /// <summary>
    /// Lover branch of 414234 / 414b30 / 41405c / 415968. Metadata is immutable;
    /// candidates and the ten item slots belong to one coordinate transaction.
    /// </summary>
    public sealed partial class LovePlusLoverDateAccessories
    {
        public sealed class Item
        {
            public int selector, owned, hair, category, attachment, rank, palette, subcategory, flags, hair_style;
        }

        public sealed class Body
        {
            public int selector, style, allow_attachment1, hair_style;
            public int[] items;
        }

        public sealed class Hair
        {
            public int family, style, selector, kind;
            public bool available;
        }

        private sealed class Girl
        {
            public int[] candidates;
            public Body[] bodies;
            public Hair[] hair;
            public Hair[] hair_lookup;
        }

        private sealed class Data
        {
            public string schema, code_sha256;
            public Item[] items;
            public Girl[] girls;
            public int[][] background_hair_weights;
        }

        private sealed class Candidate
        {
            public Item Item;
            public int Flags;
        }

        private static Data data;
        private static Dictionary<int, Item> itemLookup;
        private readonly uint girl;
        private readonly int family;
        private readonly Body body;
        private readonly int bodyStyle;
        private readonly Func<uint, uint> random;
        private readonly List<Candidate> candidates = new List<Candidate>();
        private readonly int[] items = { -1, -1, -1, -1, -1, -1, -1 };
        private readonly int[] generated = { -1, -1, -1 };
        public int RequiredHair { get; private set; } = -1;

        private readonly LovePlusLoverAppearanceState appearance;
        private readonly short[] requestedAccessories;

        public LovePlusLoverDateAccessories(uint girl, int bodySelector, int family, int bodyStyle,
            int month, int characterType, int feelingCategory, int charm, Func<uint, uint> random,
            LovePlusLoverAppearanceState appearance, short[] requestedAccessories, Func<int, bool> ownsSecondaryItem,
            Func<int, bool> ownsSpecialItem)
        {
            Load();
            if (girl >= 3 || family < 0 || family > 2 || month < 1 || month > 12) throw new ArgumentOutOfRangeException();
            if (appearance?.accessory_banned_282?.Length != 10 || requestedAccessories?.Length != 10 ||
                appearance.accessory_special_2c4?.Length != 8 || appearance.clothing_owned_1f4?.Length != 6)
                throw new NotSupportedException("Original date accessory owners are unavailable.");
            if (ownsSecondaryItem == null || ownsSpecialItem == null) throw new ArgumentNullException();
            this.girl = girl; this.family = family; this.bodyStyle = bodyStyle;
            this.appearance = appearance; this.requestedAccessories = requestedAccessories; this.random = random ?? throw new ArgumentNullException(nameof(random));
            body = GetBody(girl, bodySelector);
            var useFree = Draw(100) < (charm < 128 ? 70 : 30);
            var restrictOwned = feelingCategory < 4 || (charm < 64 && Draw(100) >= 50);
            var palette = characterType == 0 || characterType == 2 ? 1 : 0;
            var item13Marked = false;
            var ownedCategory1 = false; var category2 = false; var category9 = false;
            foreach (var selector in data.girls[girl].candidates)
            {
                var item = itemLookup[selector];
                if (Array.IndexOf(appearance.accessory_banned_282, (short)selector) >= 0) continue;
                if ((selector >= 154 && selector <= 157) || (selector >= 88 && selector <= 90) ||
                    (selector >= 231 && selector <= 236)) continue;
                if (selector == 13)
                {
                    if (charm >= 128 || Draw(100) >= 60) continue;
                    item13Marked = true;
                }
                if (selector >= 318 && selector <= 320 && month >= 5 && month <= 10) continue;
                if (item.attachment == 8 || item.attachment == 9 || item.category == 5 || item.category == 10) continue;
                if (item.category == 9 && (((appearance.flags_20c & 4) == 0) == (item.subcategory == 9))) continue;
                var flags = 0;
                if (item.owned < 0)
                {
                    if (!useFree && item.category != 3 && item.category != 4 && item.category != 6 && item.category != 7) continue;
                }
                else
                {
                    if (useFree) continue;
                    if ((item.flags & 1) != 0)
                    {
                        if (!ownsSpecialItem(item.owned & 255)) continue;
                    }
                    else if ((item.flags & 2) != 0)
                    {
                        if (item.owned >= 250 || (appearance.accessory_special_2c4[item.owned / 32] & (1u << (item.owned % 32))) == 0) continue;
                    }
                    else
                    {
                        if (!ownsSecondaryItem(item.owned)) continue;
                        if (!WasUsed((int)girl, item.owned, appearance)) flags |= 2;
                        if (item.category == 1) ownedCategory1 = true;
                        flags |= 1;
                        if (restrictOwned && (flags & 2) == 0) continue;
                    }
                }
                if (item.palette == palette) flags |= 4;
                if (item.category == 2) category2 = true;
                else if (item.category == 9) category9 = true;
                if (ownedCategory1 && category2 && category9) appearance.flags_20c |= 0x20;
                if (item.attachment == 1 && body?.allow_attachment1 != 1 && (selector < 270 || selector > 272)) continue;
                candidates.Add(new Candidate { Item = item, Flags = flags });
            }
            // Original compaction uses the decremented count even if13 failed
            // another eligibility check. Retain this observable native edge case.
            if (!ownedCategory1 && item13Marked)
            {
                var thirteen = candidates.FindIndex(value => value.Item.selector == 13);
                if (thirteen >= 0) candidates.RemoveAt(thirteen);
                else if (candidates.Count > 0) candidates.RemoveAt(candidates.Count - 1);
            }
        }

        public static bool WasUsed(int girl, int item, LovePlusLoverAppearanceState owner)
        {
            var index = WardrobeIndex(girl, item);
            return index >= 0 && index < 192 && (owner.clothing_owned_1f4[index / 32] & 1) != 0;
        }

        private static int WardrobeIndex(int girl, int item)
        {
            if (item < 0 || item >= 388) return -1;
            if (item < 36) { var index = item - girl * 12; return index >= 0 && index < 12 ? index : -1; }
            if (item < 52) return item - 23;
            if (item < 235) { var index = item - girl * 61; return index >= 51 && index < 112 ? index - 23 : -1; }
            if (item <= 246) return -1;
            if (item < 331) return item - 157;
            if (item < 348) return (item - 330) % 6 + 173;
            if (item < 354) return (item - 348) % 2 + 179;
            if (item < 360) return (item - 354) % 2 + 181;
            if (item < 363) return item - 177;
            if (item < 369) return (item - 363) % 2 + 184;
            if (item < 375) return (item - 369) % 2 + 186;
            if (item < 381) return (item - 375) % 2 + 188;
            return item < 387 ? (item - 381) % 2 + 190 : -1;
        }

        public static Body GetBody(uint girl, int selector)
        {
            Load();
            return data.girls[girl].bodies.FirstOrDefault(value => value.selector == selector);
        }

        public static Item GetItem(int selector)
        {
            Load();
            return itemLookup.TryGetValue(selector, out var item) ? item : null;
        }

        public static Hair GetHair(uint girl, int family, int style)
        {
            Load();
            return data.girls[girl].hair.FirstOrDefault(value => value.family == family && value.style == style);
        }

        public static Hair GetHairBySelector(uint girl, int selector)
        {
            Load();
            return data.girls[girl].hair.FirstOrDefault(value => value.selector == selector);
        }

        public static Hair GetOriginalHairBySelector(uint girl, int selector)
        {
            Load();
            if (data.girls[girl].hair_lookup == null)
                throw new InvalidOperationException("Original417a90 hair lookup metadata is unavailable.");
            return data.girls[girl].hair_lookup.FirstOrDefault(value => value.selector == selector);
        }

        public void Restore(LovePlusCoordinateAppearance source)
        {
            // 0x415384 restores slots directly, without re-running insertion.
            Array.Copy(source.Items, items, items.Length);
            Array.Copy(source.GeneratedItems, generated, generated.Length);
        }

        public void AddSeasonalDefaults(int month)
        {
            for (var slot = 0; slot < 4; slot++)
            {
                if (items[slot] != -1 || (slot < 2 && month > 2 && month != 12) ||
                    (slot == 2 && (uint)bodyStyle >= 5)) continue;
                var category = new[] { 3, 4, 6, 7 }[slot];
                var eligible = candidates.Where(value => value.Item.category == category &&
                    value.Item.selector != 6 && (value.Item.selector < 109 || value.Item.selector > 112)).Take(20).ToList();
                eligible = Rank(eligible);
                if (eligible.Count == 0) continue;
                var selected = eligible[eligible.Count == 1 ? 0 : Draw(eligible.Count)];
                if (Add(selected.Item.selector)) candidates.Remove(selected);
            }
        }

        private List<Candidate> Rank(List<Candidate> source, int requestedCategory = -1)
        {
            // 0x413a04 returns immediately for a singleton, before any filter.
            if (source.Count <= 1) return source;
            var fresh = source.Where(value => (value.Flags & 2) != 0).ToList();
            if (fresh.Count != 0) source = fresh;
            else
            {
                var requested = source.Where(value => Array.IndexOf(requestedAccessories, (short)value.Item.selector) >= 0).ToList();
                if (requested.Count != 0) source = requested;
            }
            Func<Candidate, int> priority = value => Math.Min(2, bodyStyle == 0 ? value.Item.rank % 10 :
                bodyStyle == 1 ? value.Item.rank % 100 / 10 : bodyStyle == 2 ? value.Item.rank * 41 >> 12 : 2);
            var best = source.Min(priority);
            source = source.Where(value => priority(value) == best).ToList();
            if (requestedCategory >= 0)
            {
                var requested = source.Where(value => value.Item.category == requestedCategory).ToList();
                if (requested.Count != 0) source = requested;
            }
            var palette = source.Where(value => (value.Flags & 4) != 0).ToList();
            return palette.Count != 0 ? palette : source;
        }

        public bool Add(int selector)
        {
            if (selector < 0 || items.Contains(selector) || !itemLookup.TryGetValue(selector, out var item)) return false;
            if (item.hair >= 0)
            {
                if (RequiredHair == -1)
                {
                    if (GetHairBySelector(girl, item.hair)?.family != family) return false;
                    RequiredHair = item.hair;
                }
                if (RequiredHair != item.hair) return false;
            }
            if (item.hair_style != -1)
            {
                var hair = GetHair(girl, family, item.hair_style)?.selector ?? -1;
                if (RequiredHair == -1) RequiredHair = hair;
                if (RequiredHair != hair) return false;
            }
            int slot;
            switch (item.category)
            {
                case 3: slot = 0; break;
                case 4: slot = 1; break;
                case 6: slot = 2; break;
                case 7: slot = 3; break;
                default:
                    if (items.Any(value => value != -1 && itemLookup.TryGetValue(value, out var other) &&
                        other.attachment == item.attachment)) return false;
                    for (var index = 0; index < generated.Length; index++)
                        if (itemLookup.TryGetValue(generated[index], out var other) && other.attachment == item.attachment)
                            generated[index] = -1;
                    slot = Array.FindIndex(items, 4, 3, value => value == -1);
                    if (slot < 0) return false;
                    break;
            }
            items[slot] = selector;
            return true;
        }

        //415904 removes the attachment group from all ten slots, preserving order.
        public void RemoveAttachment(int attachment)
        {
            for (var i = 0; i < items.Length; i++)
                if (itemLookup.TryGetValue(items[i], out var item) && item.attachment == attachment) items[i] = -1;
            for (var i = 0; i < generated.Length; i++)
                if (itemLookup.TryGetValue(generated[i], out var item) && item.attachment == attachment) generated[i] = -1;
        }

        //414ae4 clears selector295 only from the three generated slots.
        public void RemoveGeneratedSelector(int selector)
        {
            for (var i=0;i<generated.Length;i++) if (generated[i]==selector) generated[i]=-1;
        }

        public void AddClothItems()
        {
            foreach (var selector in body?.items ?? Array.Empty<int>()) Add(selector);
        }

        public void CopyTo(LovePlusCoordinateAppearance target)
        {
            Array.Copy(items, target.Items, items.Length);
            Array.Copy(generated, target.GeneratedItems, generated.Length);
        }

        public int SelectHair(int bodyStyle, int background, int runtimeKind)
        {
            // 0x413308's style classification, native MapParam weights and FSP
            // kind are independent from the visible hair/model cache.
            var classes = new[] { 2, 2, 1, 2, 0, 0, 0, 1, 1, 0, -1, -1, -1, -1, 1, 2, 0, 1, 2, 0, 1, -1, -1, -1 };
            var weights = background >= -1 && background < 512 ? data.background_hair_weights[background + 1] : new int[3];
            var shift = runtimeKind >= 1 && runtimeKind <= 4 ? new[] { 0, -5, -10, -15, -30 }[runtimeKind] : 0;
            var available = data.girls[girl].hair.Where(value => value.family == family && classes[value.style] >= 0)
                .Select(value => new { Hair = value, Score = Math.Max(0, weights[classes[value.style]] +
                    (classes[value.style] == bodyStyle ? 30 : 0) + (value.kind == 0 ? 30 : 0) + shift) }).ToArray();
            if (available.Length == 0) return -1;
            var best = available.Max(value => value.Score);
            var choices = available.Where(value => value.Score == best).ToArray();
            return choices[choices.Length == 1 ? 0 : Draw(choices.Length)].Hair.selector;
        }

        public int[][] CandidateSnapshot() => candidates.Select(value => new[] { value.Item.selector,
            value.Item.category, value.Item.attachment, value.Item.rank, value.Flags }).ToArray();

        public static int NormalizeHair(int value)
        {
            switch (value)
            {
                case 431: return 331; case 432: return 330; case 433: return 9;
                case 435: return 338; case 436: return 340; case 437: return 339;
                case 439: return 342; case 440: return 343; case 441: return 345;
                case 443: return 350; case 444: case 445: return 348;
                case 447: case 449: return 353; case 448: return 354;
                case 451: return 47; case 452: return 360; case 453: return 361;
                case 455: case 457: return 370; case 456: return 367;
                case 459: return 376; case 460: case 461: return 373;
                case 463: case 465: return 382; case 464: return 379;
                default: return value;
            }
        }

        // 4149c4 runs after the final hairstyle has been resolved.
        public void ConstrainToHair(int selector)
        {
            if (selector == -1 || RequiredHair == selector) return;
            for (var i = 0; i < generated.Length; i++)
            {
                var item = GetItem(generated[i]);
                if (item == null) continue;
                if (item.selector == 26 || item.selector == 27)
                {
                    if (Array.IndexOf(HairAllowing26And27, selector) < 0) generated[i] = -1;
                }
                else if (item.category == 2)
                {
                    var required = GetHair(girl, family, item.hair_style)?.selector ?? -1;
                    if (required != selector && required != NormalizeHair(selector)) generated[i] = -1;
                }
                else if (item.hair >= 0 && item.hair != selector) generated[i] = -1;
            }
        }

        int suggestedItem = -1;
        public void GenerateDate() => GenerateDate(-1);
        public void GenerateDate(int preferred)
        {
            suggestedItem = preferred;
            try { Generate(1); }
            finally { suggestedItem = -1; }
        }
        public void GenerateOrdinary() => Generate(0);
        public void GenerateSchool() => Generate(2);

        //4155a4, also applied by414b30 mode2 before hair constraints.
        public void ConstrainToSchool()
        {
            for (var i = 0; i < generated.Length; i++)
            {
                if (!itemLookup.TryGetValue(generated[i], out var item)) continue;
                var keep = item.category == 1 ? item.selector != 295 || item.attachment == 0 :
                    item.category == 0 ? item.attachment != 3 : item.attachment == 0 && item.category != 9;
                if (!keep) generated[i] = -1;
            }
        }

        //4154bc filters the three generated accessory slots after hair checks.
        internal void ConstrainToSchoolSwimsuit()
        {
            for (var i = 0; i < generated.Length; i++)
            {
                if (!itemLookup.TryGetValue(generated[i], out var item)) continue;
                var keep = item.category == 1 ? item.selector != 295 :
                    item.category == 0 ? item.attachment != 3 : item.category == 9;
                if (!keep) generated[i] = -1;
            }
        }

        private void Generate(int mode)
        {
            var requested = RequestedCategory();
            var tried1 = false; var tried2 = false; var tried9 = false;
            for (var round = 0; round < 3; round++)
            {
                var eligible = new List<Candidate>();
                if (!tried1 && appearance.cooldown_26d > 0) { eligible = Collect(1); tried1 = true; }
                if (mode == 1 && !tried2 && appearance.cooldown_2b8 > 0) { eligible = Collect(2); tried2 = true; }
                if (mode != 2 && !tried9 && requested == 9) { eligible = Collect(9); tried9 = true; }
                if (eligible.Count == 0)
                {
                    if (mode == 1)
                    {
                        eligible = Collect(0);
                        if (appearance.cooldown_26d >= 0) eligible.AddRange(Collect(1));
                        if (appearance.cooldown_2b8 >= 0) eligible.AddRange(Collect(2));
                        eligible.AddRange(Collect(8)); eligible.AddRange(Collect(9));
                    }
                    else
                    {
                        //414b30 mode0 groups attachment0,3,4 in that order,
                        //then restricts categories. This differs from date1.
                        foreach(var attachment in mode == 2 ? new[]{3,4} : new[]{0,3,4})
                            eligible.AddRange(candidates.Where(value=>value.Item.attachment==attachment));
                        eligible=eligible.Where(value=>(value.Item.category==0&&value.Item.attachment!=3)||
                            (appearance.cooldown_26d>0&&value.Item.category==1)||(mode!=2&&value.Item.category==9)).ToList();
                    }
                }
                if (eligible.Count == 0) break;
                eligible = Rank(eligible, requested);
                if (eligible.Count == 0) break;
                for (var attempt = 0; attempt < 10; attempt++)
                {
                    var selected = eligible[Draw(eligible.Count)];
                    if (attempt == 0 && requested < 0 && suggestedItem >= 0)
                        selected = eligible.FirstOrDefault(c => (c.Item.flags & 3) == 0 &&
                            c.Item.owned == suggestedItem) ?? selected;
                    if (!AddGenerated(selected.Item.selector)) continue;
                    if (selected.Item.category == requested) requested = -1;
                    candidates.Remove(selected);
                    break;
                }
            }
            if ((mode != 1 || appearance.cooldown_2b8 < 1) && RequestedCategory() != 2 && Draw(100) < 50)
                for (var i = 0; i < generated.Length; i++)
                    if (itemLookup.TryGetValue(generated[i], out var item) && item.category == 2)
                    { generated[i] = -1; RequiredHair = -1; }
            if (mode == 2) ConstrainToSchool();
        }

        private int RequestedCategory()
        {
            var value = appearance.cooldown_31b;
            if (value % 14 == 0) return -1;
            var group = (value * 73 + 73) >> 10;
            return group == 0 ? 1 : group == 1 ? 2 : group == 2 ? 9 : -1;
        }

        private List<Candidate> Collect(int category) => candidates.Where(value => value.Item.category == category &&
            value.Item.selector != 6 && (value.Item.selector < 109 || value.Item.selector > 112)).Take(728).ToList();

        private bool AddGenerated(int selector)
        {
            if (generated.Contains(selector) || !itemLookup.TryGetValue(selector, out var item)) return false;
            if (item.hair >= 0)
            {
                if (RequiredHair == -1)
                {
                    if (GetHairBySelector(girl, item.hair)?.family != family) return false;
                    RequiredHair = item.hair;
                }
                if (RequiredHair != item.hair) return false;
            }
            if (item.hair_style != -1)
            {
                var hair = GetHair(girl, family, item.hair_style)?.selector ?? -1;
                if (RequiredHair == -1) RequiredHair = hair;
                if (RequiredHair != hair) return false;
            }
            if (items.Skip(4).Any(value => itemLookup.TryGetValue(value, out var other) && other.attachment == item.attachment) ||
                generated.Any(value => itemLookup.TryGetValue(value, out var other) && other.attachment == item.attachment)) return false;
            var slot = Array.IndexOf(generated, -1);
            if (slot < 0) return false;
            generated[slot] = selector;
            return true;
        }

        private int Draw(int count)
        {
            var value = random((uint)count);
            if (value >= count) throw new InvalidOperationException("Fashion RNG returned an invalid index.");
            return (int)value;
        }

        public static bool PrepareResourceData(string json)
        {
            if (data != null) return true;
            var source = JsonConvert.DeserializeObject<Data>(json);
            if (source?.schema != "loveplus-native-coordinate-metadata-v1" ||
                source.code_sha256 != "6f8aa532a6eae003a37807d22b0efbd3fdfaf3ae052166d24e94c7c76a317f4c" ||
                source.girls?.Length != 3 || source.items == null || source.background_hair_weights?.Length != 513)
                throw new InvalidDataException("Invalid native coordinate metadata.");
            itemLookup = source.items.ToDictionary(value => value.selector);
            data = source;
            return true;
        }

        private static void Load()
        {
            if (data != null) return;
            var asset = LovePlus.Content.LovePlusResources.Load<TextAsset>("LovePlusDemo/NativeCoordinateMetadata");
            if (asset == null) throw new InvalidDataException("Missing native coordinate metadata.");
            PrepareResourceData(asset.text);
        }
    }
}
