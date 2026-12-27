using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace LovePlus.Models
{
    [DefaultExecutionOrder(9000)]
    public sealed class LovePlusNativeGazeController : MonoBehaviour
    {
        private static readonly Matrix4x4 Coordinates = Matrix4x4.Scale(new Vector3(-100, 100, 100));
        private static readonly Matrix4x4 InverseCoordinates = Matrix4x4.Scale(new Vector3(-.01f, .01f, .01f));
        private Transform neck, head, face;
        private Transform[] eyes;
        private Matrix4x4[] bindLocal;
        private Matrix4x4[] eyeLocal, eyeWorld, eyeParentWorld, solvedEyes;
        private LovePlusNativeBoneMatrices matrices;
        public LovePlusNativeGazeState State { get; private set; }
        public Camera TargetCamera { get; set; }
        public Vector3? TestTargetWorld { get; set; }
        //Explicit task targets are independent head/eye pointers. A returned
        //null clears that target; an absent delegate retains the ordinary host.
        public Func<Vector3?> HeadTargetWorld { get; set; }
        public Func<Vector3?> EyeTargetWorld { get; set; }
        private Vector3? NativeTarget(Func<Vector3?> source)
        {
            if (source == null) return Target;
            var value = source();
            return value.HasValue ? Coordinates.MultiplyPoint3x4(value.Value) : (Vector3?)null;
        }
        public float FaceBlendProgress { get; set; }
        public bool IsBound => head != null;
        public void UseState(LovePlusNativeGazeState state)
        {
            State = state;
            if (state != null) state.HasPoseDriver = true;
        }

        public static LovePlusNativeGazeController Bind(GameObject root, LovePlusNativeGazeState state,
            IReadOnlyDictionary<string, int> embeddedBones = null)
        {
            var component = root.GetComponent<LovePlusNativeGazeController>() ?? root.AddComponent<LovePlusNativeGazeController>();
            component.RestoreAnimation();
            component.matrices = LovePlusNativeBoneMatrices.Bind(root);
            component.UseState(state);
            var identity = root.GetComponent<LovePlusModelIdentity>();
            var bones = identity != null ? identity.BoneTransforms() : root.GetComponentsInChildren<Transform>(true)
                .Where(bone => embeddedBones != null && embeddedBones.ContainsKey(bone.name))
                .GroupBy(bone => embeddedBones[bone.name]).ToDictionary(group => group.Key, group => group.First());
            foreach (var id in new[] { 0x20, 0x21, 0x98, 0x99, 0x9a })
                if (!bones.ContainsKey(id)) throw new InvalidOperationException("Gaze host lacks original BONE ID " + id);
            component.neck = bones[0x20];
            component.head = bones[0x21];
            component.face = bones[0x98];
            component.eyes = new[] { bones[0x9a], bones[0x99] };
            component.matrices.RegisterBones(bones.Values);
            component.bindLocal = component.eyes.Select(component.matrices.Local).ToArray();
            component.eyeLocal = new Matrix4x4[component.eyes.Length];
            component.eyeWorld = new Matrix4x4[component.eyes.Length];
            component.eyeParentWorld = new Matrix4x4[component.eyes.Length];
            component.solvedEyes = new Matrix4x4[component.eyes.Length];
            var restore = root.GetComponent<LovePlusNativeGazePoseRestore>() ?? root.AddComponent<LovePlusNativeGazePoseRestore>();
            restore.Owner = component;
            var eyePass = root.GetComponent<LovePlusNativeGazeEyePass>() ?? root.AddComponent<LovePlusNativeGazeEyePass>();
            eyePass.Owner = component;
            return component;
        }

        private static Matrix4x4 Native(Matrix4x4 unity) => Coordinates * unity * InverseCoordinates;
        private Matrix4x4 BoneWorld(Transform bone) => matrices.World(bone);
        private Vector3? Target
        {
            get
            {
                var camera = TargetCamera != null ? TargetCamera : Camera.main;
                var world = TestTargetWorld ?? (camera == null ? (Vector3?)null : camera.transform.position);
                return world.HasValue ? Coordinates.MultiplyPoint3x4(world.Value) : (Vector3?)null;
            }
        }
        public void RestoreAnimation() => matrices?.ResetPose();
        private void LateUpdate() => SampleHead(Time.unscaledDeltaTime);
        public void SampleHead(float seconds)
        {
            if (!IsBound || State == null) return;
            State.AdvanceIdle(Math.Max(0, seconds) * 1000f);
            State.AdvanceDelays(Math.Max(0, seconds) * 1000f);
            State.AdvanceBlink(LovePlus.Scenario.LovePlusNativeMotionTiming.ClampAnimationStep(seconds) * 1000f);
            FaceBlendProgress = State.Blink.Weight;
            var local = matrices.Local(head);
            if (State.Solver.SolveHead(LovePlus.Scenario.LovePlusNativeMotionTiming.ClampAnimationStep(seconds) * 1000f,
                State.LookAtCamera ? NativeTarget(HeadTargetWorld) : null, Native(transform.localToWorldMatrix), BoneWorld(neck), local,
                BoneWorld(face).GetColumn(3), out var result))
            {
                matrices.SetLocal(head, result);
            }
        }
        public void SampleEyes(float seconds)
        {
            if (!IsBound || State == null) return;
            var mode = State.LookMode;
            // Snapshot all inputs before writing either eye, just as the old
            // arrays did. Never share scratch buffers between gaze owners.
            for (var index = 0; index < eyes.Length; index++)
            {
                eyeLocal[index] = matrices.Local(eyes[index]);
                eyeWorld[index] = BoneWorld(eyes[index]);
                eyeParentWorld[index] = BoneWorld(eyes[index].parent);
            }
            State.Solver.SolveEyesInto(LovePlus.Scenario.LovePlusNativeMotionTiming.ClampAnimationStep(seconds) * 1000f,
                mode.Item1, mode.Item2, State.LookTargetAvailable ? NativeTarget(EyeTargetWorld) : null, Native(transform.localToWorldMatrix),
                BoneWorld(head), eyeLocal, eyeWorld, eyeParentWorld, bindLocal, solvedEyes, FaceBlendProgress);
            State.Solver.ApplyEyeSway(LovePlus.Scenario.LovePlusNativeMotionTiming.ClampAnimationStep(seconds) * 1000f,
                solvedEyes, State.ProcessRandomUnit);
            for (var index = 0; index < eyes.Length; index++)
            {
                matrices.SetWorld(eyes[index], solvedEyes[index], false);
            }
        }
        private void OnDisable() => RestoreAnimation();
    }
}
