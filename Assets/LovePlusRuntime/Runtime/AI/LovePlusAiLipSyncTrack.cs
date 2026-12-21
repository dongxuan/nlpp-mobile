using System;
using System.Collections.Generic;

namespace LovePlus.AI
{
    // Synthesized speech lip-sync for the AI Girlfriend Demo ONLY.
    // Original game voice/phoneme tracks (LovePlusVoiceLipSync / LovePlusNativeLipSyncData) never use this class.
    public sealed class LovePlusAiLipSyncTrack
    {
        private const byte VowelClosed = 0;
        private const byte VowelA = 1; // あ
        private const byte VowelI = 2; // い
        private const byte VowelU = 3; // う
        private const byte VowelE = 4; // え
        private const byte VowelO = 5; // お
        private const byte VowelAuto = 255;

        private struct MoraToken
        {
            public byte Vowel;
            public bool BilabialClosure;
            public float Weight;
        }

        private readonly int[] mouths;
        private readonly int framesPerWindow;
        public int FrameCount { get; }

        public LovePlusAiLipSyncTrack(LovePlusAiSpeechAudio audio, string spokenTextJa = null)
        {
            FrameCount = audio.Samples.Length / audio.Channels;
            framesPerWindow = Math.Max(1, audio.SampleRate / 50); // 20 ms windows (50 Hz)
            var windowCount = (FrameCount + framesPerWindow - 1) / framesPerWindow;
            var levels = new double[windowCount];
            var zcrs = new double[windowCount];

            for (var i = 0; i < windowCount; i++)
            {
                var firstFrame = i * framesPerWindow;
                var endFrame = Math.Min(firstFrame + framesPerWindow, FrameCount);
                var firstSample = firstFrame * audio.Channels;
                var endSample = Math.Min(endFrame * audio.Channels, audio.Samples.Length);
                if (endSample <= firstSample) continue;

                double energy = 0;
                for (var s = firstSample; s < endSample; s++)
                    energy += (double)audio.Samples[s] * audio.Samples[s];
                levels[i] = Math.Sqrt(energy / (endSample - firstSample));

                // Measure zero-crossing rate on channel 0 to help separate bright/front vs open/rounded vowels on Kanji.
                var crossings = 0;
                var frames = endFrame - firstFrame;
                if (frames > 1)
                {
                    var prev = audio.Samples[firstSample];
                    for (var f = 1; f < frames; f++)
                    {
                        var curr = audio.Samples[firstSample + f * audio.Channels];
                        if ((prev >= 0f && curr < 0f) || (prev < 0f && curr >= 0f))
                            crossings++;
                        prev = curr;
                    }
                    zcrs[i] = (double)crossings / (frames - 1);
                }
            }

            if (windowCount == 0)
            {
                mouths = Array.Empty<int>();
                return;
            }

            // Normalize each utterance so loud cloned voices do not pin the mouth open.
            var sorted = (double[])levels.Clone();
            Array.Sort(sorted);
            var reference = sorted[(int)((sorted.Length - 1) * .9)];
            mouths = new int[windowCount];

            if (string.IsNullOrWhiteSpace(spokenTextJa))
            {
                BuildPureAmplitudeTrack(levels, reference);
                return;
            }

            var clauses = ParseJapaneseClauses(spokenTextJa);
            if (clauses.Count == 0 || reference < 0.0008)
            {
                BuildPureAmplitudeTrack(levels, reference);
                return;
            }

            BuildHybridJapaneseTrack(levels, zcrs, reference, clauses);
        }

