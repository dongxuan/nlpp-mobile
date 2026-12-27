using System;
using System.Linq;
using System.Threading;
using LovePlus.Scenario;
using UnityEngine;
using Journal = LovePlus.Scenario.LovePlusCompanionJournal;
using Options = LovePlus.Demo.LovePlusCompanionOptions;

namespace LovePlus.Demo
{
    public sealed partial class LovePlusDemoBootstrap
    {
        CancellationTokenSource reflectionWork;
        float nextReflection;
        int reflectionFailures;
        string thinkingRoom;
        LovePlusPersistentSession reflectionOwner;

        internal static string[] MealTopics(int month)
        {
            var catalog = LovePlusFriendMailTextCatalog.TryLoadFromResources();
            if (catalog == null) return Array.Empty<string>();
            return LovePlusDateMeal.SeasonalTopics(month, id =>
            {
                string name = null;
                OptionalFact(() => name = catalog.Resolve(0x6300, id));
                return name;
            });
        }

        void StopReflection()
        {
            reflectionWork?.Cancel();
            nextReflection = 0;
            reflectionFailures = 0;
        }

        bool ReflectionIdle => companionOptions?.ReflectionRooms.Count > 0 &&
            MemorySession && companionOptions.Online && MindAllowed && CanUseCompanion(persistentSession) &&
            loverHomeRoot != null && loverHomeRoot.activeInHierarchy &&
            companionPanel == null && settingsOverlay?.IsVisible != true && loverSaveDialog?.IsVisible != true &&
            aiRoomLink == null && meetingPanel == null && aiTurn == null && meetingRequest == null &&
            !IsLoverIncomingTelephoneRinging && loverIncomingTelephoneTransaction == null &&
            loverTelephoneTransaction == null && loverInvitationTransaction == null && loverDateSession == null &&
            !(phone?.Outbox.Count > 0) && !(phone?.Incoming.Count > 0);

        bool ReflectionNetwork(string room) =>
            Application.internetReachability == NetworkReachability.ReachableViaLocalAreaNetwork ||
            Application.internetReachability == NetworkReachability.ReachableViaCarrierDataNetwork &&
                companionOptions.ReflectionMobile.Contains(room);

        void TickReflection()
        {
            if (reflectionWork != null)
            {
                if (!ReflectionIdle || reflectionOwner != persistentSession || !ReflectionNetwork(thinkingRoom) ||
                    !companionOptions.ReflectionRooms.Contains(thinkingRoom)) reflectionWork.Cancel();
                return;
            }
            if (!ReflectionIdle || memoryWork != null || Time.realtimeSinceStartup < nextReflection) return;
            nextReflection = Time.realtimeSinceStartup + 45;
            ReflectAtHome();
        }

        // Only one in-flight update. Keep the untrusted response detached until the
        // active user, session, permissions, evidence and state revision have been rechecked.
        async void ReflectAtHome()
        {
            var owner = persistentSession;
            string slot = owner.SlotName, key = owner.LocalContentId;
            if (key == null) return;
            int girl = owner.Progression.LoverMode.GirlId;
            reflectionOwner = owner;
            var options = companionOptions;
            var journal = companionJournal;
            using var work = reflectionWork = new CancellationTokenSource();
            try
            {
                var now = LoverLocalNow;
                if (!LovePlusCompanionMind.CanReflect(PhoneActivity(now), now)) return;
                var tail = journal.ReadForRoom(slot, girl, key);
                var room = thinkingRoom = tail.roomId;
                if (!options.ReflectionRooms.Contains(room) || !ReflectionNetwork(room)) return;
                var staged = PendingFor(owner, girl);
                staged.MergeInto(tail);
                if (!options.CanReflect(tail)) return;
                if (tail.life.self is LovePlusCompanionSelf saved &&
                    now.Ticks - saved.last < TimeSpan.TicksPerMinute * LovePlusCompanionReflection.IntervalMinutes) return;
                var endpoint = options.MemoryEndpoint(Options.ReflectionModelIndex);
                LovePlusCompanionReflection Capture(out Journal.History history)
                {
                    history = journal.Read(slot,girl,key);
                    staged.MergeInto(history);
                    if (history.roomId != room || !options.CanReflect(history)) return null;
                    history.allowSelf = true;
                    var archive = LovePlusAiRoomLink.CallArchive(options,journal,slot,girl,history);
                    if (archive?.SaveFailed == true) return null;
                    var world = ReadCompanionWorld(true);
                    world.allowDateOpening = options.DateChats.Contains(room);
                    if (world.places.Any(p => p.meal))
                        OptionalFact(() => world.mealTopics = MealTopics(world.now.Month));
                    return new LovePlusCompanionReflection(world, history,
                        archive?.ForGirl(girl), options.Turns, options.Recall);
                }

                var before = Capture(out _);
                work.Token.ThrowIfCancellationRequested();
                if (before?.Due != true) return;
                var result = await before.RunAsync(endpoint,work.Token);
                if (this == null || work.IsCancellationRequested || !ReflectionIdle ||
                    owner != persistentSession || owner.LocalContentId != key || owner.SlotName != slot ||
                    owner.Progression.LoverMode.GirlId != girl || staged != pendingMemory ||
                    journal != companionJournal || options != companionOptions || !ReflectionNetwork(room)) return;
                var live = options.MemoryEndpoint(Options.ReflectionModelIndex);
                if (live == null || live.Url != endpoint.Url || live.Model != endpoint.Model || live.Key != endpoint.Key ||
                    !LovePlusCompanionMind.CanReflect(PhoneActivity(LoverLocalNow),LoverLocalNow)) return;
                var after = Capture(out var latest);
                if (after?.Due != true || after.Stamp != before.Stamp || result.last > LoverLocalNow.Ticks) return;
                latest.life.self = result;
                if (staged.Any) staged.StageLife(latest.life);
                else journal.SaveLife(slot,girl,key,latest.life);
                companionDailyKey = null;
                reflectionFailures = 0;
            }
            catch (OperationCanceledException) when (work.IsCancellationRequested) { }
            catch (Exception)
            {
                // No response bodies, prompts or provider credentials in diagnostics.
                reflectionFailures = Math.Min(5, reflectionFailures + 1);
                nextReflection = Time.realtimeSinceStartup + (60 << reflectionFailures);
            }
            finally
            {
                if (reflectionWork == work)
                {
                    reflectionWork = null;
                    reflectionOwner = null;
                    thinkingRoom = null;
                }
            }
        }
    }
}
