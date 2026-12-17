#if UNITY_EDITOR
using System;

namespace LovePlus.Demo.Experiments
{
    public static class PrismDuelSmoke
    {
        static void Check(bool pass, string name)
        {
            if (!pass) throw new InvalidOperationException(name);
        }

        static int CountIncoming(PrismDuel board)
        {
            int count = 0;
            foreach (int cell in board.Cells)
                if (cell < 0) count++;
            return count;
        }

        static void CheckAnimatedCascade()
        {
            var a=new PrismDuel(2) { AnimateClears=true };
            var b=new PrismDuel(3);
            a.Cells[0,0]=a.Cells[1,0]=a.A=1;
            a.Cells[0,1]=2; a.Cells[1,1]=-2;
            a.B=2;
            a.Drop(b);
            var first=a.CurrentWave;
            Check(first!=null && first.Number==1 && first.Grow[1,1] && first.Removed[0,0],
                "first clear and adjacent conversion");
            Check(b.Pending==6 && !a.Move(1,0,0),"cascade attack and input lock");
            a.Drop(b);
            Check(a.Pairs==1,"no extra drop during animation");
            for(int i=0;i<first.FallStart+PrismDuel.Wave.Gravity;i++) a.Tick(b,false);
            var second=a.CurrentWave;
            Check(second!=null && second.Number==2 && second.Before[2,0]==2 &&
                second.Removed[2,0] && first.Before[1,1]==-2,"independent cascade frames");
            for(int i=0;i<5;i++) a.Tick(b,false);
            Check(a.LandingFrame(1,0)==2,"converted ball opens mouth on landing");
            for(int i=0;i<60 && a.Settling;i++) a.Tick(b,false);
            Check(a.Score==640 && a.Cleared==6 && a.MaxChain==2 && b.Score==0,
                "score once per wave, independent boards");
            Check(!a.Settling && a.Cells[2,0]==0 && b.Pending==6 && a.Move(1,0,0),
                "cascade releases input without repeating attack");
        }

        static void CheckPairMotion()
        {
            var a=new PrismDuel(6);
            var b=new PrismDuel(7);
            Check(a.Move(-1,0,0) && a.X==1 && a.DisplayX==2,"slide origin");
            a.Tick(b,false);
            Check(a.DisplayX>1 && a.DisplayX<2 && a.MovingFrame==3,"slide in progress");
            Check(a.Move(0,0,-1) && a.Rotation==3,"turn wraps left");
            for(int i=0;i<2;i++) a.Tick(b,false);
            Check(a.DisplayTurn==3.5f && a.DisplayX==1,"left arc midpoint");
            for(int i=0;i<2;i++) a.Tick(b,false);
            Check(a.DisplayTurn==3 && a.MovingFrame==0 && !a.Move(-1,0,0),"wall stops slide");
            Check(a.Move(0,0,1),"turn wraps right");
            for(int i=0;i<2;i++) a.Tick(b,false);
            Check(a.DisplayTurn==-.5f,"right arc midpoint");
            a.QuickDrop();
            a.Tick(b,false);
            Check(a.HalfRow && a.Pairs==0,"fast fall shows intermediate row");
            for(int i=0;i<30;i++) a.Tick(b,false);
            Check(a.Pairs==1 && !a.HalfRow && a.Y==13 && a.DisplayTurn==0,"fast fall ends at spawn");
        }