        /// <summary>
        /// Splits Japanese spoken text into natural sentence chunks (each guaranteed 1..160 speakable chars,
        /// free of unpaired surrogates or "&lt;|") so the first short sentence can begin TTS playback immediately
        /// while remaining sentences prefetch in order.
        /// </summary>
        public static IReadOnlyList<string> SplitJapaneseSentences(string textJa)
        {
            const int maxChunkLen = 160;
            if (string.IsNullOrWhiteSpace(textJa)) return Array.Empty<string>();
            var trimmed = SanitizeSpeechInput(textJa);
            if (!ContainsSpeakableChar(trimmed)) return Array.Empty<string>();
            if (trimmed.Length <= 18) return new[] { trimmed };

            var raw = new List<string>();
            var start = 0;
            for (var i = 0; i < trimmed.Length; i++)
            {
                var c = trimmed[i];
                var isEnd = c == '。' || c == '！' || c == '？' || c == '!' || c == '?' || c == '\n';
                if (!isEnd) continue;
                // Consume consecutive trailing punctuation / closing quotes.
                while (i + 1 < trimmed.Length &&
                       (trimmed[i + 1] == '。' || trimmed[i + 1] == '！' || trimmed[i + 1] == '？' ||
                        trimmed[i + 1] == '!' || trimmed[i + 1] == '?' || trimmed[i + 1] == '」' ||
                        trimmed[i + 1] == '』' || trimmed[i + 1] == '…' || trimmed[i + 1] == '〜' || trimmed[i + 1] == '～'))
                {
                    i++;
                }
                var piece = trimmed.Substring(start, i - start + 1).Trim();
                if (piece.Length > 0) raw.Add(piece);
                start = i + 1;
            }
            if (start < trimmed.Length)
            {
                var rest = trimmed.Substring(start).Trim();
                if (rest.Length > 0) raw.Add(rest);
            }

            if (raw.Count == 0) return Array.Empty<string>();

            // Merge tiny 1–4 char interjections or pure-punctuation fragments into neighbors when <= 160 chars.
            var merged = new List<string>();
            var carry = "";
            foreach (var part in raw)
            {
                var candidate = carry.Length == 0 ? part : carry + part;
                if ((candidate.Length < 5 || !ContainsSpeakableChar(candidate)) && candidate.Length < maxChunkLen)
                {
                    carry = candidate;
                }
                else
                {
                    merged.Add(candidate);
                    carry = "";
                }
            }
            if (carry.Length > 0)
            {
                if (merged.Count > 0 && merged[merged.Count - 1].Length + carry.Length <= maxChunkLen)
                    merged[merged.Count - 1] += carry;
                else if (ContainsSpeakableChar(carry))
                    merged.Add(carry);
            }

            // Cap chunk count at 3 when merging does not exceed the 160-character single-request limit.
            while (merged.Count > 3 &&
                   merged[merged.Count - 2].Length + merged[merged.Count - 1].Length <= maxChunkLen)
            {
                merged[merged.Count - 2] += merged[merged.Count - 1];
                merged.RemoveAt(merged.Count - 1);
            }

            // Split any single chunk > 160 characters along secondary Japanese punctuation or safe boundaries.
            var bounded = new List<string>(merged.Count);
            foreach (var item in merged)
            {
                if (item.Length <= maxChunkLen)
                {
                    if (ContainsSpeakableChar(item)) bounded.Add(item);
                    continue;
                }
                SplitOverlongSpeechChunk(item, maxChunkLen, bounded);
            }
            return bounded;
        }

        private static string SanitizeSpeechInput(string raw)
        {
            var sb = new System.Text.StringBuilder(raw.Length);
            for (var i = 0; i < raw.Length; i++)
            {
                var ch = raw[i];
                if (char.IsHighSurrogate(ch))
                {
                    if (i + 1 < raw.Length && char.IsLowSurrogate(raw[i + 1]))
                    {
                        sb.Append(ch);
                        sb.Append(raw[++i]);
                    }
                    continue;
                }
                if (char.IsLowSurrogate(ch)) continue;
                if (ch == '<' && i + 1 < raw.Length && raw[i + 1] == '|')
                {
                    sb.Append("< ");
                    continue;
                }
                sb.Append(ch);
            }
            return sb.ToString().Trim();
        }

        private static bool ContainsSpeakableChar(string text)
        {
            if (string.IsNullOrEmpty(text)) return false;
            foreach (var ch in text)
            {
                if (char.IsLetterOrDigit(ch) ||
                    (ch >= '\u3041' && ch <= '\u3096') ||
                    (ch >= '\u30A1' && ch <= '\u30FA') ||
                    (ch >= '\u4E00' && ch <= '\u9FFF') ||
                    (ch >= '\uFF66' && ch <= '\uFF9D'))
                    return true;
            }
            return false;
        }

