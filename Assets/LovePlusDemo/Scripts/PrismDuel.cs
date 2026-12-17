using System;
using System.Collections.Generic;

namespace LovePlus.Demo.Experiments
{
    // Independent sandbox. Each board gets the same sequence of pairs.
    internal sealed class PrismDuel
    {
        internal const int Width = 6, VisibleHeight = 13, Height = 15;
        // Zero is empty. Negative values are dormant balls of the corresponding color.
        internal readonly int[,] Cells = new int[Width, Height];
        // Follow individual balls through compaction, including same-colour replacements.
        readonly int[,] landed = new int[Width, Height];
        int visualTick;
        // The editor plays back intermediate boards. Resolve still computes attacks once.
        internal bool AnimateClears;
        internal sealed class Wave
        {
            internal readonly int[,] Before, ContactTicks;
            internal readonly bool[,] Removed;
            internal readonly int Number;
            internal readonly int[,] Fall = new int[Width,Height];
            internal readonly bool[,] Grow = new bool[Width,Height];
            internal int Age;
            internal const int Contact=13, Shrink=10, Morph=21, Gravity=8;
            internal readonly int FallStart;
            internal Wave(int[,] cells,bool[,] removed,int number,int[,] contacts)
            {
                Before=(int[,])cells.Clone();
                ContactTicks=number==1 ? (int[,])contacts.Clone() : new int[Width,Height];
                Removed=removed;
                Number=number;
                bool converts=false;
                for(int x=0;x<Width;x++)
                {
                    int holes=0;
                    for(int y=0;y<Height;y++)
                    {
                        Fall[x,y]=holes;
                        if(removed[x,y]) holes++;
                        if(cells[x,y]>=0) continue;
                        for(int d=0;d<4;d++)
                        {
                            int u=x+Dx[d],v=y+Dy[d];
                            if(u>=0 && u<Width && v>=0 && v<Height && removed[u,v])
                                converts=Grow[x,y]=true;
                        }
                    }
                }
                FallStart=Contact+(converts ? Morph : Shrink);
            }
        }
        readonly Queue<Wave> waves = new Queue<Wave>();
        internal Wave CurrentWave => waves.Count==0 ? null : waves.Peek();
        internal int LandingFrame(int x,int y)
        {
            int contact=(CurrentWave?.ContactTicks ?? landed)[x,y];
            int age=visualTick+1-contact;
            if (contact==0 || age>=Wave.Contact) return 0;
            return age<2 ? 0 : age<5 ? 1 : 2;
        }

        void AdvanceWave()
        {
            var wave=CurrentWave;
            if(++wave.Age<wave.FallStart+Wave.Gravity) return;
            waves.Dequeue();
            if(CurrentWave==null && hitAfterCascade)
            {
                hitAfterCascade=false;
                AttackReceived?.Invoke();
            }
            for(int x=0;x<Width;x++)
            for(int y=0;y<Height;y++)
                if(wave.Before[x,y]!=0 && !wave.Removed[x,y] && wave.Fall[x,y]>0)
                {
                    int dest=y-wave.Fall[x,y];
                    int value=wave.Grow[x,y] ? -wave.Before[x,y] : wave.Before[x,y];
                    if(CurrentWave!=null) CurrentWave.ContactTicks[x,dest]=visualTick+1;
                    else if(Cells[x,dest]==value) landed[x,dest]=visualTick+1;
                }
        }

        internal int X, Y, Rotation, A, B, Pending, Chain, Pairs;
        internal int NextA, NextB, LaterA, LaterB, ThirdA, ThirdB;
        internal bool Lost;
        internal int Score { get; private set; }
        internal int MaxChain { get; private set; }
        internal int Cleared { get; private set; }
        internal event Action<int, int, int> AttackSent;
        internal event Action AttackReceived;
        bool hitAfterCascade;

        // Visual warning only. The spawn column matters more than the outer stacks.
        internal bool InDanger => (CurrentWave?.Before ?? Cells)[2, VisibleHeight-3]!=0;
        int clearX, clearY;
        readonly Random random;
        // Experimental tuning. These values are not verified cartridge constants.
        internal static class Rules
        {
            internal const int SpawnColumn = 2, WaveLimit = 24;
            // CHN r4: clear points only. Keep the attack calculation independent.
            internal const int ScoreLimit=9999999;
            static readonly int[] ClearFactors={0,1,2,8,8,9,10,11,12,13,14,14,15,16,17,18};
            internal static int ClearPoints(int count,int chain)
            {
                if(count<3 || chain<1) return 0;
                int factor=ClearFactors[Math.Min(count,18)-3]+(chain>1 ? 15 : 0);
                return Math.Max(1,factor)*(chain<=3 ? 40 : 36+2*chain);
            }
            internal static int Total(int previous,int points) => Math.Min(ScoreLimit,previous+points);

