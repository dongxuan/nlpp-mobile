using System;
using System.Collections.Generic;

namespace LovePlus.Scenario
{
    /// <summary>413308, reached by the real date Fashion owner after clothing and accessory constraints.</summary>
    public static partial class LovePlusLoverDateHair
    {
        private static readonly int[] StyleClasses = { 2,2,1,2,0,0,0,1,1,0,-1,-1,-1,-1,1,2,0,1,2,0,1,-1,-1,-1 };

        public static int Resolve(int girl, int family, int bodyStyle, int background, int feelingCategory,
            LovePlusLoverAppearanceState appearance, Func<uint, uint> random, int suggestedHair = 0)
        {
            if (girl < 0 || girl >= 3 || family < 0 || family >= 3) throw new ArgumentOutOfRangeException();
            if (random == null || appearance == null) throw new ArgumentNullException();
            if (!appearance.hair_213.HasValue || !appearance.hair_214.HasValue ||
                !appearance.hair_request_31e.HasValue || appearance.hair_preferences_215?.Length != 72)
                throw new NotSupportedException("The original date hair preference owner is unavailable.");
            var request = appearance.hair_request_31e.Value;
            if (request == 3 || request == 1 && Defaults[girl] == family)
            {
                appearance.hair_request_31e = 0;
                return Selector(girl, family, request == 3 ? appearance.hair_212 : 0);
            }
            if (appearance.hair_213 != -1)
            {
                var requested = appearance.hair_213.Value;
                appearance.hair_213 = -1;
                return Selector(girl, family, requested);
            }
            var weights = background >= -1 && background < 512 ? BackgroundWeights[background + 1] : new int[3];
            var shift = feelingCategory >= 1 && feelingCategory <= 4 ? new[] { 0,-5,-10,-15,-30 }[feelingCategory] : 0;
            var best = 0;
            var choices = new List<int>();
            for (var style = 0; style < 24; style++)
            {
                if (style == appearance.hair_212 && request == 2)
                {
                    appearance.hair_request_31e = 0;
                    continue;
                }
                var kind = StyleClasses[style];
                if (kind < 0 || Selector(girl, family, style) < 0) continue;
                var score = weights[kind] + (bodyStyle == kind ? 30 : 0) +
                    (Hair[girl * 3 + family][style * 2 + 1] == appearance.hair_214 ? 30 : 0);
                score = Math.Max(0, score + shift);
                var preference = appearance.hair_preferences_215[family * 24 + style];
                if (preference < 0) continue;
                if (request == 0 && appearance.hair_214 <= 0 && suggestedHair > 0 &&
                    Hair[girl * 3 + family][style * 2 + 1] == suggestedHair) score += 30;
                score += preference == 5 ? 70 : preference > 0 ? 30 : 0;
                if (score > best) { best = score; choices.Clear(); }
                if (score == best) choices.Add(style);
            }
            if (choices.Count == 0) return -1;
            var index = choices.Count == 1 ? 0 : random((uint)choices.Count);
            if (index >= choices.Count) throw new InvalidOperationException("Original hair RNG returned an invalid index.");
            return Selector(girl, family, choices[(int)index]);
        }

        public static int Arrangement(int girl, int family, int style) =>
            Selector(girl, family, style) < 0 ? 0 : Hair[girl * 3 + family][style * 2 + 1];

        public static int Selector(int girl, int family, int style)
        {
            if (girl < 0 || girl >= 3 || family < 0 || family >= 3 || style < 0 || style >= 24) return -1;
            return Hair[girl * 3 + family][style * 2];
        }
    }
}