        public static void Run()
        {
            CheckPairMotion();
            int[] expectedTotals={40,640,1240,1900,2590,3310};
            int sum=0;
            for(int chain=1;chain<=6;chain++)
            {
                sum+=PrismDuel.Rules.ClearPoints(3,chain);
                Check(sum==expectedTotals[chain-1],"clear score chain "+chain);
            }
            Check(PrismDuel.Rules.ClearPoints(2,1)==0 && PrismDuel.Rules.ClearPoints(4,1)==40 &&
                PrismDuel.Rules.ClearPoints(5,1)==80 && PrismDuel.Rules.ClearPoints(6,1)==320 &&
                PrismDuel.Rules.ClearPoints(7,1)==320 && PrismDuel.Rules.ClearPoints(19,1)==720,
                "simultaneous clear points");
            Check(PrismDuel.Rules.Total(900,640)==1540 &&
                PrismDuel.Rules.Total(9999998,640)==9999999,"stage carry and cap");
            CheckAnimatedCascade();
            var a = new PrismDuel(2);
            var b = new PrismDuel(2);
            Check(PrismDuel.Width == 6 && PrismDuel.Height == 15 && PrismDuel.VisibleHeight == 13, "board dimensions");
            Check(a.A == b.A && a.B == b.B && a.NextA == b.NextA && a.NextB == b.NextB,
                "pair seed");
            Check(a.X == 2 && a.Y == 13 && b.X == 2, "spawn column");
            int nextA = a.NextA, nextB = a.NextB;
            int thirdA = a.ThirdA, thirdB = a.ThirdB;
            Check(a.Move(0, 0, 1) && a.Rotation == 1, "clockwise rotation");
            Check(a.Move(0, 0, -1) && a.Rotation == 0, "counterclockwise rotation");
            Check(a.Move(0, 0, -1) && a.Rotation == 3, "counterclockwise wrap");
            Check(a.Move(0, 0, 1) && a.Rotation == 0, "clockwise wrap");
            Check(a.NextA == nextA && a.NextB == nextB, "preview while moving");
            a.Drop(b);
            Check(a.A == nextA && a.B == nextB && a.Pairs == 1, "preview becomes active");
            Check(a.LaterA == thirdA && a.LaterB == thirdB, "third preview advances");
            b.Drop(a);
            Check(a.NextA == b.NextA && a.NextB == b.NextB, "matching preview sequence");

            a = new PrismDuel(2);
            for (int x = 0; x < 3; x++) a.Cells[x, 0] = 1;
            a.Cells[0, 1] = a.Cells[1, 1] = 2;
            a.Cells[2, 1] = -2;
            a.Cells[2, 2] = -4;
            Check(a.Resolve() == 6 && a.Chain == 2 && a.Cells[1, 0] == 0, "conversion cascade");
            Check(a.Cells[2, 0] == 4, "second clear converts its four-neighbor");

            a = new PrismDuel(2);
            for (int x = 0; x < 3; x++) a.Cells[x, 0] = 1;
            a.Cells[3, 0] = 3;
            a.Cells[3, 1] = -4;
            Check(a.Resolve() == 0 && a.Chain == 1 && a.Cells[3, 1] == -4, "diagonal stays small");
            a.Cells[0, 0] = a.Cells[1, 0] = 2;
            a.Cells[2, 0] = -2;
            Check(a.Resolve() == 0 && a.Chain == 0 && a.Cells[2, 0] == -2, "small ball cannot clear");

            a = new PrismDuel(2);
            while (a.Move(-1, 0, 0)) { }
            Check(a.X == 0 && !a.Move(-1, 0, 0), "wall");
            Check(!a.Move(0, 0, -1) && a.Rotation == 0, "blocked rotation");
            Check(a.Move(0, 0, 1), "rotate away from wall");

            b = new PrismDuel(2);
            int spawnColumn = b.X;
            for (int y = 0; y < PrismDuel.Height - 2; y++) b.Cells[spawnColumn, y] = y % 2 + 2;
            b.A = 4;
            b.B = 2;
            b.Drop(a);
            Check(b.Lost, "overflow");

            for (int size = 3; size <= 7; size++)
            {
                a = new PrismDuel(2);
                for (int y = 0; y < size; y++) a.Cells[0, y] = 1;
                int expected = size < 6 ? 0 : size - 3;
                Check(a.Resolve() == expected && a.Chain == 1, "single-wave attack size");
            }

            a = new PrismDuel(2);
            for (int x = 0; x < 3; x++)
            {
                a.Cells[x, 0] = 1;
                a.Cells[x, 1] = x == 2 ? -2 : 2;
                a.Cells[x, 2] = -3;
            }
            Check(a.Resolve() == 12 && a.Chain == 3, "three waves of three balls");

            for (int height = 12; height <= 14; height++)
            {
                a = new PrismDuel(7);
                b = new PrismDuel(7);
                a.Move(-1, 0, 0);
                for (int y = 0; y < height; y++) a.Cells[2,y] = -1;
                a.Drop(b);
                Check(a.Lost == (height == 14), "pivot threshold " + height);
            }

            a = new PrismDuel(7, rise: true);
            b = new PrismDuel(7);
            for (int y = 0; y < 15; y++) a.Cells[0,y] = -2;
            a.Cells[0,14] = -3;
            a.Pending = 6;
            a.Drop(b);
            Check(!a.Lost && a.Cells[0,14] == -2 && a.Pending == 0, "edge overflow discarded");

            for (int pending = 0; pending <= 3; pending++)
            {
                a = new PrismDuel(7, cancel: true);
                b = new PrismDuel(7);
                int column = a.X;
                a.A = a.B = 1;
                for (int y = 0; y < 4; y++) a.Cells[column, y] = 1;
                a.Pending = pending;
                int calls = 0;
                a.AttackSent += (x, y, n) =>
                {
                    calls++;
                    Check(x == column && y == 0 && n == 3 - pending, "attack source and net amount");
                };
                a.Drop(b);
                Check(a.Pending == 0 && a.Chain == 1, "cancel");
                Check(calls == (pending == 3 ? 0 : 1) && b.Pending == 3 - pending, "attack feedback");
            }

            a = new PrismDuel(7);
            b = new PrismDuel(7);
            a.A = a.B = 1;
            for (int y = 0; y < 4; y++) a.Cells[a.X, y] = 1;
            a.Pending = 2;
            int hits=0;
            a.AttackReceived+=()=>hits++;
            a.Drop(b);
            Check(hits==1,"one reaction per incoming wave");
            b.Cells[2,10]=1;
            Check(b.InDanger,"spawn lane warning");
            b.Cells[2,10]=0;
            Check(!b.InDanger,"warning cleared");
            var reacting=new PrismDuel(7){AnimateClears=true,Pending=2,A=1,B=1};
            reacting.Cells[reacting.X,0]=1;
            reacting.AttackReceived+=()=>hits++;
            reacting.Drop(b);
            Check(reacting.CurrentWave!=null && hits==1,"impact waits for visible wave");
            for(int t=0;t<240 && reacting.CurrentWave!=null;t++) reacting.Tick(b,false);
            Check(hits==2,"impact follows visible wave");
            Check(a.Pending == 0 && b.Pending == 3 && CountIncoming(a) == 2, "cancel disabled");

            a = new PrismDuel(7);
            b.Pending = 254;
            a.A = a.B = 1;
            for (int y = 0; y < 4; y++) a.Cells[a.X, y] = 1;
            a.Drop(b);
            Check(b.Pending == 255, "queue saturation");

            foreach (bool rise in new[] { false, true })
            {
                a = new PrismDuel(7, true, rise);
                b = new PrismDuel(7);
                a.A = 1;
                a.B = 2;
                a.Pending = 25;
                a.Drop(b);
                Check(!a.Lost && a.Pending == 1 && CountIncoming(a) == 24, "receive at most 24");
                int baseY = rise ? 4 : 0;
                Check(a.Cells[2, baseY] == 1 && a.Cells[2, baseY + 1] == 2, "full incoming rows");
                a.A = 3;
                a.B = 4;
                a.Drop(b);
                Check(!a.Lost && a.Pending == 0 && CountIncoming(a) == 25, "remaining batch received");
                Check(a.Cells[2, baseY] == 1 && a.Cells[2, baseY + 1] == 2, "partial row falls from above");
            }

            int[] normalLevels = { 0, 1, 2, 3, 4, 14, 15 };
            int[] hardLevels = { 2, 5, 9, 10, 12, 14, 15 };
            foreach (bool hard in new[] { false, true })
            {
                int[] levels = hard ? hardLevels : normalLevels;
                for (int stage = 1; stage <= levels.Length; stage++)
                {
                    string context = " at stage " + stage + ", hard=" + hard;
                    int expected = levels[stage - 1];
                    Check(PrismDuel.LevelFor(stage, hard, false) == expected, "CPU level" + context);
                    Check(PrismDuel.LevelFor(stage, hard, true) == expected + (stage == 5 ? 1 : 0),
                        "CPU level with bonus" + context);
                }
            }

            a = new PrismDuel(7);
            b = new PrismDuel(8);
            a.SetLevel(0);
            a.A = a.B = 1;
            a.Cells[4, 0] = a.Cells[5, 0] = 1;
            for (int step = 0; step < 22; step++)
            {
                a.Think(b);
                Check(a.X == 2 && a.Y == 13 && a.Rotation == 0 && a.Pairs == 0, "CPU waits to select a column");
            }

            a = new PrismDuel(7);
            a.SetLevel(15);
            a.A = a.B = 1;
            a.Cells[4, 0] = a.Cells[5, 0] = 1;
            int lastDescent = -2;
            bool descended = false;
            bool moved = false;
            for (int step = 0; step < 100 && a.Pairs == 0 && !a.Lost; step++)
            {
                int previousX = a.X, previousY = a.Y;
                a.Think(b);
                if (a.Pairs != 0) break;
                if (!moved && a.X != previousX)
                {
                    Check(a.X == previousX + 1, "CPU chooses a same-color column before an empty one");
                    moved = true;
                }
                int descent = previousY - a.Y;
                Check(descent >= 0 && descent <= 1, "one CPU step moves down at most one row");
                if (descent == 0) continue;
                if (descended) Check(step - lastDescent == 1, "CPU soft drop advances each tick");
                lastDescent = step;
                descended = true;
            }
            Check(moved && descended && a.Pairs == 1, "CPU soft-drops and locks");
            Check(a.Chain == 1 && a.Cells[4, 0] == 0 && a.Cells[5, 0] == 0, "CPU prefers a same-color clear");

            // Two different colors should match both tops, including reversed order.
            foreach (bool reverse in new[] { false, true })
            {
                a = new PrismDuel(1);
                a.SetStage(7,true,false);
                a.A = 2;
                a.B = 3;
                a.Cells[3,0] = reverse ? 3 : 2;
                a.Cells[4,0] = reverse ? 2 : 3;
                for (int tick = 0; tick < 100 && a.Pairs == 0; tick++) a.Think(b);
                Check(a.Cells[3,1] == a.Cells[3,0] && a.Cells[4,1] == a.Cells[4,0],
                    "pair matches both tops");
            }

            a = new PrismDuel(4);
            a.SetStage(7,true,false);
            a.A = 1;
            a.B = 2;
            for (int y = 0; y < 8; y++) a.Cells[0,y] = -4;
            a.Cells[5,0] = a.Cells[5,1] = 1;
            for (int tick = 0; tick < 100 && a.Pairs == 0; tick++) a.Think(b);
            Check(a.Chain == 1 && a.Cells[5,0] == 0 && a.Cells[4,0] == 2, "crowded board connects two active balls");

            a = new PrismDuel(4);
            a.SetStage(7,false,false);
            a.A = a.B = 1;
            for (int y = 0; y < 5; y++) a.Cells[2,y] = -1;
            for (int tick = 0; tick < 100 && a.Pairs == 0; tick++) a.Think(b);
            Check(a.Cells[0,0] == 1 && a.Cells[2,5] == 0, "protect third column");

            int[,] halfTicks = { {13,13,11,11,11,9,9}, {8,7,6,5,4,3,2} };
            for (int route = 0; route < 2; route++)
            for (int stage = 1; stage <= 7; stage++)
            {
                a = new PrismDuel(7);
                b = new PrismDuel(8);
                a.SetStage(stage,route == 1,false);
                int ticks = halfTicks[route,stage-1];
                for (int i = 1; i < ticks; i++) a.Tick(b,false);
                Check(!a.HalfRow && a.Y == 13,"no premature gravity");
                a.Tick(b,false);
                Check(a.HalfRow && a.Y == 13,"gravity half step");
                for (int i = 0; i < ticks; i++) a.Tick(b,false);
                Check(!a.HalfRow && a.Y == 12,"gravity full step");
            }

            a = new PrismDuel(7);
            for (int i = 0; i < PrismDuel.TickRate; i++) a.Tick(b,false);
            Check(a.GameSeconds == 2,"recorded timer rate");

            // Opening pairs from the local beginner recording. Compare relative contacts.
            int[] colors = {1,2,1,3,4,2,3,4,2,3};
            double[] contacts = {0,2.34,4.52,6.80,9.14};
            a = new PrismDuel(2);
            b = new PrismDuel(4);
            int totalTicks = 0, first = 0;
            for (int n = 0; n < contacts.Length; n++)
            {
                a.A = colors[n*2];
                a.B = colors[n*2+1];
                for (int t = 0; t < 240 && a.Pairs == n; t++)
                {
                    a.Think(b);
                    totalTicks++;
                }
                if (n == 0) first = totalTicks;
                double time = (totalTicks-first)/(double)PrismDuel.TickRate;
                Check(a.Pairs == n+1 && Math.Abs(time-contacts[n]) < .12, "stage 1 contact timing");
            }

            for (int pattern=0; pattern<12; pattern++)
            foreach (int count in new[] {1,5,6,11,12,23,24,25})
            {
                a = new PrismDuel(9);
                b = new PrismDuel(8);
                a.SetIncoming(pattern);
                a.Pending=count;
                a.A=1; a.B=2;
                a.Drop(b);
                Check(CountIncoming(a)==Math.Min(count,24) && a.Pending==Math.Max(0,count-24),
                    "wave size " + pattern + "/" + count);
                foreach (int cell in a.Cells) Check(cell >= -4 && cell <= 4,"color range");
                if (count==6 && (pattern==3 || pattern==5 || pattern==6))
                    Check(a.Cells[2,1]==1,"rising pattern");
                if (count==6 && (pattern==2 || pattern==11))
                    Check(a.Cells[0,2]<0 && a.Cells[5,2]<0,"edge pattern");
                if (count==6 && (pattern==7 || pattern==9))
                    Check(a.Cells[0,0]==0 && a.Cells[5,0]==0,"center pattern");
                if (count==12 && pattern==10) Check(a.Cells[2,1]==1,"mixed wave");
            }
            for (int id=0; id<11; id++)
            for (int personality=0; personality<5; personality++)
            {
                a=new PrismDuel(2);
                a.SetCpuIncoming(id,personality);
                a.Pending=24;
                a.Drop(new PrismDuel(3));
                Check(CountIncoming(a)==24,"cpu wave");
            }

            for (int seed = 0; seed < 200; seed++)
            {
                a = new PrismDuel(seed);
                b = new PrismDuel(seed + 1);
                a.SetCpuIncoming(seed % 11);
                b.SetIncoming(seed % 12);
                a.SetLevel(seed % 16);
                b.SetLevel((seed + 7) % 16);
                for (int i = 0; i < 2000 && !a.Lost && !b.Lost; i++)
                {
                    a.Think(b);
                    b.Think(a);
                }
                Check(a.Pairs > 0 && b.Pairs > 0, "bot progress for seed " + seed);
            }
        }
    }
}

#endif
