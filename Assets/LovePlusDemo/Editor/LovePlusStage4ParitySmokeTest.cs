using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using LovePlus.Content;
using LovePlus.Models;
using LovePlus.Scenario;
using UnityEngine;
using UnityEngine.UI;
using UnityEngine.Video;

namespace LovePlus.Demo.Editor
{
    public static class LovePlusStage4ParitySmokeTest
    {
        public static void RunFromCommandLine()
        {
            VerifyNaughtyAndLingeringSkinship();
            VerifyFilmPlaybackAndVideoPlayerUi();
            VerifyColdStartLooseCheckAndSkinMeshCaches();
            VerifyNativeAnimationBridgeAndManagedEquivalence();
            VerifyPredecessorSaveTransferAndRewards();
            Debug.Log("LOVEPLUS_STAGE4_PARITY_SMOKE_OK");
        }

        private sealed class FakeLegacySkinshipHost : LovePlusLegacySkinshipSession.IHost, IScenarioSkinshipLowerMotionSource
        {
            public readonly LovePlusNativeMotionRegionState Lower =
                new LovePlusNativeMotionRegionState(new[] { null, "seatA", "seatB", "walk", "manual" }, _ => 100);
            public LovePlusNativeMotionRegionState ResolveSkinshipLowerMotion(uint storyGirl) => storyGirl == 0 ? Lower : null;
            public bool Ready { get; set; } = true;
            public long Milliseconds { get; set; } = 1000;
            public bool PollMotionCompletion() => false;
            public bool IsFirstMotionPlaying => false;
            public bool IsSecondMotionPlaying => false;
            public bool IsVoicePlaying => false;
            public int EnvironmentClass => 0;
            public bool HasFirstItem => false;
            public bool HasSecondItem => false;
            public bool InputActive { get; private set; }
            public void BeginInput(Func<int, bool> enabledRegion, Action<bool, bool, int, float, float> sample) => InputActive = true;
            public void EndInput() => InputActive = false;
            public void PlayMotion(int selector, int delayMilliseconds, bool queued) { }
        }

        private sealed class FakeLegacyResourcesHost : LovePlusLegacySkinshipResources.IHost
        {
            public void Request(uint resource, Action<byte[]> completed) { }
            public void Release(uint resource) { }
        }

