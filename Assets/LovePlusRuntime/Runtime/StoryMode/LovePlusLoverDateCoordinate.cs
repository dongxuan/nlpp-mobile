using System;
using System.Collections.Generic;

namespace LovePlus.Scenario
{
    /// <summary>
    /// 419ee8..41aa14 for a newly selected Lover date outfit (context 3/22).
    /// The caller owns clothing selection and supplies its transaction copies.
    /// This does not create a DatePlay session or publish persistent state.
    /// </summary>
    public static class LovePlusLoverDateCoordinate
    {
        public sealed class PreparedOutfit
        {
            public int Context = 3;
            public LovePlusCoordinateAppearance Casual;
            public LovePlusLoverAppearanceState Owner;
            public LovePlusLoverFashionRelationship Relationship;
            public LovePlusLoverDateClothing.Result Clothing;
            public Result Coordinate;
        }

        // Fresh DatePlay Fashion owner, without a temporary/replay outfit or
        // explicit suntan override. RNG must belong to the caller's transaction.
        public static PreparedOutfit Prepare(uint girl, int context, int month, int personality,
            int feeling, int feelingCategory, int charm, int itemRequest, int background,
            LovePlusLoverAppearanceState source, LovePlusLoverFashionRelationship relationship,
            Func<int, bool> ownsItem, Func<int, bool> ownsSpecialItem, Func<uint, uint> random,
            sbyte suntanOverride = -1, byte overrideStrength = 0, bool specialEvent = false, LovePlusCompanionLook look = null)
        {
            if (source == null || relationship == null) throw new ArgumentNullException();
            var owner = source.Copy();
            var relation = relationship.Copy();
            owner.EnsureInitializedForFashion(girl, checked((uint)personality));
            if (!owner.clothing_25d.HasValue || !owner.clothing_25e.HasValue || !owner.clothing_25f.HasValue ||
                !owner.clothing_kind_2b6.HasValue)
                throw new NotSupportedException("The original base appearance is unavailable.");
            // 41ec18 acquires the saved hair/color before the clothing branch.
            var initialHair = LovePlusLoverDateHair.Selector((int)girl, owner.hair_210, owner.hair_212);
            int suntanMode;
            uint suntanStrength;
            if (suntanOverride != -1)
            {
                suntanMode = unchecked((byte)suntanOverride);
                suntanStrength = overrideStrength;
            }
            else
            {
                var tan = Math.Min(3, owner.progress_26c * 171 >> 10);
                if ((owner.flags_20c & 1) != 0) tan--;
                suntanStrength = unchecked((byte)tan);
                suntanMode = (byte)tan != 0 ? unchecked((byte)owner.suntan_26b) : 0;
            }
            var selected = new LovePlusCoordinateAppearance
            {
                Hair = initialHair, HairVariant = unchecked((ushort)relation.value_70),
                Color = new uint[] { owner.clothing_25d.Value, owner.clothing_25e.Value, owner.clothing_25f.Value },
                ColorKind = owner.clothing_kind_2b6.Value,
                SuntanStrength = suntanStrength,
                SuntanMode = suntanMode
            };
            if (context != 3 || specialEvent || itemRequest != 0) look = null;
            var clothing = LovePlusLoverDateClothing.Resolve((int)girl, month, personality, feeling,
                relation.flags_84[5] != 0, owner, ownsItem, random,
                () => LovePlusLoverMeetingCoordinate.ResolveSchoolFallback(girl, month, personality, 1, owner), context, look?.style ?? -1);
            for (var i = 0; i < 4; i++)
            {
                selected.Cloth[i] = clothing.Selectors[i];
                selected.Variants[i] = clothing.Variants[i];
            }
            relation.ApplyClothing(clothing);
            var coordinate = Complete(girl, context, selected, initialHair, clothing.BodyStyle, month,
                personality, feelingCategory, charm, itemRequest, background, owner, ownsItem, ownsSpecialItem, random,
                specialEvent: specialEvent, look: look);
            relation.ApplyCoordinate(coordinate);
            return new PreparedOutfit { Context = context, Owner = owner, Relationship = relation, Clothing = clothing, Coordinate = coordinate };
        }