            const int ExtraChain = 6, Simultaneous = 6, Bonus = 3;
            internal static int Attack(int count, int chain) =>
                (chain > 1 ? ExtraChain : 0) + (count >= Simultaneous ? Bonus + count - Simultaneous : 0);
        }

        readonly bool cancel, rise;
        int received;
        static readonly int[] Lanes = { 2, 3, 1, 4, 0, 5 };
        internal static readonly int[] Dx = {0, 1, 0, -1};
        internal static readonly int[] Dy = {1, 0, -1, 0};

        internal PrismDuel(int seed, bool cancel = false, bool rise = false)
        {
            random = new Random(seed);
            this.cancel = cancel;
            this.rise = rise;
            NextA = random.Next(1, 5);
            NextB = random.Next(1, 5);
            LaterA = random.Next(1, 5);
            LaterB = random.Next(1, 5);
            ThirdA = random.Next(1, 5);
            ThirdB = random.Next(1, 5);
            Spawn();
        }

        void Spawn()
        {
            slideTicks=turnTicks=blinkTicks=0;
            quickDrop=false;
            X = Rules.SpawnColumn;
            phase = Phase.Plan; elapsed = retries = halfStep = 0;
            gravity = GravityDelay;
            Y = Height - 2;
            // Only the pivot cell gates spawning. Movement still checks both cells.
            Lost = Cells[X, Y] != 0;
            if (Lost) return;
            Rotation = 0;
            A = NextA;
            B = NextB;
            NextA = LaterA;
            NextB = LaterB;
            LaterA = ThirdA;
            LaterB = ThirdB;
            ThirdA = random.Next(1, 5);
            ThirdB = random.Next(1, 5);
        }

        bool Free(int x, int y) =>
            x >= 0 && x < Width && y >= 0 && y < Height && Cells[x, y] == 0;

        bool Fits(int x, int y, int r) =>
            Free(x, y) && Free(x + Dx[r], y + Dy[r]);

        // Grid collision remains discrete. Only the displayed pair interpolates.
        const int SlideDuration=3, TurnDuration=4;
        int slideTicks,turnTicks,blinkTicks;
        float slideOffset,turnOffset;
        bool quickDrop;
        internal float DisplayX => X+slideOffset*slideTicks/SlideDuration;
        internal float DisplayTurn => Rotation+turnOffset*turnTicks/TurnDuration;
        internal int MovingFrame => blinkTicks>0 ? 3 : 0;
        internal void QuickDrop()
        {
            if (!Settling && !Lost) quickDrop=true;
        }

        internal bool Move(int dx, int dy, int turn)
        {
            int r = (Rotation + turn + 4) % 4;
            if (CurrentWave!=null || Lost || !Fits(X + dx, Y + dy, r)) return false;
            if(dx!=0)
            {
                slideOffset=DisplayX-(X+dx);
                slideTicks=SlideDuration;
                blinkTicks=5;
            }
            if(turn!=0)
            {
                // Keep the signed quarter turn across the 3 <-> 0 boundary.
                turnOffset=DisplayTurn-Rotation-turn;
                turnTicks=TurnDuration;
            }
            X += dx;
            Y += dy;
            Rotation = r;
            return true;
        }

        internal void Drop(PrismDuel opponent)
        {
            if (CurrentWave!=null || Lost || opponent.Lost) return;
            while (Move(0, -1, 0)) { }
            Cells[X, Y] = A;
            Cells[X + Dx[Rotation], Y + Dy[Rotation]] = B;
            landed[X,Y]=landed[X+Dx[Rotation],Y+Dy[Rotation]]=visualTick+1;
            Pairs++;
            int pressure = Resolve();
            int blocked = cancel ? Math.Min(pressure, Pending) : 0;
            int sent = Math.Min(pressure - blocked, 255 - opponent.Pending);
            opponent.Pending += sent;
            Pending -= blocked;
            if (sent > 0) AttackSent?.Invoke(clearX, clearY, sent);
            int waiting=Pending;
            ReceiveWave();
            if(Pending<waiting)
            {
                if(CurrentWave==null) AttackReceived?.Invoke();
                else hitAfterCascade=true;
            }
            if (!Lost) Spawn();
        }

