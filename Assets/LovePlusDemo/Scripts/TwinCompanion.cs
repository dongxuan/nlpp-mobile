using System;
using LovePlus.Content;
using LovePlus.Models;
using LovePlus.Scenario;
using UnityEngine;

namespace LovePlus.Demo.Bee
{
    public sealed partial class TwinHost
    {
        // A separate camera and skeleton keep the date actor and its queued
        // scenario commands intact while the shooting game is running.
        GameObject studio, actor;
        LovePlusCommittedFashionState outfit;
        LovePlusPerformanceLibrary performance;
        LovePlusContentScanResult scan;
        LovePlusExternalModelCommandSession dressed;
        internal void SetDateOutfit(LovePlusCommittedFashionState state,LovePlusPerformanceLibrary library,LovePlusContentScanResult resources)
        {
            outfit=state; performance=library; scan=resources;
        }

        // Story order: Manaka, Rinko, Nene. Only the debug setup uses these selectors.
        static readonly uint[,] TestClothes={{89,101,113},{172,184,196},{254,266,278}};

        void PrepareTestOutfit()
        {
            outfit=null;
            testWarning=null;
            if(testLook==0) return;
            // Keep trial coordinates separate from the live scenario and save.
            var holder=new GameObject("Twin outfit preview");
            try
            {
                var fashion=holder.AddComponent<LovePlusFashionPresentationController>();
                var girl=(uint)partner;
                fashion.Initialize(performance.Fashion);
                fashion.ResetCharacter(girl);
                fashion.SetCloth(TestClothes[partner,testLook-1],0,girl);
                fashion.Commit(girl);
                outfit=fashion.CaptureTwinOutfit(girl);
                if(outfit==null) throw new InvalidOperationException("Preview outfit unavailable");
            }
            catch(Exception e)
            {
                testWarning="试穿失败，使用基础造型";
                Debug.LogWarning("Twin preview: "+e.Message);
            }
            finally
            {
                if(Application.isPlaying) Destroy(holder); else DestroyImmediate(holder);
            }
        }

        Camera portrait;
        Vector3 portraitCenter;
        int framingRevision;
        RenderTexture picture;
        LovePlusCharacterPresentationController motion;
        LovePlusVoiceLipSync lips;
        LovePlusPresentationDocument presentation;
        LovePlusExternalScenarioVoiceLoader voices;
        AudioSource dialogue;
        TwinTalk talk;
        TwinConversation chat;
        TwinTalk.Line speaking;
        System.Random reactions;
        int loadedGirl=-1, requestId, lastLoan, lastStage, ending, speechId;
        float remaining, delay, idle, yaw, pendingTime;
        string actorStatus;
        bool ready, lending;
        bool Vertical=>kung ? duel!=null && partner>=0 : game!=null && game.Pair;

        void StartCompanion()
        {
            if(!Vertical) return;
            chat=new TwinConversation(Environment.TickCount);
            reactions=new System.Random(Environment.TickCount+17);
            if(!kung) game.Reaction=React;
            lastLoan=lastStage=ending=speechId=0;
            remaining=delay=idle=pendingTime=0;
            lending=false;
            speaking=null;
            dialogue.Stop();
            if(studio && loadedGirl==partner && ready && actor)
            {
                studio.SetActive(true);
                Turn(false);
                Animate(1303,0);
                return;
            }
            RemoveCompanion();
            loadedGirl=partner;
            ready=false;
            actorStatus="正在准备"+NameOfPartner+"的模型…";
            try { talk=new TwinTalk(LovePlusResources.ActiveRomDirectoryPath,partner); }
            catch(Exception e) { Debug.LogWarning("Twin dialogue: "+e.Message); }
            var ticket=++requestId;
            if(outfit!=null && outfit.StoryGirlAxis==(uint)partner)
            {
                LoadDressed(ticket);
                return;
            }
            LoadDefault(ticket);
        }

        async void LoadDressed(int ticket)
        {
            try { await InstallDressed(ticket); }
            catch(Exception e)
            {
                if(!this || closed || ticket!=requestId) return;
                if(testing) testWarning="试穿失败，使用基础造型";
                Debug.LogWarning("Twin outfit load: "+e);
                ReleaseStudio();
                pendingTime=0;
                LoadDefault(++requestId);
            }
        }

