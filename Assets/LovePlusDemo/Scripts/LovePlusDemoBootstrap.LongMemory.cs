using System;
using System.IO;
using System.Linq;
using System.Threading;
using LovePlus.Scenario;
using UnityEngine;
using Journal = LovePlus.Scenario.LovePlusCompanionJournal;
using Memory = LovePlus.Scenario.LovePlusLongMemory;

namespace LovePlus.Demo
{
    internal static class LovePlusMemoryAccess
    {
        internal static LovePlusMemoryEndpoint[] Endpoints(LovePlusCompanionOptions o) =>
            Enumerable.Range(0,4).Select(o.MemoryEndpoint).ToArray();

        internal static Memory Open(LovePlusCompanionOptions options, string roomFile)
        {
            if (!options.Enabled || !options.Record || !options.Share || !options.Personal || options.Turns <= 0) return null;
            var path = roomFile + ".memory";
            if (!File.Exists(path + ".settings")) return null;
            try
            {
                var memory = new Memory(path, Endpoints(options));
                return memory.Allowed ? memory : null;
            }
            catch (Exception) { return null; }
        }

        internal static Memory.View Inspect(Memory memory, Journal.History history, LovePlus.AI.LovePlusAiHeroineMemory calls,
            bool world, bool personal)
        {
            var eligible = LovePlusCompanionContext.Eligible(history.turns, true, world, personal,
                world && personal && history.life.autonomy, calls);
            return memory.Inspect(eligible, history.events);
        }

        internal static string LastError, LastPath;
        // Only transient status is shared with the phone. No prompts or credentials.
        internal static string RunningPath, Activity;
        internal static float Started;
        internal static int Version;
        internal static CancellationTokenSource Running;
        internal static bool Connected(Memory.Settings c) =>
            Application.internetReachability == NetworkReachability.ReachableViaLocalAreaNetwork ||
            !c.WifiOnly && Application.internetReachability == NetworkReachability.ReachableViaCarrierDataNetwork;

        internal static void Changed(string path)
        {
            if (path == RunningPath) Running?.Cancel();
            Version++;
        }
    }

    public sealed partial class LovePlusDemoBootstrap
    {
        float nextMemoryCheck;
        NetworkReachability memoryNetwork;
        CancellationTokenSource memoryWork;
        Memory.Settings runningPolicy;
        LovePlusPersistentSession memoryOwner;
        int memoryGirl, memoryVersion;

        void StopMemoryWork()
        {
            StopReflection();
            memoryWork?.Cancel();
            nextMemoryCheck = 0;
        }

        // UI visibility and conversation activity affect starting a job, not the lifetime of a posted request.
        bool MemorySession => companionOptions?.Enabled == true && companionOptions.Record && companionOptions.Share &&
            companionOptions.Personal && companionOptions.Turns > 0 && !companionStorageError && !isQuitting &&
            persistentSession?.Progression?.LoverMode?.IsActive == true && skipSession == null &&
            !profilePreviewOnly && !IsMyroomDebugTest && dateTravelDebugOriginal == null &&
            !persistentSession.Progression.IsRetrospectActive && !persistentSession.HasScheduledEventCheckpoint &&
            (titleRoot == null || !titleRoot.activeInHierarchy);

        bool SameMemorySession => MemorySession && persistentSession == memoryOwner &&
            persistentSession.Progression.LoverMode.GirlId == memoryGirl &&
            (!applicationPaused || runningPolicy?.FinishOnPause == true);

        void TickMemory()
        {
            TickReflection();
            if (reflectionWork != null) return;
            if (memoryWork != null)
            {
                if (!SameMemorySession || runningPolicy?.WifiOnly == true && !LovePlusMemoryAccess.Connected(runningPolicy))
                    StopMemoryWork();
                return;
            }
            if (memoryOwner != persistentSession) memoryOwner = null;
            if (applicationPaused || !MemorySession || !persistentSession.CanSave ||
                persistentSession.StoryMode?.Phase != LovePlusStoryModePhase.LoverHome ||
                (loverHomeRoot == null || !loverHomeRoot.activeInHierarchy) && aiRoomLink == null && meetingPanel == null)
                return;
            // Give outgoing messages first use of the network. An unsent/failed SMS must not block repair forever.
            if ((phone?.Outbox.Count > 0 && phone.Error == null) || aiTurn != null || meetingRequest != null ||
                IsLoverIncomingTelephoneRinging || loverSaveDialog?.IsVisible == true || settingsOverlay?.IsVisible == true)
                return;
            var network = Application.internetReachability;
            if (memoryNetwork != network || memoryVersion != LovePlusMemoryAccess.Version || memoryOwner != persistentSession)
            {
                memoryNetwork = network;
                memoryVersion = LovePlusMemoryAccess.Version;
                nextMemoryCheck = 0;
            }
            if (Time.realtimeSinceStartup < nextMemoryCheck) return;
            nextMemoryCheck = Time.realtimeSinceStartup + 30;
            memoryOwner = persistentSession;
            memoryGirl = memoryOwner.Progression.LoverMode.GirlId;
            BuildOneMemory();
        }