        int incoming = -1, colorPhase;
        static readonly int[] OutsideIn = {0,5,1,4,2,3};
        static readonly int[] Alternating = {0,2,4,1,3,5};
        static readonly int[] Staggered = {5,2,4,1,3,0};
        static readonly int[] Bands = {1,2,4,3};
        static readonly int[] Shifted = {3,2,1,4};

        // The sender selects a pattern. Its cursor belongs to the receiving board.
        internal void SetIncoming(int pattern)
        {
            if (pattern < 0 || pattern >= 12) throw new ArgumentOutOfRangeException(nameof(pattern));
            incoming = pattern;
            colorPhase = 0;
        }

        // CPU opponents have a separate dispatch table. The partner defaults
        // to the first personality column until the host supplies that value.
        static readonly int[] CpuPatterns = {3,3,3,0,6,5,2,1,9,12,10};
        internal void SetCpuIncoming(int id, int personality = 0)
        {
            if (id < 0 || id >= CpuPatterns.Length || personality < 0 || personality > 4)
                throw new ArgumentOutOfRangeException();
            incoming = id >= 3 ? CpuPatterns[id] :
                personality < 2 ? 3 : personality == 2 ? 4 : id == 1 ? 8 : 7;
            colorPhase = 0;
        }

        int ColorAt(int x, int row)
        {
            switch (incoming)
            {
                case 0: case 6: return Bands[row & 3];
                case 1: return 1 + (x & 3);
                case 2: case 7: return 1 + ((x+3) & 3);
                case 3: return 1 + ((x+1) & 3);
                case 4: case 5: return 1 + ((x+2) & 3);
                case 8: return Shifted[(x+(row%3 == 1 ? 1 : 0)) & 3];
                case 9: return 1 + ((x+3-row) & 3);
                default: return 1 + (row & 1) + 2*(x & 1);
            }
        }

        void PushRow()
        {
            for (int x=0; x<Width; x++)
            {
                for (int y=Height-1; y>0; y--) { Cells[x,y]=Cells[x,y-1]; landed[x,y]=landed[x,y-1]; }
                landed[x,0]=0;
                Cells[x,0] = -ColorAt(x,colorPhase);
            }
            colorPhase = (colorPhase+1) & 3;
            Pending -= Width;
        }

        void Place(int x, int y, int row, ref int remaining)
        {
            if (remaining == 0 || y >= Height-1 || Cells[x,y] != 0) return;
            Cells[x,y] = -ColorAt(x,row);
            remaining--;
            Pending--;
        }

        void PatternWave()
        {
            int remaining = Math.Min(Pending,Rules.WaveLimit);
            if (incoming == 3 || incoming == 5 || incoming == 6)
            {
                while (remaining >= Width) { PushRow(); remaining -= Width; }
            }
            else if (incoming == 10 && remaining >= 12)
            {
                PushRow();
                remaining -= Width;
            }

            if (incoming == 0)
            {
                for (int x=0; x<Width; x++)
                {
                    heights[x]=0;
                    while (heights[x]<Height && Cells[x,heights[x]]!=0) heights[x]++;
                }
                for (int row=0; row<4 && remaining>0; row++)
                for (int x=0; x<Width; x++)
                    Place(x,heights[x]+row,row,ref remaining);
            }
            else if (incoming == 2 || incoming == 3 || incoming == 11 || incoming == 12)
            {
                for (int pair=0; pair<6 && remaining>0; pair+=2)
                for (int y=0; y<10 && remaining>0; y++)
                for (int i=0; i<2; i++)
                    Place(OutsideIn[pair+i],y,incoming == 12 ? y : colorPhase,ref remaining);
            }
            else if (incoming == 4 || incoming == 8)
            {
                int[] order = incoming == 4 ? Alternating : Staggered;
                foreach (int x in order)
                    for (int y=0; y<10 && remaining>0; y++)
                        Place(x,y,colorPhase,ref remaining);
            }
            else if (incoming == 7 || incoming == 9)
            {
                for (int y=0; y<10 && remaining>0; y++)
                for (int x=1; x<=4; x++)
                    Place(x,y,colorPhase,ref remaining);
            }

            // Fill gaps by absolute height. Leave the final buffer row clear.
            for (int y=0; y<Height-1 && remaining>0; y++)
            for (int x=0; x<Width; x++)
                Place(x,y,y,ref remaining);

        }

