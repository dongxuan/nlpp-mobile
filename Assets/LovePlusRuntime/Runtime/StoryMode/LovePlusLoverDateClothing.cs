using System;
using System.Collections.Generic;
using System.Linq;

namespace LovePlus.Scenario
{
    /// <summary>Original 41aef0 date body selection, with live ownership, history and RNG.</summary>
    public static partial class LovePlusLoverDateClothing
    {
        private sealed class Candidate
        {
            public readonly int Selector, Variant, Style, Item, Palette, SelectionPalette, Wardrobe, Flags, TypeField;
            public readonly int BodyType, BodyStyle, LegType, LinkedSelector, LinkedVariant;
            public readonly int[] RequiredItems, Unlocks;
            public Candidate(int selector, int variant, int style, int item, int palette, int selectionPalette, int wardrobe,
                int flags, int typeField, int bodyType, int bodyStyle, int legType, int linkedSelector,
                int linkedVariant, int[] requiredItems, int[] unlocks)
            {
                Selector = selector; Variant = variant; Style = style; Item = item; Palette = palette;
                SelectionPalette = selectionPalette; Wardrobe = wardrobe; Flags = flags; TypeField = typeField; BodyType = bodyType;
                BodyStyle = bodyStyle; LegType = legType; LinkedSelector = linkedSelector;
                LinkedVariant = linkedVariant; RequiredItems = requiredItems; Unlocks = unlocks;
            }
        }

        public sealed class Result
        {
            public readonly int[] Selectors = { -1, -1, -1, -1 };
            public readonly byte[] Variants = new byte[4];
            public int BodyStyle;
            public bool PreferredStyleSatisfied;
            public bool ClearRelationshipFlags4And5;
            public bool? RelationshipFlag6;
            public bool UsedSchoolFallback;
        }

