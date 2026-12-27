using System;
using LovePlus.Models;
using UnityEngine;

namespace LovePlus.Demo
{
    internal sealed class LovePlusAlpGesture : IDisposable
    {
        private LovePlusAlpGesturePass pass;

        public bool Bind(LovePlusExternalModelCommandSession session, Camera camera)
        {
            var actor = session?.ActiveVisual;
            if (session?.HasVisiblePublishedAppearance != true || session.IsAppearanceLoading ||
                actor == null || camera == null)
            {
                Dispose();
                return false;
            }
            if (pass != null && pass.Matches(session, actor, camera)) return true;

            Dispose();
            var matrices = actor.GetComponent<LovePlusNativeBoneMatrices>();
            var identity = actor.GetComponent<LovePlusModelIdentity>();
            if (matrices == null || identity == null ||
                actor.GetComponent<LovePlusNativeGazePoseRestore>() == null ||
                !identity.BoneTransforms().TryGetValue(0x21, out var head))
                return false;

            pass = actor.AddComponent<LovePlusAlpGesturePass>();
            pass.Bind(session, camera, matrices, head);
            return true;
        }

        public void Play(string name, float seconds)
        {
            if (pass != null) pass.Play(name, seconds);
        }

        public void Look(bool player)
        {
            if (pass != null) pass.LookAtPlayer = player;
        }

        public void Stop()
        {
            if (pass != null) pass.Stop();
        }

        public void Dispose()
        {
            if (pass == null) return;
            pass.enabled = false;
            UnityEngine.Object.Destroy(pass);
            pass = null;
        }
    }

    // Head gaze has already run. Hair physics, eye gaze and native skinning
    // still read the adjusted bone in the usual order.
    [DefaultExecutionOrder(9500)]
    internal sealed class LovePlusAlpGesturePass : MonoBehaviour
    {
        private LovePlusExternalModelCommandSession session;
        private Camera view;
        private LovePlusNativeBoneMatrices matrices;
        private Transform head;
        private int generation;
        private string gesture;
        internal bool LookAtPlayer;
        private float elapsed, duration, lookWeight;
        private Matrix4x4 baseLocal, appliedLocal;
        private bool hasAppliedPose;

        internal bool Matches(LovePlusExternalModelCommandSession owner, GameObject actor, Camera camera) =>
            enabled && session == owner && generation == owner.LifetimeGeneration &&
            gameObject == actor && view == camera && head != null;

        internal void Bind(LovePlusExternalModelCommandSession owner, Camera camera,
            LovePlusNativeBoneMatrices boneMatrices, Transform headBone)
        {
            session = owner;
            generation = owner.LifetimeGeneration;
            view = camera;
            matrices = boneMatrices;
            head = headBone;
        }

        internal void Play(string name, float seconds)
        {
            if ((name != "nod" && name != "shake" && name != "tilt") ||
                float.IsNaN(seconds) || float.IsInfinity(seconds) || seconds <= 0f)
                return;

            Stop();
            gesture = name;
            duration = Mathf.Clamp(seconds, .35f, 4f);
            elapsed = 0f;
        }

        internal void Stop()
        {
            gesture = null;
            Restore();
        }

        private void Restore()
        {
            if (!hasAppliedPose) return;
            hasAppliedPose = false;
            // The native frame-start restore may already have cleared this layer.
            if (matrices != null && head != null && matrices.Local(head).Equals(appliedLocal))
                matrices.SetLocal(head, baseLocal);
        }

        private void OnDisable() => Stop();

        private void LateUpdate()
        {
            if (gesture == null && !LookAtPlayer && lookWeight == 0f && !hasAppliedPose) return;
            if (session.LifetimeGeneration != generation || session.ActiveVisual != gameObject ||
                !session.HasVisiblePublishedAppearance || session.IsAppearanceLoading ||
                matrices == null || head == null || view == null)
            {
                Stop();
                return;
            }

            Restore();
            float progress = gesture == null ? 0 : elapsed / duration;
            elapsed += Time.unscaledDeltaTime;
            if (progress >= 1f) { gesture = null; progress = 0; }
            lookWeight = Mathf.MoveTowards(lookWeight, LookAtPlayer ? 1f : 0f, Time.unscaledDeltaTime * 2.6f);

            // The squared sine envelope eases both ends back to the animated pose.
            float envelope = Mathf.Sin(Mathf.PI * progress);
            envelope *= envelope;
            var cameraPose = view.transform;
            Vector3 worldAxis;
            float degrees;
            switch (gesture)
            {
                case "nod":
                    worldAxis = cameraPose.right;
                    degrees = -9f * envelope;
                    break;
                case "shake":
                    worldAxis = cameraPose.up;
                    degrees = 8f * envelope * Mathf.Sin(4f * Mathf.PI * progress);
                    break;
                default:
                    worldAxis = cameraPose.forward;
                    degrees = 10f * envelope;
                    break;
            }
            // Only assist downward-facing poses. Recompute from the native frame,
            // so a writing pose can raise its gaze without leaving the chair.
            var headWorld = matrices.World(head);
            var forward = transform.TransformDirection(
                LovePlusNativeBoneMatrices.Unity(headWorld).MultiplyVector(Vector3.forward)).normalized;
            float lift = Mathf.Clamp((-Vector3.Dot(forward, cameraPose.up) - .1f) * 23f, 0f, 12f)
                * Mathf.SmoothStep(0, 1, lookWeight);
            if (Mathf.Abs(degrees) + lift < .001f) return;

            var actorAxis = transform.InverseTransformDirection(worldAxis);
            var rotation = Quaternion.AngleAxis(degrees, actorAxis) *
                Quaternion.AngleAxis(lift, transform.InverseTransformDirection(cameraPose.right));
            var delta = LovePlusNativeBoneMatrices.Native(Matrix4x4.Rotate(rotation));
            var rotatedWorld = delta * headWorld;
            rotatedWorld.SetColumn(3, headWorld.GetColumn(3));
            baseLocal = matrices.Local(head);
            appliedLocal = matrices.World(head.parent).inverse * rotatedWorld;
            matrices.SetLocal(head, appliedLocal);
            hasAppliedPose = true;
        }
    }
}
