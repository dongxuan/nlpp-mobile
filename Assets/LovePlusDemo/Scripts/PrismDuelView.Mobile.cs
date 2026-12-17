using UnityEngine;

namespace LovePlus.Demo.Experiments
{
    public sealed partial class PrismDuelView
    {
        internal bool RequestPack;
        internal bool AtStart => page==Page.Instructions;
        Font mobileFont;
        int dx,dy;
        bool quit;
        const float Height=240*Unit, Rail=150;
        static readonly Rect Left=new Rect(-470,0,66,70), Right=new Rect(-400,0,66,70),
            Down=new Rect(-436,76,68,68), Up=new Rect(-436,-76,68,68),
            A=new Rect(395,-26,76,78), B=new Rect(338,64,76,78);

        internal void OpenMobile(PrismMobileArt source,Font font)
        {
            mobileFont=font;
            Populate(source.LoadTexture,source.LoadLayout,source.AllowFallback);
            if(!source.AllowFallback && (!layouts.ContainsKey(12) || !layouts.ContainsKey(19) || !layouts.ContainsKey(25) || !layouts.ContainsKey(32) || !HasEnding || !HasGroup(114000,0,3) || !layouts.ContainsKey(17) || !layouts.ContainsKey(18)))
                throw new System.IO.InvalidDataException("Missing duel layouts");
            Enter(Page.Instructions);
        }

        internal static Rect Safe(float w,float h,Rect area)
        {
            float x=Mathf.Max(area.xMin,w-area.xMax);
            float y=Mathf.Max(area.yMin,h-area.yMax);
            return new Rect(x,y,w-2*x,h-2*y);
        }
        static float Scale(Rect safe) => Mathf.Min(safe.width/(656+2*Rail),safe.height/480);
        bool Playing => page==Page.Duel && !Finished && !paused && !Opening;

        internal void Touch()
        {
            if(!Playing || player.Settling) return;
            var safe=Safe(Screen.width,Screen.height,Screen.safeArea);
            if(Scale(safe)<=0) return;
            if(Input.touchCount==0 && Input.GetMouseButtonDown(0)) Press(Input.mousePosition,safe);
            for(int i=0;i<Input.touchCount;i++)
            {
                var t=Input.GetTouch(i);
                if(t.phase==TouchPhase.Began) Press(t.position,safe);
            }
        }

        void Press(Vector2 point,Rect safe)
        {
            if(player.Settling) return;
            point.y=Screen.height-point.y;
            point=(point-safe.center)/Scale(safe);
            int x=player.X,r=player.Rotation;
            if(Left.Contains(point)) player.Move(-1,0,0);
            else if(Right.Contains(point)) player.Move(1,0,0);
            else if(A.Contains(point)) player.Move(0,0,1);
            else if(B.Contains(point)) player.Move(0,0,-1);
            else if(Down.Contains(point)) player.QuickDrop();
            if(x!=player.X) Sound?.Cue(2);
            if(r!=player.Rotation) Sound?.Cue(3);
        }

        internal void Suspend()
        {
            if(page==Page.Duel && !Finished && !paused) { quit=false; Toggle(); }
        }

        internal bool Back()
        {
            Sound?.Cue(5);
            if(page==Page.Instructions) return true;
            dx=dy=0;
            if(page!=Page.Duel) Enter(page-1);
            else if(Finished) return true;
            else if(paused) Toggle();
            else Suspend();
            return false;
        }

        bool Advance()
        {
            if(page!=Page.Duel) Confirm();
            else if(Finished)
            {
                if(resultAge<ResultDelay) resultAge=ResultDelay;
                else if(CanAdvance) { stage++; StartRound(true); BeginOpening(false); }
                else if(resultAge<ResultDelay+9.45) resultAge=ResultDelay+10.3;
                else if(resultAge<ResultDelay+15.5) resultAge=ResultDelay+16.5;
                else Enter(Page.Character);
            }
            else if(paused)
            {
                if(quit) return true;
                Toggle();
            }
            return false;
        }