        void ReceiveWave()
        {
            if (Pending == 0) return;
            if (incoming >= 0) { PatternWave(); return; }
            int count = Math.Min(Pending, Rules.WaveLimit);
            // Rising attacks push whole rows. A partial row falls from above.
            while (rise && count >= Width)
            {
                // Rising rows discard cells pushed past the logical ceiling.
                for (int x = 0; x < Width; x++)
                {
                    for (int y = Height-1; y > 0; y--) { Cells[x,y] = Cells[x,y-1]; landed[x,y]=landed[x,y-1]; }
                    landed[x,0]=0;
                    Cells[x,0] = -(1 + (received / Width) % 4);
                }
                received += Width;
                Pending -= Width;
                count -= Width;
            }
            while (count-- > 0)
            {
                int lane = Lanes[received % Width];
                int y = 0;
                while (y < Height && Cells[lane,y] != 0) y++;
                if (y == Height) { Lost = true; return; }
                // Fixed diagonal stripes, independent of the falling pair sequence.
                Cells[lane,y] = -(1 + (lane + received / Width) % 4);
                received++;
                Pending--;
            }
        }

        internal int Resolve()
        {
            Chain = 0;
            int pressure = 0;
            var group = new List<int>();
            while (true)
            {
                for (int x = 0; x < Width; x++)
                {
                    int n = 0;
                    for (int y = 0; y < Height; y++)
                        if (Cells[x, y] != 0)
                        {
                            if (n!=y) landed[x,n]=visualTick+1;
                            Cells[x, n++] = Cells[x, y];
                        }
                    while (n < Height) { landed[x,n]=0; Cells[x, n++] = 0; }
                }
                var seen = new bool[Width, Height];
                var remove = new bool[Width, Height];
                int total = 0;
                for (int x = 0; x < Width; x++)
                for (int y = 0; y < Height; y++)
                {
                    int color = Cells[x, y];
                    if (color <= 0 || seen[x, y]) continue;
                    group.Clear();
                    group.Add(x + Width * y);
                    seen[x, y] = true;
                    for (int i = 0; i < group.Count; i++)
                    for (int d = 0; d < 4; d++)
                    {
                        int u = group[i] % Width + Dx[d], v = group[i] / Width + Dy[d];
                        if (u < 0 || u >= Width || v < 0 || v >= Height ||
                            seen[u, v] || Cells[u, v] != color) continue;
                        seen[u, v] = true;
                        group.Add(u + Width * v);
                    }
                    if (group.Count < 3) continue;
                    if (Chain == 0 && total == 0) { clearX = x; clearY = y; }
                    total += group.Count;
                    foreach (int id in group) remove[id % Width, id / Width] = true;
                }
                if (total == 0) return pressure;
                Chain++;
                MaxChain=Math.Max(MaxChain,Chain);
                Cleared+=total;
                Score=Rules.Total(Score,Rules.ClearPoints(total,Chain));
                if (AnimateClears) waves.Enqueue(new Wave(Cells,remove,Chain,landed));
                pressure += Rules.Attack(total, Chain);
                for (int x = 0; x < Width; x++)
                for (int y = 0; y < Height; y++)
                {
                    if (!remove[x, y]) continue;
                    Cells[x, y] = 0;
                    for (int d = 0; d < 4; d++)
                    {
                        int u = x + Dx[d], v = y + Dy[d];
                        if (u >= 0 && u < Width && v >= 0 && v < Height && Cells[u, v] < 0)
                            Cells[u, v] = -Cells[u, v];
                    }
                }
            }
        }