        private static void VerifyNaughtyAndLingeringSkinship()
        {
            // 1. Strict registry check: 217, 218, 219, 220, 235, 862, 863, 864, 865 must never hit generic portable trap.
            var progression = new LovePlusProgressionState();
            progression.LoverMode.CompleteConfession(0, progression.Relationship(0u), progression.Calendar.OriginalDate);
            progression.LoverMode.SetLegacyRelationship40(0);

            var strictState = new ScenarioGameState(1);
            LovePlusLoverActivityStatistics.InitializeNewRelationship(strictState);
            var strictSkinshipHost = new LovePlusLoverSkinshipHost(strictState, progression.LoverMode, () => 0, _ => { });
            var dateState = new LovePlusLoverDateScriptState();
            var control = new LovePlusLoverSkinshipControlOwner(progression.LoverMode, dateState, strictSkinshipHost.SetInterruptEnabled);

            var sink = new LovePlusScenarioPlayerPresentationSink();
            var strictRegistry = LovePlusNativeCommands.CreateDefault(sink);
            new LovePlusLoverScriptProcessState(0, control).Configure(strictRegistry);

            var strictRuntime = new ScenarioRuntime(strictState, strictRegistry) { RejectGenericPortableCommands = true };
            var unboundObj = BuildLinearNativeScript(new[]
            {
                (217u, new[] { 0u }),
                (862u, new[] { 0u }),
                (863u, Array.Empty<uint>()),
                (865u, Array.Empty<uint>()),
                (219u, Array.Empty<uint>()),
                (220u, Array.Empty<uint>()),
                (235u, Array.Empty<uint>()),
                (864u, Array.Empty<uint>()),
                (218u, Array.Empty<uint>()),
            });
            Need(strictRuntime.Start(unboundObj, 0) == ScenarioRuntimeStatus.Completed,
                "Unbound [tka]912 naughty/lingering opcodes faulted under RejectGenericPortableCommands.");

            // 2. Live LovePlusLegacySkinshipSession D3/D4 naughty tap loop & D2 lingering re-arm.
            var fakeHost = new FakeLegacySkinshipHost();
            var reaction = control.OrdinaryReaction;
            reaction.Mode = 1;
            using var resources = new LovePlusLegacySkinshipResources(new FakeLegacyResourcesHost());
            using var session = new LovePlusLegacySkinshipSession(
                progression.LoverMode,
                resources,
                control.LegacyPoints,
                fakeHost,
                bound => 0u,
                () => false,
                () => 50,
                (_, _) => { },
                ssb: null,
                reaction: reaction);

            var lingeringReenabledCount = 0;
            session.LingeringDialogueReenableRequested += () => lingeringReenabledCount++;

            var liveState = new ScenarioGameState(1);
            var liveRegistry = LovePlusNativeCommands.CreateDefault(sink);
            var liveProcess = new LovePlusLoverScriptProcessState(0, control);
            liveProcess.Configure(liveRegistry);
            var liveRuntime = new ScenarioRuntime(liveState, liveRegistry)
                { RejectGenericPortableCommands = true, LoverScriptProcess = liveProcess };
            session.BindRegisteredWaits();
            session.Configure(liveRegistry, liveRuntime);

            LiveExec(liveRuntime, 862u, 0u);
            LiveExec(liveRuntime, 863u);
            Need(session.PollRegisteredWait(liveRuntime, 863u), "863 should wait while FirstControllerState == 3.");

            // First 2 taps advance through blushing intermediate state 4; 3rd tap reaches finish 25 (0x19).
            Need(session.SubmitNaughtyTap(1), "First naughty tap rejected.");
            Need(!session.PollRegisteredWait(liveRuntime, 863u) && reaction.ReadNaughtyStatus() == 4u && !reaction.CheckNaughtyTouchFinished(),
                "First tap did not transition Mode 1 state to 4.");

            LiveExec(liveRuntime, 863u);
            Need(session.SubmitNaughtyTap(2), "Second naughty tap rejected.");
            Need(reaction.ReadNaughtyStatus() == 4u && !reaction.CheckNaughtyTouchFinished(),
                "Second tap should stay in intermediate blushing loop.");

            LiveExec(liveRuntime, 863u);
            Need(session.SubmitNaughtyTap(1), "Third naughty tap rejected.");
            Need(reaction.ReadNaughtyStatus() == 0x19u && reaction.CheckNaughtyTouchFinished() && reaction.Success == 1,
                "Third tap did not reach 0x19 finish state and Success == 1.");

            LiveExec(liveRuntime, 864u);
            Need(!session.IsNaughtyActive, "864 nskspEnd did not retire naughty slot.");

            foreach (byte mode in new byte[] { 1, 2 })
            {
                reaction.Mode = mode;
                fakeHost.Lower.Select(4, 0, null, 0);
                liveProcess.SetSituation(2);
                LiveExec(liveRuntime, 862u, 0u, 0u);
                LiveExec(liveRuntime, 863u);
                Need(fakeHost.Lower.Selector == 1 && fakeHost.InputActive && session.PollRegisteredWait(liveRuntime, 863u),
                    "The lower track and touch wait must coexist after deferred startup.");
                liveProcess.SetSituation(3);
                Need(fakeHost.Lower.Selector == 2 && session.SubmitNaughtyTap(1) && !session.PollRegisteredWait(liveRuntime, 863u),
                    "Changing seats interrupted the active touch task.");
                LiveExec(liveRuntime, 864u);
                Need(!fakeHost.InputActive && !session.IsNaughtyActive && fakeHost.Lower.Selector == 4,
                    "Ending the interaction did not release input and restore the manual pose.");
            }

            LiveExec(liveRuntime, 218u);
            Need(lingeringReenabledCount == 1 && session.IsLingeringActive,
                "218 skspWait did not re-arm lingering dialogue touch.");
            fakeHost.Milliseconds += 2000;
            session.Tick();
            Need(!session.IsLingeringActive, "Lingering touch window did not complete cleanly after deadline.");
        }

