using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using UnityEngine;

namespace LovePlus.Models
{
    public sealed class LovePlusBoneSkeleton
    {
        public sealed class Bone
        {
            public int Slot;
            public int Id;
            public int ParentSlot;
            public Vector3 Translation;
            public Vector3 EulerRadians;
            public Vector3 Scale;
        }

        private LovePlusBoneSkeleton(Bone[] bones)
        {
            Bones = bones;
        }

        public Bone[] Bones { get; }

        public static LovePlusBoneSkeleton Read(string path) => Parse(File.ReadAllBytes(path));

        public static LovePlusBoneSkeleton Parse(byte[] bytes)
        {
            var reader = new LovePlusBinaryCursor(bytes);
            if (reader.Ascii(0, 4) != "BONE")
            {
                throw new InvalidDataException("Not a LovePlus BONE file.");
            }
            var count = reader.Int32(4);
            var idOffset = reader.Int32(8);
            var parentOffset = reader.Int32(12);
            var transformOffset = reader.Int32(16);
            if (count < 0 || idOffset != 0x14 || parentOffset != idOffset + count * 4 ||
                transformOffset != parentOffset + count * 4 ||
                transformOffset + count * 36 != bytes.Length)
            {
                throw new InvalidDataException("LovePlus BONE table ranges are invalid.");
            }
            var bones = new Bone[count];
            var ids = new HashSet<int>();
            for (var slot = 0; slot < count; slot++)
            {
                var id = reader.Int32(idOffset + slot * 4);
                var parent = reader.Int32(parentOffset + slot * 4);
                if (!ids.Add(id) || parent < -1 || parent >= count)
                {
                    throw new InvalidDataException("LovePlus BONE hierarchy is invalid.");
                }
                var offset = transformOffset + slot * 36;
                bones[slot] = new Bone
                {
                    Slot = slot,
                    Id = id,
                    ParentSlot = parent,
                    Translation = reader.Vector3(offset),
                    EulerRadians = reader.Vector3(offset + 12),
                    Scale = reader.Vector3(offset + 24)
                };
            }
            return new LovePlusBoneSkeleton(bones);
        }
    }

    public sealed class LovePlusMotClip
    {
        internal struct Value
        {
            public float Scalar;
            public float Incoming;
            public float Outgoing;
            public bool Linear;
        }

        internal sealed class Track
        {
            public int BoneId;
            public int[] Channels;
            public ushort[] Frames;
            public Value[] Values;

            public float Evaluate(int channelIndex, float frame)
            {
                if (Frames.Length == 1 || frame <= Frames[0])
                {
                    return Values[channelIndex].Scalar;
                }
                var last = Frames.Length - 1;
                if (frame >= Frames[last])
                {
                    return Values[last * Channels.Length + channelIndex].Scalar;
                }
                var low = 0;
                var high = Frames.Length;
                while (low < high)
                {
                    var middle = low + (high - low) / 2;
                    if (Frames[middle] <= frame) low = middle + 1;
                    else high = middle;
                }
                var right = low;
                var left = right - 1;
                var startFrame = Frames[left];
                var endFrame = Frames[right];
                var duration = endFrame - startFrame;
                if (duration <= 0)
                {
                    return Values[right * Channels.Length + channelIndex].Scalar;
                }
                var start = Values[left * Channels.Length + channelIndex];
                var end = Values[right * Channels.Length + channelIndex];
                var u = (frame - startFrame) / duration;
                if (start.Linear)
                {
                    return Mathf.LerpUnclamped(start.Scalar, end.Scalar, u);
                }
                var u2 = u * u;
                var u3 = u2 * u;
                var h00 = 2f * u3 - 3f * u2 + 1f;
                var h10 = u3 - 2f * u2 + u;
                var h01 = -2f * u3 + 3f * u2;
                var h11 = u3 - u2;
                return h00 * start.Scalar + h10 * duration * start.Outgoing +
                    h01 * end.Scalar + h11 * duration * end.Incoming;
            }
        }

        private static readonly int[] ChannelMasks =
            { 0x100, 0x080, 0x040, 0x020, 0x010, 0x008, 0x004, 0x002, 0x001 };

        private LovePlusMotClip(
            int durationFrames,
            Track[] tracks,
            LovePlusNativeAnimationBridge.NativeMotHandle nativeHandle = null)
        {
            DurationFrames = durationFrames;
            Tracks = tracks;
            NativeHandle = nativeHandle;
        }

        public int DurationFrames { get; }
        public int TrackCount => Tracks.Length;
        public bool HasNativeHandle => NativeHandle != null && !NativeHandle.IsInvalid && !NativeHandle.IsClosed;
        internal Track[] Tracks { get; }
        internal LovePlusNativeAnimationBridge.NativeMotHandle NativeHandle { get; }

