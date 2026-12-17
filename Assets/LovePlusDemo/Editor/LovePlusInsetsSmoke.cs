using System;
using System.IO;
using System.Reflection;
using UnityEditor;
using LovePlus.Scenario;
using UnityEngine;
using UnityEngine.UI;
using Object = UnityEngine.Object;

namespace LovePlus.Demo.Editor
{
    public static class LovePlusInsetsSmoke
    {
        public static async void Run()
        {
            try
            {
                var root = Environment.GetEnvironmentVariable("LOVEPLUS_EXTERNAL_CONTENT_ROOT");
                if (File.Exists(Path.Combine(root, "rom-index.json"))) root = Directory.GetParent(root).FullName;
                var mount = LovePlus.Content.LovePlusResources.Mount(root);
                while (mount.MoveNext()) await System.Threading.Tasks.Task.Yield();
                var dir = Path.GetFullPath("Builds/tmp/insets");
                Directory.CreateDirectory(dir);
                Verify(dir);
                Debug.Log("INSETS_OK");
                EditorApplication.Exit(0);
            }
            catch (Exception ex) { Debug.LogException(ex); EditorApplication.Exit(1); }
        }

        private static void Verify(string dir)
        {
            const int w = 1080, h = 2460;
            var root = new GameObject("Portrait",typeof(RectTransform),typeof(Canvas));
            var bounds = (RectTransform)root.transform;
            bounds.sizeDelta = new Vector2(240, h / 4.5f);
            root.GetComponent<Canvas>().renderMode = RenderMode.WorldSpace;
            var camera = new GameObject("Capture",typeof(Camera)).GetComponent<Camera>();
            var old = RenderTexture.active;
            var target = new RenderTexture(w,h,24);
            try
            {
                camera.transform.position = new Vector3(0,0,-10);
                camera.orthographic = true;
                camera.orthographicSize = h / 9f;
                camera.backgroundColor = new Color32(102,156,179,255);
                camera.clearFlags = CameraClearFlags.SolidColor;
                camera.targetTexture = target;
                camera.cullingMask = 1 << 30;
                var font = LovePlusFonts.Current(LovePlusFontRole.Interface);
                var safe = (RectTransform)new GameObject("Safe", typeof(RectTransform)).transform;
                safe.SetParent(bounds,false);
                safe.gameObject.AddComponent<LovePlusSafeArea>();
                using var panel = new LovePlusLplusHomePanel(safe,font,(c,i)=>"",()=>{},tools:()=>{},titleParent:bounds);
                var title = panel.TitleBar;
                var gallery = new LovePlusGalleryMenuStyle(font);
                var heading = gallery.Header(bounds, "图集", screen: true);
                var galleryBar = heading.GetComponent<LovePlusTitleBar>();
                heading.gameObject.SetActive(false);
                title.Label.text = "班会";
                title.transform.Find("Lplus Date").GetComponent<Text>().text = "12/14（一） PM 02:58";
                var apply = typeof(LovePlusTitleBar).GetMethod("ApplyScreenInsets", BindingFlags.Instance|BindingFlags.NonPublic);
                var host = new GameObject("Room test");
                host.SetActive(false);
                host.transform.SetParent(root.transform, false);
                var demo = host.AddComponent<LovePlusDemoBootstrap>();
                const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic;
                var type = typeof(LovePlusDemoBootstrap);
                type.GetField("canvas",flags).SetValue(demo,root.GetComponent<Canvas>());
                type.GetField("safeAreaRoot",flags).SetValue(demo,safe);
                type.GetField("uiFont",flags).SetValue(demo,font);
                type.GetMethod("EnsureRoomEnvironmentCreated",flags).Invoke(demo,null);
                var shell = (GameObject)type.GetField("loverRoomShellRoot",flags).GetValue(demo);
                var chrome = (RectTransform)shell.transform.Find("Lover Room Safe Area");
                var header = (RectTransform)chrome.Find("Room Page Header");
                var setTitle = type.GetMethod("SetLoverRoomPageTitle",flags);
                var mailHost = (RectTransform)new GameObject("Native Mail",typeof(RectTransform)).transform;
                mailHost.SetParent(bounds,false);
                mailHost.anchorMin=Vector2.zero; mailHost.anchorMax=Vector2.one;
                mailHost.offsetMin=mailHost.offsetMax=Vector2.zero;
                var mail = mailHost.gameObject.AddComponent<LovePlusFriendMailUi>();
                var saves = Path.Combine(Path.GetTempPath(),"mail-insets-" + Guid.NewGuid().ToString("N"));
                mail.Initialize(new LovePlusPersistentSession(new LovePlusJsonSaveStore(saves)),font,_=>{},()=>{});
                var todo = host.AddComponent<LovePlusTodoUi>();
                var todoType = typeof(LovePlusTodoUi);
                todoType.GetField("ownerRoot",flags).SetValue(todo,root);
                todoType.GetField("font",flags).SetValue(todo,font);
                var data = (GameObject)todoType.GetMethod("CreatePage",flags).Invoke(todo,new object[]{"Data","我的数据"});
                data.SetActive(false);
                var refresh = typeof(LovePlusSafeArea).GetMethod("RefreshIcon",flags);
                foreach (var (top,bottom) in new[] { (122,0), (170,82), (0,0) })
                {
                    var screen = new Rect(0,bottom,w,h-top-bottom);
                    LovePlusSafeArea.CalculateAnchors(screen,w,h,out var min,out var max);
                    safe.anchorMin=min; safe.anchorMax=max;
                    safe.offsetMin=safe.offsetMax=Vector2.zero;
                    apply.Invoke(title, new object[] { screen,w,h });
                    apply.Invoke(galleryBar, new object[] { screen,w,h });
                    if (Mathf.Abs((heading.anchoredPosition.y + 13)*4.5f + top) > .1f ||
                        (heading.Find("Title Safe Extension")?.gameObject.activeSelf == true) != (top > 0))
                        throw new Exception("Gallery title inset mismatch");
                    foreach (var tr in root.GetComponentsInChildren<Transform>(true)) tr.gameObject.layer=30;
                    Canvas.ForceUpdateCanvases();
                    var r = (RectTransform)title.transform;
                    if (Mathf.Abs((r.anchoredPosition.y + 13)*4.5f + top) > .1f)
                        throw new Exception("Title inset mismatch");
                    var exit = (RectTransform)panel.Root.transform.Find("Lplus Exit");
                    var corners = new Vector3[4];
                    exit.GetWorldCorners(corners);
                    if (camera.WorldToScreenPoint(corners[0]).y < bottom - 1) throw new Exception("Footer outside safe area");
                    camera.Render();
                    RenderTexture.active = target;
                    var shot = new Texture2D(w,h,TextureFormat.RGB24,false);
                    shot.ReadPixels(new Rect(0,0,w,h),0,0); shot.Apply();
                    File.WriteAllBytes(Path.Combine(dir, "top-" + top + ".png"),shot.EncodeToPNG());
                    if (top>0 && shot.GetPixel(w/2,h-top/2).r < .95f) throw new Exception("Title gap");
                    void CaptureHeader(string name)
                    {
                        foreach (var tr in root.GetComponentsInChildren<Transform>(true)) tr.gameObject.layer=30;
                        Canvas.ForceUpdateCanvases();
                        camera.Render();
                        RenderTexture.active = target;
                        var crop = new Texture2D(w,300,TextureFormat.RGB24,false);
                        crop.ReadPixels(new Rect(0,h-300,w,300),0,0); crop.Apply();
                        File.WriteAllBytes(Path.Combine(dir,name+"-"+top+".png"),crop.EncodeToPNG());
                        Object.DestroyImmediate(crop);
                    }
                    void VerifyCorner(RectTransform area, string path)
                    {
                        var icon = (RectTransform)area.Find(path);
                        void Check(float x, int expected)
                        {
                            refresh.Invoke(area.GetComponent<LovePlusSafeArea>(),
                                new object[]{w,h,new[]{new Rect(x,h-top,80,top)}});
                            icon.GetWorldCorners(corners);
                            var gap = h-camera.WorldToScreenPoint(corners[1]).y;
                            if (Mathf.Abs(gap-expected-9)>1)
                                throw new Exception(path+" icon gap "+gap+" expected "+(expected+9));
                        }
                        Check(40,top);
                        Check(w/2-40,0);
                    }
                    CaptureHeader("study");
                    title.gameObject.SetActive(false);
                    shell.SetActive(true);
                    chrome.anchorMin=min; chrome.anchorMax=max;
                    chrome.offsetMin=chrome.offsetMax=Vector2.zero;
                    foreach (var page in new[] { "日程", "邮件", "电话", "日程" })
                    {
                        setTitle.Invoke(demo,new object[] { page });
                        Canvas.ForceUpdateCanvases();
                        VerifyCorner(chrome,"Room Page Header/Room Page Icon");
                        if (page=="电话") CaptureHeader("telephone");
                        header.GetWorldCorners(corners);
                        if (header.parent != chrome || Mathf.Abs(camera.WorldToScreenPoint(corners[1]).y - (h-top)) > 1)
                            throw new Exception("Room header inset mismatch: " + page);
                        ((RectTransform)header.Find("Scene Caption")).GetWorldCorners(corners);
                        if (camera.WorldToScreenPoint(corners[1]).y > h-top+1)
                            throw new Exception("Room caption outside safe area: " + page);
                    }
                    CaptureHeader("schedule");
                    shell.SetActive(false);
                    mailHost.gameObject.SetActive(true);
                    foreach (var open in new Action[] {mail.ShowMenu,mail.ShowInbox,mail.ShowMenu})
                    {
                        open();
                        var area = mailHost.GetComponentInChildren<LovePlusSafeArea>();
                        if (!area) throw new Exception("Missing native mail safe root");
                        var page = (RectTransform)area.transform;
                        page.anchorMin=min; page.anchorMax=max;
                        page.offsetMin=page.offsetMax=Vector2.zero;
                        Canvas.ForceUpdateCanvases();
                        VerifyCorner(page,"Header Icon");
                        foreach (var part in new[] {"Header White"})
                        {
                            ((RectTransform)page.Find(part)).GetWorldCorners(corners);
                            if (camera.WorldToScreenPoint(corners[1]).y > h-top+1)
                                throw new Exception("Mail outside inset: "+part);
                        }
                        CaptureHeader("mail-"+mail.CurrentPage);
                    }
                    mailHost.gameObject.SetActive(false);
                    data.SetActive(true);
                    var dataPage = (RectTransform)data.transform;
                    dataPage.anchorMin=min; dataPage.anchorMax=max;
                    dataPage.offsetMin=dataPage.offsetMax=Vector2.zero;
                    VerifyCorner(dataPage,"Header/Clipboard Icon");
                    ((RectTransform)dataPage.Find("Header/Header Title")).GetWorldCorners(corners);
                    if (camera.WorldToScreenPoint(corners[1]).y > h-top+1)
                        throw new Exception("My Data title outside safe area");
                    CaptureHeader("data");
                    data.SetActive(false);
                    title.gameObject.SetActive(true);
                    Object.DestroyImmediate(shot);
                }
            }
            finally
            {
                RenderTexture.active = old;
                camera.targetTexture = null;
                Object.DestroyImmediate(target);
                Object.DestroyImmediate(camera.gameObject);
                Object.DestroyImmediate(root);
            }
        }
    }
}