        private static void LiveExec(ScenarioRuntime runtime, uint functionId, params uint[] args)
        {
            var script = BuildLinearNativeScript(new[] { (functionId, args ?? Array.Empty<uint>()) });
            Need(runtime.Start(script, 0) == ScenarioRuntimeStatus.Completed, "Opcode " + functionId + " did not complete.");
        }

        private static ScenarioObjectIr BuildLinearNativeScript(IReadOnlyList<(uint fid, uint[] args)> calls)
        {
            var ops = new List<ScenarioOperation>();
            var offset = 0;
            foreach (var (fid, args) in calls)
            {
                var exprs = new ScenarioArgument[args.Length];
                for (var i = 0; i < args.Length; i++)
                {
                    exprs[i] = new ScenarioArgument
                    {
                        value = new ScenarioExpression { kind = "constant", value = (int)args[i] }
                    };
                }
                ops.Add(new ScenarioOperation
                {
                    op = "call_native",
                    function = "native_" + fid,
                    function_id = (int)fid,
                    argument_count = args.Length,
                    source_offsets = new[] { offset, offset + 2 },
                    arguments = exprs
                });
                offset += 2;
            }
            return new ScenarioObjectIr
            {
                index = 0,
                route = new ScenarioDispatchRoute(),
                entry_points = new[] { new ScenarioEntryPoint { selector = 0, target = "L0", code_offset = 0 } },
                blocks = new[]
                {
                    new ScenarioBasicBlock
                    {
                        label = "L0",
                        offset = 0,
                        operations = ops.ToArray(),
                        state_out = new ScenarioBlockState
                        {
                            accumulator = new ScenarioExpression { kind = "constant", value = 0 },
                            condition_flag = new ScenarioExpression { kind = "constant", value = 0 }
                        },
                        terminator = new ScenarioTerminator
                        {
                            op = "return",
                            value = new ScenarioExpression { kind = "constant", value = 0 }
                        }
                    }
                }
            };
        }

