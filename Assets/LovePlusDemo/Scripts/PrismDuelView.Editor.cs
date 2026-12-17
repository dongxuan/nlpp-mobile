#if UNITY_EDITOR
using System.Collections.Generic;
using System.IO;
using System;
using UnityEditor;
using UnityEngine;

namespace LovePlus.Demo.Experiments
{
    public sealed partial class PrismDuelView
    {

        void SelectPage()
        {
            if (art.Count==0)
            {
                Text(new Rect(0,position.height/2-65,position.width,40),"落珠对战需要本地 ROM 图片预览",Color.white,18);
                if (Button(new Rect(position.width/2-170,position.height/2,340,44),"选择「01_对战方块」目录",Blue))
                {
                    string dir=EditorUtility.OpenFolderPanel("选择本地图片目录","","");
                    if (dir.Length>0) { EditorPrefs.SetString(ArtKey,dir); LoadArt(); }
                }
                return;
            }
            var e=Event.current;
            var key=e.type==EventType.KeyDown ? e.keyCode : KeyCode.None;
            int dx=key==KeyCode.LeftArrow ? -1 : key==KeyCode.RightArrow ? 1 : 0;
            int dy=key==KeyCode.UpArrow ? -1 : key==KeyCode.DownArrow ? 1 : 0;
            bool ok=key==KeyCode.Return || key==KeyCode.Space || key==KeyCode.A;
            bool back=key==KeyCode.Escape || key==KeyCode.B;
            if (key==KeyCode.Tab && page==Page.Character) extra=!extra;
            if (dx!=0 || dy!=0 || ok || back || key==KeyCode.Tab) { e.Use(); Repaint(); }
            var before=page;
            float width=page==Page.Instructions ? 320 : 400;
            float scale=Mathf.Min(position.width/width,(position.height-36)/240);
            var matrix=GUI.matrix;
            GUI.matrix=matrix*Matrix4x4.TRS(new Vector3((position.width-width*scale)/2,
                (position.height-36-240*scale)/2,0),Quaternion.identity,new Vector3(scale,scale,1));
            GUI.BeginGroup(new Rect(0,0,width,240));
            if (page<=Page.Title)
            {
                Intro();
                ok |= Hit(new Rect(0,0,width,240));
            }
            else
            {
                Tile(119118,32);
                if (page==Page.Character) CharacterGrid(dx,dy);
                else if (page==Page.Pattern) Patterns(dx);
                else RouteMap(dx);
                SelectionFooter();
                ok |= Hit(new Rect(202,219,198,21));
                if (Hit(new Rect(0,219,198,21)))
                {
                    if (page==Page.Character) cursor=(cursor+1)%8;
                    else if (page==Page.Pattern) pattern=(pattern+1)%12;
                    else courseB=!courseB;
                }
            }
            GUI.EndGroup();
            GUI.matrix=matrix;
            if (before!=page) return;
            float bottom=position.height-33;
            if (page>Page.Character && Button(new Rect(8,bottom,86,30),"返回",Ink)) back=true;
            if (page==Page.Character && Button(new Rect(8,bottom,128,30),extra ? "原版阵容" : "其他角色",Blue))
                extra=!extra;
            Text(new Rect(0,bottom,position.width+(page==Page.Character ? 40 : 0),30),page<=Page.Title ? "点击画面继续" :
                "方向键选择    A 确定    B 返回",Color.white,14);
            if (page>=Page.Character && Button(new Rect(position.width-94,bottom,86,30),"确定",Blue)) ok=true;
            if (back && page>Page.Orientation) Enter(page-1);
            else if (ok) Confirm();
        }