        static readonly Color KeyShadow=new Color(.02f,.15f,.34f);
        static readonly Color KeyBlue=new Color(.03f,.48f,.90f);
        static readonly Color KeySky=new Color(.27f,.80f,1f);
        static readonly Color KeyGold=new Color(1f,.61f,.12f);
        static void Round(Rect r,Color color,float radius)
        {
            GUI.DrawTexture(r,Texture2D.whiteTexture,ScaleMode.StretchToFill,true,0,color,0,radius);
        }

        bool Held(Rect r)
        {
            var safe=Safe(Screen.width,Screen.height,Screen.safeArea);
            for(int i=0;i<Input.touchCount;i++)
            {
                var t=Input.GetTouch(i);
                if(t.phase==TouchPhase.Ended || t.phase==TouchPhase.Canceled) continue;
                var p=t.position;
                p.y=Screen.height-p.y;
                if(r.Contains((p-safe.center)/Scale(safe))) return true;
            }
            return Input.touchCount==0 && Input.GetMouseButton(0) && r.Contains(Event.current.mousePosition);
        }

        bool KeyCap(Rect hit,string label)
        {
            if(Event.current.type==EventType.Repaint)
            {
                bool down=Held(hit);
                bool round=hit==A || hit==B;
                float height=round ? hit.width-6 : hit.height-7;
                float radius=round ? height/2 : Mathf.Min(19,height/2);
                var r=new Rect(hit.x+2,hit.y+(down?5:0),hit.width-4,height);
                if(!down) Round(new Rect(r.x,r.y+5,r.width,r.height),KeyShadow,radius);
                Round(r,Color.white,radius);
                r=Zoom(r,.94f);
                Round(r,round?KeyGold:KeyBlue,radius*.94f);
                r=Zoom(r,round?.89f:.92f);
                Round(r,round?(down?new Color(1,.87f,.58f):Color.white):(down?KeyBlue:KeySky),radius*.84f);
                if(!round && !down)
                    Round(new Rect(r.x,r.y+r.height*.21f,r.width,r.height*.79f),new Color(.06f,.58f,.95f),radius*.68f);
                bool rotation=label=="A" || label=="B";
                int size=rotation?32:label.Length==1?27:label.Length>=4?16:18;
                if(rotation) r.y-=6;
                var textColor=round?KeyShadow:Color.white;
                if(!round) Text(new Rect(r.x,r.y+2,r.width,r.height),label,KeyBlue,size);
                Text(r,label,textColor,size);
                if(rotation) Text(new Rect(r.x,r.center.y+15,r.width,16),label=="A"?"右转":"左转",KeyBlue,12);
            }
            return Hit(hit);
        }