        public static LovePlusMotClip Parse(byte[] bytes)
        {
            if (bytes == null || bytes.Length == 0)
            {
                throw new InvalidDataException("The MOT source is an empty placeholder.");
            }
            var reader = new LovePlusBinaryCursor(bytes);
            if (reader.Ascii(0, 4) != "MOT ")
            {
                throw new InvalidDataException("Not a LovePlus MOT file.");
            }
            var trackCount = reader.Int32(8);
            var boneMapOffset = reader.Int32(12);
            var frameCount = reader.Int32(16);
            var curveOffset = reader.Int32(20);
            var linearOffset = reader.Int32(24);
            if (trackCount < 0 || frameCount < 0 || boneMapOffset < 0 ||
                boneMapOffset + trackCount * 4 != bytes.Length)
            {
                throw new InvalidDataException("MOT header ranges are invalid.");
            }
            var nativeHandle = LovePlusNativeAnimationBridge.TryParseMot(bytes);
#if !UNITY_EDITOR
            if (!LovePlusNativeAnimationBridge.ForceManagedFallbackForTesting &&
                nativeHandle != null &&
                !nativeHandle.IsInvalid &&
                !nativeHandle.IsClosed)
            {
                // Native C++ parseMot already validated all offsets, channel masks,
                // sorted keyframes, alignment markers, and Hermite/linear table bounds.
                // Use compile-time #if !UNITY_EDITOR (never Application.isEditor, which
                // throws UnityException on Task.Run worker threads!).
                var lightTracks = new Track[trackCount];
                for (var trackIndex = 0; trackIndex < trackCount; trackIndex++)
                {
                    lightTracks[trackIndex] = new Track
                    {
                        BoneId = reader.Int32(boneMapOffset + trackIndex * 4),
                        Channels = Array.Empty<int>(),
                        Frames = Array.Empty<ushort>(),
                        Values = Array.Empty<Value>()
                    };
                }
                return new LovePlusMotClip(frameCount, lightTracks, nativeHandle);
            }
#endif
            var offsets = new int[trackCount];
            for (var index = 0; index < trackCount; index++)
            {
                offsets[index] = reader.Int32(0x1C + index * 4);
            }
            if (trackCount > 0 && offsets[0] != 0x1C + trackCount * 4)
            {
                throw new InvalidDataException("MOT first track offset is invalid.");
            }
            var trackSectionEnd = boneMapOffset;
            if (curveOffset > 0 && curveOffset < trackSectionEnd) trackSectionEnd = curveOffset;
            if (linearOffset > 0 && linearOffset < trackSectionEnd) trackSectionEnd = linearOffset;
            var curveEnd = linearOffset > 0 ? linearOffset : boneMapOffset;
            if (curveOffset < 0 || linearOffset < 0 ||
                (curveOffset > 0 && (curveEnd < curveOffset || (curveEnd - curveOffset) % 12 != 0)) ||
                (linearOffset > 0 && (boneMapOffset < linearOffset || (boneMapOffset - linearOffset) % 4 != 0)))
            {
                throw new InvalidDataException("MOT value table ranges are invalid.");
            }
            var curveCount = curveOffset == 0 ? 0 : (curveEnd - curveOffset) / 12;
            var linearCount = linearOffset == 0 ? 0 : (boneMapOffset - linearOffset) / 4;
            var tracks = new Track[trackCount];
            var channelScratch = new int[9];
            for (var trackIndex = 0; trackIndex < trackCount; trackIndex++)
            {
                var offset = offsets[trackIndex];
                var expectedEnd = trackIndex + 1 < trackCount
                    ? offsets[trackIndex + 1]
                    : trackSectionEnd;
                var keyCount = reader.UInt16(offset);
                var channelMask = reader.UInt16(offset + 2);
                if ((channelMask & ~0x1FF) != 0)
                {
                    throw new InvalidDataException("MOT track uses unknown channel bits.");
                }
                var channelCount = 0;
                for (var c = 0; c < ChannelMasks.Length; c++)
                {
                    if ((channelMask & ChannelMasks[c]) != 0)
                        channelScratch[channelCount++] = c;
                }
                var channels = new int[channelCount];
                Array.Copy(channelScratch, 0, channels, 0, channelCount);
                var frames = new ushort[keyCount];
                for (var key = 0; key < keyCount; key++)
                {
                    frames[key] = reader.UInt16(offset + 4 + key * 2);
                    if (key > 0 && frames[key] < frames[key - 1])
                    {
                        throw new InvalidDataException("MOT key frames are not sorted.");
                    }
                }
                var tokenOffset = (offset + 4 + keyCount * 2 + 3) & ~3;
                var valueCount = keyCount * channels.Length;
                if (tokenOffset + valueCount * 4 != expectedEnd)
                {
                    throw new InvalidDataException("MOT track extent is invalid.");
                }
                var values = new Value[valueCount];
                for (var valueIndex = 0; valueIndex < valueCount; valueIndex++)
                {
                    var token = reader.UInt32(tokenOffset + valueIndex * 4);
                    var linear = (token & 0x80000000u) != 0;
                    var tableIndex = checked((int)(token & 0x7fffffffu));
                    if (linear)
                    {
                        if (tableIndex >= linearCount)
                        {
                            throw new InvalidDataException("MOT linear value index is invalid.");
                        }
                        values[valueIndex] = new Value
                        {
                            Linear = true,
                            Scalar = reader.Single(linearOffset + tableIndex * 4)
                        };
                    }
                    else
                    {
                        if (tableIndex >= curveCount)
                        {
                            throw new InvalidDataException("MOT Hermite value index is invalid.");
                        }
                        var valueOffset = curveOffset + tableIndex * 12;
                        values[valueIndex] = new Value
                        {
                            Scalar = reader.Single(valueOffset),
                            Incoming = reader.Single(valueOffset + 4),
                            Outgoing = reader.Single(valueOffset + 8)
                        };
                    }
                }
                tracks[trackIndex] = new Track
                {
                    BoneId = reader.Int32(boneMapOffset + trackIndex * 4),
                    Channels = channels,
                    Frames = frames,
                    Values = values
                };
            }
            return new LovePlusMotClip(
                frameCount,
                tracks,
                nativeHandle);
        }
    }