        // Search reachable horizontal placements and rotations, one input per tick.
        // Columns: switch occupancy, pivot height, plan, rotate, move, soft drop.
        static readonly int[,] Profiles = {
            { 52, 9, 45, 60, 1, 99 },
            { 50, 8, 20, 15, 1, 65 },
            { 46, 8, 18, 14, 1, 65 },
            { 45, 8, 16, 13, 1, 60 },
            { 44, 8, 14, 12, 1, 45 },
            { 43, 7, 12, 11, 1, 40 },
            { 42, 7,  8, 10, 1, 25 },
            { 39, 7,  5,  9, 1, 20 },
            { 18, 6,  4,  8, 1, 20 },
            { 10, 6,  4,  6, 1, 10 },
            { 10, 6,  3,  4, 1,  8 },
            { 10, 6,  3,  2, 1,  6 },
            { 10, 5,  2,  2, 1,  4 },
            { 10, 5,  2,  1, 1,  3 },
            { 10, 5,  1,  1, 1,  2 },
            { 10, 4,  1,  1, 1,  1 },
        };
        static readonly int[,] Courses = { {0,1,2,3,4,14,15}, {2,5,9,10,12,14,15} };
        internal static int LevelFor(int stage, bool hard, bool bonus)
        {
            if (stage < 1 || stage > 7) throw new ArgumentOutOfRangeException(nameof(stage));
            return Courses[hard ? 1 : 0, stage-1] + (stage == 5 && bonus ? 1 : 0);
        }

        enum Phase { Plan, Rotate, Slide, Fall }
        Phase phase;
        int elapsed, retries, halfStep, matchTime, target, angle;
        int stageNumber = 1;
        bool courseB;
        internal int Level { get; private set; }
        internal void SetLevel(int level)
        {
            if (level < 0 || level >= Profiles.GetLength(0)) throw new ArgumentOutOfRangeException(nameof(level));
            Level = level;
        }
        internal void SetStage(int stage, bool hard, bool bonus)
        {
            SetLevel(LevelFor(stage, hard, bonus));
            stageNumber = stage;
            courseB = hard;
            gravity = GravityDelay;
        }

        readonly int[] heights = new int[Width];
        readonly bool[,] visited = new bool[Width, Height];
        int TopBall(int x) => heights[x] == 0 ? 0 : Cells[x, heights[x]-1];
        bool Allowed(int x) => x >= 0 && x < Width &&
            heights[x] <= (x == Rules.SpawnColumn ? Profiles[Level,1] : 11);

        void Aim(int x, int rotation)
        {
            target = x;
            angle = rotation;
        }

        // Try exact top colors first, then include dormant balls of the same color.
        bool Horizontal(bool dormant)
        {
            for (int pass = 0; pass < 4; pass++)
            {
                if (dormant && pass == 2)
                    for (int x = 0; x < Width-1; x++)
                        if (heights[x] == 0 && heights[x+1] == 0) { Aim(x,1); return true; }
                for (int x = 0; x < Width; x++)
                {
                    if (!Allowed(x)) continue;
                    int c = dormant ? Math.Abs(TopBall(x)) : TopBall(x);
                    bool reverse = c == B;
                    if (c != A && !reverse) continue;
                    if ((pass == 0 || pass == 2) && reverse || pass == 3 && !reverse) continue;
                    for (int i = 0; i < 2; i++)
                    {
                        int y = x + ((i == 0) == (pass < 2) ? -1 : 1);
                        if (!Allowed(y)) continue;
                        int adjacent = dormant ? Math.Abs(TopBall(y)) : TopBall(y);
                        if (pass == 0 && adjacent != B || pass == 1 && adjacent != 0) continue;
                        int pivot = reverse ? y : x;
                        Aim(pivot, pivot < (reverse ? x : y) ? 1 : 3);
                        return true;
                    }
                }
            }
            return false;
        }

        void Build()
        {
            if (A == B)
            {
                for (int pass = 0; pass < 3; pass++)
                for (int x = 0; x < Width; x++)
                    if (Allowed(x) && (pass == 0 ? Math.Abs(TopBall(x)) == A : pass == 2 || heights[x] == 0))
                    { Aim(x,0); return; }
            }
            else
            {
                if (Horizontal(false) || Horizontal(true)) return;
                for (int x = Width-1; x > 0; x--)
                    if (Allowed(x)) { Aim(x,0); return; }
            }
            Aim(Width-1, A != B && Math.Abs(TopBall(Width-1)) == B ? 2 : 0);
        }

        int Connected(int x, int y, int color)
        {
            int count = 0;
            for (int d = 0; d < 4; d++)
            {
                int u = x + Dx[d], v = y + Dy[d];
                if (u < 0 || u >= Width || v < 0 || v >= Height ||
                    visited[u,v] || Cells[u,v] != color) continue;
                visited[u,v] = true;
                count += 1 + Connected(u,v,color);
            }
            return count;
        }