        private static void SplitOverlongSpeechChunk(string text, int maxLen, List<string> output)
        {
            var pos = 0;
            while (pos < text.Length)
            {
                var remaining = text.Length - pos;
                if (remaining <= maxLen)
                {
                    var tail = text.Substring(pos).Trim();
                    if (ContainsSpeakableChar(tail)) output.Add(tail);
                    break;
                }
                var windowEnd = pos + maxLen;
                if (char.IsHighSurrogate(text[windowEnd - 1])) windowEnd--;
                var splitAt = -1;
                for (var i = windowEnd - 1; i >= pos + 24; i--)
                {
                    var c = text[i];
                    if (c == '、' || c == '，' || c == ',' || c == '…' || c == '；' || c == ';' ||
                        c == '：' || c == ':' || c == '」' || c == '』' || c == '　' || c == ' ')
                    {
                        splitAt = i + 1;
                        break;
                    }
                }
                if (splitAt <= pos) splitAt = windowEnd;
                var piece = text.Substring(pos, splitAt - pos).Trim();
                if (ContainsSpeakableChar(piece)) output.Add(piece);
                pos = splitAt;
            }
        }

        private void BuildPureAmplitudeTrack(double[] levels, double reference)
        {
            var openThreshold = Math.Max(.001, reference * .5);
            var closeThreshold = Math.Max(.0006, reference * .4);
            var open = false;
            var changed = -5;
            var quietWindows = 0;
            for (var i = 0; i < levels.Length; i++)
            {
                quietWindows = levels[i] < closeThreshold ? quietWindows + 1 : 0;
                // Hysteresis, 40ms quiet confirmation and 100ms minimum poses prevent chatter
                // and give the existing face transition time to reach its destination.
                if (i - changed >= 5 && ((!open && levels[i] >= openThreshold) || (open && quietWindows >= 2)))
                {
                    open = !open;
                    changed = i;
                }
                mouths[i] = open ? VowelU : VowelClosed;
            }
        }

        private void BuildHybridJapaneseTrack(double[] levels, double[] zcrs, double reference, List<List<MoraToken>> clauses)
        {
            var openThreshold = Math.Max(0.0012, reference * 0.24);
            var closeThreshold = Math.Max(0.0007, reference * 0.15);

            // 1. Detect voiced speech islands so pauses, commas, and leading/trailing silence stay strictly closed (0).
            var islands = new List<(int start, int end)>();
            var inVoice = false;
            var islandStart = 0;
            var quietCount = 0;

            for (var i = 0; i < levels.Length; i++)
            {
                if (!inVoice)
                {
                    if (levels[i] >= openThreshold)
                    {
                        inVoice = true;
                        islandStart = i;
                        quietCount = 0;
                    }
                }
                else
                {
                    if (levels[i] < closeThreshold)
                    {
                        quietCount++;
                        if (quietCount >= 2)
                        {
                            var end = i - quietCount + 1;
                            if (end > islandStart) islands.Add((islandStart, end));
                            inVoice = false;
                            quietCount = 0;
                        }
                    }
                    else quietCount = 0;
                }
            }
            if (inVoice && levels.Length > islandStart)
                islands.Add((islandStart, levels.Length));

            if (islands.Count == 0) return;

            // 2. Map clause mora sequences onto voiced islands.
            if (clauses.Count == islands.Count)
            {
                for (var c = 0; c < clauses.Count; c++)
                    RenderMoraSequenceOnIsland(levels, zcrs, reference, islands[c].start, islands[c].end, clauses[c]);
            }
            else
            {
                // Flatten clauses with brief inter-clause closure tokens and distribute proportionally across total voiced windows.
                var allMoras = new List<MoraToken>();
                for (var c = 0; c < clauses.Count; c++)
                {
                    if (c > 0)
                        allMoras.Add(new MoraToken { Vowel = VowelClosed, Weight = 0.55f });
                    allMoras.AddRange(clauses[c]);
                }

                var totalVoicedWindows = 0;
                foreach (var isl in islands) totalVoicedWindows += isl.end - isl.start;
                if (totalVoicedWindows <= 0 || allMoras.Count == 0) return;

                var moraCursor = 0;
                var consumedWindows = 0;
                for (var idx = 0; idx < islands.Count; idx++)
                {
                    var isl = islands[idx];
                    var len = isl.end - isl.start;
                    consumedWindows += len;
                    var targetEndMora = idx == islands.Count - 1
                        ? allMoras.Count
                        : Math.Min(allMoras.Count, Math.Max(moraCursor + 1,
                            (int)Math.Round((double)consumedWindows / totalVoicedWindows * allMoras.Count)));
                    if (moraCursor < targetEndMora)
                    {
                        var slice = allMoras.GetRange(moraCursor, targetEndMora - moraCursor);
                        RenderMoraSequenceOnIsland(levels, zcrs, reference, isl.start, isl.end, slice);
                        moraCursor = targetEndMora;
                    }
                }
            }

            // 3. Smooth out sub-80ms single-window flickers (except intentional brief consonant closures)
            // so the 100ms native mouth blend reaches expressive shapes cleanly.
            StabilizeMouthTimeline(levels, closeThreshold);
        }