    public sealed class LovePlusManmClip
    {
        internal struct Key
        {
            public float Frame;
            public float Scalar;
            public float Incoming;
            public float Outgoing;
        }

        internal sealed class Track
        {
            public int TargetId;
            public int ParameterId;
            public Key[] Keys;

            public float Evaluate(float frame)
            {
                if (Keys.Length == 1 || frame <= Keys[0].Frame) return Keys[0].Scalar;
                var last = Keys.Length - 1;
                if (frame >= Keys[last].Frame) return Keys[last].Scalar;
                var right = 1;
                while (right < Keys.Length && Keys[right].Frame <= frame) right++;
                var start = Keys[right - 1];
                var end = Keys[right];
                var duration = end.Frame - start.Frame;
                var u = duration <= 0f ? 1f : (frame - start.Frame) / duration;
                var u2 = u * u;
                var u3 = u2 * u;
                return (2f * u3 - 3f * u2 + 1f) * start.Scalar +
                    (u3 - 2f * u2 + u) * duration * start.Outgoing +
                    (-2f * u3 + 3f * u2) * end.Scalar +
                    (u3 - u2) * duration * end.Incoming;
            }
        }

        internal LovePlusManmClip(
            int durationFrames,
            Track[] tracks,
            LovePlusNativeAnimationBridge.NativeManmHandle nativeHandle = null)
        {
            DurationFrames = durationFrames;
            Tracks = tracks;
            NativeHandle = nativeHandle;
        }

        public int DurationFrames { get; }
        public int TrackCount => Tracks.Length;
        public bool HasNativeHandle => NativeHandle != null && !NativeHandle.IsInvalid && !NativeHandle.IsClosed;
        internal Track[] Tracks { get; }
        internal LovePlusNativeAnimationBridge.NativeManmHandle NativeHandle { get; }

        public void EvaluateAll(float frame, float[] destination)
        {
            if (destination == null || destination.Length < Tracks.Length)
                throw new ArgumentException("Destination buffer is smaller than MANM track count.", nameof(destination));
            if (Tracks.Length == 0) return;
            var clamped = Mathf.Clamp(frame, 0f, DurationFrames);
            if (LovePlusNativeAnimationBridge.TryEvaluateManmFlat(NativeHandle, clamped, destination, Tracks.Length))
                return;
            for (var i = 0; i < Tracks.Length; i++)
                destination[i] = Tracks[i].Evaluate(clamped);
        }

