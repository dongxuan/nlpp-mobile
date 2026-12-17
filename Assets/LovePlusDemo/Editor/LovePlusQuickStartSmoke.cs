using System;
using System.IO;
using LovePlus.Scenario;
using UnityEngine;

namespace LovePlus.Demo.Editor
{
    public static class LovePlusQuickStartSmoke
    {
        public static void Run()
        {
            string dir = Path.GetFullPath("Builds/tmp/lover-test-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(dir);
            try
            {
                var content = LovePlusStoryModeDemoContent.Create();
                var store = new LovePlusJsonSaveStore(dir);
                var profile = new LovePlusPlayerProfile("相川", "太郎", "あいかわ", "たろう", 5, 19);
                var source = new LovePlusPersistentSession(store,"save01");
                source.StartNewGame(profile,DateTime.Now);
                source.Save();
                string path = Path.Combine(dir,"save01.json");
                var original = File.ReadAllText(path);
                for (int girl = 0; girl < 3; girl++)
                {
                    var slot = "save0" + (girl+2);
                    var start = DateTime.Today.AddHours(12);
                    var doc = LovePlusStoryModeSession.PrepareQuickStart(profile, girl, start, content, dir);
                    if (store.TryImportEmptySlot("save01",doc) || !store.TryImportEmptySlot(slot,doc) ||
                        store.TryImportEmptySlot(slot,doc)) throw new Exception("Slot protection failed");
                    var live = new LovePlusPersistentSession(store,slot);
                    for (int read = 0; read < 2; read++)
                    {
                        if (!live.TryLoad() || !live.CanSave || live.StoryMode.Phase != LovePlusStoryModePhase.LoverHome ||
                            live.Progression.OpeningProfile.RoomStyle != 1 ||
                            live.Progression.LoverMode.GirlId != girl || live.StoryMode.Profile.DisplayName != profile.DisplayName ||
                            live.StoryMode.LoverCurrentDay == null || live.Progression.LoverMode.Feeling != 128)
                            throw new Exception("Relationship roundtrip failed for " + girl);
                        var room = LovePlusFriendModeHomeRoomResolver.ResolveRealtime(
                            live.Progression.OpeningProfile.RoomStyle, start, false);
                        if (string.IsNullOrEmpty(room.ResourcePath)) throw new Exception("Quick start missing room");
                        if (read == 0) live.Save();
                    }
                    if (live.ReviewStorySession(DateTimeOffset.UtcNow, false).SceneToken != 0)
                        throw new Exception("Unexpected recovery prompt");
                    var home = new LovePlusStoryModeSession(live.Progression, live.ScenarioState, live.StoryMode, content);
                    home.EnterLoverHome();
                    home.ObserveLoverClock(start.AddMinutes(1));
                    home.ObserveLoverClock(start.AddDays(1));
                    live.Save();
                    if (!live.TryLoad() || live.StoryMode.LoverCurrentDay?.ObservedAt?.Date != start.AddDays(1).Date)
                    {
                        throw new Exception("New relationship clock did not advance.");
                    }
                }
                if (original != File.ReadAllText(path)) throw new Exception("Source modified");
                Debug.Log("QUICK_LOVER_OK");
            }
            finally { Directory.Delete(dir,true); }
        }
    }
}