        async System.Threading.Tasks.Task InstallDressed(int ticket)
        {
            CreateStudio();
            var fallback=actor.AddComponent<LovePlusCharacterAvatarController>();
            var session=new LovePlusExternalModelCommandSession(actor.transform,fallback,performance,scan);
            dressed=session;
            session.BindCharacterCamera(portrait);
            await session.ApplyFashionStateAsync(outfit);
            if(!this || closed || ticket!=requestId || dressed!=session) return;
            motion=session.ActivePresentation;
            if(!motion) throw new InvalidOperationException(session.Status);
            session.SetVisible(true);
            BindPartner();
        }

        void LoadDefault(int ticket)
        {
            try
            {
                var path=LovePlusDemoBootstrap.OpeningCharacterResources[partner];
                var request=LovePlusResources.LoadAsync<GameObject>(path);
                request.completed+=result=>
                {
                    if(!this || closed || ticket!=requestId || !Vertical) return;
                    try { InstallActor(result.asset as GameObject,path); }
                    catch(Exception e){ ActorFailed(e); }
                };
            }
            catch(Exception e){ ActorFailed(e); }
        }

        void ActorFailed(Exception e)
        {
            Debug.LogWarning("Twin partner: "+e);
            actorStatus="模型未能载入，请检查 LPK";
            ready=true;
            if(studio) studio.SetActive(false);
            if(actor) Destroy(actor);
            actor=null; motion=null; lips=null;
        }

        void InstallActor(GameObject prefab,string path)
        {
            if(!prefab) throw new InvalidOperationException("Missing partner model");
            CreateStudio();
            motion=actor.AddComponent<LovePlusCharacterPresentationController>();
            motion.MotionCharacterAxis=LovePlusCharacterAxes.PresentationAxisFromStoryGirl((uint)partner);
            var avatar=actor.AddComponent<LovePlusCharacterAvatarController>();
            avatar.Initialize(motion,LovePlusDemoBootstrap.ApplyOriginalUnlitMaterials);
            if(!avatar.LoadBaseVisual(prefab,path,LovePlusResources.LoadAll<AnimationClip>(path)))
                throw new InvalidOperationException("Cannot bind partner");
            if(presentation==null) presentation=LovePlusPresentationDocument.FromJson(
                LovePlusResources.Load<TextAsset>("LovePlusDemo/Runtime/unity_presentation_v3").text);
            motion.SetDatabase(presentation);
            foreach(var tr in actor.GetComponentsInChildren<Transform>(true)) tr.gameObject.layer=31;
            var tint=LovePlusDemoBootstrap.DefaultOriginalHairColor("mrn"[partner]);
            foreach(var r in actor.GetComponentsInChildren<Renderer>(true))
            foreach(var m in r.sharedMaterials)
            {
                if(!m || !m.HasProperty("_LovePlusFastTev") || m.GetFloat("_LovePlusFastTev")!=5) continue;
                LovePlusNativeMaterialState.ApplyConstant1(m,tint);
                if(m.HasProperty("_HairColor")) m.SetColor("_HairColor",tint);
            }
            BindPartner();
        }

        void CreateStudio()
        {
            studio=new GameObject("Twin partner stage");
            studio.transform.position=new Vector3(140,0,0);
            actor=new GameObject("Partner");
            actor.transform.SetParent(studio.transform,false);
            actor.transform.localPosition=new Vector3(0,0,4);
            actor.AddComponent<LovePlusNativePresentationSpace>();
            actor.layer=31;
            var cameraObject=new GameObject("Twin portrait camera");
            cameraObject.transform.SetParent(studio.transform,false);
            cameraObject.transform.localPosition=new Vector3(0,partner==1?1.21f:1.31f,0);
            portrait=cameraObject.AddComponent<Camera>();
            portrait.orthographic=true;
            portraitCenter = cameraObject.transform.position;
            FramePortrait();
            portrait.clearFlags=CameraClearFlags.SolidColor;
            portrait.backgroundColor=Color.white;
            portrait.cullingMask=1<<31;
            portrait.nearClipPlane=.01f;
            portrait.farClipPlane=9;
            portrait.allowHDR=false;
            portrait.allowMSAA=false;
            picture=new RenderTexture(720,540,24){name="Twin partner",filterMode=FilterMode.Bilinear};
            if(!picture.Create()) throw new InvalidOperationException("Partner render texture");
            portrait.targetTexture=picture;
            portrait.aspect=4f/3f;
        }

