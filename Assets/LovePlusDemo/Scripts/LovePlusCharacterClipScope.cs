using System.Collections.Generic;
using LovePlus.Models;
using UnityEngine;
using Options = LovePlus.Models.LovePlusCharacterMaterialVariant.Options;

namespace LovePlus.Demo
{
    // A keyword affects every renderer sharing the material. Accumulate the
    // intersection for the entire camera before making any changes.
    internal sealed class LovePlusCharacterClipScope
    {
        private readonly LovePlusCharacterClipBounds bounds = new();
        private readonly Dictionary<Material, Options> candidates = new();
        private readonly List<(Material material, string keyword)> changed = new();
        private bool active;

        internal void Begin(bool ordinary)
        {
            Restore();
            active = ordinary && LovePlusCharacterMaterialVariant.Enabled;
        }

        internal void Exclude(Material material)
        {
            if (active) candidates[material] = Options.None;
        }

        internal void Consider(Material material, Renderer renderer, Vector4 range, Vector4 plane)
        {
            if (!active || material == null) return;
            if (!candidates.TryGetValue(material, out var options))
                options = LovePlusCharacterMaterialVariant.Evaluate(material);
            if ((options & Options.Unclipped) != 0 && !bounds.Contains(renderer, range, plane))
                options &= ~Options.Unclipped;
            candidates[material] = options;
        }

        internal void Apply()
        {
            foreach (var pair in candidates)
            {
                var keyword = LovePlusCharacterMaterialVariant.Keyword(pair.Value);
                if (keyword == null || pair.Key == null) continue;
                changed.Add((pair.Key, keyword));
                pair.Key.EnableKeyword(keyword);
            }
        }

        internal void Restore()
        {
            foreach (var (material, keyword) in changed)
                if (material != null) material.DisableKeyword(keyword);
            changed.Clear();
            candidates.Clear();
            active = false;
        }

        internal void Clear()
        {
            Restore();
            bounds.Clear();
        }
    }
}