        async void BuildOneMemory()
        {
            var owner = memoryOwner;
            var key = owner.LocalContentId;
            if (key == null) return;
            int girl = memoryGirl;
            using var work = memoryWork = new CancellationTokenSource();
            string path = null;
            Memory memory = null;
            try
            {
                var journal = companionJournal;
                var id = journal.ReadForRoom(owner.SlotName,girl,key).roomId;
                if (id == null) return;
                memory = LovePlusMemoryAccess.Open(companionOptions,journal.RoomFile(owner.SlotName,girl,id));
                if (memory?.CanSummarize != true) return;
                path = memory.Path;
                runningPolicy = memory.Config;
                var now = LoverLocalNow;
                bool reflect = memory.Config.Reflect && companionOptions.World && companionOptions.Recall &&
                    companionPanel == null && CanUseCompanion(owner);
                bool online = memory.Automatic && LovePlusMemoryAccess.Connected(memory.Config);
                if (!reflect && !online) return;
                var history = journal.Read(owner.SlotName,girl,key);
                var calls = LovePlusAiRoomLink.CallArchive(companionOptions,journal,owner.SlotName,girl,history);
                if (calls?.SaveFailed == true) return;
                var view = LovePlusMemoryAccess.Inspect(memory,history,calls?.ForGirl(girl),companionOptions.World,true);
                bool Current()
                {
                    if (this == null || work.IsCancellationRequested || !SameMemorySession ||
                        companionJournal != journal || owner.LocalContentId == null ||
                        journal.ReadForRoom(owner.SlotName,girl,owner.LocalContentId).roomId != id) return false;
                    if (LovePlusMemoryAccess.Running != work) return true;
                    // A deleted SMS or call could have been part of a still unsaved first summary.
                    // Revalidate on completion, allowing new turns to have arrived meanwhile.
                    var saved = journal.Read(owner.SlotName,girl,owner.LocalContentId);
                    var archive = LovePlusAiRoomLink.CallArchive(companionOptions,journal,owner.SlotName,girl,saved);
                    if (archive?.SaveFailed == true) return false;
                    var live = LovePlusMemoryAccess.Inspect(memory,saved,archive?.ForGirl(girl),companionOptions.World,true);
                    return view.Ordered.All(s => live.Map.TryGetValue(s.Key,out var row) && row.Text == s.Text && row.Date == s.Date);
                }
                if (reflect && history.life.autonomy && LovePlusCompanionMind.CanReflect(PhoneActivity(now),now) && Current())
                    memory.Reflect(view,now,ReadCompanionWorld(false).weather,history.life.resetAt);
                if (!online) return;
                var step = memory.AutomaticStep(view,girl,now,Current,work.Token);
                if (!step.IsCompleted)
                {
                    LovePlusMemoryAccess.Running = work;
                    LovePlusMemoryAccess.RunningPath = path;
                    LovePlusMemoryAccess.Activity = LovePlusCompanionOptions.MemoryModelTitles[memory.ActiveService] +
                        " #" + memory.ActiveNumber;
                    LovePlusMemoryAccess.Started = Time.realtimeSinceStartup;
                }
                if (await step)
                {
                    nextMemoryCheck = Time.realtimeSinceStartup + 3;
                    LovePlusMemoryAccess.LastPath = path;
                    LovePlusMemoryAccess.LastError = null;
                }
                else if (memory.Config.Flush && memory.EnabledForAuto(0) && Current() && !view.Pending().Any())
                {
                    memory.Config.Flush = false;
                    memory.SaveSettings();
                }
            }
            catch (OperationCanceledException) when (work.IsCancellationRequested) { }
            catch (Exception)
            {
                LovePlusMemoryAccess.LastPath = path;
                LovePlusMemoryAccess.LastError = "本次整理未完成。已保留记录，稍后自动检查。";
                nextMemoryCheck = Time.realtimeSinceStartup + (LovePlusMemoryAccess.Running == work ? 5 : 60);
            }
            finally
            {
                if (LovePlusMemoryAccess.Running == work)
                {
                    LovePlusMemoryAccess.Running = null;
                    LovePlusMemoryAccess.RunningPath = null;
                    LovePlusMemoryAccess.Activity = null;
                    memoryVersion = ++LovePlusMemoryAccess.Version;
                }
                if (memoryWork == work) { memoryWork = null; runningPolicy = null; }
            }
        }
    }
}