        public static LovePlusManmClip Parse(byte[] bytes)
        {
            var reader = new LovePlusBinaryCursor(bytes);
            if (reader.Ascii(0, 4) != "MANM")
            {
                throw new InvalidDataException("Not a LovePlus MANM file.");
            }
            var duration = reader.Int32(4);
            var targetCount = reader.Int32(12);
            var keyTableOffset = reader.Int32(16);
            var targetTableEnd = 0x14 + targetCount * 12;
            if (duration < 0 || targetCount < 0 || targetTableEnd > keyTableOffset ||
                keyTableOffset > bytes.Length || (bytes.Length - keyTableOffset) % 16 != 0)
            {
                throw new InvalidDataException("MANM table ranges are invalid.");
            }
            var keyCount = (bytes.Length - keyTableOffset) / 16;
            var keys = new Key[keyCount];
            for (var index = 0; index < keyCount; index++)
            {
                var offset = keyTableOffset + index * 16;
                keys[index] = new Key
                {
                    Frame = reader.Single(offset),
                    Scalar = reader.Single(offset + 4),
                    Incoming = reader.Single(offset + 8),
                    Outgoing = reader.Single(offset + 12)
                };
            }
            var tracks = new List<Track>();
            for (var targetIndex = 0; targetIndex < targetCount; targetIndex++)
            {
                var header = 0x14 + targetIndex * 12;
                var targetId = reader.Int32(header);
                var trackCount = reader.Int32(header + 4);
                var position = reader.Int32(header + 8);
                var expectedEnd = targetIndex + 1 < targetCount
                    ? reader.Int32(header + 20)
                    : keyTableOffset;
                for (var trackIndex = 0; trackIndex < trackCount; trackIndex++)
                {
                    var token = reader.UInt32(position);
                    var indices = reader.Int32(position + 4);
                    if ((token & 0xf0000000u) != 0xf0000000u || indices <= 0)
                    {
                        throw new InvalidDataException("MANM track header is invalid.");
                    }
                    var trackKeys = new Key[indices];
                    for (var index = 0; index < indices; index++)
                    {
                        var keyIndex = reader.Int32(position + 8 + index * 4);
                        if (keyIndex < 0 || keyIndex >= keys.Length)
                        {
                            throw new InvalidDataException("MANM key index is invalid.");
                        }
                        trackKeys[index] = keys[keyIndex];
                    }
                    tracks.Add(new Track
                    {
                        TargetId = targetId,
                        ParameterId = checked((int)(token & 0x0fffffffu)),
                        Keys = trackKeys
                    });
                    position += 8 + indices * 4;
                }
                if (position != expectedEnd)
                {
                    throw new InvalidDataException("MANM target extent is invalid.");
                }
            }
            return new LovePlusManmClip(
                duration,
                tracks.ToArray(),
                LovePlusNativeAnimationBridge.TryParseManm(bytes));
        }
    }

    public sealed class LovePlusAnimationRuntimePlayer : IDisposable
    {
        private sealed class BoundTrack
        {
            public int TrackIndex;
            public LovePlusMotClip.Track Track;
            public Transform Transform;
            public Vector3 BaseTranslation;
            public Vector3 BaseEuler;
            public Vector3 BaseScale;
        }

        private sealed class RestorePose
        {
            public Transform Transform;
            public Vector3 Position;
            public Quaternion Rotation;
            public Vector3 Scale;
        }

        public const float SourceFramesPerSecond = 30f;
        private readonly LovePlusMotClip mot;
        private readonly LovePlusManmClip manm;
        private readonly List<BoundTrack> boundTracks = new List<BoundTrack>();
        private readonly List<RestorePose> restorePoses = new List<RestorePose>();
        private LovePlusNativeAnimationBridge.NativeBoundTrack[] nativeBindings;
        private LovePlusNativeAnimationBridge.NativeUnityPose[] nativePoses;
        private bool disposed;
        private float currentFrame;

        internal LovePlusAnimationRuntimePlayer(
            LovePlusAnimationPackEntry entry,
            LovePlusMotClip mot,
            LovePlusManmClip manm)
        {
            Entry = entry;
            this.mot = mot;
            this.manm = manm;
            Loop = true;
            Speed = 1f;
            IsPlaying = true;
        }

        public LovePlusAnimationPackEntry Entry { get; }
        public bool IsPlaying { get; private set; }
        public bool Loop { get; set; }
        public float Speed { get; set; }
        public int MappedTrackCount => boundTracks.Count;
        public int UnmappedTrackCount => mot == null ? 0 : mot.TrackCount - boundTracks.Count;
        public float DurationSeconds => DurationFrames / SourceFramesPerSecond;
        public int DurationFrames => mot != null ? mot.DurationFrames : manm.DurationFrames;
        public float CurrentFrame => currentFrame;
        public float NormalizedTime => DurationFrames <= 0 ? 0f : Mathf.Clamp01(currentFrame / DurationFrames);
        public bool IsMaterialAnimation => manm != null;

