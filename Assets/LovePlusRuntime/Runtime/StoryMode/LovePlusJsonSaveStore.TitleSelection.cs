using System;
using System.IO;
using System.Text;
using Newtonsoft.Json;

namespace LovePlus.Scenario
{
    public sealed partial class LovePlusJsonSaveStore
    {
        // savedata0+28 -> save manager+70 -> Title manager+5c (one based).
        // Keep this common identity separate from FileSelect's browsing cursor.
        private sealed class TitleSelectionDocument
        {
            public string schema = "loveplus-title-selection-v1";
            public string slot;
        }

        private string TitleSelectionPath => Path.Combine(rootDirectory, "common-title-selection.json");

        internal static bool IsStorySlot(string slot)
        {
            for (var index = 1; index <= StorySlotCount; index++)
                if (slot == $"save{index:00}") return true;
            return false;
        }

        /// <summary>
        /// Recover the last committed story slot. Older Unity builds never
        /// recorded it: migrate their valid remembered cursor once, otherwise
        /// the first valid slot. This fallback is not an original-game rule.
        /// A deleted/corrupt recorded slot produces no Title actor.
        /// </summary>
        public string ResolveTitlePreviewSlot(string legacyCursorSlot = null)
        {
            foreach (var path in new[] { TitleSelectionPath, TitleSelectionPath + ".bak" })
                if (TryReadTitleSelection(path, out var selected))
                    return TryLoad(selected, out _) ? selected : null;
            if (File.Exists(TitleSelectionPath) || File.Exists(TitleSelectionPath + ".bak")) return null;
            var slot = IsStorySlot(legacyCursorSlot) && TryLoad(legacyCursorSlot, out _) ? legacyCursorSlot : null;
            for (var index = 1; slot == null && index <= StorySlotCount; index++)
            {
                var candidate = $"save{index:00}";
                if (TryLoad(candidate, out _)) slot = candidate;
            }
            if (slot != null) WriteTitleSelection(slot);
            return slot;
        }

        private bool TryReadTitleSelection(string path, out string slot)
        {
            slot = null;
            if (!File.Exists(path)) return false;
            try
            {
                var value = JsonConvert.DeserializeObject<TitleSelectionDocument>(File.ReadAllText(path, Encoding.UTF8));
                if (value?.schema != "loveplus-title-selection-v1" || !IsStorySlot(value.slot)) return false;
                slot = value.slot;
                return true;
            }
            catch (Exception error) when (error is JsonException || error is IOException || error is UnauthorizedAccessException)
            { return false; }
        }

        private void CheckTitleSelectionPaths()
        {
            foreach (var path in new[] { TitleSelectionPath, TitleSelectionPath + ".bak", TitleSelectionPath + ".tmp" })
                if (Directory.Exists(path)) throw new IOException("A Title selection file path is occupied by a directory.");
        }

        private void WriteTitleSelection(string slot)
        {
            CheckTitleSelectionPaths();
            Directory.CreateDirectory(rootDirectory);
            var temporary = TitleSelectionPath + ".tmp";
            try
            {
                using (var stream = new FileStream(temporary, FileMode.Create, FileAccess.Write, FileShare.None))
                using (var writer = new StreamWriter(stream, new UTF8Encoding(false)))
                {
                    writer.Write(JsonConvert.SerializeObject(new TitleSelectionDocument { slot = slot }));
                    writer.Flush(); stream.Flush(true);
                }
                if (TryReadTitleSelection(TitleSelectionPath, out _))
                    File.Copy(TitleSelectionPath, TitleSelectionPath + ".bak", true);
                File.Copy(temporary, TitleSelectionPath, true);
            }
            finally { if (File.Exists(temporary)) File.Delete(temporary); }
        }
    }
}
