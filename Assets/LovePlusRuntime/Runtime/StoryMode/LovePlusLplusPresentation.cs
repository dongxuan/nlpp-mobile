using System;
using System.Collections.Generic;

namespace LovePlus.Scenario
{
    public static class LovePlusLplusPresentation
    {
        public sealed class Motion
        {
            public int Row { get; internal set; }
            public int NativeMotion { get; internal set; }
            public int DurationSeconds { get; internal set; }
            public int ExpressionIndex { get; internal set; }
            internal List<int> Candidates;

            // Activities share only a subset of the native motion pool.
            public bool SupportsMotion(uint selector)
            {
                if (Candidates == null) return false;
                var rows = LovePlusLplusPresentationRows.Rows;
                foreach (var offset in Candidates)
                    if (LovePlusLplusPresentationRows.Motions[rows[offset + 4]] == selector) return true;
                return false;
            }
        }
        public static int Camera(int girl, sbyte activity, byte mode)
        {
            if (girl < 0 || girl > 2) throw new ArgumentOutOfRangeException(nameof(girl));
            if (mode == 2) return new[] { 1, 86, 168 }[girl];
            if (mode == 3) return new[] { 25, 110, 192 }[girl];
            if (mode != 0) return -1;
            var category = Category(activity, 1);
            return category < 0 ? -1 : LovePlusLplusPresentationRows.Cameras[girl * 10 + category];
        }
        public static int AppearanceCategory(sbyte activity, int weekday, bool alternateOutfit)
        {
            if (weekday < 0 || weekday > 6) throw new ArgumentOutOfRangeException(nameof(weekday));
            if (alternateOutfit) return 13;
            var category = Category(activity, 2);
            if (activity == 3 && weekday == 0) category = 6;
            if (activity == 10 && weekday == 0) category = 2;
            return category;
        }
        //1f40a8/43f4 selects from original motiontable; RNG is the caller's
        //shared original stream. Do not replace this with a generic idle motion.
        public static Motion SelectMotion(int girl, sbyte activity, Func<int, int> random)
        {
            if (girl < 0 || girl > 2) throw new ArgumentOutOfRangeException(nameof(girl));
            if (random == null) throw new ArgumentNullException(nameof(random));
            var rows = LovePlusLplusPresentationRows.Rows; var category = Category(activity, 1);
            var candidates = new List<int>();
            for (var offset = 0; offset < rows.Length && candidates.Count < 32; offset += 7)
                if ((rows[offset + 3] == -1 || rows[offset + 3] == girl) &&
                    (rows[offset + 1] != -1 && rows[offset + 1] == category || rows[offset + 2] != 0 && rows[offset + 2] == activity))
                    candidates.Add(offset);
            if (candidates.Count == 0) throw new InvalidOperationException("Original L+ activity has no motion descriptor.");
            var selected = candidates.FindAll(at => rows[at] == 1);
            if (selected.Count == 0) selected = candidates.FindAll(at => rows[at] == 3);
            var row = candidates[0];
            if (selected.Count != 0)
            {
                var choice = random(selected.Count);
                if (choice < 0 || choice >= selected.Count) throw new ArgumentOutOfRangeException(nameof(random));
                row = selected[choice];
            }
            return Descriptor(row, candidates);
        }
        public static Motion Advance(Motion current, Func<int,int> random)
        {
            if(current?.Candidates==null||random==null)throw new ArgumentNullException();
            var rows=LovePlusLplusPresentationRows.Rows;var candidates=current.Candidates;
            var index=candidates.IndexOf(current.Row*7);var link=LovePlusLplusPresentationRows.Links[current.Row];
            if(link>=0 && candidates.Contains(link*7))return Descriptor(link*7,candidates);
            var kind=rows[current.Row*7];
            if(kind==3||kind==5||kind==6)
            {
                var choices=candidates.FindAll(row=>row!=current.Row*7&&rows[row]==3);
                if(choices.Count>0)
                {
                    var selected=random(choices.Count);
                    if(selected<0||selected>=choices.Count)throw new InvalidOperationException("Invalid L+ motion RNG result.");
                    return Descriptor(choices[selected],candidates);
                }
            }
            if(kind==1||kind==2||kind==3||kind==5||kind==6)index=(index+1)%candidates.Count;
            return Descriptor(candidates[index],candidates);
        }

        public static uint? SelectFace(Motion motion,int feelingLevel,Func<int,int> random)
        {
            if(motion==null||random==null)throw new ArgumentNullException();
            var faces=LovePlusLplusPresentationRows.Faces;var at=motion.ExpressionIndex*2;
            if(faces[at]!=-1 || faces[at+1]!=-1)return unchecked((uint)faces[at]);
            if(feelingLevel<0||feelingLevel>4)throw new ArgumentOutOfRangeException(nameof(feelingLevel));
            var table=LovePlusLplusPresentationRows.FallbackFaces;var start=feelingLevel*22;
            var selected=random(table[start]);
            if(selected<0||selected>=table[start])throw new InvalidOperationException("Invalid L+ face RNG result.");
            var accepted=0;var index=0;var chosen=0;
            do
            {
                if(unchecked((short)table[start+index*4+4])==0){accepted++;chosen=index;}
                index++;if(index>=selected)index=0;
            }while(accepted<=selected);
            return unchecked((uint)table[start+chosen*4+2]);
        }

        private static Motion Descriptor(int offset,List<int> candidates)
        {
            var rows=LovePlusLplusPresentationRows.Rows;
            return new Motion { Row=offset/7,NativeMotion=LovePlusLplusPresentationRows.Motions[rows[offset+4]],
                DurationSeconds=rows[offset+6]/15,ExpressionIndex=rows[offset+5],Candidates=candidates };
        }

        public static int GuideCategoryCount => LovePlusLplusPresentationRows.GuideOffsets.Length;

        public static void GetGuideCategoryRange(int category, out int start, out int end)
        {
            var offsets = LovePlusLplusPresentationRows.GuideOffsets;
            if (category < 0 || category >= offsets.Length)
                throw new ArgumentOutOfRangeException(nameof(category));
            start = offsets[category];
            end = LovePlusGuideState.TutorialCount;
            for (var i = 0; i < offsets.Length; i++)
                if (offsets[i] > start && offsets[i] < end) end = offsets[i];
        }

        public static int GuideTextIndex(int category,int item)
        {
            if(category<0||category>=LovePlusLplusPresentationRows.GuideOffsets.Length||item<0)
                throw new ArgumentOutOfRangeException(nameof(category));
            //296584 has its own table7c6f12 and category1900.
            return LovePlusLplusPresentationRows.GuideOffsets[category]+item;
        }

        public static int DialogTextIndex(int category,int item)
        {
            if(category<0||category>=LovePlusLplusPresentationRows.DialogOffsets.Length||item<0)
                throw new ArgumentOutOfRangeException(nameof(category));
            //295fa4 first maps the UI group through7c6f5c, then6c0d4c(1901,index).
            return LovePlusLplusPresentationRows.DialogOffsets[category]+item;
        }

        private static int Category(sbyte activity, int field)
        {
            var values = LovePlusLplusPresentationRows.Activities;
            for (var offset = 0; offset < values.Length; offset += 3)
                if (values[offset] == activity) return values[offset + field];
            return field == 1 ? -1 : 0;
        }
    }
}