        public string Diagnostic
        {
            get
            {
                if (manm != null)
                {
                    var values = manm.Tracks.Take(3).Select(value =>
                        string.Format(
                            CultureInfo.InvariantCulture,
                            "{0}:{1}={2:0.###}",
                            value.TargetId,
                            value.ParameterId,
                            value.Evaluate(CurrentFrame)));
                    return "MANM " + string.Join("  ", values);
                }
                return $"MOT mapped={MappedTrackCount} unmapped={UnmappedTrackCount}";
            }
        }

        public static LovePlusAnimationRuntimePlayer Create(
            LovePlusAnimationPackEntry entry,
            byte[] bytes)
        {
            if (entry == null) throw new ArgumentNullException(nameof(entry));
            if (entry.format == "MOT")
            {
                return new LovePlusAnimationRuntimePlayer(entry, LovePlusMotClip.Parse(bytes), null);
            }
            if (entry.format == "MANM")
            {
                return new LovePlusAnimationRuntimePlayer(entry, null, LovePlusManmClip.Parse(bytes));
            }
            throw new InvalidDataException("Unsupported animation format " + entry.format + ".");
        }

        public void Bind(
            GameObject root,
            int[] slotBoneIds,
            IDictionary<string, int> aliases = null,
            LovePlusBoneSkeleton skeleton = null)
        {
            if (mot == null || root == null || slotBoneIds == null) return;
            Restore();
            boundTracks.Clear();
            restorePoses.Clear();
            var slotsById = slotBoneIds
                .Select((id, slot) => new { id, slot })
                .GroupBy(value => value.id)
                .ToDictionary(value => value.Key, value => value.First().slot);
            var targetSlots = mot.Tracks
                .Select(value =>
                {
                    var resolvedId = value.BoneId;
                    if (aliases != null && aliases.TryGetValue(
                            value.BoneId.ToString(
                                CultureInfo.InvariantCulture),
                            out var alias))
                    {
                        resolvedId = alias;
                    }
                    return slotsById.TryGetValue(resolvedId, out var slot)
                        ? slot
                        : -1;
                })
                .Where(value => value >= 0)
                .ToHashSet();
            var transforms = root.GetComponentsInChildren<Transform>(true)
                .Where(value => value.name.StartsWith("bone_", StringComparison.Ordinal))
                .Select(value => new
                {
                    Transform = value,
                    Slot = ParseSlot(value.name)
                })
                .Where(value => targetSlots.Contains(value.Slot))
                .GroupBy(value => value.Slot)
                .ToDictionary(
                    value => value.Key,
                    value => value.First().Transform);
            // The instantiated GLB contains the authoritative merged bind pose for
            // its active body, outfit, hair, face and hand components. The optional
            // BONE skeleton only supplies the global-ID-to-slot map; applying its
            // face-component transforms here would pull every other component away
            // from the bind pose used by its skin.
            for (var trackIdx = 0; trackIdx < mot.Tracks.Length; trackIdx++)
            {
                var track = mot.Tracks[trackIdx];
                // 0x6a04bc includes every declared bone, and 0x7409d4
                // returns its reference pose when the track has zero frames.
                // Dropping it changes native two-input bone membership.
                var resolvedId = track.BoneId;
                if (aliases != null && aliases.TryGetValue(
                        track.BoneId.ToString(CultureInfo.InvariantCulture), out var alias))
                {
                    resolvedId = alias;
                }
                if (!slotsById.TryGetValue(resolvedId, out var slot) ||
                    !transforms.TryGetValue(slot, out var transform))
                {
                    continue;
                }
                CaptureRestorePose(transform);
                boundTracks.Add(new BoundTrack
                {
                    TrackIndex = trackIdx,
                    Track = track,
                    Transform = transform,
                    BaseTranslation = UnityToSourceTranslation(transform.localPosition),
                    BaseEuler = UnityToSourceEuler(transform.localRotation),
                    BaseScale = transform.localScale
                });
            }
            RebuildNativeBindingBuffers();
            Sample();
        }

        public void Bind(IReadOnlyDictionary<int, Transform> bones)
        {
            if (mot == null || bones == null) return;
            Restore();
            boundTracks.Clear();
            restorePoses.Clear();
            for (var trackIdx = 0; trackIdx < mot.Tracks.Length; trackIdx++)
            {
                var track = mot.Tracks[trackIdx];
                if (!bones.TryGetValue(track.BoneId, out var bone)) continue;
                CaptureRestorePose(bone);
                boundTracks.Add(new BoundTrack
                {
                    TrackIndex = trackIdx,
                    Track = track, Transform = bone,
                    BaseTranslation = UnityToSourceTranslation(bone.localPosition),
                    BaseEuler = UnityToSourceEuler(bone.localRotation), BaseScale = bone.localScale
                });
            }
            RebuildNativeBindingBuffers();
            Sample();
        }

