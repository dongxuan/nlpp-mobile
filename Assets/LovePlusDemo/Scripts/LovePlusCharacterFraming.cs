using UnityEngine;

#if UNITY_EDITOR
[assembly: System.Runtime.CompilerServices.InternalsVisibleTo("Assembly-CSharp-Editor")]
#endif

namespace LovePlus.Demo
{
    // Always start with the scene's own pose. Keep camera distance to the
    // skeleton intact so native clip planes and focus effects still work.
    internal static class LovePlusCharacterFraming
    {
        internal const int HeightLimit = 40;
        internal const int Near = 60, Far = 300;
        private static int height, distance = 100;

        internal static int Revision { get; private set; }

        // Interaction framing expires with the scene. A gesture changes the saved values.
        internal static bool Configure(LovePlusGameSettingsState state, bool interaction = false)
        {
            bool original = interaction && state.OriginalCameraForInteraction;
            int nextHeight = original ? 0 : state.CharacterHeightPercent;
            int nextDistance = original ? 100 : state.CameraDistancePercent;
            if (height == nextHeight && distance == nextDistance) return false;
            height = nextHeight;
            distance = nextDistance;
            Revision++;
            return true;
        }

        internal static float FieldOfView(float degrees) => distance == 100 ? degrees :
            Mathf.Min(179f, 2f * Mathf.Rad2Deg * Mathf.Atan(
                Mathf.Tan(degrees * Mathf.Deg2Rad * .5f) * (distance * .01f)));

        internal static void Perspective(ref Vector3 position, ref Vector3 target,
            Quaternion rotation, ref float degrees)
        {
            degrees = FieldOfView(degrees);
            if (height == 0) return;
            float halfHeight = Vector3.Distance(position, target) * Mathf.Tan(degrees * Mathf.Deg2Rad * .5f);
            var shift = rotation * Vector3.down * (halfHeight * .02f * height);
            position += shift;
            target += shift;
        }

        internal static void Orthographic(Camera camera, float size, Vector3 center) =>
            Orthographic(camera, size, center, height, distance);

        internal static void Orthographic(Camera camera, float size, Vector3 center, int height, int distance)
        {
            camera.orthographicSize = size * (distance * .01f);
            camera.transform.position = center - camera.transform.up * (camera.orthographicSize * .02f * height);
        }
    }
}