        EditorWindow host;
        Rect position => host.position;
        public void Attach(EditorWindow window)
        {
            host=window;
            repaint=window.Repaint;
            resize=size=>window.minSize=size;
            editorTime=()=>EditorApplication.timeSinceStartup;
            editorFocused=()=>EditorWindow.focusedWindow==window;
            LoadArt();
            Enter(Page.Instructions);
        }
        byte[] EditorLayout(string dir,int group,string name)
        {
            string file="0001_L2RG_"+name+".l2rg";
            string sub=group.ToString("D5");
            string path=Path.Combine(dir,sub,file);
            if(!File.Exists(path))
            {
                var folder=new DirectoryInfo(dir);
                var preview=folder.Parent?.Parent?.Parent;
                if(preview?.Name!="05_图片预览" || preview.Parent==null) return null;
                path=Path.Combine(preview.Parent.FullName,folder.Parent.Parent.Name,
                    folder.Parent.Name,folder.Name,sub,file);
            }
            if(!File.Exists(path)) return null;
            byte[] bytes;
            try
            {
                if(new FileInfo(path).Length>16*1024*1024) throw new InvalidDataException("布局文件过大");
                bytes=File.ReadAllBytes(path);
            }
            catch(Exception ex) when (ex is IOException || ex is UnauthorizedAccessException || ex is InvalidDataException)
            {
                Debug.LogWarning("跳过对战布局 "+ex.Message);
                return null;
            }
            return bytes;
        }
        void LoadArt()
        {
            Dispose();
            string dir = EditorPrefs.GetString(ArtKey, "");
            string hint = Path.Combine(Application.dataPath, "../Builds/tmp/PrismDuel/art-path.txt");
            if (!Directory.Exists(dir) && File.Exists(hint)) dir = File.ReadAllText(hint).Trim();
            if (!Directory.Exists(dir)) return;
            try
            {
                string common=Path.Combine(Path.GetDirectoryName(dir.TrimEnd(Path.DirectorySeparatorChar)),"00_周边与共用候选");

                Populate((group,id)=>EditorTexture(group==94?common:dir,group,id),
                    (group,name)=>EditorLayout(dir,group,name));
                EditorPrefs.SetString(ArtKey, dir);
            }
            catch (System.Exception ex)
            {
                Dispose();
                EditorPrefs.DeleteKey(ArtKey);
                Debug.LogWarning("落珠对战素材未载入 " + ex.Message);
            }
        }

        Texture2D EditorTexture(string dir, int group, int id)
        {
            string path = Path.Combine(dir, group.ToString("D5"),
                $"{id+2:D4}_L2MG_{id:D3}.l2mgtex.png");
            byte[] bytes = File.ReadAllBytes(path);
            var tex = new Texture2D(2,2,TextureFormat.RGBA32,false) {
                hideFlags = HideFlags.HideAndDontSave, wrapMode = TextureWrapMode.Clamp,
                filterMode = FilterMode.Bilinear
            };

            bool ring=group==94 && id==4;
            if (!tex.LoadImage(bytes,!ring))
            {
                Release(tex);
                throw new InvalidDataException(Path.GetFileName(path));
            }
            return tex;
        }
        void DrawStageControls(float x)
        {
            using (new EditorGUI.DisabledScope(started))
            {
                if (Button(new Rect(x,658,90,35),"上一关",Ink))
                {
                    stage = stage == 1 ? 7 : stage-1;
                    ApplyStage();
                }
                if (Button(new Rect(x+98,658,208,35),$"第 {stage} 关   ·   {(courseB ? "上级" : "初级")}",Blue))
                {
                    courseB = !courseB;
                    ApplyStage();
                }
                if (Button(new Rect(x+314,658,90,35),"下一关",Ink))
                {
                    stage = stage % 7 + 1;
                    ApplyStage();
                }
            }
            if (stage == 5 && !started)
            {
                if (Button(new Rect(x+412,658,228,35),fifthBonus ? "第 5 关加档 · 开" : "第 5 关加档 · 关",Ink))
                {
                    fifthBonus = !fifthBonus;
                    ApplyStage();
                }
            }
            else Text(new Rect(x+412,658,228,35),$"电脑  ·  {rival.Level} 档",Ink);
        }