        private static void VerifyFilmPlaybackAndVideoPlayerUi()
        {
            uint[] expectedSelectors =
            {
                0x01000241u, 0x01000242u, 0x01000243u,
                0x01000246u, 0x01000247u, 0x01000245u
            };
            string[] expectedPreviewAssets =
            {
                "rgba8_evg_201", "rgba8_evg_202", "rgba8_evg_203",
                "rgba8_evg_204", "rgba8_evg_205", "rgba8_evg_206"
            };
            for (var item = 30; item < 36; item++)
            {
                Need(!LovePlusLoverMediaPlayback.IsMusic(item) && LovePlusLoverMediaPlayback.IsFilm(item),
                    "DVD film classification mismatch for item " + item);
                Need(LovePlusLoverMediaPlayback.FilmIndex(item) == item - 30, "FilmIndex mismatch.");
                Need(LovePlusLoverMediaPlayback.FilmSoundSelector(item) == expectedSelectors[item - 30],
                    "0x3611cc film sound selector mismatch for item " + item);
                Need(LovePlusLoverMediaPlayback.FilmPreviewAsset(item) == expectedPreviewAssets[item - 30],
                    "0x4c7a34 case 8 DVD preview asset mismatch for item " + item);
            }

            var state = new ScenarioGameState();
            LovePlusLoverSharedStock.InitializeNewPlayer(state);
            var stock = new LovePlusLoverSharedStock(state, LovePlusLoverItemInventory.CreateNew());
            stock.Acquire(1, 30, new DateTime(2014, 5, 1));

            var events = new List<string>();
            uint? activeBgm = 0x010001ebu;
            var canvasObj = new GameObject("Film Test Canvas", typeof(RectTransform), typeof(Canvas));
            var tempRoot = Path.Combine(Path.GetTempPath(), "loveplus-stage4-movie-" + Guid.NewGuid().ToString("N"));
            try
            {
                // Mode B: Retail soundtrack & poster screening fallback
                var fallbackPlayback = new LovePlusLoverMediaPlayback(
                    stock,
                    () => activeBgm,
                    sel => { activeBgm = sel; events.Add("play:" + sel); },
                    fade => { activeBgm = null; events.Add("stop:" + fade); });

                var uiFallback = LovePlusMediaVideoPlayerUi.Show(
                    canvasObj.transform, null, fallbackPlayback, 30, "测试电影", "测试简介", null);
                Need(!uiFallback.IsUsingExternalVideo, "Expected soundtrack screening mode when no .mp4 exists.");
                Need(uiFallback.PreviewAssetName == "rgba8_evg_201", "Expected 0x4c7a34 cinema preview asset rgba8_evg_201.");
                Need(uiFallback.transform.Find("Movie Popup Frame") != null, "Missing Lyt_ItemPop01 ItemPopupPlus card.");
                Need(uiFallback.transform.Find("Movie Popup Frame/Movie Popup Outline") != null, "Missing Lyt_ItemPop01 PopupOutline frame.");
                var closeButtonTransform = uiFallback.GetComponentsInChildren<Button>(true)
                    .FirstOrDefault(b => b.name == "Movie Close Button");
                Need(closeButtonTransform != null, "Missing centered Stop button.");
                Need(activeBgm == 0x01000241u, "0x3611cc soundtrack did not start.");
                closeButtonTransform.onClick.Invoke();
                Need(activeBgm == 0x010001ebu, "Previous room BGM was not restored on Stop click.");

                // Mode A: External .mp4 VideoPlayer mode via movies/index.json
                var moviesDir = Path.Combine(tempRoot, "movies");
                Directory.CreateDirectory(moviesDir);
                var fakeMp4 = Path.Combine(moviesDir, "dvd_00.mp4");
                File.WriteAllBytes(fakeMp4, new byte[] { 0x00, 0x00, 0x00, 0x18, (byte)'f', (byte)'t', (byte)'y', (byte)'p' });
                File.WriteAllText(Path.Combine(moviesDir, "index.json"),
                    "{\"schema\":\"loveplus-movies-v1\",\"count\":1,\"entries\":[{\"id\":\"dvd_00\",\"item\":30,\"file\":\"dvd_00.mp4\"}]}");

                var resolved = LovePlusMediaVideoPlayerUi.ResolveMovieFilePath(30, tempRoot);
                Need(!string.IsNullOrEmpty(resolved) && Path.GetFullPath(resolved) == Path.GetFullPath(fakeMp4),
                    "ResolveMovieFilePath failed to locate dvd_00.mp4 from movies/index.json.");

                var videoPlayback = new LovePlusLoverMediaPlayback(
                    stock,
                    () => activeBgm,
                    sel => { activeBgm = sel; events.Add("play:" + sel); },
                    fade => { activeBgm = null; events.Add("stop:" + fade); });
                var uiVideo = LovePlusMediaVideoPlayerUi.Show(
                    canvasObj.transform, null, videoPlayback, 30, "转码影片", "MP4 播放", null, explicitVideoPath: resolved);
                Need(uiVideo.IsUsingExternalVideo && uiVideo.GetComponent<VideoPlayer>() != null,
                    "VideoPlayer component was not attached for external .mp4.");
                Need(activeBgm == null, "Room BGM was not paused for external .mp4 playback.");
                uiVideo.Close();
                Need(activeBgm == 0x010001ebu, "Previous room BGM was not restored after closing external .mp4 player.");
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(canvasObj);
                if (Directory.Exists(tempRoot)) Directory.Delete(tempRoot, true);
            }
        }

