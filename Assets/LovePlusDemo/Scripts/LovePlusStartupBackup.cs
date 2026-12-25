#if UNITY_ANDROID && !UNITY_EDITOR
using System;
using System.Collections;
using System.IO;
using System.Threading.Tasks;
using LovePlus.Scenario;
using UnityEngine;

namespace LovePlus.Demo
{
    public sealed partial class LovePlusDemoBootstrap
    {
        private static bool backupAttempted;

        private IEnumerator BackupBeforeLoad()
        {
            if (backupAttempted || profilePreviewOnly) yield break;
            backupAttempted = true;
            var root = Path.Combine(Application.persistentDataPath, "LovePlusSaves");
            var cache = Path.Combine(Application.temporaryCachePath, "startup-backup.zip");
            Task<string> snapshot = null;
            try
            {
                using var bridge = new AndroidJavaClass(LovePlusDataManagementUi.BackupBridge);
                if (bridge.CallStatic<bool>("enabled"))
                {
                    // Finish reading the save tree before activation or migration can mutate it.
                    snapshot = Task.Run(() =>
                    {
                        File.Delete(cache);
                        for (int i = 1; i <= LovePlusJsonSaveStore.StorySlotCount; ++i)
                        {
                            var slot = Path.Combine(root, $"save{i:00}");
                            if (!File.Exists(slot + ".json") && !File.Exists(slot + ".bak")) continue;
                            LovePlusLocalBackup.Export(root, cache, out var fingerprint);
                            LovePlusLocalBackup.InspectArchive(cache);
                            return fingerprint;
                        }
                        return null;
                    });
                }
            }
            catch (Exception error) { Debug.LogWarning("Startup backup: " + error.GetType().Name); }
            if (snapshot == null) yield break;
            while (!snapshot.IsCompleted) yield return null;
            try
            {
                using var bridge = new AndroidJavaClass(LovePlusDataManagementUi.BackupBridge);
                if (snapshot.IsFaulted)
                {
                    Debug.LogWarning("Startup backup: " + snapshot.Exception.GetBaseException().GetType().Name);
                    bridge.CallStatic("failed");
                    File.Delete(cache);
                }
                else if (snapshot.Result != null)
                    bridge.CallStatic("publish", cache, snapshot.Result);
            }
            catch (Exception error) { Debug.LogWarning("Startup backup: " + error.GetType().Name); }
        }
    }
}
#endif