        // Pass a transaction-owned appearance. This writes both original history
        // matrices and preference264; publication belongs to the date transaction.
        public static Result Resolve(int girl, int month, int personality, int feeling,
            bool relationshipFlag5, LovePlusLoverAppearanceState appearance,
            Func<int, bool> ownsInventoryItem, Func<uint, uint> random,
            Func<Result> schoolFallback, int context = 3, int suggestedStyle = -1)
        {
            if (girl < 0 || girl >= 3 || month < 1 || month > 12 || personality < 0 || personality >= 4 ||
                (context != 3 && context != 22)) throw new ArgumentOutOfRangeException();
            if (appearance == null || ownsInventoryItem == null || random == null)
                throw new ArgumentNullException();
            RequireOwner(appearance);
            var originalStyle = appearance.style_263.Value;
            var preferredStyle = PreferredStyle(girl, personality, appearance);
            int style = appearance.preference_264.Value;
            if (style == -1) style = relationshipFlag5 ? preferredStyle :
                context == 3 && suggestedStyle >= 0 && suggestedStyle < 3 ? suggestedStyle : originalStyle;
            else if (style == 3) style = feeling > 191 ? 3 : originalStyle;
            var palette = personality == 0 || personality == 2 ? 1 : 2;
            var season = month >= 3 && month <= 5 ? 0 : month >= 6 && month <= 8 ? 1 :
                month >= 9 && month <= 11 ? 2 : 3;
            var result = new Result();
            var bodyType = -1;
            var legType = -1;
            Candidate linked = null;
            for (var slot = 0; slot < 4; slot++)
            {
                if (slot == 1 && bodyType == 0 || slot == 3 && month > 2 && month != 12) continue;
                Candidate selected;
                if (slot == 2 && linked != null) selected = linked;
                else
                {
                    var index = ((girl * 4 + season) * 4 + slot) * 5 + legType + 1;
                    var all = Pools[Lookup[index]].Select(i => Candidates[i]).Where(row =>
                        (appearance.flags_20c & row.Flags) == row.Flags &&
                        row.Unlocks.All(bit => (appearance.clothing_unlock_2bc[bit / 32] & (1u << (bit % 32))) != 0) &&
                        row.RequiredItems.All(ownsInventoryItem)).ToArray();
                    var pool = all;
                    Func<int, int, bool> filter = (kind, value) =>
                    {
                        pool = pool.Where(row => Accept(row, slot, kind, value, appearance)).ToArray();
                        return (pool.Length & 255) != 0;
                    };
                    Func<int, Candidate> select = preference => Select(pool, preference, random, true);
                    selected = null;
                    if (context == 22 && filter(11, 3))
                    {
                        selected = select(palette);
                        if (filter(0, style & 255)) selected = select(palette);
                    }
                    if (selected == null && appearance.color_request_31f != 0)
                    {
                        pool = all;
                        if (filter(7, appearance.color_request_31f.Value) ||
                            filter(8, appearance.color_request_31f.Value) || filter(9, appearance.color_request_31f.Value))
                        {
                            selected = select(0);
                            if (filter(0, style & 255)) selected = select(0);
                        }
                    }
                    if (selected == null && appearance.type_request_320 != 0)
                    {
                        pool = all;
                        if (filter(11, appearance.type_request_320.Value))
                        {
                            selected = select(palette);
                            if (filter(0, style & 255)) selected = select(palette);
                        }
                    }
                    if (selected == null && style == 3)
                    {
                        pool = all;
                        var any = filter(0, 3);
                        if (slot != 2) any = filter(4, 10);
                        if (any) selected = select(palette);
                    }
                    if (selected == null)
                    {
                        pool = all;
                        filter(10, 5);
                        if (slot != 2) { filter(4, 5); filter(3, 5); }
                        if (filter(0, style & 255))
                        {
                            selected = select(palette);
                            if (filter(5, 0)) selected = select(palette);
                        }
                    }
                    if (selected == null)
                    {
                        pool = all;
                        if (slot != 2) { filter(4, 5); filter(3, 5); }
                        if (filter(6, appearance.leg_kind_26a.Value))
                        {
                            selected = select(palette);
                            if (filter(0, style & 255)) selected = select(palette);
                        }
                    }
                    if (selected == null)
                    {
                        pool = all;
                        filter(1, 3);
                        if (filter(1, 4)) selected = select(palette);
                    }
                    if (selected == null)
                    {
                        if (schoolFallback == null)
                            throw new NotSupportedException("Original date clothing fallback needs its school coordinate owner.");
                        result = schoolFallback();
                        result.UsedSchoolFallback = true;
                        return result;
                    }
                }
                result.Selectors[slot] = selected.Selector;
                result.Variants[slot] = (byte)selected.Variant;
                RecordSeen(girl, appearance, selected.Selector, selected.Variant);
                appearance.RecordClothingHistory(false, slot, (short)selected.Selector, (byte)selected.Variant);
                appearance.RecordClothingHistory(true, slot, (short)selected.Selector, (byte)selected.Variant);
                if (slot == 0) { bodyType = selected.BodyType; result.BodyStyle = selected.BodyStyle; }
                style = result.BodyStyle;
                if (slot >= 2) continue;
                linked = selected.LinkedSelector < 0 ? null : new Candidate(selected.LinkedSelector,
                    selected.LinkedVariant, 0, 0, 0, 0, -1, 0, -1, -1, -1, -1, -1, 0,
                    Array.Empty<int>(), Array.Empty<int>());
                if (linked != null)
                {
                    RecordSeen(girl, appearance, linked.Selector, linked.Variant);
                    result.Selectors[2] = linked.Selector;
                    result.Variants[2] = (byte)linked.Variant;
                }
                if (selected.BodyType != 1) legType = selected.LegType;
            }
            result.PreferredStyleSatisfied = result.BodyStyle == preferredStyle && relationshipFlag5;
            result.ClearRelationshipFlags4And5 = result.PreferredStyleSatisfied;
            // 41b6cc..41b6e8 uses original263, omitted from the Ghidra call signature.
            if (result.BodyStyle == style) result.RelationshipFlag6 = originalStyle != style;
            if (result.BodyStyle == appearance.preference_264) appearance.preference_264 = -1;
            return result;
        }

        private static void RecordSeen(int girl, LovePlusLoverAppearanceState a, int selector, int variant)
        {
            var packed = ((uint)girl << 24) | (uint)selector | ((uint)variant << 16);
            if (SeenIndices.TryGetValue(packed, out var index)) a.clothing_seen_298[index / 32] |= 1u << (index % 32);
        }