        // Existing Fashion+40 is authoritative. 41ec18 restores its hair/color,
        // then reads current suntan/relationship; 41aef0 restores clothes only.
        // Candidate construction still runs, even though GenerateDate is skipped.
        public static Result Reuse(uint girl, int month, int personality, int feelingCategory,
            int charm, LovePlusLoverAppearanceState owner, LovePlusLoverFashionRelationship relationship,
            Result previous, Func<int, bool> ownsItem, Func<int, bool> ownsSpecialItem, Func<uint, uint> random,
            sbyte suntanOverride = -1, byte overrideStrength = 0, int itemRequest = 0, bool specialEvent = false)
        {
            if (previous?.Temporary?.IsValid != true || owner == null || relationship == null)
                throw new InvalidOperationException("Date outfit reuse requires the original temporary descriptor and owners.");
            var selected = previous.Temporary.Copy();
            if (suntanOverride != -1)
            {
                selected.SuntanMode = unchecked((byte)suntanOverride);
                selected.SuntanStrength = overrideStrength;
            }
            else
            {
                var tan = Math.Min(3, owner.progress_26c * 171 >> 10);
                if ((owner.flags_20c & 1) != 0) tan--;
                selected.SuntanStrength = unchecked((byte)tan);
                selected.SuntanMode = (byte)tan != 0 ? unchecked((byte)owner.suntan_26b) : 0;
            }
            selected.HairVariant = unchecked((ushort)relationship.value_70);
            var bodyStyle = LovePlusLoverDateAccessories.GetBody(girl, selected.Cloth[0])?.style ?? -1;
            var result = Complete(girl, 3, selected, selected.Hair, bodyStyle, month, personality,
                feelingCategory, charm, itemRequest, 0, owner, ownsItem, ownsSpecialItem, random, previous.Temporary,
                specialEvent: specialEvent);
            result.ChangeFlags = previous.ChangeFlags;
            result.AccessoryToCheck = previous.AccessoryToCheck;
            return result;
        }

        public sealed class Result
        {
            public LovePlusCoordinateAppearance Appearance;
            public LovePlusCoordinateAppearance Temporary;
            public LovePlusCoordinateAppearance SnapshotItems;
            public uint ChangeFlags;
            public int AccessoryToCheck = -1;
            // 26c054 and 26c478(flag2,0) belong to the relationship owner.
            public bool ResetHairRelationship;
        }