        private static void VerifyColdStartLooseCheckAndSkinMeshCaches()
        {
            var tempDir = Path.Combine(Path.GetTempPath(), "loveplus-stage4-loose-" + Guid.NewGuid().ToString("N"));
            var hostA = new GameObject("SkinHostA");
            var hostB = new GameObject("SkinHostB");
            Mesh donorMesh = null;
            try
            {
                Directory.CreateDirectory(Path.Combine(tempDir, "extra"));
                Need(!LovePlusLooseExtraStore.HasLooseFiles(tempDir), "Empty extra/ directory reported loose files.");
                File.WriteAllText(Path.Combine(tempDir, "extra", "probe.json"), "{}");
                Need(LovePlusLooseExtraStore.HasLooseFiles(tempDir), "Populated extra/ directory was not detected.");

                LovePlusControllerSkinMesh.ClearSharedCache();
                LovePlusNativeVertexSkin.ClearCache();

                donorMesh = new Mesh { name = "DonorBody" };
                donorMesh.vertices = new[] { Vector3.zero, Vector3.right, Vector3.up };
                donorMesh.normals = new[] { Vector3.back, Vector3.back, Vector3.back };
                donorMesh.uv = new[] { Vector2.zero, Vector2.right, Vector2.up };
                donorMesh.boneWeights = new[]
                {
                    new BoneWeight { boneIndex0 = 0, weight0 = 1f },
                    new BoneWeight { boneIndex0 = 0, weight0 = 1f },
                    new BoneWeight { boneIndex0 = 0, weight0 = 1f },
                };
                donorMesh.bindposes = new[] { Matrix4x4.identity };
                donorMesh.triangles = new[] { 0, 1, 2 };

                var smrA = hostA.AddComponent<SkinnedMeshRenderer>();
                smrA.sharedMesh = donorMesh;
                smrA.bones = new[] { hostA.transform };

                var smrB = hostB.AddComponent<SkinnedMeshRenderer>();
                smrB.sharedMesh = donorMesh;
                smrB.bones = new[] { hostB.transform };

                var customBindposes = new[] { Matrix4x4.Translate(new Vector3(0f, 1f, 0f)) };
                LovePlusControllerSkinMesh.Bind(smrA, customBindposes);
                LovePlusControllerSkinMesh.Bind(smrB, customBindposes);
                Need(ReferenceEquals(smrA.sharedMesh, smrB.sharedMesh) && LovePlusControllerSkinMesh.CachedSharedMeshCount == 1,
                    "LovePlusControllerSkinMesh did not share identical controller-reference mesh.");

                using var skinA = new LovePlusNativeVertexSkin(smrA);
                using var skinB = new LovePlusNativeVertexSkin(smrB);
                Need(LovePlusNativeVertexSkin.CachedEntryCount == 1 && skinA.BoneCount == 1 && skinB.VertexCount == 3,
                    "LovePlusNativeVertexSkin did not reuse expanded lighting mesh from shared controller source.");
                skinA.Publish();
                skinA.Publish(); // Second publish hits dirty-row skip path cleanly.
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(hostA);
                UnityEngine.Object.DestroyImmediate(hostB);
                LovePlusControllerSkinMesh.ClearSharedCache();
                LovePlusNativeVertexSkin.ClearCache();
                if (donorMesh != null) UnityEngine.Object.DestroyImmediate(donorMesh);
                if (Directory.Exists(tempDir)) Directory.Delete(tempDir, true);
            }
        }

        private static void VerifyNativeAnimationBridgeAndManagedEquivalence()
        {
            var motBytes = BuildSyntheticMotPayload();
            var manmBytes = BuildSyntheticManmPayload();
            var entryMot = new LovePlusAnimationPackEntry { id = "synthetic_mot", format = "MOT" };
            var rootNative = new GameObject("AnimRootNative");
            var boneNative = new GameObject("bone_0").transform;
            boneNative.SetParent(rootNative.transform, false);

            var rootManaged = new GameObject("AnimRootManaged");
            var boneManaged = new GameObject("bone_0").transform;
            boneManaged.SetParent(rootManaged.transform, false);

            var prevForce = LovePlusNativeAnimationBridge.ForceManagedFallbackForTesting;
            try
            {
                LovePlusNativeAnimationBridge.ForceManagedFallbackForTesting = false;
                using var playerNative = LovePlusAnimationRuntimePlayer.Create(entryMot, motBytes);
                playerNative.Bind(rootNative, new[] { 42 });

                LovePlusNativeAnimationBridge.ForceManagedFallbackForTesting = true;
                using var playerManaged = LovePlusAnimationRuntimePlayer.Create(entryMot, motBytes);
                playerManaged.Bind(rootManaged, new[] { 42 });

                foreach (var frame in new[] { 0f, 5f, 10f, 15f, 20f })
                {
                    LovePlusNativeAnimationBridge.ForceManagedFallbackForTesting = false;
                    playerNative.SampleFrame(frame);

                    LovePlusNativeAnimationBridge.ForceManagedFallbackForTesting = true;
                    playerManaged.SampleFrame(frame);

                    Need(Vector3.Distance(boneNative.localPosition, boneManaged.localPosition) < 1e-5f,
                        "Native vs Managed MOT translation diverged at frame " + frame);
                    Need(Quaternion.Angle(boneNative.localRotation, boneManaged.localRotation) < 0.01f,
                        "Native vs Managed MOT rotation diverged at frame " + frame);
                }

                var manm = LovePlusManmClip.Parse(manmBytes);
                var valsA = new float[manm.TrackCount];
                var valsB = new float[manm.TrackCount];
                LovePlusNativeAnimationBridge.ForceManagedFallbackForTesting = false;
                manm.EvaluateAll(5f, valsA);
                LovePlusNativeAnimationBridge.ForceManagedFallbackForTesting = true;
                manm.EvaluateAll(5f, valsB);
                Need(Mathf.Abs(valsA[0] - 0.5f) < 1e-5f && Mathf.Abs(valsA[0] - valsB[0]) < 1e-5f,
                    "Native vs Managed MANM evaluation diverged.");
            }
            finally
            {
                LovePlusNativeAnimationBridge.ForceManagedFallbackForTesting = prevForce;
                UnityEngine.Object.DestroyImmediate(rootNative);
                UnityEngine.Object.DestroyImmediate(rootManaged);
            }
        }

