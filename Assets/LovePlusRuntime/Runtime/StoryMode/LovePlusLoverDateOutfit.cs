using System;

namespace LovePlus.Scenario
{
    /// <summary>Fresh ordinary DatePlay Fashion owner: capture raw charm before
    /// p900 changes the abilities, then run the original context3 coordinate.
    /// The caller supplies transaction copies and keeps this outfit for later
    /// stages. No persistent live save or displayed mesh is read here.</summary>
    public sealed class LovePlusLoverDateOutfit
    {
        public uint Girl { get; }
        public int CapturedCharm { get; }
        public LovePlusLoverDateCoordinate.PreparedOutfit Prepared { get; }

        private readonly LovePlusLoverModeState lover;
        private readonly Func<int, bool> ownsItem, ownsSpecialItem;
        public int ReuseCount { get; private set; }
        public bool Completed { get; private set; }
        //4223c8 starts both gates at0; beach arrival and context4 independently
        //write+6e and+6d. Returning to ordinary clothes retains these gates.
        private byte? exposureGate6d = 0, exposureGate6e = 0;
        private short? exposureSelector50;
        private readonly LovePlusLoverSwimsuit.Cache swimsuit = new LovePlusLoverSwimsuit.Cache();

        private LovePlusLoverDateOutfit(uint girl, int charm, LovePlusLoverDateCoordinate.PreparedOutfit prepared,
            LovePlusLoverModeState lover, Func<int, bool> ownsItem, Func<int, bool> ownsSpecialItem)
        {
            Girl = girl; CapturedCharm = charm; Prepared = prepared;
            this.lover = lover; this.ownsItem = ownsItem; this.ownsSpecialItem = ownsSpecialItem;
        }

        //421f7c is the actual mode2 matching Appearance, independently of the
        //descriptor cached in Prepared.609 must write this transaction owner.
        public LovePlusLoverAppearanceState AcquireFashionAppearance(uint girl)
        {
            if (Completed) throw new InvalidOperationException("The date outfit has already ended.");
            if (!lover.HasNativeRecord || lover.NativeMode != 2 || lover.GirlId != girl) return null;
            if (lover.Appearance == null || !lover.CharacterType.HasValue)
                throw new NotSupportedException("The date's actual Fashion Appearance is unknown.");
            lover.Appearance.EnsureInitializedForFashion(girl, (uint)lover.CharacterType.Value);
            return lover.Appearance;
        }

        public void SynchronizeAppearanceChanges()
        {
            if (Completed) throw new InvalidOperationException("The date outfit has already ended.");
            Prepared.Owner = lover.Appearance.Copy();
        }

        public void CoordinateScript(int context, DateTime clock, ScenarioGameState state, int background = 0)
        {
            if (Completed) throw new InvalidOperationException("The date outfit has already ended.");
            if (context == 3 && Prepared.Coordinate.Temporary != null)
            { ReuseOrdinary(clock.Month, state.NextRandom); return; }
            if (context != 1 && context != 3 && context != 4) throw new NotSupportedException("Date clothing requires its original context owner.");
            LovePlusLoverDateCoordinate.PreparedOutfit next;
            if (context == 4)
            {
                next = LovePlusLoverSwimsuit.Prepare(Girl,clock,background,lover.CharacterType.Value,
                    lover.Feeling.Value,unchecked((short)new LovePlusPlayerAbilityState(state).Get(3)),
                    lover.Appearance,lover.FashionRelationship,ownsItem,ownsSpecialItem,state.NextRandom,
                    swimsuit,state,Prepared.Coordinate.Temporary,Prepared.Casual,
                    Prepared.Coordinate.ChangeFlags,Prepared.Coordinate.AccessoryToCheck);
                if (LovePlusMapBackgroundRules.MainMap(unchecked((uint)background)) == 305) exposureGate6d = 1;
                exposureSelector50 = swimsuit.Selector;
            }
            else if (context == 3)
                next = LovePlusLoverDateCoordinate.Prepare(Girl, 3, clock.Month, lover.CharacterType.Value,
                    lover.Feeling.Value, LovePlusGirlFeelingRules.Level(lover.CharacterType.Value, lover.Feeling.Value),
                    CapturedCharm, 0, 0, lover.Appearance, lover.FashionRelationship, ownsItem, ownsSpecialItem, state.NextRandom);
            else
            {
                if (Prepared.Coordinate.Temporary != null)
                    throw new NotSupportedException("A school override of an active date wardrobe needs its temporary owner.");
                var owner = lover.Appearance.Copy(); var relation = lover.FashionRelationship.Copy();
                var school = LovePlusLoverMeetingCoordinate.Prepare(Girl, 1, clock, 0, lover.CharacterType.Value,
                    lover.Feeling.Value, owner, relation, ownsItem, ownsSpecialItem, state.NextRandom, 1,
                    CapturedCharm, state, previousCasual: Prepared.Casual);
                var clothes = new LovePlusLoverDateClothing.Result { BodyStyle = school.BodyStyle };
                Array.Copy(school.Visible.Cloth, clothes.Selectors, 4);
                for (var i = 0; i < 4; i++) clothes.Variants[i] = (byte)school.Visible.Variants[i];
                next = new LovePlusLoverDateCoordinate.PreparedOutfit { Context = 1, Casual = school.Casual,
                    Owner = owner, Relationship = relation, Clothing = clothes,
                    Coordinate = new LovePlusLoverDateCoordinate.Result { Appearance = school.Visible } };
            }
            Prepared.Context = next.Context; Prepared.Casual = next.Casual;
            Prepared.Owner = next.Owner; Prepared.Relationship = next.Relationship;
            Prepared.Clothing = next.Clothing; Prepared.Coordinate = next.Coordinate;
            lover.ApplyPreparedDateAppearance(Prepared); ReuseCount++;
        }