        internal bool DrawMobile(Rect safe)
        {
            if(caption==null)
            {
                caption=new GUIStyle(GUI.skin.label){font=mobileFont,alignment=TextAnchor.MiddleCenter};
                heading=new GUIStyle(caption);
                buttonText=new GUIStyle(caption){fontSize=19};
            }
            float scale=Scale(safe);
            var root=Matrix4x4.TRS(safe.center,Quaternion.identity,new Vector3(scale,scale,1));
            GUI.matrix=root;
            if(AtStart && KeyCap(new Rect(339,-180,124,54),"备用资源"))
                RequestPack=true;
            int previousCursor=cursor, previousPattern=pattern;
            bool previousCourse=courseB;
            var before=page;
            bool ok=false,back=false;
            bool menu=page!=Page.Duel;
            if(KeyCap(new Rect(-463,-180,122,54),"退出")) return true;
            if(menu || Finished || paused)
            {
                if((menu && page>=Page.Character) || (!menu && paused))
                {
                    if(KeyCap(Left,"←")) dx=-1;
                    if(KeyCap(Right,"→")) dx=1;
                }
                if(page==Page.Character || (!menu && paused))
                {
                    if(KeyCap(Up,"↑")) dy=-1;
                    if(KeyCap(Down,"↓")) dy=1;
                }
                if(page==Page.Character && KeyCap(new Rect(339,-180,124,54),"切换阵容")) extra=!extra;
                ok=KeyCap(A,menu?"A 确定":paused?"确定":CanAdvance?"下一关":resultAge>=ResultDelay+15.5?"选人":"继续");
                back=KeyCap(B,"B 返回");
            }
            else
            {
                if(KeyCap(new Rect(339,-180,124,54),"暂停")) Suspend();
                KeyCap(Left,"←");
                KeyCap(Right,"→");
                KeyCap(Down,"快落");
                KeyCap(A,"A");
                KeyCap(B,"B");
            }

            if(menu || openingTime<.44f)
            {
                float w=page==Page.Instructions?320:400;
                GUI.matrix=root*Matrix4x4.Scale(new Vector3(Unit,Unit,1));
                GUI.BeginGroup(new Rect(-w/2,-120,w,240));
                if(page<=Page.Title) { Intro(); ok|=Hit(new Rect(0,0,w,240)); }
                else
                {
                    Tile(119118,32);
                    if(page==Page.Character) CharacterGrid(dx,dy);
                    else if(page==Page.Pattern) Patterns(dx);
                    else RouteMap(dx,menu);
                    SelectionFooter();
                    if(menu) ok|=Hit(new Rect(202,219,198,21));
                    else Wipe(400,240);
                }
                GUI.EndGroup();
                dx=dy=0;
            }
            else
            {
                bool ending=Finished && resultAge>=ResultDelay;
                GUI.matrix=root;
                GUI.BeginGroup(new Rect(-328,ending?-Height/2:-240,656,ending?Height:480));
                if(ending)
                {
                    GUI.BeginGroup(new Rect(0,-43.2f,656,480));
                    DrawEnding((float)(resultAge-ResultDelay));
                    GUI.EndGroup();
                }
                else
                {
                    Sprite(115045,new Rect(0,0,328,480),0,0,128,256);
                    Sprite(115046,new Rect(328,0,328,480),0,0,128,256);
                    Fill(new Rect(0,0,656,480),new Color(1,1,1,.62f));
                    float slide=Mathf.SmoothStep(226,0,(openingTime-2.21f)/.32f);
                    DrawBoard(player,8-slide,true);
                    DrawBoard(rival,438+slide,false);
                    DrawPanel(8);
                    DrawShots(8);
                    if(Opening) DrawOpening(openingTime);
                    Wipe(656,480);
                }
                GUI.EndGroup();
            }
            if(!menu && paused)
            {
                GUI.matrix=root*Matrix4x4.Scale(new Vector3(Unit,Unit,1));
                Fill(new Rect(-200,-120,400,240),new Color(0,0,0,.55f));
                if(dy!=0 || dx!=0) quit=!quit;
                dx=dy=0;
                if(layouts.ContainsKey(17) && layouts.ContainsKey(18))
                {
                    DrawLayout(17,0,0,0,0,1);
                    DrawLayout(18,0,(float)(Now*60%60),0,quit?32:0,1);
                }
                else
                {
                    Text(new Rect(-80,-16,160,32),"继续游戏",quit?Color.white:Color.yellow,18);
                    Text(new Rect(-80,16,160,35),"退出对战",quit?Color.yellow:Color.white,18);
                }
                if(Hit(new Rect(-80,-16,160,32))) { quit=false; ok=true; }
                if(Hit(new Rect(-80,16,160,35))) return true;
            }
            if(before!=page) return false;
            if(previousCursor!=cursor || previousPattern!=pattern || previousCourse!=courseB) Sound?.Cue(3);
            if(back) return Back();
            return ok && Advance();
        }
    }
}