        private void RebuildNativeBindingBuffers()
        {
            var count = boundTracks.Count;
            if (count == 0)
            {
                nativeBindings = null;
                nativePoses = null;
                return;
            }
            if (nativeBindings == null || nativeBindings.Length < count)
            {
                nativeBindings = new LovePlusNativeAnimationBridge.NativeBoundTrack[count];
                nativePoses = new LovePlusNativeAnimationBridge.NativeUnityPose[count];
            }
            for (var i = 0; i < count; i++)
            {
                var bt = boundTracks[i];
                nativeBindings[i] = new LovePlusNativeAnimationBridge.NativeBoundTrack
                {
                    TrackIndex = bt.TrackIndex,
                    BaseTx = bt.BaseTranslation.x,
                    BaseTy = bt.BaseTranslation.y,
                    BaseTz = bt.BaseTranslation.z,
                    BaseRx = bt.BaseEuler.x,
                    BaseRy = bt.BaseEuler.y,
                    BaseRz = bt.BaseEuler.z,
                    BaseSx = bt.BaseScale.x,
                    BaseSy = bt.BaseScale.y,
                    BaseSz = bt.BaseScale.z,
                };
            }
        }

        public void Tick(float deltaSeconds)
        {
            if (disposed || !IsPlaying || Speed == 0f) return;
            uint flags = Loop ? 1u : 0u;
            var ended = LovePlus.Scenario.LovePlusNativeMotionTiming.StepClock(
                ref currentFrame, DurationFrames, Speed,
                Mathf.Max(0f, deltaSeconds) * SourceFramesPerSecond, ref flags, 0);
            if (ended && !Loop) IsPlaying = false;
            Sample();
        }

        public void SetPlaying(bool value) => IsPlaying = value;

        public void SeekNormalized(float value)
        {
            currentFrame = Mathf.Clamp01(value) * DurationFrames;
            Sample();
        }

        public void SampleFrame(float frame)
        {
            currentFrame = Mathf.Clamp(frame, 0f, DurationFrames);
            Sample();
        }

        // Sample just the requested binding without advancing the clip or publishing a pose.
        [ThreadStatic] private static LovePlusNativeAnimationBridge.NativeBoundTrack[] probeBinding;
        [ThreadStatic] private static LovePlusNativeAnimationBridge.NativeUnityPose[] probePose;

        internal bool TrySampleTransitionJoint(int id, float frame, out Transform bone, out Quaternion rotation)
        {
            bone = null;
            rotation = Quaternion.identity;
            if (disposed || mot == null) return false;
            for (var i = 0; i < boundTracks.Count; i++)
            {
                var value = boundTracks[i];
                if (value.Track.BoneId != id) continue;
                // Track zero is the missing-track sentinel, even if earlier tracks did not bind.
                if (value.TrackIndex == 0 || value.Transform == null) return false;
                var name = value.Transform.name;
                if (!name.StartsWith("bone_", StringComparison.Ordinal) || ParseSlot(name) <= 0) return false;

                frame = Mathf.Clamp(frame, 0f, DurationFrames);
                if (mot.HasNativeHandle && LovePlusNativeAnimationBridge.IsActive)
                {
                    // Player builds omit managed curves when the native MOT parser succeeds.
                    probeBinding ??= new LovePlusNativeAnimationBridge.NativeBoundTrack[1];
                    probePose ??= new LovePlusNativeAnimationBridge.NativeUnityPose[1];
                    probeBinding[0] = nativeBindings[i];
                    if (!LovePlusNativeAnimationBridge.TrySampleMotBatch(mot.NativeHandle, frame, probeBinding, 1, probePose))
                        return false;
                    rotation = probePose[0].Rotation;
                }
                else
                {
                    EvaluateManagedTrack(value, frame, out _, out rotation, out _);
                }
                bone = value.Transform;
                return true;
            }
            return false;
        }

        public void ReadReferencePose(Action<Transform, Vector3, Quaternion, Vector3> publish)
        {
            foreach (var pose in restorePoses)
                publish(pose.Transform, pose.Position, pose.Rotation, pose.Scale);
        }

        public void Restore()
        {
            foreach (var value in restorePoses)
            {
                if (value.Transform == null) continue;
                value.Transform.localPosition = value.Position;
                value.Transform.localRotation = value.Rotation;
                value.Transform.localScale = value.Scale;
            }
        }

        public void Dispose()
        {
            Dispose(true);
        }