        public void ReuseOrdinary(int month, Func<uint, uint> random)
        {
            if (Completed) throw new InvalidOperationException("The date outfit has already ended.");
            if (!lover.IsActive || lover.GirlId != Girl || !lover.CharacterType.HasValue || !lover.Feeling.HasValue)
                throw new InvalidOperationException("The date outfit no longer has its active Lover owner.");
            var owner = lover.Appearance.Copy();
            var relationship = lover.FashionRelationship.Copy();
            var result = LovePlusLoverDateCoordinate.Reuse(Girl, month, lover.CharacterType.Value,
                LovePlusGirlFeelingRules.Level(lover.CharacterType.Value, lover.Feeling.Value), CapturedCharm,
                owner, relationship, Prepared.Coordinate, ownsItem, ownsSpecialItem, random);
            Prepared.Owner = owner;
            Prepared.Relationship = relationship;
            Prepared.Coordinate = result;
            Prepared.Context = 3;
            lover.ApplyPreparedDateAppearance(Prepared);
            ReuseCount++;
        }

        //3b1a94 stage11/305 writes+6e from3ac724's effective Date weather.
        public void ObserveBeachArrival(uint weather)
        {
            if (Completed) throw new InvalidOperationException("The date outfit has already ended.");
            exposureGate6e = weather == 0 ? (byte)1 : (byte)0;
        }

        //Explicit restoration boundary for an externally captured Fashion owner.
        //Unknown fields remain null and prevent an unsafe completion.
        public void ObserveExposureState(byte? gate6d, byte? gate6e, short? selector50)
        {
            if (Completed) throw new InvalidOperationException("The date outfit has already ended.");
            exposureGate6d = gate6d; exposureGate6e = gate6e; exposureSelector50 = selector50;
        }

        public LovePlusLoverDateOutfitCompletion.Result CompleteOrdinary(bool loverMode)
            => CompleteOrdinaryCore(loverMode, null, -1, 0);

        public LovePlusLoverDateOutfitCompletion.Result CompleteOrdinaryWithDisplay(bool loverMode,
            byte equipment, sbyte suntanOverride = -1, byte overrideStrength = 0)
            => CompleteOrdinaryCore(loverMode, equipment, suntanOverride, overrideStrength);

        private LovePlusLoverDateOutfitCompletion.Result CompleteOrdinaryCore(bool loverMode,
            byte? equipment, sbyte suntanOverride, byte overrideStrength)
        {
            if (Completed) throw new InvalidOperationException("The date outfit has already ended.");
            if (!lover.IsActive || lover.GirlId != Girl)
                throw new InvalidOperationException("The date outfit no longer has its active Lover owner.");
            var completion = LovePlusLoverDateOutfitCompletion.Complete(lover.Appearance,
                lover.FashionRelationship, Prepared.Coordinate.Temporary, exposureGate6d,
                exposureGate6e, exposureSelector50, loverMode);
            if (equipment.HasValue)
            {
                var rebuilt = LovePlusLoverOrdinaryAppearance.Rebuild(Girl, completion.Owner,
                    completion.Relationship, equipment.Value, suntanOverride, overrideStrength);
                completion.VisibleAppearance = rebuilt.Appearance;
                completion.VisibleBodyStyle = rebuilt.BodyStyle;
            }
            Prepared.Owner = completion.Owner;
            Prepared.Relationship = completion.Relationship;
            lover.ApplyPreparedDateAppearance(Prepared);
            //421f18/421f20 release the temporary descriptor and clear changes.
            //The old visible date appearance is invalid after ending. Retain
            //only a rebuilt descriptor when actual Fashion inputs were supplied.
            Prepared.Coordinate.Appearance = completion.VisibleAppearance?.Copy();
            Prepared.Coordinate.Temporary = null;
            Prepared.Coordinate.ChangeFlags = 0;
            exposureGate6d = exposureGate6e = 0;
            Completed = true;
            return completion;
        }

