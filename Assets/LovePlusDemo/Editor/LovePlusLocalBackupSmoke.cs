using System;
using System.IO;
using System.IO.Compression;
using LovePlus.Scenario;
using UnityEditor;
using UnityEngine;

namespace LovePlus.Demo.Editor
{
    public static class LovePlusLocalBackupSmoke
    {
        static void Check(bool ok, string msg = "Local save test failed") { if (!ok) throw new Exception(msg); }

        public static void RunFromCommandLine()
        {
            try
            {
                Run();
                EditorApplication.Exit(0);
            }
            catch (Exception error)
            {
                Debug.LogException(error);
                EditorApplication.Exit(1);
            }
        }

        public static void Run()
        {
            string folder = Path.GetFullPath("Builds/tmp/save-test-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(folder);
            try
            {
                string src = Path.Combine(folder, "source");
                string dst = Path.Combine(folder, "target");
                string zip = Path.Combine(folder, "export.zip");
                var store = new LovePlusJsonSaveStore(src);
                foreach (var name in new[] { "save01", "save03", "save06" })
                {
                    var session = new LovePlusPersistentSession(store, name);
                    session.StartNewGame();
                    session.Save(); session.Save();
                }
                File.Delete(Path.Combine(src, "save06.json"));
                var original = new LovePlusPersistentSession(new LovePlusJsonSaveStore(dst), "save02");
                original.StartNewGame(); original.Save();
                Directory.CreateDirectory(Path.Combine(src, "photographs/save01"));
                File.WriteAllText(Path.Combine(src, "photographs/save01/photo.bin"), "photo-test");
                Directory.CreateDirectory(Path.Combine(src, "save06.3ds/photographs"));
                File.WriteAllText(Path.Combine(src, "save06.3ds/photographs/imported.bin"), "3ds-photo");
                File.WriteAllText(Path.Combine(src, "save01.tmp"), "bad temporary");

                // 1. Multi-slot selective export & per-slot atomic import (with slot remapping + directory entries)
                string multiZip = Path.Combine(folder, "multi-export.zip");
                Check(LovePlusLocalBackup.ExportSlots(src, multiZip, new[] { 0, 5 }) == "01、06", "ExportSlots label mismatch");
                using (var fs = File.Open(multiZip, FileMode.Open, FileAccess.ReadWrite))
                using (var za = new ZipArchive(fs, ZipArchiveMode.Update))
                {
                    za.CreateEntry("saves/");
                    za.CreateEntry("saves/photographs/");
                }
                var summary = LovePlusLocalBackup.InspectArchive(multiZip);
                Check(summary.OccupiedCount == 2 && summary.Slots[0].HasData && !summary.Slots[2].HasData && summary.Slots[5].HasData,
                    "InspectArchive failed on selective multi-slot ZIP with directory entries");
                Check(summary.Slots[0].HasPhotographs && summary.Slots[5].Has3dsMedia, "InspectArchive missed per-slot media flags");

                string perSlotRoot = Path.Combine(folder, "per-slot-target");
                var perSlotStore = new LovePlusJsonSaveStore(perSlotRoot);
                var existingSlot2 = new LovePlusPersistentSession(perSlotStore, "save02");
                existingSlot2.StartNewGame(); existingSlot2.Save();
                Directory.CreateDirectory(Path.Combine(perSlotRoot, "photographs/save02"));
                File.WriteAllText(Path.Combine(perSlotRoot, "photographs/save02/old.bin"), "old-photo");

                // Import source slot 0 (save01) -> empty target slot 3 (save04)
                LovePlusLocalBackup.ImportSlot(multiZip, 0, perSlotStore, 3, allowOverwrite: false);
                Check(perSlotStore.TryLoad("save04", out _) &&
                      File.ReadAllText(Path.Combine(perSlotRoot, "photographs/save04/photo.bin")) == "photo-test",
                      "Per-slot import into empty slot did not remap photographs/save01 -> photographs/save04");

                // Overwrite occupied target slot 1 (save02) with backup-only source slot 5 (save06 + save06.3ds)
                LovePlusLocalBackup.ImportSlot(multiZip, 5, perSlotStore, 1, allowOverwrite: true);
                Check(perSlotStore.TryLoad("save02", out _) &&
                      !Directory.Exists(Path.Combine(perSlotRoot, "photographs/save02")) &&
                      File.ReadAllText(Path.Combine(perSlotRoot, "save02.3ds/photographs/imported.bin")) == "3ds-photo" &&
                      perSlotStore.TryLoad("save04", out _),
                      "Per-slot overwrite did not atomically replace media or disturbed sibling slot");

                // 2. Original whole-directory Export / Prepare / Confirm / Activate / rollback / tamper checks
                store.Delete("save03");
                Check(LovePlusLocalBackup.Export(src, zip, out var first) == "01、06");
                Check(LovePlusLocalBackup.InspectArchive(zip).OccupiedCount == 2);
                File.WriteAllText(Path.Combine(src, "save-select-cache.json"), "{}");
                LovePlusLocalBackup.Export(src, zip + ".second", out var unchanged);
                Check(first == unchanged, "Transient cache changed backup fingerprint");
                var extra = Path.Combine(src, "backup-test.bin");
                File.WriteAllText(extra, "A");
                LovePlusLocalBackup.Export(src, zip + ".third", out var changed);
                File.WriteAllText(extra, "B");
                LovePlusLocalBackup.Export(src, zip + ".fourth", out var sameSize);
                Check(first != changed && changed != sameSize, "Backup missed content change");
                File.Delete(extra);
                Check(LovePlusLocalBackup.Prepare(dst, zip) == "01、06");
                LovePlusLocalBackup.Cancel(dst);
                Check(!LovePlusLocalBackup.Pending(dst) && File.Exists(Path.Combine(dst, "save02.json")));
                LovePlusLocalBackup.Prepare(dst, zip);
                LovePlusLocalBackup.Confirm(dst);
                Check(File.Exists(Path.Combine(dst, "save02.json")));
                Check(LovePlusLocalBackup.Activate(dst));
                var restored = new LovePlusJsonSaveStore(dst);
                Check(restored.TryLoad("save01", out _) && restored.TryLoad("save06", out _) && !restored.TryLoad("save02", out _));
                Check(!File.Exists(Path.Combine(dst, "save01.tmp")) && File.ReadAllText(Path.Combine(dst, "photographs/save01/photo.bin")) == "photo-test");
                var undo = Path.Combine(folder, "undo.zip");
                LovePlusLocalBackup.Export(LovePlusLocalBackup.Previous(dst), undo);
                LovePlusLocalBackup.Prepare(dst, undo);
                LovePlusLocalBackup.Confirm(dst);
                Directory.Move(dst, Path.Combine(dst + ".ready", "old"));
                Check(LovePlusLocalBackup.Activate(dst) && restored.TryLoad("save02", out _));
                LovePlusLocalBackup.Prepare(dst, zip);
                LovePlusLocalBackup.Confirm(dst);
                File.WriteAllText(Path.Combine(dst + ".ready", "data/save01.json"), "bad");
                try { LovePlusLocalBackup.Activate(dst); throw new Exception("Accepted damaged save"); }
                catch (InvalidDataException) { }
                Check(restored.TryLoad("save02", out _));
                foreach (var bad in new[] { "saves/../escape", "saves//absolute", "saves/save01.json" })
                {
                    var corrupt = Path.Combine(folder, Guid.NewGuid().ToString("N") + ".zip");
                    File.Copy(zip, corrupt);
                    using (var file = File.Open(corrupt, FileMode.Open, FileAccess.ReadWrite))
                    using (var archive = new ZipArchive(file, ZipArchiveMode.Update))
                        archive.CreateEntry(bad);
                    try { LovePlusLocalBackup.Prepare(dst, corrupt); throw new Exception("Invalid archive accepted"); }
                    catch (InvalidDataException) { }
                    Check(!LovePlusLocalBackup.Pending(dst) && restored.TryLoad("save02", out _));
                }
                Debug.Log("LOCAL_SAVE_TRANSFER_OK");
            }
            finally { Directory.Delete(folder, true); }
        }
    }
}