        private static byte[] BuildSyntheticMotPayload()
        {
            using var ms = new MemoryStream();
            using var bw = new BinaryWriter(ms);
            bw.Write(new byte[] { (byte)'M', (byte)'O', (byte)'T', (byte)' ' });
            bw.Write(1u);    // version
            bw.Write(1u);    // trackCount
            bw.Write(0x58u); // boneMapOffset
            bw.Write(20u);   // durationFrames
            bw.Write(0x38u); // curveOffset
            bw.Write(0x50u); // linearOffset
            bw.Write(0x20u); // track[0] offset

            bw.Write((ushort)2);      // keyCount
            bw.Write((ushort)0x0110); // TX + RY
            bw.Write((ushort)0);
            bw.Write((ushort)20);
            bw.Write(0x80000000u | 0u);
            bw.Write(0u);
            bw.Write(0x80000000u | 1u);
            bw.Write(1u);

            // Hermite (2 entries * 12B)
            bw.Write(0f); bw.Write(0f); bw.Write(0f);
            bw.Write(0.5f); bw.Write(0f); bw.Write(0f);
            // Linear (2 entries * 4B)
            bw.Write(10f);
            bw.Write(30f);
            // Bone map (1 * 4B)
            bw.Write(42u);
            return ms.ToArray();
        }

        private static byte[] BuildSyntheticManmPayload()
        {
            using var ms = new MemoryStream();
            using var bw = new BinaryWriter(ms);
            bw.Write(new byte[] { (byte)'M', (byte)'A', (byte)'N', (byte)'M' });
            bw.Write(10u);
            bw.Write(0u);
            bw.Write(1u);
            bw.Write(48u);
            bw.Write(7u);
            bw.Write(1u);
            bw.Write(32u);
            bw.Write(0xF0000003u);
            bw.Write(2u);
            bw.Write(0u);
            bw.Write(1u);
            bw.Write(0f); bw.Write(0.2f); bw.Write(0f); bw.Write(0f);
            bw.Write(10f); bw.Write(0.8f); bw.Write(0f); bw.Write(0f);
            return ms.ToArray();
        }