        public static LovePlusLoverDateOutfit PrepareOrdinary(ScenarioGameState transactionGame,
            LovePlusLoverModeState transactionLover, LovePlusLoverDateEntryContext entry)
        {
            if (transactionLover?.Inventory == null) throw new ArgumentNullException(nameof(transactionLover));
            return PrepareOrdinary(transactionGame, transactionLover, entry,
                transactionLover.Inventory.ReadDateAccessoryOwnership);
        }

        public static LovePlusLoverDateOutfit PrepareOrdinary(ScenarioGameState transactionGame,
            LovePlusLoverModeState transactionLover, LovePlusLoverDateEntryContext entry,
            Func<int, bool> ownsSpecialItem, Func<uint, uint> random = null)
        {
            if (transactionGame == null || transactionLover == null || entry == null || ownsSpecialItem == null)
                throw new ArgumentNullException();
            if (entry.DateType < 0 || entry.DateType > 3) throw new ArgumentOutOfRangeException(nameof(entry));
            if (!transactionLover.IsActive || transactionLover.GirlId < 0 || transactionLover.GirlId >= 3 ||
                !transactionLover.CharacterType.HasValue || !transactionLover.Feeling.HasValue ||
                transactionLover.Appearance == null || transactionLover.FashionRelationship == null ||
                transactionLover.Inventory?.secondaryOwned == null)
                throw new InvalidOperationException("Date outfit needs the original Lover, appearance and secondary item ownership records.");
            transactionLover.Inventory.Validate();
            var girl = (uint)transactionLover.GirlId;
            var personality = transactionLover.CharacterType.Value;
            var feeling = transactionLover.Feeling.Value;
            //41d6bc reads ability3+4 as signed16 before native135 consumes it.
            var charm = unchecked((short)new LovePlusPlayerAbilityState(transactionGame).Get(3));
            Func<int, bool> ownsItem = id =>
            {
                if (!transactionLover.Inventory.TryReadSecondaryOwned(id, out var owned))
                    throw new InvalidOperationException("Secondary item ownership is unavailable.");
                return owned;
            };
            //4223c8 initializes itemRequest+84 to0. DatePlay3b1720 passes
            //background0, not the selected destination or rendered background.
            LovePlusLoverDateCoordinate.PreparedOutfit prepared;
            if (entry.DateType == 1)
            {
                var owner = transactionLover.Appearance.Copy();
                var relation = transactionLover.FashionRelationship.Copy();
                //3b1720 selects context1 only for main task type1.
                var school = LovePlusLoverMeetingCoordinate.Prepare(girl, 1, entry.ExecutedAt, 0,
                    personality, feeling, owner, relation, ownsItem, ownsSpecialItem,
                    random ?? transactionGame.NextRandom, 1, charm, transactionGame);
                var clothes = new LovePlusLoverDateClothing.Result { BodyStyle = school.BodyStyle };
                Array.Copy(school.Visible.Cloth, clothes.Selectors, 4);
                for (var i = 0; i < 4; i++) clothes.Variants[i] = (byte)school.Visible.Variants[i];
                prepared = new LovePlusLoverDateCoordinate.PreparedOutfit { Context = 1, Casual = school.Casual,
                    Owner = owner, Relationship = relation, Clothing = clothes,
                    Coordinate = new LovePlusLoverDateCoordinate.Result { Appearance = school.Visible } };
            }
            else prepared = LovePlusLoverDateCoordinate.Prepare(girl, 3, entry.ExecutedAt.Month,
                personality, feeling, LovePlusGirlFeelingRules.Level(personality, feeling), charm, 0, 0,
                transactionLover.Appearance, transactionLover.FashionRelationship, ownsItem,
                ownsSpecialItem, random ?? transactionGame.NextRandom,
                look: entry.IsSkip ? null : entry.CompanionLook);
            transactionLover.ApplyPreparedDateAppearance(prepared);
            return new LovePlusLoverDateOutfit(girl, charm, prepared, transactionLover, ownsItem, ownsSpecialItem);
        }
    }
}