        public void Dispose(bool restorePose)
        {
            if (disposed) return;
            if (restorePose) Restore();
            disposed = true;
        }

        public void SampleCurrentPose()
        {
            if (!disposed) Sample();
        }

        public struct SampledBonePose
        {
            public Vector3 Position;
            public Vector3 Scale;
            public Quaternion Rotation;

            public static SampledBonePose Read(Transform bone) => new SampledBonePose
            {
                Position = bone.localPosition,
                Rotation = bone.localRotation,
                Scale = bone.localScale
            };

            public void Apply(Transform bone)
            {
                bone.localPosition = Position;
                bone.localRotation = Rotation;
                bone.localScale = Scale;
            }

            public static SampledBonePose Blend(SampledBonePose first, SampledBonePose second, float weight) => new SampledBonePose
            {
                Position = Vector3.LerpUnclamped(first.Position, second.Position, weight),
                Scale = Vector3.LerpUnclamped(first.Scale, second.Scale, weight),
                Rotation = LovePlusNativePoseBlend.Rotation(first.Rotation, second.Rotation, weight)
            };
        }

        private void Sample()
        {
            if (disposed || mot == null) return;
            var frame = Mathf.Clamp(CurrentFrame, 0f, DurationFrames);
            var count = boundTracks.Count;
            if (count == 0) return;

            if (nativeBindings != null &&
                LovePlusNativeAnimationBridge.TrySampleMotBatch(
                    mot.NativeHandle,
                    frame,
                    nativeBindings,
                    count,
                    nativePoses))
            {
                for (var i = 0; i < count; i++)
                {
                    ref readonly var pose = ref nativePoses[i];
                    var bone = boundTracks[i].Transform;
                    bone.localPosition = pose.Position;
                    bone.localRotation = pose.Rotation;
                    bone.localScale = pose.Scale;
                }
                return;
            }

            for (var i = 0; i < count; i++)
            {
                var value = boundTracks[i];
                EvaluateManagedTrack(value, frame, out var position, out var rotation, out var scale);
                value.Transform.localPosition = position;
                value.Transform.localRotation = rotation;
                value.Transform.localScale = scale;
            }
        }

        public void SamplePose(float frame, Dictionary<Transform, SampledBonePose> output)
        {
            if (disposed || mot == null || output == null) return;
            frame = Mathf.Clamp(frame, 0f, DurationFrames);
            var count = boundTracks.Count;
            if (count == 0) return;

            if (nativeBindings != null &&
                LovePlusNativeAnimationBridge.TrySampleMotBatch(
                    mot.NativeHandle,
                    frame,
                    nativeBindings,
                    count,
                    nativePoses))
            {
                for (var i = 0; i < count; i++)
                {
                    ref readonly var pose = ref nativePoses[i];
                    output[boundTracks[i].Transform] = new SampledBonePose
                    {
                        Position = pose.Position,
                        Rotation = pose.Rotation,
                        Scale = pose.Scale
                    };
                }
                return;
            }

            for (var i = 0; i < count; i++)
            {
                var value = boundTracks[i];
                EvaluateManagedTrack(value, frame, out var position, out var rotation, out var scale);
                output[value.Transform] = new SampledBonePose
                {
                    Position = position,
                    Rotation = rotation,
                    Scale = scale
                };
            }
        }

        // Side-effect-free sampling is required by the native region
        // descriptors: sampling one input must not contaminate another input.
        public void SamplePose(float frame, Action<Transform, Vector3, Quaternion, Vector3> publish)
        {
            if (disposed || mot == null) return;
            frame = Mathf.Clamp(frame, 0f, DurationFrames);
            var count = boundTracks.Count;
            if (count == 0) return;

            if (nativeBindings != null &&
                LovePlusNativeAnimationBridge.TrySampleMotBatch(
                    mot.NativeHandle,
                    frame,
                    nativeBindings,
                    count,
                    nativePoses))
            {
                for (var i = 0; i < count; i++)
                {
                    ref readonly var pose = ref nativePoses[i];
                    publish(
                        boundTracks[i].Transform,
                        pose.Position,
                        pose.Rotation,
                        pose.Scale);
                }
                return;
            }

            for (var i = 0; i < count; i++)
            {
                var value = boundTracks[i];
                EvaluateManagedTrack(value, frame, out var position, out var rotation, out var scale);
                publish(value.Transform, position, rotation, scale);
            }
        }