        private void RenderMoraSequenceOnIsland(double[] levels, double[] zcrs, double reference,
            int startWin, int endWin, List<MoraToken> moras)
        {
            var length = endWin - startWin;
            if (length <= 0 || moras == null || moras.Count == 0) return;

            float totalWeight = 0f;
            for (var i = 0; i < moras.Count; i++)
                totalWeight += Math.Max(0.35f, moras[i].Weight);
            if (totalWeight <= 0f) return;

            float cursor = startWin;
            byte prevRenderedVowel = VowelClosed;

            for (var m = 0; m < moras.Count; m++)
            {
                var token = moras[m];
                var span = Math.Max(0.35f, token.Weight) / totalWeight * length;
                var segStart = Math.Max(startWin, (int)Math.Round(cursor));
                cursor += span;
                var segEnd = m == moras.Count - 1
                    ? endWin
                    : Math.Min(endWin, Math.Max(segStart + 1, (int)Math.Round(cursor)));
                if (segStart >= endWin) break;
                if (segEnd <= segStart) segEnd = Math.Min(endWin, segStart + 1);

                // Measure segment peak/mean RMS and mean ZCR.
                double sumRms = 0, peakRms = 0, sumZcr = 0;
                for (var w = segStart; w < segEnd; w++)
                {
                    sumRms += levels[w];
                    if (levels[w] > peakRms) peakRms = levels[w];
                    sumZcr += zcrs[w];
                }
                var segLen = segEnd - segStart;
                var meanRms = sumRms / segLen;
                var meanZcr = sumZcr / segLen;
                var normAmp = reference > 1e-6 ? meanRms / reference : 0.0;

                byte vowel = token.Vowel;
                if (vowel == VowelClosed || normAmp < 0.16)
                {
                    for (var w = segStart; w < segEnd; w++) mouths[w] = VowelClosed;
                    prevRenderedVowel = VowelClosed;
                    continue;
                }

                if (vowel == VowelAuto)
                    vowel = EstimateVowelFromAcoustics(normAmp, meanZcr);

                // Scale wide-open mouth shapes down gracefully when the syllable energy is soft.
                vowel = ModulateApertureByEnergy(vowel, normAmp);

                // Prevent "frozen open mouth" across continuous speech:
                // 1) Bilabial m/b/p onset closes briefly for 1-2 windows (20-40ms).
                // 2) Repeated identical vowels or long multi-window spans dip at the onset/valley so lips visibly articulate.
                var bodyStart = segStart;
                if (token.BilabialClosure && segLen >= 3 && prevRenderedVowel != VowelClosed)
                {
                    var closeWins = segLen >= 6 ? 2 : 1;
                    for (var w = segStart; w < segStart + closeWins; w++) mouths[w] = VowelClosed;
                    bodyStart += closeWins;
                }
                else if (vowel == prevRenderedVowel && segLen >= 4)
                {
                    var dipShape = StepDownVowel(vowel);
                    var dipWins = segLen >= 7 ? 2 : 1;
                    for (var w = segStart; w < segStart + dipWins; w++) mouths[w] = dipShape;
                    bodyStart += dipWins;
                }

                for (var w = bodyStart; w < segEnd; w++)
                {
                    // Also respect genuine deep acoustic syllable valleys inside long spans.
                    var localNorm = peakRms > 1e-6 ? levels[w] / peakRms : 1.0;
                    var globalNorm = reference > 1e-6 ? levels[w] / reference : 0.0;
                    if (globalNorm < 0.18 || (segLen >= 6 && localNorm < 0.42))
                        mouths[w] = StepDownVowel(vowel);
                    else
                        mouths[w] = vowel;
                }

                prevRenderedVowel = vowel;
            }
        }