        int Best(int color, int offset, out int column)
        {
            column = 0;
            int best = -1;
            for (int x = 0; x < Width; x++)
            {
                int y = heights[x] + offset;
                if (y >= Height) continue;
                Array.Clear(visited,0,visited.Length);
                int score = Connected(x,y,color);
                // Keep the leftmost equal score. Original sort stability is unknown.
                if (score > best) { best = score; column = x; }
            }
            return best;
        }

        void Connect()
        {
            int a = Best(A,0,out int left), b = Best(B,0,out int right);
            if (Math.Max(a,b) < 2)
            {
                if (Best(A,1,out int upper) > 2) { Aim(upper,2); return; }
                if (Best(B,1,out upper) > 2) { Aim(upper,0); return; }
                if (A == B)
                    for (int x = 0; x < Width; x++)
                    {
                        int y = heights[x];
                        if (y + 1 >= Height) continue;
                        Array.Clear(visited,0,visited.Length);
                        if (Connected(x,y,A) + Connected(x,y+1,A) > 0) { Aim(x,0); return; }
                    }
                if (Math.Max(a,b) < 1) { Build(); return; }
            }
            if (Math.Abs(left-right) == 1) Aim(left,left < right ? 1 : 3);
            else if (a >= b) Aim(left,0);
            else Aim(right,2);
        }

        void Advance()
        {
            phase++;
            elapsed = retries = 0;
        }

        void Slide()
        {
            if (target != X) Move(Math.Sign(target-X),0,0);
        }

        // Ordinary course, row 17 of each stage block. Each tick consumes two units.
        static readonly int[,] Delays = { {25,25,21,21,21,17,17}, {15,13,11,9,7,5,4} };
        int GravityDelay => Delays[courseB ? 1 : 0,stageNumber-1];
        int gravity, settle;
        internal bool Settling => settle > 0 || CurrentWave!=null;
        internal bool HalfRow => halfStep != 0 && Fits(X,Y-1,Rotation);
        internal int GameSeconds => matchTime / 60;
        internal const int TickRate = 60;
        // Includes contact, rebound and next pair entry. Estimated from stage 1 footage.
        const int CpuEntryTicks = 22;

        internal void Think(PrismDuel other) => Tick(other,true);

        internal void Tick(PrismDuel other, bool cpu)
        {
            if (Lost || other.Lost) return;
            visualTick++;
            if(slideTicks>0) slideTicks--;
            if(turnTicks>0) turnTicks--;
            if(blinkTicks>0) blinkTicks--;
            matchTime += 2;
            if (CurrentWave!=null)
            {
                if (settle>0) settle--;
                AdvanceWave();
                return;
            }
            if (settle > 0) { settle--; return; }
            bool fast = cpu && phase == Phase.Fall && elapsed + 2 >= Profiles[Level,5];
            if (cpu) Decide();
            gravity -= 2;
            if (!quickDrop && !fast && gravity > 0) return;
            gravity = GravityDelay;
            if (!fast && halfStep == 0 && Fits(X,Y-1,Rotation))
            {
                halfStep = 1;
                return;
            }
            if (!fast) halfStep = 0;
            if (!Move(0,-1,0))
            {
                Drop(other);
                if (cpu) settle = CpuEntryTicks;
            }
        }

        void Decide()
        {
            elapsed += 2;
            bool danger = Cells[Rules.SpawnColumn,10] != 0;
            bool input = (matchTime & 7) != 0;
            switch (phase)
            {
                case Phase.Plan:
                    if (elapsed < Profiles[Level,2] && !(courseB && danger) && matchTime <= 3600) return;
                    int total = 0;
                    for (int x = 0; x < Width; x++)
                    {
                        int h = 0;
                        while (h < Height && Cells[x,h] != 0) h++;
                        total += heights[x] = h;
                    }
                    if (danger || total >= Profiles[Level,0]) Connect();
                    else Build();
                    Advance();
                    break;
                case Phase.Rotate:
                    if (!danger && elapsed < Profiles[Level,3]) return;
                    if (!input) return;
                    if (stageNumber >= 3) Slide();
                    if (Rotation == angle || retries++ > 20) Advance();
                    else Move(0,0,(angle-Rotation+4)%4 == 3 ? -1 : 1);
                    break;
                case Phase.Slide:
                    if (!danger && elapsed < Profiles[Level,4]) return;
                    if (elapsed > 29 || (input && X == target)) Advance();
                    else if (input) Slide();
                    break;
                case Phase.Fall:
                    break;
            }
        }
    }
}