        public void DrawEditor()
        {
            if (Event.current.type==EventType.KeyUp && Event.current.keyCode==KeyCode.DownArrow) downHeld=false;
            if (caption == null)
            {
                caption = new GUIStyle(EditorStyles.boldLabel) { alignment=TextAnchor.MiddleCenter };
                heading = new GUIStyle(caption);
                buttonText = new GUIStyle(caption) { fontSize=15 };
            }
            if (page!=Page.Duel)
            {
                EditorGUI.DrawRect(new Rect(0,0,position.width,position.height),new Color(.075f,.095f,.15f));
                SelectPage();
                return;
            }
            if (openingTime<.44f)
            {
                var saved=GUI.matrix;
                float scale=Mathf.Min(position.width/400,(position.height-36)/240);
                GUI.matrix=saved*Matrix4x4.TRS(new Vector3((position.width-400*scale)/2,
                    (position.height-36-240*scale)/2,0),Quaternion.identity,new Vector3(scale,scale,1));
                GUI.BeginGroup(new Rect(0,0,400,240));
                Tile(119118,32);
                RouteMap(0,false);
                SelectionFooter();
                GUI.EndGroup();
                GUI.matrix=saved;
                Wipe(position.width,position.height);
                return;
            }
            EditorGUI.DrawRect(new Rect(0,0,position.width,position.height),new Color(1,.97f,.91f));
            GUI.BeginGroup(new Rect((position.width-656)/2,(position.height-696)/2,656,696));

            const float x = 8;
            Sprite(115045,new Rect(0,0,328,480),0,0,128,256);
            Sprite(115046,new Rect(328,0,328,480),0,0,128,256);
            EditorGUI.DrawRect(new Rect(0,0,656,480),new Color(1,1,1,.62f));
            GUI.BeginGroup(new Rect(0,0,656,480));
            float slide=Mathf.SmoothStep(226,0,(openingTime-2.21f)/.32f);
            DrawBoard(player,x-slide,true);
            DrawBoard(rival,x+430+slide,false);
            DrawPanel(x);
            DrawShots(x);
            if (Opening) DrawOpening(openingTime);
            if (Finished && resultAge>=ResultDelay)
            {
                if(HasEnding) DrawEnding((float)(resultAge-ResultDelay));
                else Text(new Rect(190,390,276,60),$"SCORE   {PlayerTotal:D7}",Ink,21);
            }
            GUI.EndGroup();
            if(Finished && HasEnding && !CanAdvance && resultAge<ResultDelay+19)
            {
                if(Button(new Rect(x+130,482,380,30),"继续  ▶",Blue))
                {
                    if(resultAge<ResultDelay) resultAge=ResultDelay;
                    else if(resultAge<ResultDelay+9.45) resultAge=ResultDelay+9.45+.85;
                    else resultAge=ResultDelay+20;
                }
            }
            else if (art.Count == 0)
            {
                if (Button(new Rect(x+110,482,420,30),"选择本地图片预览中的「01_对战方块」目录",Ink))
                {
                    string path = EditorUtility.OpenFolderPanel("对战方块 PNG 目录","","");
                    if (path.Length > 0) { EditorPrefs.SetString(ArtKey,path); LoadArt(); }
                }
            }
            else if(!Finished)
            {
                Text(new Rect(x,480,478,32),"三消变大  ·  二连或同消六颗可攻击",Ink);
                if (Button(new Rect(x+486,482,154,30),$"试玩速度 {speedPercent}%",Blue))
                    speedPercent=speedPercent==100 ? 75 : speedPercent==75 ? 50 : 100;
            }
            using (new EditorGUI.DisabledScope(paused || Opening || player.Settling || Finished))
            {
                var e = Event.current;
                var key = !paused && !Opening && !player.Settling && !Finished && e.type == EventType.KeyDown ? e.keyCode : KeyCode.None;
                if (Button(new Rect(x,516,120,40),"← 左移",Blue) || key==KeyCode.LeftArrow) player.Move(-1,0,0);
                if (Button(new Rect(x+130,516,120,40),"右移 →",Blue) || key==KeyCode.RightArrow) player.Move(1,0,0);
                if (Button(new Rect(x+260,516,120,40),"Z 左转",Ink) || key==KeyCode.Z) player.Move(0,0,-1);
                if (Button(new Rect(x+390,516,120,40),"X 右转 ↑",Ink) || key==KeyCode.UpArrow || key==KeyCode.X) player.Move(0,0,1);
                if (Button(new Rect(x+520,516,120,40),"↓ 快落",Pink) || (key==KeyCode.DownArrow && !downHeld)) player.QuickDrop();
                if(key==KeyCode.DownArrow) downHeld=true;
                if (key==KeyCode.Z || key==KeyCode.X || key==KeyCode.LeftArrow || key==KeyCode.RightArrow ||
                    key==KeyCode.UpArrow || key==KeyCode.DownArrow) { e.Use(); Repaint(); }
            }
            if (!Finished && Button(new Rect(x,566,315,42),paused ? "开始 / 继续" : "暂停",Blue))
            {
                if (!started) BeginOpening(false);
                else Toggle();
            }
            bool next = Finished && rival.Lost && !player.Lost && stage < 7;
            if (next && Button(new Rect(x,566,315,42),"下一关",Blue))
            {
                stage++;
                StartRound(true);
            }
            if (Button(new Rect(x+325,566,315,42),"重新开局",Pink)) StartRound();
            using (new EditorGUI.DisabledScope(started))
            {
                if (Button(new Rect(x,616,315,32),cancelAttacks ? "攻击抵消 · 开" : "攻击抵消 · 关",Ink))
                {
                    cancelAttacks = !cancelAttacks;
                    StartRound();
                }
            }
            if (Button(new Rect(x+325,616,315,32),"重新选人",Ink))
            {
                Enter(Page.Character);
            }
            DrawStageControls(x);
            GUI.EndGroup();
            Wipe(position.width,position.height);
        }
    }
}
#endif
