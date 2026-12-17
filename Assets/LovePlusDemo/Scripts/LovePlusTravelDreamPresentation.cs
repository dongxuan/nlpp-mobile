using System;
using System.Linq;
using System.Collections.Generic;
using Newtonsoft.Json.Linq;
using LovePlus.Scenario;
using UnityEngine;
using UnityEngine.UI;

namespace LovePlus.Demo
{
    /// <summary>Real BCLYT/BCLAN presentation for the TripDream
    /// scenes. The portrait aperture is an explicit phone adaptation; original
    /// per-scene scale, expressions, slide and two face clocks remain separate.</summary>
    public sealed class LovePlusTravelDreamPresentation : LovePlusTravelDreamSession.IPresentation,
        LovePlusTravelDreamSession.IBlowInput
    {
        public struct VoiceFrame
        { public bool Playing; public int Kind, Phoneme; public float Peak; }
        private const string Eye = "0x5c7dc0", Mouth = "0x5c8064", Brow = "0x5c69d4", Cheek = "0x5c7f30";
        private readonly RectTransform aperture;
        private readonly Func<uint,uint> random;
        private readonly Func<VoiceFrame> voice;
        private readonly Func<float> unitRandom;
        private readonly Font inputFont;
        private LovePlusTexturedButton blowButton;
        private int queuedBlows;
        private bool blowRelease;
        private Sprite fireflySprite;
        private Sprite[] steamSprites;
        private List<byte[]> recognitionModels;
        private LovePlusTravelBubbleState bubbles;
        private RectTransform bubbleRoot;
        private Image[] bubbleImages;
        private LovePlusTravelFireflyState fireflies;
        private RectTransform fireflyRoot;
        private Image[] fireflyImages;
        private readonly LovePlusTravelDreamLayerGraph[] graphs = new LovePlusTravelDreamLayerGraph[2];
        private readonly LovePlusTravelDreamFaceState[] faces = new LovePlusTravelDreamFaceState[2];
        private readonly LovePlusTravelDreamFaceState.Mouth[][] mouths = new LovePlusTravelDreamFaceState.Mouth[2][];
        private byte scene;
        private LovePlusLoverTravelDreamControl.Frame activeFrame;
        private int hair, transitionFrames;
        private float faceTickAccumulator;
        private bool mainPending, disposed;
        private float sceneScale = 1;
        public bool MainPending => mainPending;
        public bool FaceTransitioning => transitionFrames != 0;
        public LovePlusTravelDreamPresentation(RectTransform parent, Func<uint,uint> nativeRandom,
            Func<VoiceFrame> actualVoice, Func<float> nativeUnitRandom, Font inputFont = null)
        {
            random = nativeRandom ?? throw new ArgumentNullException(nameof(nativeRandom));
            voice = actualVoice ?? throw new ArgumentNullException(nameof(actualVoice));
            unitRandom=nativeUnitRandom??throw new ArgumentNullException(nameof(nativeUnitRandom));
            this.inputFont = inputFont;
            aperture = new GameObject("Original TripDream Portrait Aperture", typeof(RectTransform)).GetComponent<RectTransform>();
            aperture.SetParent(parent, false);
            aperture.anchorMin = Vector2.zero; aperture.anchorMax = Vector2.one;
            aperture.offsetMin = aperture.offsetMax = Vector2.zero;
            var backdrop = aperture.gameObject.AddComponent<Image>();backdrop.color=Color.black;backdrop.raycastTarget=false;
            aperture.gameObject.AddComponent<RectMask2D>();
        }
        public void PrepareScene(byte requestedScene, int requestedHair) { scene=requestedScene;hair=requestedHair; }
        public void RequestMain(byte requestedScene, int requestedHair, uint resource)
        {
            scene = requestedScene; hair = requestedHair;
            // The original resource load has a distinct task phase even when
            // the phone's bundle cache can resolve all textures immediately.
            mainPending = true;
            graphs[0] = new LovePlusTravelDreamLayerGraph(aperture, scene, hair);
            graphs[1] = new LovePlusTravelDreamLayerGraph(aperture, scene, hair);
            // Preserve the second original face clock/RNG owner. The phone
            // uses one continuous artwork aperture instead of duplicate screens.
            graphs[1].Root.gameObject.AddComponent<CanvasGroup>().alpha = 0;
            mainPending = false;
        }
        public void CloseMain() { CleanupScene(); }
        public void ReleaseAuxiliary(uint resource)
        {
            if(resource==0x16760000 && fireflySprite!=null){UnityEngine.Object.Destroy(fireflySprite);fireflySprite=null;}
            if(resource==0x167b0000 && steamSprites!=null){foreach(var sprite in steamSprites)UnityEngine.Object.Destroy(sprite);steamSprites=null;}
            if(resource==0x0ff50000)recognitionModels=null;
        }
        public void RequestAuxiliary(uint resource)
        {
            if(resource==0x16760000)
            {
                var texture=LovePlus.Content.LovePlusResources.Load<Texture2D>("LovePlusDemo/UI/TravelDream/Effects/Firefly");
                if(texture==null || texture.width!=16 || texture.height!=16)throw new InvalidOperationException("Original16760001 firefly texture is unavailable.");
                fireflySprite=Sprite.Create(texture,new Rect(0,0,16,16),Vector2.one*.5f,1);return;
            }
            if(resource==0x167b0000)
            {
                steamSprites=new Sprite[3];
                for(var i=0;i<3;i++)
                {
                    var texture=LovePlus.Content.LovePlusResources.Load<Texture2D>("LovePlusDemo/UI/TravelDream/Effects/Steam"+i);
                    if(texture==null)throw new InvalidOperationException("Original steam texture is unavailable: "+i);
                    steamSprites[i]=Sprite.Create(texture,new Rect(0,0,texture.width,texture.height),Vector2.one*.5f,1);
                }
                return;
            }
            if(resource==0x0ff50000)
            {
                var manifest=LovePlus.Content.LovePlusResources.Load<TextAsset>("LovePlusDemo/UI/TravelDream/presentation");
                var models=JObject.Parse(manifest.text)["recognition"];
                if(models==null || models.Count()!=25)throw new InvalidOperationException("Original recognition bank manifest is incomplete.");
                recognitionModels=new List<byte[]>();
                foreach(var entry in models)
                {
                    var model=LovePlus.Content.LovePlusResources.LoadBytes((string)entry["resource"]);
                    if(model==null || model.Length!=(int)entry["size"])throw new InvalidOperationException("Original recognition model is unavailable: "+entry["resource"]);
                    recognitionModels.Add(model);
                }
                return; // Models belong to the original input task; the phone submits deliberate touch input.
            }
            throw new NotSupportedException("Unknown original TripDream auxiliary bank: 0x" + resource.ToString("x8"));
        }
        public bool AuxiliaryReady(uint resource) => resource==0x16760000 ? fireflySprite!=null :
            resource==0x167b0000 ? steamSprites!=null && steamSprites.All(s=>s!=null) :
            resource==0x0ff50000 ? recognitionModels?.Count==25 : false;
        public void InitializeFace(LovePlusLoverTravelDreamControl.Frame frame)
        {
            // Same-resource 1123 still rebuilds the face manager. Reloading the
            // authored graph is allocation only and does not consume RNG.
            DisposeFace();
            RequestMain(scene, hair, 0);
            activeFrame=frame;
            var native = graphs[0].OriginalProfile;
            if (native.counts == null || native.counts.Length != 7)
                throw new InvalidOperationException("Invalid TripDream original counts.");
            frame.BackgroundCount = native.counts[0]; frame.CheekCount = native.counts[1];
            frame.MouthCount = native.counts[2]; frame.EyebrowCount = native.counts[3]; frame.EyeCount = native.counts[4];
            frame.Background = native.background; frame.GroupedEyes = native.grouped;
            for (var screen=0; screen<2; screen++)
            {
                faces[screen] = new LovePlusTravelDreamFaceState(random);
                mouths[screen] = new LovePlusTravelDreamFaceState.Mouth[8];
                for (var slot=0; slot<8; slot++)
                {
                    mouths[screen][slot] = new LovePlusTravelDreamFaceState.Mouth();
                    if (graphs[screen].HasLayer(Cheek,slot)) graphs[screen].SetVisible(Cheek,slot,false);
                }
            }
            if (native.initial_background >= 0) Render(0x5c6b60,native.initial_background,0);
            if (frame.EyebrowCount == 0 && graphs[0].HasLayer(Brow, 0) && graphs[0].ActCount(Brow, 0) > 0)
                Render(0x5c7370, 0, 0);
            sceneScale = LovePlusLoverTravelDreamControl.IsPhotoreal(scene) ? .75f : 1;
            Render(0x5c74a4,frame.Background,1);
            Render(0x5c79d4,1,0); //5a30ac immediately updates both face clocks.
            transitionFrames = 2; //5c677c: one interpolation tick, then the completion tick.
            faceTickAccumulator = 0f;
            ApplyPortraitTransform(frame);
        }
        public void InitializeFloatingEffects()
        {
            ClearFloatingEffects();
            if(scene!=14)return;
            if(fireflySprite==null)throw new InvalidOperationException("Original firefly resource did not finish loading.");
            fireflies=new LovePlusTravelFireflyState(random,unitRandom);
            fireflyRoot=new GameObject("Original TripDream Fireflies",typeof(RectTransform)).GetComponent<RectTransform>();
            fireflyRoot.SetParent(aperture,false);fireflyRoot.anchorMin=fireflyRoot.anchorMax=fireflyRoot.pivot=Vector2.one*.5f;
            fireflyImages=new Image[20];
            var shader=LovePlus.Content.LovePlusResources.Load<Shader>("LovePlusDemo/Shaders/DreamAdditive");
            if(shader==null)throw new InvalidOperationException("Original firefly additive shader is unavailable.");
            fireflyMaterial=new Material(shader);
            for(var i=0;i<20;i++)
            {
                var image=new GameObject("Firefly "+i,typeof(RectTransform),typeof(Image)).GetComponent<Image>();
                image.transform.SetParent(fireflyRoot,false);image.sprite=fireflySprite;image.raycastTarget=false;
                image.material=fireflyMaterial;image.rectTransform.sizeDelta=new Vector2(16,16);image.gameObject.SetActive(false);fireflyImages[i]=image;
            }
            for(var i=0;i<100;i++)fireflies.Advance(.033333335f,activeFrame.Position);
            DrawFireflies(activeFrame);
        }
        private Material fireflyMaterial;
        private Material steamMaterial;
        public void InitializeBubbles()
        {
            ClearBubbles();
            if(!IsBubbleScene)return;
            if(steamSprites==null)throw new InvalidOperationException("Original steam resource did not finish loading.");
            bubbles=new LovePlusTravelBubbleState(scene<=6?0:scene<=13?1:2,unitRandom);
            bubbleRoot=new GameObject("Original TripDream Steam",typeof(RectTransform)).GetComponent<RectTransform>();
            bubbleRoot.SetParent(aperture,false);bubbleRoot.anchorMin=bubbleRoot.anchorMax=bubbleRoot.pivot=Vector2.one*.5f;
            var shader=LovePlus.Content.LovePlusResources.Load<Shader>("LovePlusDemo/Shaders/DreamAdditive");
            if(shader!=null)steamMaterial=new Material(shader);
            bubbleImages=new Image[30];
            for(var i=0;i<30;i++)
            {
                var image=new GameObject("Steam "+i,typeof(RectTransform),typeof(Image)).GetComponent<Image>();
                image.transform.SetParent(bubbleRoot,false);image.sprite=steamSprites[i%3];image.raycastTarget=false;
                if(steamMaterial!=null)image.material=steamMaterial;
                image.rectTransform.sizeDelta=image.sprite.rect.size;
                image.rectTransform.localEulerAngles=new Vector3(0,0,bubbles.Particles[i].FirstRotation*Mathf.Rad2Deg+180f);
                image.gameObject.SetActive(false);bubbleImages[i]=image;
            }
        }
        public void WarmupBubbles()
        {
            if(!IsBubbleScene)return;
            if(bubbles==null)throw new InvalidOperationException("Original bubble warmup needs its initialized owner.");
            bubbles.Advance(.033333335f,true,activeFrame.Flag7,false);
            DrawBubbles(activeFrame);
        }
        private void ClearBubbles()
        {
            bubbles=null;bubbleImages=null;
            if(bubbleRoot!=null){UnityEngine.Object.Destroy(bubbleRoot.gameObject);bubbleRoot=null;}
            if(steamMaterial!=null){UnityEngine.Object.Destroy(steamMaterial);steamMaterial=null;}
        }
        private void DrawBubbles(LovePlusLoverTravelDreamControl.Frame frame)
        {
            ComputePortraitLayout(frame, out var fit, out var portraitY);
            var effectivePosition = fit > 0.0001f ? -portraitY / fit : frame.Position;
            bubbleRoot.localScale=Vector3.one*fit;
            for(var i=0;i<30;i++)
            {
                var p=bubbles.Particles[i];var image=bubbleImages[i];image.gameObject.SetActive(p.Active);
                image.rectTransform.anchoredPosition=new Vector2(-p.DisplayX,-p.DisplayY-effectivePosition+frame.BaseOffset);
                image.color=new Color(1,1,1,p.Alpha);
            }
        }
        private bool IsBubbleScene => LovePlusLoverTravelDreamControl.IsBlowBubbleScene(scene);

        public void SetBlowInputActive(bool active)
        {
            if (!active)
            {
                queuedBlows = 0;
                blowRelease = false;
                if (blowButton != null) blowButton.gameObject.SetActive(false);
                return;
            }
            if (blowButton == null)
            {
                blowButton = LovePlusTexturedButton.Create(aperture, inputFont, "Travel Dream Blow",
                    "吹气", Vector2.zero, new Vector2(64, 24), () =>
                    {
                        if (blowButton != null && blowButton.gameObject.activeInHierarchy)
                            queuedBlows = Math.Min(3, queuedBlows + 1);
                    }, fontSize: 10);
                var rect = (RectTransform)blowButton.transform;
                rect.anchorMin = rect.anchorMax = new Vector2(.5f, 0f);
                rect.pivot = new Vector2(.5f, 0f);
            }
            LayoutBlowButton();
            blowButton.transform.SetAsLastSibling();
            blowButton.gameObject.SetActive(true);
        }

        private void LayoutBlowButton()
        {
            if (blowButton == null) return;
            var rect = (RectTransform)blowButton.transform;
            var rootCanvas = aperture.GetComponentInParent<Canvas>()?.rootCanvas;
            var canvasHeight = rootCanvas != null ? ((RectTransform)rootCanvas.transform).rect.height : aperture.rect.height;
            var bottomSafe = Screen.height > 0 ? LovePlusSafeArea.ContentSafeArea.yMin * canvasHeight / Screen.height : 0f;
            var controlScale = Mathf.Clamp(aperture.rect.width / 240f, 0.85f, 1.8f);
            rect.localScale = Vector3.one * controlScale;
            rect.anchoredPosition = new Vector2(0f, bottomSafe + 18f * controlScale);
        }

        public int ReadBlowLevel()
        {
            if (blowRelease)
            {
                blowRelease = false;
                return 0;
            }
            if (queuedBlows == 0) return 0;
            queuedBlows--;
            blowRelease = true;
            return 20;
        }
        public void Render(uint method,int value,int slot)
        {
            for (var screen=0; screen<2; screen++)
            {
                var graph=graphs[screen]; if (graph==null || faces[screen]==null) continue;
                switch(method)
                {
                    case 0x5c7370: graph.Play(Brow,slot,value,true); break;
                    case 0x5c6ba8:
                        if(activeFrame.GroupedEyes) LovePlusTravelDreamFaceState.QueueEye(faces[screen].Eyes[slot],graph.CurrentAct(Eye,slot),value);
                        else graph.Play(Eye,slot,value,true); //5c6ba8 ungrouped first photo expression is already an act index.
                        break;
                    case 0x5c70a8: graph.Play(Mouth,slot,unchecked(value*2+1),true); break;
                    case 0x5c71f8: graph.SetVisible(Cheek,slot,value!=0); break;
                    case 0x5c6b60: graph.Play("bg",0,value,true); break;
                    case 0x5c6f24: break; // Original uniform scale is1 for these commands.
                    case 0x5c72b4: sceneScale=(float)value/slot; break;
                    case 0x5c74a4: mouths[screen][value].Enabled=slot!=0; break;
                    case 0x5c79d4: TickFace(screen); break;
                    default: throw new NotSupportedException("Unbound original TripDream face method "+method.ToString("x"));
                }
            }
        }
        private void TickFace(int screen)
        {
            var graph=graphs[screen]; var face=faces[screen];
            if (graph==null || face==null) return;
            for (var slot=0;slot<8;slot++)
            {
                var captured=slot;
                if (graph.HasLayer(Eye,slot)) face.TickEye(slot,graph.HasFinished(Eye,slot),
                    act=>graph.Play(Eye,captured,act,true),act=>graph.Enqueue(Eye,captured,act),()=>graph.Restart(Eye,captured));
            }
            var audio=voice();
            for (var slot=0;slot<8;slot++)
            {
                var captured=slot;
                if (graph.HasLayer(Mouth,slot)) face.TickMouth(mouths[screen][slot],graph.CurrentAct(Mouth,slot),
                    graph.IsVisible(Mouth,slot),audio.Playing,audio.Kind,audio.Peak,audio.Phoneme,
                    act=>graph.Play(Mouth,captured,act,true),position=>graph.FreezeFrame(Mouth,captured,position));
            }
        }
        public void Advance(float deltaSeconds,LovePlusLoverTravelDreamControl.Frame frame)
        {
            if (disposed) throw new ObjectDisposedException(nameof(LovePlusTravelDreamPresentation));
            if (frame.Sliding)
            {
                frame.SlideElapsed += deltaSeconds;
                if (frame.SlideElapsed < frame.SlideDuration)
                    frame.Position=(int)((frame.SlideTarget-frame.SlideFrom)*frame.SlideElapsed/frame.SlideDuration+frame.SlideFrom);
                else { frame.Position=frame.SlideTarget;frame.SlideElapsed=frame.SlideDuration;frame.Sliding=false; }
            }
            faceTickAccumulator = Mathf.Min(faceTickAccumulator + Mathf.Clamp(deltaSeconds, 0f, 0.25f), 0.25f);
            while (faceTickAccumulator >= 1f / 60f)
            {
                faceTickAccumulator -= 1f / 60f;
                for (var screen = 0; screen < 2; screen++)
                {
                    TickFace(screen);
                    var graph = graphs[screen];
                    if (graph != null && faces[screen] != null && graph.HasLayer("other", frame.Background))
                        graph.SetVisible("other", frame.Background, graph.CurrentAct(Eye, frame.Background) == 0 && graph.HasFinished(Eye, frame.Background));
                }
                if (transitionFrames > 0) transitionFrames--;
            }
            for (var screen = 0; screen < 2; screen++)
                graphs[screen]?.Advance(deltaSeconds);
            ApplyPortraitTransform(frame);
            if(fireflies!=null){fireflies.Advance(deltaSeconds,frame.Position);DrawFireflies(frame);}
            if (bubbles != null)
            {
                if (frame.Flag7) bubbles.Delay = .1f; //5a2c98 arms the centered steam source.
                bubbles.Advance(deltaSeconds, frame.Warmed, frame.Flag7);
                DrawBubbles(frame);
            }
        }
        private void ComputePortraitLayout(LovePlusLoverTravelDreamControl.Frame frame, out float fit, out float portraitY)
        {
            var isPhotoreal = LovePlusLoverTravelDreamControl.IsPhotoreal(scene);
            var artWidth = isPhotoreal ? 400f : 320f;
            var artHeight = isPhotoreal ? 808f : 658f;
            var rect = aperture.rect;
            fit = rect.width > 1f && rect.height > 1f
                ? Mathf.Max(rect.width / artWidth, rect.height / artHeight)
                : 1f;
            var maxPan = Mathf.Max(0f, artHeight * 0.5f * fit - rect.height * 0.5f);
            var rawY = frame != null ? -frame.Position * fit : 0f;
            portraitY = Mathf.Clamp(rawY, -maxPan, maxPan);
        }
        private void DrawFireflies(LovePlusLoverTravelDreamControl.Frame frame)
        {
            ComputePortraitLayout(frame, out var fit, out var portraitY);
            var effectivePosition = fit > 0.0001f ? -portraitY / fit : frame.Position;
            fireflyRoot.localScale=Vector3.one*fit;
            for(var i=0;i<20;i++)
            {
                var particle=fireflies.Particles[i];var image=fireflyImages[i];image.gameObject.SetActive(particle.Active);
                image.rectTransform.anchoredPosition=new Vector2(-particle.DisplayX,-particle.DisplayY-effectivePosition+frame.BaseOffset);
                image.rectTransform.localScale=Vector3.one*particle.Scale;
                image.color=new Color(1,1,1,particle.Alpha);
            }
        }
        private void ApplyPortraitTransform(LovePlusLoverTravelDreamControl.Frame frame)
        {
            ComputePortraitLayout(frame, out var fit, out var portraitY);
            for(var screen=0;screen<2;screen++)
            {
                var graph=graphs[screen];if(graph==null)continue;
                graph.Root.localEulerAngles=new Vector3(0,0,90);
                graph.Root.localScale=Vector3.one*(fit*sceneScale);
                graph.Root.anchoredPosition=new Vector2(0,portraitY);
            }
            if (blowButton != null && blowButton.gameObject.activeSelf) LayoutBlowButton();
        }
        public void DisposeFace()
        {
            for(var i=0;i<2;i++) { graphs[i]?.Dispose();graphs[i]=null;faces[i]=null;mouths[i]=null; }
            transitionFrames=0;
        }
        public void CleanupScene()
        {
            SetBlowInputActive(false);
            DisposeFace(); ClearFloatingEffects(); ClearBubbles();
        }
        private void ClearFloatingEffects()
        {
            fireflies=null;fireflyImages=null;
            if(fireflyRoot!=null){UnityEngine.Object.Destroy(fireflyRoot.gameObject);fireflyRoot=null;}
            if(fireflyMaterial!=null){UnityEngine.Object.Destroy(fireflyMaterial);fireflyMaterial=null;}
        }
        public void Dispose()
        {
            if (disposed) return;
            disposed = true;
            aperture.gameObject.SetActive(false);
            CleanupScene();
            ReleaseAuxiliary(0x16760000);
            ReleaseAuxiliary(0x167b0000);
            ReleaseAuxiliary(0x0ff50000);
            UnityEngine.Object.Destroy(aperture.gameObject);
        }
    }
}