        private static byte EstimateVowelFromAcoustics(double normAmp, double zcr)
        {
            if (normAmp < 0.20) return VowelClosed;
            if (normAmp >= 0.72)
                return zcr < 0.105 ? VowelO : VowelA;
            if (normAmp >= 0.46)
                return zcr >= 0.135 ? VowelE : VowelA;
            return zcr >= 0.145 ? VowelI : VowelU;
        }

        private static byte ModulateApertureByEnergy(byte vowel, double normAmp)
        {
            if (normAmp < 0.28)
            {
                if (vowel == VowelA) return VowelE;
                if (vowel == VowelO) return VowelU;
            }
            return vowel;
        }

        private static byte StepDownVowel(byte vowel)
        {
            switch (vowel)
            {
                case VowelA: return VowelE;
                case VowelO: return VowelU;
                case VowelE: return VowelI;
                default: return VowelClosed;
            }
        }

        private void StabilizeMouthTimeline(double[] levels, double closeThreshold)
        {
            // Keep silent windows strictly closed and merge single-window vowel spikes (<40ms) into neighbors.
            for (var i = 0; i < mouths.Length; i++)
            {
                if (levels[i] < closeThreshold * 0.85)
                    mouths[i] = VowelClosed;
            }
            for (var i = 1; i < mouths.Length - 1; i++)
            {
                if (mouths[i] != VowelClosed && mouths[i - 1] == mouths[i + 1] && mouths[i] != mouths[i - 1])
                    mouths[i] = mouths[i - 1];
            }
        }

        private static List<List<MoraToken>> ParseJapaneseClauses(string text)
        {
            var clauses = new List<List<MoraToken>>();
            var current = new List<MoraToken>();

            void Flush()
            {
                if (current.Count > 0)
                {
                    clauses.Add(current);
                    current = new List<MoraToken>();
                }
            }

            for (var i = 0; i < text.Length; i++)
            {
                var ch = text[i];
                if (IsPauseDelimiter(ch))
                {
                    Flush();
                    continue;
                }

                // Long vowel mark extends previous mora.
                if ((ch == 'ー' || ch == '〜' || ch == '～') && current.Count > 0)
                {
                    var last = current[current.Count - 1];
                    last.Weight = Math.Min(2.4f, last.Weight + 0.85f);
                    current[current.Count - 1] = last;
                    continue;
                }

                // Small yoon / vowel modifiers (ゃゅょぁぃぅぇぉ / ャュョァィゥェォ) replace preceding mora's vowel.
                if (TryMapSmallYoonVowel(ch, out var smallVowel))
                {
                    if (current.Count > 0)
                    {
                        var last = current[current.Count - 1];
                        last.Vowel = smallVowel;
                        last.Weight = Math.Max(last.Weight, 1.1f);
                        current[current.Count - 1] = last;
                    }
                    else
                    {
                        current.Add(new MoraToken { Vowel = smallVowel, Weight = 1.0f });
                    }
                    continue;
                }

                // Sokuon (っ/ッ) & Moraic nasal (ん/ン) briefly close the mouth.
                if (ch == 'っ' || ch == 'ッ' || ch == 'ん' || ch == 'ン')
                {
                    current.Add(new MoraToken { Vowel = VowelClosed, Weight = 0.75f });
                    continue;
                }

                if (TryMapKanaMora(ch, out var vowel, out var bilabial))
                {
                    // Coalesce colloquial Japanese long vowels (o + う -> long o, e + い -> long e).
                    if (!bilabial && current.Count > 0)
                    {
                        var prev = current[current.Count - 1];
                        if ((ch == 'う' || ch == 'ウ') && prev.Vowel == VowelO ||
                            (ch == 'い' || ch == 'イ') && prev.Vowel == VowelE)
                        {
                            prev.Weight = Math.Min(2.2f, prev.Weight + 0.8f);
                            current[current.Count - 1] = prev;
                            continue;
                        }
                    }
                    current.Add(new MoraToken { Vowel = vowel, BilabialClosure = bilabial, Weight = 1.0f });
                    continue;
                }

                // Kanji -> allocate 2 acoustic-estimated moras on average.
                if (ch >= '\u4e00' && ch <= '\u9fff')
                {
                    current.Add(new MoraToken { Vowel = VowelAuto, Weight = 0.95f });
                    current.Add(new MoraToken { Vowel = VowelAuto, Weight = 0.95f });
                    continue;
                }

                if (char.IsLetterOrDigit(ch))
                    current.Add(new MoraToken { Vowel = VowelAuto, Weight = 1.0f });
            }

            Flush();
            return clauses;
        }