        void BindPartner()
        {
            lips=actor.AddComponent<LovePlusVoiceLipSync>();
            lips.Initialize(dialogue,motion);
            // This actor lives on a separate stage, far from Camera.main.
            partnerGaze=actor.GetComponentInChildren<LovePlusNativeGazeController>(true);
            if(partnerGaze) partnerGaze.TargetCamera=portrait;
            yaw=GameYaw; turnTime=1; turnWait=0;
            actor.transform.localRotation=Quaternion.Euler(0,yaw,0);
            Animate(1303,0);
            if(dressed!=null){dressed.Tick(0); dressed.Tick(.05f);}
            else {motion.TickNativePresentation(0);motion.TickNativePresentation(.05f);}
            actorStatus=null; ready=true;
            dressed?.SetPlaybackPaused(paused);
            motion.SetPlaybackPaused(paused);
        }

        void RemoveCompanion()
        {
            requestId++;
            if(dialogue) dialogue.Stop();
            ReleaseStudio();
            talk=null; speaking=null; ready=false; loadedGirl=-1;
        }

        void ReleaseStudio()
        {
            partnerGaze=null;
            dressed?.Dispose();
            dressed=null;
            if(portrait) {portrait.enabled=false;portrait.targetTexture=null;}
            if(picture){picture.Release();Destroy(picture);}
            if(studio){studio.SetActive(false);Destroy(studio);}
            picture=null; portrait=null; actor=null; studio=null; motion=null; lips=null;
        }

        LovePlusNativeGazeController partnerGaze;
        float turnStart,turnTime,turnWait;
        // The paired motions already turn the upper body and head. Leave
        // enough room for the neck to track the player without overshooting.
        const float GameYaw=264f, PlayerYaw=224f;
        void Turn(bool player)
        {
            float target=player?PlayerYaw:GameYaw;
            if(partnerGaze && partnerGaze.State!=null)
            {
                partnerGaze.State.SetHead(player,0);
                partnerGaze.State.SetEyes(player,0);
            }
            if(yaw==target) return;
            turnStart=actor?actor.transform.localEulerAngles.y:target;
            yaw=target;
            turnTime=0;
            turnWait=player ? .05f : .28f;
        }

        void AdvanceTurn(float dt)
        {
            if(!actor || turnTime>=1) return;
            if(turnWait>0){turnWait-=dt;return;}
            turnTime=Mathf.Min(1,turnTime+dt/(yaw==PlayerYaw ? .78f : 1.02f));
            float eased=Mathf.SmoothStep(0,1,turnTime);
            actor.transform.localRotation=Quaternion.Euler(0,Mathf.LerpAngle(turnStart,yaw,eased),0);
        }
        void Animate(uint move,uint face)
        {
            if(!motion) return;
            try
            {
                var args=new uint[]{480,move};
                if(dressed!=null)
                {
                    dressed.PlayMotion(move,false,args);
                    dressed.ApplyFace(face,false);
                }
                else
                {
                    motion.RequestMotion(move,false,args);
                    motion.RequestFace(face,false);
                }
            }
            catch(Exception e){Debug.LogWarning("Twin motion "+move+": "+e.Message);}
        }

        void Speak(int selector)
        {
            var line=talk?.Get(selector);
            if(line==null) return;
            speaking=line;
            speechId=selector;
            bool look=(selector>=21 && selector<=30) || (selector>=81 && selector<=103)
                || (selector>=141 && selector<=163) || selector>=221;
            Turn(look);
            Animate(line.Motion,line.Face);
            dialogue.Stop();
            remaining=Mathf.Clamp(.75f+line.Text.Length*.095f,1.2f,3.6f);
            if(voices && line.Voice>0 && dialogue.volume>0)
            {
                try
                {
                    var clip=voices.ResolveCompanionVoice(line.Voice);
                    if(clip)
                    {
                        dialogue.clip=clip;
                        dialogue.Play();
                        remaining=Mathf.Max(1.15f,clip.length+.12f);
                        if(lips) lips.StartVoice(line.Voice);
                    }
                }
                catch(Exception e){Debug.LogWarning("Twin voice: "+e.Message);}
            }
        }