        private static void VerifyPredecessorSaveTransferAndRewards()
        {
            // 1. Segment 01 +0x34..+0x89 subrecord v4 import check
            var sec01 = new byte[0xaa];
            BitConverter.GetBytes(1u).CopyTo(sec01, 0x00);
            BitConverter.GetBytes(4u).CopyTo(sec01, 0x34); // subrecord version 4
            BitConverter.GetBytes(LovePlusPredecessorSaveTransfer.NewLovePlusToNlppBit).CopyTo(sec01, 0x38);
            var slot3Rtc = 0x3c + 3 * 12;
            BitConverter.GetBytes(2014u).CopyTo(sec01, slot3Rtc);
            sec01[slot3Rtc + 4] = 3;  // March
            sec01[slot3Rtc + 5] = 27; // 27th
            sec01[slot3Rtc + 7] = 18;
            sec01[slot3Rtc + 8] = 30;
            sec01[slot3Rtc + 9] = 15;
            BitConverter.GetBytes(12500u).CopyTo(sec01, 0x6c + 3 * 4);
            sec01[0x7c] = 1;

            var importedState = new ScenarioGameState();
            Need(LovePlusPredecessorSaveTransfer.ImportSection01History(sec01, importedState),
                "ImportSection01History failed on valid v4 transfer subrecord.");
            Need(LovePlusPredecessorSaveTransfer.HasTransferBadge(importedState) &&
                 LovePlusPredecessorSaveTransfer.ReadHistoryMask(importedState) == 0x08u &&
                 LovePlusPredecessorSaveTransfer.ReadTransferredFriendshipSample(importedState) == 12500u &&
                 LovePlusPredecessorSaveTransfer.TryReadTransferTimestamp(importedState, 3, out var ts) &&
                 ts == new DateTime(2014, 3, 27, 18, 30, 15),
                "Segment 01 transfer history fields did not round-trip accurately.");

            // 2. Full 0x228f18 + 0x5c0c64 predecessor transfer reward application
            var targetState = new ScenarioGameState();
            var inventory = LovePlusLoverItemInventory.CreateNew();
            targetState.WriteNativeValue(0xa5f60100u + 0u, 0x000001u); // unlocked Lv.1 spot
            targetState.WriteNativeValue(0xa5f60100u + 1u, 0x000000u); // locked spot
            targetState.WriteBitFlag(0x94000c1du, 1u); // Atami trip 1 seen
            targetState.WriteBitFlag(0x94000ba5u, 1u); // Atami tier 2 seen

            var report = LovePlusPredecessorSaveTransfer.ApplyPredecessorTransferRewards(
                targetState,
                inventory,
                new DateTime(2014, 3, 27, 12, 0, 0),
                girlId: 0,
                relationshipDays: 400,
                friendshipSample: 15000u);

            Need(LovePlusPredecessorSaveTransfer.HasTransferBadge(targetState), "Transfer badge flag not set.");
            Need(targetState.ReadBitFlag(LovePlusPredecessorSaveTransfer.TransferCompletedFlag) == 1u &&
                 targetState.ReadBitFlag(LovePlusPredecessorSaveTransfer.TransferBonusEligibleFlag) == 1u &&
                 targetState.ReadBitFlag(LovePlusPredecessorSaveTransfer.TransferCeremonyDoneFlag) == 1u,
                "Core 0x228f18 transfer bit flags missing.");
            Need(report.AtamiCarryOverTier == 2 &&
                 targetState.ReadU8Flag(LovePlusPredecessorSaveTransfer.AtamiTierPrimaryU8) == 2 &&
                 targetState.ReadU8Flag(LovePlusPredecessorSaveTransfer.AtamiTierSecondaryU8) == 2,
                "Atami travel carry-over tier mismatch.");
            Need(report.BoostedDateSpots == 1 &&
                 LovePlusFriendSpotHistory.TryReadRecord(targetState, 0, out var boostedSpot) &&
                 LovePlusFriendSpotExperienceTable.Levels[(boostedSpot >> 8) & 0xffu] >= 1 &&
                 LovePlusFriendSpotHistory.TryReadRecord(targetState, 1, out var lockedSpot) &&
                 (lockedSpot & 1u) == 0u,
                "Unlocked spot was not boosted to Lv.2 or locked spot was erroneously modified.");

            var stock = new LovePlusLoverSharedStock(targetState, inventory);
            Need(stock.IsOwned(0, 62) && stock.IsOwned(0, 63) && stock.IsOwned(0, 30),
                "Transfer-exclusive camera equipment items were not granted.");
            var cameraWork = new LovePlusCameraWork(targetState);
            Need(cameraWork.SelectedMemoryCard == 63,
                "40-shot transfer SD card (item 63) was not auto-selected by CameraWork.");

            var coupons = new LovePlusLoverCouponInventory(targetState);
            Need(coupons.IsOwned(27) && coupons.IsOwned(48) && coupons.IsOwned(49) && coupons.IsOwned(50),
                "Predecessor transfer coupons were not granted.");
            Need(report.CeremonyPages.Count == 7, "Expected 7-page 0x7cd366 transfer ceremony report.");
        }

        private static void Need(bool condition, string message)
        {
            if (!condition) throw new InvalidOperationException("Stage4ParitySmokeTest: " + message);
        }
    }
}
