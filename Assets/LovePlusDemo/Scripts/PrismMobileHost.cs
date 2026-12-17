using System;
using System.IO;
using LovePlus.Scenario;
using UnityEngine;
using UnityEngine.EventSystems;

namespace LovePlus.Demo.Experiments
{
    public sealed class PrismMobileHost : MonoBehaviour
    {
        Canvas owner;
        UnityScenarioAudioSink homeAudio;
        bool previousMusicMute;
        EventSystem events;
        ScreenOrientation previous;
        PrismDuelView view;
        Font font;
        PrismAudio sound;
        string message;
        bool closed;
        AndroidJavaClass picker;
        string FileName => Path.Combine(Application.persistentDataPath,"PrismDuel.zip");

        internal void Open(Canvas canvas, Font uiFont, UnityScenarioAudioSink audio, Vector3 volumes)
        {
            font=uiFont;
            if(audio)
            {
                previousMusicMute=audio.IsModeMuted(ScenarioAudioBus.BackgroundMusic);
                audio.SetModeMuted(ScenarioAudioBus.BackgroundMusic,true);
                homeAudio=audio;
            }
            sound=new PrismAudio(gameObject,FileName,volumes);
            owner=canvas.enabled ? canvas : null;
            if(owner) owner.enabled=false;
            events=EventSystem.current;
            if(events) events.enabled=false;
            previous=Screen.orientation;
            if(Application.isMobilePlatform) Screen.orientation=ScreenOrientation.LandscapeLeft;
            Load(FileName);
        }

        void Load(string path)
        {
            var next=new PrismDuelView();
            try
            {
                using(var source=new PrismMobileArt(path,path!=FileName)) next.OpenMobile(source,font);
                if(path!=FileName)
                {
                    if(view!=null)
                    {
                        using(var pack=new LovePlus.Content.LovePlusResources.Supplement(path))
                            if(pack.LoadBytes("Audio/SAR_SE_PZL05.ogg")==null && pack.LoadBytes("Audio/SAR_SE_PZL05.pcm")==null)
                                throw new InvalidDataException("No audio in update");
                    }
                    if(File.Exists(FileName)) File.Replace(path,FileName,null);
                    else File.Move(path,FileName);
                }
                view?.Dispose();
                view=next;
                sound.Reload();
                view.Sound=sound;
                if(path!=FileName) sound.Cue(5);
                message=null;
            }
            catch(Exception e)
            {
                next.Dispose();
                message=path==FileName?"LPK 图片不完整，可选择备用 ZIP":"请重新选择 PrismDuel-OGG.zip";
                Debug.LogWarning(e.Message);
            }
        }

        void Import()
        {
#if UNITY_ANDROID && !UNITY_EDITOR
            try
            {
                picker=new AndroidJavaClass("dev.loveplus.content.ContentPicker");
                picker.CallStatic("chooseSave",gameObject.name,Application.temporaryCachePath);
            }
            catch(Exception e) { FinishImport("error"); Debug.LogWarning(e.Message); }
#elif UNITY_EDITOR
            var path=UnityEditor.EditorUtility.OpenFilePanel("对战方块","","zip");
            if(path.Length==0) return;
            File.Copy(path,FileName+".tmp",true);
            Load(FileName+".tmp");
#else
            message="请将 PrismDuel.zip 放入应用数据目录";
#endif
        }

        void FinishImport(string result)
        {
            picker?.Dispose();
            picker=null;
            var tmp=FileName+".tmp";
            if(result=="ok") Load(tmp);
            else if(result!="cancel") message="文件读取失败，请重新选择";
            if(File.Exists(tmp)) File.Delete(tmp);
        }

        public void OnPackCopyProgress(string value) { }
        public void OnPackError(string error) => FinishImport("error");
        public void OnPackSelected(string path)
        {
            if(picker==null) return;
            if(string.IsNullOrEmpty(path)) { FinishImport("cancel"); return; }
            try
            {
                var file=new FileInfo(path);
                if(file.DirectoryName!=Path.GetFullPath(Application.temporaryCachePath) ||
                   !file.Name.StartsWith("selected-",StringComparison.Ordinal) || file.Extension!=".zip")
                    throw new InvalidDataException("Unexpected temporary file");
                File.Copy(path,FileName+".tmp",true);
                file.Delete();
                FinishImport("ok");
            }
            catch(Exception ex) { Debug.LogWarning(ex.Message); FinishImport("error"); }
        }

        void Update()
        {
            if(picker!=null) return;
            if(Input.GetKeyDown(KeyCode.Escape) && (view==null || view.Back())) { Close(); return; }
            if(view==null || Screen.width<Screen.height) return;
            sound.Update();
            view.Touch();
            view.Tick();
        }

        void OnApplicationPause(bool suspended) { if(suspended) view?.Suspend(); }
        void OnApplicationFocus(bool focused) { if(!focused) view?.Suspend(); }

        void OnGUI()
        {
            var matrix=GUI.matrix;
            var color=GUI.color;
            var depth=GUI.depth;
            try
            {
                GUI.depth=-1000;
                GUI.matrix=Matrix4x4.identity;
                GUI.color=Color.black;
                GUI.DrawTexture(new Rect(0,0,Screen.width,Screen.height),Texture2D.whiteTexture);
                GUI.color=Color.white;
                var safe=PrismDuelView.Safe(Screen.width,Screen.height,Screen.safeArea);
                if(safe.width<=0 || safe.height<=0) return;
                if(view!=null && Screen.width>=Screen.height)
                {
                    if(view.DrawMobile(safe)) Close();
                    else if(view.RequestPack && picker==null)
                    {
                        view.RequestPack=false;
                        Import();
                    }
                    if(view!=null && message!=null && view.AtStart)
                    {
                        GUI.matrix=Matrix4x4.identity;
                        GUI.Label(safe,message,new GUIStyle(GUI.skin.label){font=font,fontSize=22,alignment=TextAnchor.UpperCenter});
                    }
                    return;
                }
                float k=Mathf.Min(safe.width/480,safe.height/240);
                GUI.matrix=Matrix4x4.TRS(safe.center,Quaternion.identity,new Vector3(k,k,1));
                var style=new GUIStyle(GUI.skin.label){font=font,fontSize=16,alignment=TextAnchor.MiddleCenter};
                GUI.Label(new Rect(-240,-90,480,48),view!=null?"请横屏游玩":message??"首次游玩请选择 PrismDuel-OGG.zip",style);
                style=new GUIStyle(GUI.skin.button){font=font,fontSize=17};
                if(picker==null && view==null && GUI.Button(new Rect(-110,-28,220,48),"选择资源包",style)) Import();
                if(picker==null && GUI.Button(new Rect(-110,36,220,48),"返回",style)) Close();
            }
            finally { GUI.matrix=matrix; GUI.color=color; GUI.depth=depth; }
        }

        void Close() { enabled=false; Destroy(gameObject); }
        void OnDisable()
        {
            if(closed) return;
            closed=true;
            if(Application.isMobilePlatform) Screen.orientation=previous;
            if(owner) owner.enabled=true;
            if(events) events.enabled=true;
            picker?.Dispose();
            view?.Dispose();
            sound?.Dispose();
            if(homeAudio) homeAudio.SetModeMuted(ScenarioAudioBus.BackgroundMusic,previousMusicMute);
        }
    }
}
