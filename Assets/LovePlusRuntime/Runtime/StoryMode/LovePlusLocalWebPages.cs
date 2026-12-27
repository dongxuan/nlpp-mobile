using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;

namespace LovePlus.Scenario
{
    public static partial class LovePlusLocalWebPages
    {
        public sealed class Article
        {
            private readonly byte[] raw;
            internal Article(byte[] raw) { this.raw = raw; }
            public byte[] CaptureRaw() => (byte[])raw.Clone();
            // Original row renderer 0x2beeb8 consumes these byte offsets.
            // Kind/Area select the authored Pts_Spot_Pnl/Area animation states;
            // Icon selects Web_Spot%02d. Keep them separate from one another.
            public int Kind => raw[0];
            public int Area => raw[1];
            public int Icon => raw[2];
            public bool Hot => raw[5] != 0;
            // Only programme rows have a current/preview flag. A news item's
            // publication date cannot establish that an event runs on that day.
            internal bool OnSchedule => Kind != 3 && raw[6] == 1;
            internal int ProgrammeKey => Kind != 3 && U16(10) != 0 ? (Kind << 16) | U16(10) : -1;
            public int Month => raw[3];
            public int Day => raw[4];
            public string Title(LovePlusFriendMailTextCatalog text) => text.Resolve(U16(8),U16(10));
            public string Body(LovePlusFriendMailTextCatalog text)
            {
                var body = text.Resolve(U16(12),U16(14));
                if (U16(16) == 0) return body;
                var values = new[] { (int)raw[20], (int)raw[21] }; var index = 0;
                var suffix = Regex.Replace(text.Resolve(U16(16),U16(18)), @"%[0-9]*d", match =>
                    values[Math.Min(index++,1)].ToString(CultureInfo.InvariantCulture));
                return body + "\n" + suffix;
            }
            private ushort U16(int offset) => (ushort)(raw[offset] | raw[offset+1] << 8);
        }
        public sealed class Fortune
        {
            public int[] Order { get; }
            public int[] TextIds { get; }
            internal Fortune(int[] order,int[] texts) { Order=order;TextIds=texts; }
        }
        public static IReadOnlyList<Article> News(DateTime date)
        {
            var sunday = date.Date.AddDays(-(int)date.DayOfWeek);
            var first = new DateTime(sunday.Year,sunday.Month,1);
            var firstSunday = first.AddDays((7-(int)first.DayOfWeek)%7);
            var week = (sunday-firstSunday).Days/7+1;
            if (week>4) { week=4; sunday=sunday.AddDays(-7); }
            var rows = new List<Article>();
            for (var i=0;i<Weekly.Length;i++)
            {
                var table=Weekly[i];
                if (table[1]!=first.Month || table[2]!=week && table[2]!=100) continue;
                var row=Row(3,table[3],0,first.Month,sunday.Day,1);
                Put(row,8,0x8202);Put(row,10,table[0]);Put(row,12,0x8203);Put(row,14,i);
                if(rows.Count<15)rows.Add(new Article(row));
            }
            for (var i=0;i<Monthly.Length;i++)
            {
                var table=Monthly[i];
                if(table[0]!=first.Month || week<3 && table[1]==20 || week>=3 && table[1]==10)continue;
                var row=Row(3,table[2],0,first.Month,firstSunday.Day+(table[1]==20?14:0),0);
                Put(row,8,0x8200);Put(row,10,i);Put(row,12,0x8201);Put(row,14,i);
                if(rows.Count<15)rows.Add(new Article(row));
            }
            return rows.AsReadOnly();
        }
        public static IReadOnlyList<Article> Programmes(DateTime date)
        {
            var rows=new List<byte[]>();
            for(var channel=0;channel<4;channel++)
            {
                var value=Programme(date,channel);if(value<0)continue;
                var back=date.Date;var forward=date.Date;
                for(var n=1;n<=100;n++){back=back.AddDays(-1);if(Programme(back,channel)!=value || n==99)break;}
                for(var n=1;n<=100;n++){forward=forward.AddDays(1);if(Programme(forward,channel)!=value || n==99)break;}
                AddProgramme(rows,channel*2+1,value,back.AddDays(1),forward.AddDays(-1));
                var next=date.Date;
                for(var n=1;n<21;n++)
                {
                    next=next.AddDays(1);var upcoming=Programme(next,channel);
                    if(upcoming==value)continue;
                    AddProgramme(rows,channel*2,upcoming,next.AddDays(-21),next);value=upcoming;
                }
            }
            //4af984 and6ce32c both use this literal comparator (month*10).
            for(var i=0;i<rows.Count-1;i++)for(var j=i+1;j<rows.Count;j++)
            {
                var a=rows[i];var b=rows[j];
                if(a[6]==0 && b[6]==1 || a[6]==b[6] &&
                    (b[20]*10+b[21]<a[20]*10+a[21] || b[20]*10+b[21]==a[20]*10+a[21] && b[3]*100+b[4]<a[3]*100+a[4]))
                {rows[i]=b;rows[j]=a;}
            }
            return rows.Select(row=>new Article(row)).ToArray();
        }
        private static int Programme(DateTime date,int channel)
        {
            var week=((date.DayOfYear-1+(int)new DateTime(date.Year,1,1).DayOfWeek)/7)%52+1;
            return ProgrammeTable[week*4+channel];
        }
        private static void AddProgramme(List<byte[]> rows,int type,int value,DateTime start,DateTime end)
        {
            if(rows.Count>=15)return;
            var channel=type/2;var kind=channel==3?2:channel;var current=type&1;
            var row=Row(kind,kind==0?0:kind==1?2:3,kind==0?1:kind==1?3:2,start.Month,start.Day,0);
            row[6]=(byte)current; var label=0;
            for(var i=0;i<ProgrammeLabels.Length;i++)if(ProgrammeLabels[i][0]==value&&ProgrammeLabels[i][1]==kind){label=i+1;break;}
            Put(row,8,0x8100);Put(row,10,label);Put(row,12,0x8101);Put(row,14,label);
            Put(row,16,0x8102);Put(row,18,kind*2+current+(channel==3?2:0));row[20]=(byte)end.Month;row[21]=(byte)end.Day;
            rows.Add(row);
        }
        //349fd4 displays TRB0106[0..3]=A/B/O/AB;34a3a4 stores row-1 to Profile+28.
        public static int? NativeBloodType(LovePlusBloodType value)
        {
            var ordinal = (int)value;
            return ordinal >= 1 && ordinal <= 4 ? ordinal - 1 : (int?)null;
        }
        public static Fortune DailyFortune(DateTime date)
        {
            var seed=unchecked((uint)(date.Year*365+date.Month*30+date.Day));
            var state=new ScenarioGameState();state.BindRandomStream(new ScenarioRandomStream(seed));
            var order=new[]{0,1,2,3};
            for(var i=0;i<4;i++){var index=i+(int)state.NextRandom((uint)(4-i));var old=order[i];order[i]=order[index];order[index]=old;}
            state=new ScenarioGameState();state.BindRandomStream(new ScenarioRandomStream(seed));
            var value=(int)state.NextRandom(80);
            return new Fortune(order,FortuneBases.Select(b=>b+value).ToArray());
        }
        private static byte[] Row(int kind,int area,int icon,int month,int day,int hot)
        { var row=new byte[22];row[0]=(byte)kind;row[1]=(byte)area;row[2]=(byte)icon;row[3]=(byte)month;row[4]=(byte)day;row[5]=(byte)hot;return row; }
        private static void Put(byte[] row,int offset,int value){row[offset]=(byte)value;row[offset+1]=(byte)(value>>8);}
    }
}