        private static void RequireOwner(LovePlusLoverAppearanceState a)
        {
            if (!a.style_263.HasValue || !a.preference_264.HasValue || !a.style_score_265.HasValue ||
                !a.style_score_266.HasValue || !a.style_score_267.HasValue || !a.leg_kind_26a.HasValue ||
                !a.color_request_31f.HasValue || !a.type_request_320.HasValue ||
                a.clothing_history_84?.Length != 40 || a.clothing_history_124?.Length != 40 ||
                a.clothing_owned_1f4?.Length != 6 || a.clothing_unlock_2bc?.Length != 2 || a.clothing_seen_298?.Length != 4)
                throw new NotSupportedException("This save has no complete original date clothing owner.");
        }

        public static int PreferredStyle(int girl, int personality, LovePlusLoverAppearanceState a)
        {
            if (girl < 0 || girl >= 3 || personality < 0 || personality >= 4) return -1;
            if (!a.style_score_265.HasValue || !a.style_score_266.HasValue || !a.style_score_267.HasValue)
                throw new NotSupportedException("Original clothing preference weights are unavailable.");
            var start = girl * 12 + personality * 3;
            var values = new[] { StyleWeights[start] + a.style_score_265.Value,
                StyleWeights[start + 1] + a.style_score_266.Value, StyleWeights[start + 2] + a.style_score_267.Value };
            return values[2] >= Math.Max(values[0], values[1]) ? 2 : values[1] >= values[0] ? 1 : 0;
        }

        private static bool Accept(Candidate c, int slot, int kind, int value, LovePlusLoverAppearanceState a)
        {
            switch (kind)
            {
                case 0: return c.Style == value;
                case 1: return c.Style != value;
                case 3: case 4:
                    var history = kind == 3 ? a.clothing_history_84 : a.clothing_history_124;
                    var packed = (uint)c.Selector | ((uint)c.Variant << 16);
                    for (var i = 0; i < value && i < 10; i++)
                        if ((history[i * 4 + slot] & 0xffffff) == packed) return false;
                    return true;
                case 5:
                    // Preserve the native 72d00c/72d014/72d018 quirk: shifted bit
                    // is normalized to one before AND, so this reads word bit0.
                    return c.Wardrobe < 0 || c.Wardrobe >= 192 || (a.clothing_owned_1f4[c.Wardrobe / 32] & 1) == 0;
                case 6:
                    if (slot == 2) return value == 1 ? c.LegType == 4 : value == 2 ? c.LegType >= 2 && c.LegType <= 3 :
                        value != 3 || c.LegType <= 1;
                    return c.BodyType == 1 || value < 2 || (value == 2 ? c.LegType <= 1 : value != 3 || c.LegType == 0);
                case 7: return PaletteScore(c.Palette, value) == 3;
                case 8: return PaletteScore(c.Palette, value) >= 2;
                case 9: var score = PaletteScore(c.Palette, value); return score == 1 || score == 3;
                case 10: return c.Item <= 512;
                case 11:
                    if (slot == 2) return true;
                    return value == 1 ? c.BodyType == 1 || c.TypeField == 0 : value == 2 ? c.BodyType == 0 :
                        value == 3 ? c.BodyType == 1 || c.TypeField == 1 : value != 4 || c.BodyType == 1 || c.LegType == 0;
                default: throw new ArgumentOutOfRangeException(nameof(kind));
            }
        }

        private static Candidate Select(Candidate[] rows, int preference, Func<uint, uint> random, bool wrappedCount)
        {
            var count = wrappedCount ? rows.Length & 255 : rows.Length;
            if (count == 0) return null;
            var chosen = rows[count < 2 ? 0 : Draw(random, count)];
            if (preference == 0) return chosen;
            var variants = rows.Where(row => row.Selector == chosen.Selector).GroupBy(row => row.Variant)
                .Select(group => group.First()).ToArray();
            var best = variants.Max(row => PaletteScore(row.SelectionPalette, preference));
            var matching = variants.Where(row => PaletteScore(row.SelectionPalette, preference) == best).ToArray();
            return matching[Draw(random, matching.Length)];
        }

        public static int PaletteScore(int source, int preference)
        {
            if (source == preference) return 3;
            var a = source == 1 || source == 3;
            var b = preference == 1 || preference == 3;
            var c = source == 1 || source == 2;
            var d = preference == 1 || preference == 2;
            return a != b ? c != d ? 0 : 1 : 2;
        }

        private static int Draw(Func<uint, uint> random, int count)
        {
            var result = random((uint)count);
            if (result >= count) throw new InvalidOperationException("Original clothing RNG is out of range.");
            return (int)result;
        }
    }
}