        private static void EvaluateManagedTrack(
            BoundTrack value,
            float frame,
            out Vector3 position,
            out Quaternion rotation,
            out Vector3 scale)
        {
            var translation = value.BaseTranslation;
            var euler = value.BaseEuler;
            scale = value.BaseScale;
            for (var channelIndex = 0; channelIndex < value.Track.Channels.Length; channelIndex++)
            {
                var scalar = value.Track.Evaluate(channelIndex, frame);
                switch (value.Track.Channels[channelIndex])
                {
                    case 0: translation.x = scalar; break;
                    case 1: translation.y = scalar; break;
                    case 2: translation.z = scalar; break;
                    case 3: euler.x = scalar; break;
                    case 4: euler.y = scalar; break;
                    case 5: euler.z = scalar; break;
                    case 6: scale.x = scalar; break;
                    case 7: scale.y = scalar; break;
                    case 8: scale.z = scalar; break;
                }
            }
            position = SourceToUnityTranslation(translation);
            rotation = SourceEulerToUnityQuaternion(euler);
        }

        private static int ParseSlot(string name) =>
            int.TryParse(name.Substring(5), NumberStyles.Integer, CultureInfo.InvariantCulture, out var slot)
                ? slot
                : -1;

        private void CaptureRestorePose(Transform transform)
        {
            if (restorePoses.Any(value => value.Transform == transform)) return;
            restorePoses.Add(new RestorePose
            {
                Transform = transform,
                Position = transform.localPosition,
                Rotation = transform.localRotation,
                Scale = transform.localScale
            });
        }

        private static Vector3 SourceToUnityTranslation(Vector3 value) =>
            new Vector3(-value.x, value.y, value.z) * 0.01f;

        private static Vector3 UnityToSourceTranslation(Vector3 value) =>
            new Vector3(-value.x, value.y, value.z) / 0.01f;

        private static Quaternion SourceEulerToUnityQuaternion(Vector3 euler)
        {
            var sx = Mathf.Sin(euler.x * 0.5f);
            var cx = Mathf.Cos(euler.x * 0.5f);
            var sy = Mathf.Sin(euler.y * 0.5f);
            var cy = Mathf.Cos(euler.y * 0.5f);
            var sz = Mathf.Sin(euler.z * 0.5f);
            var cz = Mathf.Cos(euler.z * 0.5f);
            var gltf = new Quaternion(
                cz * cy * sx - sz * sy * cx,
                cz * sy * cx + sz * cy * sx,
                sz * cy * cx - cz * sy * sx,
                cz * cy * cx + sz * sy * sx).normalized;
            return new Quaternion(gltf.x, -gltf.y, -gltf.z, gltf.w);
        }

        private static Vector3 UnityToSourceEuler(Quaternion value)
        {
            value = new Quaternion(value.x, -value.y, -value.z, value.w);
            value = Quaternion.Normalize(value);
            var r20 = 2f * (value.x * value.z - value.y * value.w);
            var y = Mathf.Asin(Mathf.Clamp(-r20, -1f, 1f));
            var x = Mathf.Atan2(
                2f * (value.y * value.z + value.x * value.w),
                1f - 2f * (value.x * value.x + value.y * value.y));
            var z = Mathf.Atan2(
                2f * (value.x * value.y + value.z * value.w),
                1f - 2f * (value.y * value.y + value.z * value.z));
            return new Vector3(x, y, z);
        }
    }

    internal sealed class LovePlusBinaryCursor
    {
        private readonly byte[] bytes;

        public LovePlusBinaryCursor(byte[] bytes)
        {
            this.bytes = bytes ?? throw new ArgumentNullException(nameof(bytes));
        }

        public string Ascii(int offset, int count)
        {
            Require(offset, count);
            return System.Text.Encoding.ASCII.GetString(bytes, offset, count);
        }

        public ushort UInt16(int offset)
        {
            Require(offset, 2);
            return BitConverter.ToUInt16(bytes, offset);
        }

        public uint UInt32(int offset)
        {
            Require(offset, 4);
            return BitConverter.ToUInt32(bytes, offset);
        }

        public int Int32(int offset)
        {
            Require(offset, 4);
            return BitConverter.ToInt32(bytes, offset);
        }

        public float Single(int offset)
        {
            Require(offset, 4);
            var value = BitConverter.ToSingle(bytes, offset);
            if (float.IsNaN(value) || float.IsInfinity(value))
            {
                throw new InvalidDataException("Animation contains a non-finite float.");
            }
            return value;
        }

        public Vector3 Vector3(int offset) =>
            new Vector3(Single(offset), Single(offset + 4), Single(offset + 8));

        private void Require(int offset, int count)
        {
            if (offset < 0 || count < 0 || offset > bytes.Length - count)
            {
                throw new InvalidDataException("Animation table extends beyond the source bytes.");
            }
        }
    }
}