        void React(int selector)
        {
            if(!Vertical || !ready || Over || chat.Asking || lending || remaining>0 || delay>0) return;
            Speak(selector);
        }

        void Ask(bool force)
        {
            if(talk==null || chat.Asking || lending || Over || paused || game.State!=TwinFlight.Phase.Flying) return;
            if(!force && (remaining>0 || delay>0)) return;
            int q=chat.Check(force);
            if(q==0) return;
            if(talk.Get(q)?.Options.Length!=3){chat.Answer(-1);return;}
            Speak(q);
        }

        void Reply(int index)
        {
            if(!chat.Asking) return;
            Speak(chat.Answer(index));
        }

        void GivePlane(bool accept)
        {
            game.Lend(accept);
            lending=false; lastLoan=0;
            Speak(accept?231:232);
        }

        void ConversationTick()
        {
            if(!Vertical || !ready) return;
            if(game.LoanTime>0)
            {
                if(lastLoan==0)
                {
                    if(chat.Asking) chat.Answer(-1);
                    lending=true;
                    Speak(221+reactions.Next(3));
                }
                lastLoan=game.LoanTime;
                return;
            }
            if(lastLoan>0){lastLoan=0;lending=false;Speak(161+reactions.Next(3));}
            if(Over) return;
            if(chat.Asking)
            {
                int timeout=chat.TickAnswer();
                if(timeout>0) Speak(timeout);
            }
            else Ask(false);
        }

        void FramePortrait()
        {
            framingRevision = LovePlusCharacterFraming.Revision;
            LovePlusCharacterFraming.Orthographic(portrait, .425f, portraitCenter);
        }

        void CompanionUpdate()
        {
            if (portrait && framingRevision != LovePlusCharacterFraming.Revision) FramePortrait();
            if(!Vertical || paused) return;
            if(!ready)
            {
                pendingTime+=Time.unscaledDeltaTime;
                if(pendingTime>(dressed!=null?30:12))
                {
                    if(dressed!=null){requestId++;ReleaseStudio();pendingTime=0;LoadDefault(requestId);}
                    else {requestId++;ActorFailed(new TimeoutException("Partner loading"));}
                }
                return;
            }
            float dt=Mathf.Min(Time.unscaledDeltaTime,1f/15);
            AdvanceTurn(dt);
            dressed?.Tick(dt);
            if(!kung && lastStage!=game.Stage.Number)
            {
                lastStage=game.Stage.Number;
                if(!chat.Asking && !lending) Speak(lastStage==firstStage?71+reactions.Next(3):11+reactions.Next(2));
            }
            if(remaining>0)
            {
                remaining=Mathf.Max(0,remaining-Time.unscaledDeltaTime);
                if(remaining==0 && !chat.Asking && !lending)
                {
                    Turn(false);
                    uint move=speaking?.ReturnMotion??1303;
                    Animate(move>=1303 && move<=1305?move:1303,speaking?.ReturnFace??0);
                    speaking=null;
                    delay=.45f;
                }
            }
            else if(delay>0) delay-=Time.unscaledDeltaTime;
            else if(ending!=0)
            {
                int line=ending; ending=0; Speak(line);
            }
            else if(!chat.Asking && !lending && (idle+=Time.unscaledDeltaTime)>4)
            {
                idle=0;
                Animate((uint)(1303+reactions.Next(3)),0);
            }
        }

        void FinishCompanion(bool highScore)
        {
            if(!Vertical) return;
            if(chat.Asking) chat.Answer(-1);
            lending=false;
            Speak((game.State==TwinFlight.Phase.Won?81:91)+reactions.Next(3));
            ending=highScore?101+reactions.Next(3):0;
        }
    }
}