        public static Result Complete(uint girl, int context, LovePlusCoordinateAppearance selected,
            int initialHair, int bodyStyle, int month, int personality, int feelingCategory,
            int charm, int itemRequest, int background, LovePlusLoverAppearanceState owner,
            Func<int, bool> ownsItem, Func<int, bool> ownsSpecialItem, Func<uint, uint> random,
            LovePlusCoordinateAppearance temporary = null, bool school = false, bool travelHair = false, short swimHair = -1, bool savedCoordinatePresent = false, bool swimEventHair = false, bool specialEvent = false, LovePlusCompanionLook look = null)
        {
            var dateClothing = context == 3 || context == 22;
            if (girl >= 3 || context < 0 || context > 32 || context == 9) throw new ArgumentOutOfRangeException();
            if (selected == null || owner == null || ownsItem == null || ownsSpecialItem == null || random == null)
                throw new ArgumentNullException();
            if (!owner.hair_211.HasValue || !owner.clothing_260.HasValue || !owner.clothing_261.HasValue ||
                !owner.clothing_262.HasValue || !owner.clothing_kind_2b7.HasValue || !owner.style_263.HasValue ||
                owner.accessory_requested_26e?.Length != 10 || owner.accessory_banned_282?.Length != 10)
                throw new NotSupportedException("The original date appearance owner is incomplete.");
            var result = new Result { Appearance = selected.Copy() };
            var output = result.Appearance;
            var family = (int)owner.hair_210;
            if (context == 3 && temporary == null)
            {
                var requested = family;
                if (owner.cooldown_31a == 0)
                {
                    requested = owner.hair_211.Value;
                    if (family == 0 && requested == 2)
                    {
                        owner.cooldown_31a = 32;
                        requested = 1;
                    }
                }
                if (requested != -1 && requested != family)
                {
                    var style = owner.hair_212;
                    owner.hair_210 = checked((sbyte)requested);
                    owner.hair_212 = style == 7 ? (sbyte)14 : style == 8 ? (sbyte)2 : style == 9 ? (sbyte)4 : style;
                    family = requested;
                    // 419f64..419f9c retains the remapped style in r2 for
                    // 418a60; the decompiler omits that third argument.
                    output.Hair = LovePlusLoverDateHair.Selector((int)girl, family, owner.hair_212);
                    output.HairVariant = 0;
                    result.ChangeFlags |= 1;
                    result.ResetHairRelationship = true;
                }
                var color = new uint[] { owner.clothing_260.Value, owner.clothing_261.Value, owner.clothing_262.Value };
                if (color[0] != owner.clothing_25d || color[1] != owner.clothing_25e || color[2] != owner.clothing_25f)
                    result.ChangeFlags |= 4;
                output.Color = color;
                output.ColorKind = owner.clothing_kind_2b7.Value;
                if (unchecked((sbyte)output.ColorKind) > 14) result.ChangeFlags |= 8;
            }
            var accessories = new LovePlusLoverDateAccessories(girl, output.Cloth[0], family, bodyStyle,
                month, personality, feelingCategory, charm, random, owner, owner.accessory_requested_26e,
                ownsItem, ownsSpecialItem);
            // Context22 temporarily suppresses the category2 cooldown request.
            var cooldown = owner.cooldown_2b8;
            try
            {
                if (temporary != null) accessories.Restore(temporary);
                else
                {
                    if (context == 22) owner.cooldown_2b8 = -1;
                    if (dateClothing) accessories.GenerateDate(look?.accessory ?? -1);
                    else if (school) accessories.GenerateSchool();
                    else accessories.GenerateOrdinary();
                }
            }
            finally { owner.cooldown_2b8 = cooldown; }
            accessories.AddSeasonalDefaults(month);
            var finalHairForChecks = initialHair;
            if (output.Hair == initialHair)
            {
                if ((context == 4 || context == 8) && swimEventHair)
                {
                    var eventHair = new[] {345,340,334,360,356,351,377,373,370}[(int)girl*3+family];
                    var normalized = LovePlusLoverDateAccessories.NormalizeHair(eventHair);
                    if (owner.hair_212 != (LovePlusLoverDateAccessories.GetHairBySelector(girl,normalized)?.style ?? -1))
                        result.ChangeFlags |= 2;
                    var color = LovePlusLoverClothingSelection.Decode(0,girl);
                    if (owner.clothing_25d != color[0] || owner.clothing_25e != color[1] || owner.clothing_25f != color[2])
                        result.ChangeFlags |= 4;
                    output.Hair=eventHair;output.Color=new uint[]{color[0],color[1],color[2]};output.ColorKind=0;
                    accessories.RemoveAttachment(4);
                }
                var chosen = SpecialHair(output.Cloth[0], family);
                if (chosen < 0)
                {
                    var body = LovePlusLoverDateAccessories.GetBody(girl, output.Cloth[0]);
                    chosen = LovePlusLoverDateHair.Selector((int)girl, family, body?.hair_style ?? -1);
                    if (!Available(girl, chosen))
                    {
                        var required = accessories.RequiredHair;
                        // 41a34c loads the accessory requirement into r0;
                        // only an alias changed by422608 overrides this choice.
                        if (required != -1 && LovePlusLoverDateAccessories.NormalizeHair(required) != required)
                            chosen = required;
                        if (!Available(girl, chosen) && dateClothing && itemRequest != 3 && temporary == null)
                            chosen = LovePlusLoverDateHair.Resolve((int)girl, family, bodyStyle,
                                background, feelingCategory, owner, random, look?.hair ?? 0);
                    }
                }
                if (!Available(girl, chosen) && context == 4)
                {
                    chosen = swimHair != -1 ? swimHair : LovePlusLoverDateHair.Selector((int)girl, family, 5);
                    if (swimHair == -1 && !savedCoordinatePresent && (owner.flags_20c & 0x100) != 0)
                    {
                        var draw = random(100);
                        if (draw >= 100) throw new InvalidOperationException("Invalid original swimming hair random value.");
                        if (draw < (feelingCategory < 3 ? 70u : 80u)) chosen = -1;
                    }
                }
                if (!Available(girl, chosen) && travelHair && (context == 27 || context == 28))
                {
                    //4210d8: Atami event hair is a final fallback, after the
                    //body and accessory hair requirements. It resets attachment4.
                    chosen = new[] {345,340,334,360,356,351,377,373,370}[(int)girl * 3 + family];
                    var color = LovePlusLoverClothingSelection.Decode(0, girl);
                    output.Color = new uint[] { color[0], color[1], color[2] };
                    output.ColorKind = 0;
                    accessories.RemoveAttachment(4);
                }
                if (chosen >= 0 && (chosen >= 996 || Available(girl, chosen))) output.Hair = chosen;
                finalHairForChecks = output.Hair;
            }
            // The native local retains initialHair when a family change above
            // bypassed this selection block. Preserve that ordering for checks.
            accessories.ConstrainToHair(finalHairForChecks);
            if (school) accessories.ConstrainToSchool();
            if (context == 6) accessories.ConstrainToSchoolSwimsuit();
            if (specialEvent) accessories.RemoveGeneratedSelector(295);
            result.SnapshotItems = new LovePlusCoordinateAppearance();
            accessories.CopyTo(result.SnapshotItems);
            //419320: ordinary Title also applies the requested accessory group;
            //an active trip suppresses this automatic request (local_74).
            if (itemRequest == 2 || (context == 8 && !specialEvent))
                AddRequestedItem(accessories, owner.cooldown_2b5, ownsItem, random);
            accessories.AddClothItems();
            accessories.CopyTo(output);
            if (context == 3 && temporary == null)
            {
                foreach (var selector in output.GeneratedItems)
                {
                    var item = LovePlusLoverDateAccessories.GetItem(selector);
                    if (item == null || item.owned < 0 || item.owned >= 513) continue;
                    if (!LovePlusLoverDateAccessories.WasUsed((int)girl, item.owned, owner))
                    {
                        result.AccessoryToCheck = selector;
                        result.ChangeFlags = (result.ChangeFlags & ~64u) | 32;
                        break;
                    }
                    if (Array.IndexOf(owner.accessory_requested_26e, (short)selector) >= 0)
                    {
                        result.AccessoryToCheck = selector;
                        result.ChangeFlags |= 64;
                    }
                }
                for (var i = 9; i > 0; i--)
                {
                    owner.accessory_requested_26e[i] = owner.accessory_requested_26e[i - 1];
                    owner.accessory_banned_282[i] = owner.accessory_banned_282[i - 1];
                }
                owner.accessory_requested_26e[0] = -1;
                var previousStyle = owner.date_descriptor_48?.IsValid == true
                    ? LovePlusLoverDateAccessories.GetBody(girl, owner.date_descriptor_48.Cloth[0])?.style ?? -1
                    : owner.style_263.Value;
                if (bodyStyle != previousStyle) result.ChangeFlags |= 16;
                var normalized = LovePlusLoverDateAccessories.NormalizeHair(finalHairForChecks);
                if (owner.hair_212 != (LovePlusLoverDateAccessories.GetHairBySelector(girl, normalized)?.style ?? -1))
                    result.ChangeFlags |= 2;
            }
            result.Temporary = temporary?.Copy() ?? output.Copy();
            if (temporary == null) result.Temporary.CopyItemsFrom(result.SnapshotItems);
            if (context == 22)
            {
                output.Cloth[3] = -1;
                output.Variants[3] = 0;
                output.Items[0] = output.Items[1] = output.Items[2] = -1;
            }
            return result;
        }

