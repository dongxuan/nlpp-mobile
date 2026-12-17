using System;
using System.IO;

namespace LovePlus.Scenario
{
    public sealed partial class LovePlusStoryModeSession
    {
        // Only run on a fresh, isolated session. Never advance the player's current session.
        public static LovePlusSaveDocument PrepareQuickStart(LovePlusPlayerProfile profile, int girl,
            DateTime today, LovePlusScheduleContent content, string temporaryRoot)
        {
            if (girl < 0 || girl >= LovePlusProgressionState.GirlCount)
                throw new ArgumentOutOfRangeException(nameof(girl));
            var folder = Path.Combine(temporaryRoot, "quick-lover-" + Guid.NewGuid().ToString("N"));
            try
            {
                var store = new LovePlusJsonSaveStore(folder);
                var fresh = new LovePlusPersistentSession(store, "save01", () => today);
                fresh.StartNewGame(profile, today, deleteExistingSave: false);
                // The skipped opening normally sets this before room selector 489 is used.
                fresh.Progression.OpeningProfile.SetRoomStyle(1);
                fresh.StoryMode.BeginOpening();
                fresh.StoryMode.CompleteOpening();
                fresh.Progression.FriendMode.Complete(girl);
                fresh.Progression.RecordProfileConfessionDate((uint)girl, today);
                LovePlusLoverCookingInitialization.ApplyAcceptedCoda(fresh.ScenarioState,
                    fresh.ScenarioState, (uint)girl);
                var story = new LovePlusStoryModeSession(fresh.Progression, fresh.ScenarioState,
                    fresh.StoryMode, content) { CurrentNativeTime = () => today };
                story.CompleteFriendModeAfterEndingScript();
                story.EnterLoverHome();
                fresh.Save();
                var doc = store.Load("save01");
                var check = LovePlusSaveCodec.Restore(doc);
                if (check.Progression.OpeningProfile.RoomStyle != 1 || check.StoryMode.Phase != LovePlusStoryModePhase.LoverHome ||
                    check.StoryMode.LoverCurrentDay == null || !check.Progression.LoverMode.IsActive ||
                    check.Progression.LoverMode.GirlId != girl || check.StoryMode.Profile.DisplayName != profile.DisplayName)
                    throw new InvalidDataException("Invalid new relationship");
                return doc;
            }
            finally
            {
                if (Directory.Exists(folder)) Directory.Delete(folder, true);
            }
        }
    }
}