        private static bool IsPauseDelimiter(char ch) =>
            char.IsWhiteSpace(ch) ||
            ch == '、' || ch == '。' || ch == '，' || ch == ',' || ch == '.' ||
            ch == '！' || ch == '!' || ch == '？' || ch == '?' || ch == '…' ||
            ch == '・' || ch == '；' || ch == ';' || ch == '：' || ch == ':' ||
            ch == '「' || ch == '」' || ch == '『' || ch == '』' || ch == '（' || ch == '）' || ch == '(' || ch == ')';

        private static bool TryMapSmallYoonVowel(char ch, out byte vowel)
        {
            // Normalize Katakana to Hiragana range (\u3041..\u3096).
            if (ch >= '\u30a1' && ch <= '\u30f6')
                ch = (char)(ch - 0x60);
            switch (ch)
            {
                case 'ぁ': case 'ゃ': case 'ゎ': vowel = VowelA; return true;
                case 'ぃ': vowel = VowelI; return true;
                case 'ぅ': case 'ゅ': vowel = VowelU; return true;
                case 'ぇ': vowel = VowelE; return true;
                case 'ぉ': case 'ょ': vowel = VowelO; return true;
                default: vowel = 0; return false;
            }
        }

        private static bool TryMapKanaMora(char ch, out byte vowel, out bool bilabial)
        {
            bilabial = false;
            if (ch == 'ヴ') { vowel = VowelU; return true; }
            if (ch >= '\u30a1' && ch <= '\u30f6')
                ch = (char)(ch - 0x60);

            switch (ch)
            {
                case 'ま': case 'ば': case 'ぱ':
                    bilabial = true; vowel = VowelA; return true;
                case 'み': case 'び': case 'ぴ':
                    bilabial = true; vowel = VowelI; return true;
                case 'む': case 'ぶ': case 'ぷ':
                    bilabial = true; vowel = VowelU; return true;
                case 'め': case 'べ': case 'ぺ':
                    bilabial = true; vowel = VowelE; return true;
                case 'も': case 'ぼ': case 'ぽ':
                    bilabial = true; vowel = VowelO; return true;

                case 'あ': case 'か': case 'が': case 'さ': case 'ざ': case 'た': case 'だ':
                case 'な': case 'は': case 'や': case 'ら': case 'わ':
                    vowel = VowelA; return true;

                case 'い': case 'き': case 'ぎ': case 'し': case 'じ': case 'ち': case 'ぢ':
                case 'に': case 'ひ': case 'り': case 'ゐ':
                    vowel = VowelI; return true;

                case 'う': case 'く': case 'ぐ': case 'す': case 'ず': case 'つ': case 'づ':
                case 'ぬ': case 'ふ': case 'ゆ': case 'る': case 'ゔ':
                    vowel = VowelU; return true;

                case 'え': case 'け': case 'げ': case 'せ': case 'ぜ': case 'て': case 'で':
                case 'ね': case 'へ': case 'れ': case 'ゑ':
                    vowel = VowelE; return true;

                case 'お': case 'こ': case 'ご': case 'そ': case 'ぞ': case 'と': case 'ど':
                case 'の': case 'ほ': case 'よ': case 'ろ': case 'を':
                    vowel = VowelO; return true;

                default:
                    vowel = 0;
                    return false;
            }
        }

        // AudioSource.timeSamples counts sample frames, independent of channels and render frame rate.
        public int MouthAt(int sampleFrame) => sampleFrame < 0 || sampleFrame >= FrameCount || mouths.Length == 0
            ? 0 : mouths[Math.Min(mouths.Length - 1, sampleFrame / framesPerWindow)];
    }
}