        private static bool Available(uint girl, int selector) => selector >= 996 ||
            LovePlusLoverDateAccessories.GetHairBySelector(girl, selector)?.available == true;

        private static int SpecialHair(int cloth, int family)
        {
            switch (cloth)
            {
                case 529: return 997;
                case 595: return 998;
                case 659: return 999;
                case 1004: return family + 1000;
                case 1011: return family + 1007;
                case 1018: return family + 1014;
                default: return -1;
            }
        }

        private static void AddRequestedItem(LovePlusLoverDateAccessories accessories, byte request,
            Func<int, bool> ownsItem, Func<uint, uint> random)
        {
            if (request == 0) return;
            var group = (request - 1) / 14; //72ccd4; this is a request group, not the current girl.
            if (group > 2) return;
            var candidates = new List<int>();
            foreach (var selector in new[] { 88 + group, 231 + 2 * group, 232 + 2 * group })
            {
                var item = LovePlusLoverDateAccessories.GetItem(selector);
                if (item != null && ownsItem(item.owned)) candidates.Add(selector);
            }
            if (candidates.Count == 0) return;
            var index = candidates.Count == 1 ? 0u : random((uint)candidates.Count);
            if (index >= candidates.Count) throw new InvalidOperationException("Original accessory RNG index is invalid.");
            accessories.Add(candidates[(int)index]);
        }
    }
}
