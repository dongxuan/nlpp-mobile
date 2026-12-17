using System;
using System.Collections;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using LovePlus.Content;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace LovePlus.Demo
{
    /// <summary>Runs before gameplay and its static resource caches are created.</summary>
    public sealed class LovePlusContentSetup : MonoBehaviour
    {
#if UNITY_IOS && !UNITY_EDITOR
        [DllImport("__Internal")]
        private static extern void lp_content_choose(string receiver, string cache);
        [DllImport("__Internal")]
        private static extern void lp_content_cancel();
        [DllImport("__Internal")]
        private static extern long lp_content_available_bytes(string path);
#endif
        public LovePlusContentScanResult ValidatedScan { get; private set; }

        private Action ready;
        private Action<LovePlusContentScanResult> validated;
        private string persistent;
        private string folder;
        private string stagedPackPath;
        private string requiredVersion = LovePlusOfflineContent.DefaultRequiredResourceVersion;
        private string message = "请选择完整资源包，程序将自动解压、校验，并在完成后重新启动游戏。全程无需联网。";
        private bool visible;
        private bool busy;
        private bool restarting;
        private volatile bool cancelled;
        private long completed;
        private long total;
        private Font font;
        private ResourceRequest fontRequest;
        private bool presentationEnabled = true;
        private bool destroyed;

        public void Begin(Action onReady, bool deferPresentation = false,
            Action<LovePlusContentScanResult> onValidated = null)
        {
            var timing = LovePlus.Models.LovePlusModelLoadTiming.Start();
            ready = onReady;
            validated = onValidated;
            presentationEnabled = !deferPresentation;
            requiredVersion = LovePlusOfflineContent.LoadRequiredResourceVersion();
            persistent = Application.persistentDataPath;
            message = BuildDefaultPromptMessage();
            var cache = Path.Combine(Application.temporaryCachePath, "loveplus-import");
            if (Directory.Exists(cache))
            {
                foreach (var leftover in Directory.GetFiles(cache, "selected-*.lpk")) File.Delete(leftover);
                foreach (var leftover in Directory.GetFiles(cache, "selected-*.lpcontent")) File.Delete(leftover);
            }
            folder = LovePlusOfflineContent.SelectedRoot(persistent);
#if UNITY_STANDALONE_WIN && !UNITY_EDITOR
            folder = ResolveStandaloneContentRoot(folder);
#endif
            // Gameplay requests its own font asynchronously after mounting. The
            // importer needs this font only when its UI actually becomes visible.
            LovePlus.Models.LovePlusModelLoadTiming.Mark(timing, "startup/setup-selection");
            var forceSetup = false;
#if UNITY_ANDROID && !UNITY_EDITOR
            using (var player = new AndroidJavaClass("com.unity3d.player.UnityPlayer"))
            using (var activity = player.GetStatic<AndroidJavaObject>("currentActivity"))
            using (var intent = activity.Call<AndroidJavaObject>("getIntent"))
            {
                forceSetup = intent.Call<bool>("getBooleanExtra", "loveplus.content_setup", false);
                intent.Call("removeExtra", "loveplus.content_setup");
            }
#endif
            var setupFlag = Path.Combine(persistent, "loveplus-content-setup.flag");
            if (File.Exists(setupFlag)) { forceSetup = true; File.Delete(setupFlag); }
            visible = forceSetup || !LovePlusResources.HasContentIndex(folder);
            if (!visible) LoadInstalledContent();
        }

        [UnityEngine.Scripting.Preserve]
        public void OnPackSelected(string path)
        {
            if (string.IsNullOrEmpty(path))
            {
                busy = false;
                message = BuildDefaultPromptMessage();
                return;
            }
            ImportPack(path);
        }

        [UnityEngine.Scripting.Preserve]
        public void OnPackError(string error)
        {
            message = error;
            busy = false;
        }

        [UnityEngine.Scripting.Preserve]
        public void OnPackCopyProgress(string value)
        {
            message = "正在读取本地资源文件… " + value + " MiB";
        }

        private async void ImportPack(string path)
        {
            busy = true;
            message = "正在校验并安装，请保留原资源包，直到安装成功。";
            var available = long.MaxValue;
#if UNITY_ANDROID && !UNITY_EDITOR
            using (var stat = new AndroidJavaObject("android.os.StatFs", persistent))
                available = stat.Call<long>("getAvailableBytes");
#elif UNITY_IOS && !UNITY_EDITOR
            available = lp_content_available_bytes(persistent);
#endif
            var imported = false;
            try
            {
#if UNITY_OPENHARMONY && !UNITY_EDITOR
                using (var bridge = new OpenHarmonyJSObject("LovePlusBridge"))
                    available = (long)bridge.Call<double>("freeBytes", persistent);
#endif
                if (available < 0) throw new IOException("无法读取设备剩余空间，请重试。");
                folder = await Task.Run(() => LovePlusOfflineContent.Import(path, persistent,
                    (done, length) => { Interlocked.Exchange(ref completed, done); Interlocked.Exchange(ref total, length); },
                    () => cancelled, available, requireComplete: true, minimumContentVersion: requiredVersion));
                imported = true;
                restarting = true;
                message = "资源安装完成，正在重新启动游戏…";
            }
            catch (Exception exception) { message = "导入未完成：" + exception.Message; }
            finally
            {
                // Only remove our picker cache or transient system Inbox drop, never the player's own source file.
                var fullPath = Path.GetFullPath(path);
                var cache = Path.GetFullPath(Path.Combine(Application.temporaryCachePath, "loveplus-import")) + Path.DirectorySeparatorChar;
                if (fullPath.StartsWith(cache, StringComparison.Ordinal) && File.Exists(fullPath))
                {
                    File.Delete(fullPath);
                }
                else if (imported && !string.IsNullOrEmpty(persistent))
                {
                    var inbox = Path.GetFullPath(Path.Combine(persistent, "Inbox")) + Path.DirectorySeparatorChar;
                    if (fullPath.StartsWith(inbox, StringComparison.Ordinal) && File.Exists(fullPath))
                        File.Delete(fullPath);
                }
                if (!imported)
                    stagedPackPath = LovePlusOfflineContent.FindStagedPack(persistent, requiredVersion);
                busy = imported;
            }
            if (imported) StartCoroutine(RestartGame());
        }

        private IEnumerator RestartGame()
        {
            // Import runs before BeginGame and before any external bundles mount.
            // Reload the startup scene so every gameplay component initializes afresh.
            yield return null;
            yield return SceneManager.LoadSceneAsync(gameObject.scene.buildIndex, LoadSceneMode.Single);
        }

        private string BuildDefaultPromptMessage()
        {
            stagedPackPath = LovePlusOfflineContent.FindStagedPack(persistent, requiredVersion);
            var expected = LovePlusOfflineContent.ExpectedPackFileName(requiredVersion);
            if (!string.IsNullOrEmpty(stagedPackPath))
            {
                return "已检测到应用目录内的资源包：" + Path.GetFileName(stagedPackPath) +
                       "。点击下方「直接安装应用目录内的资源包」即可自动解压、校验并启动游戏。";
            }
#if UNITY_IOS && !UNITY_EDITOR
            return "请选择完整资源包 " + expected +
                   "（也可先将资源包放入系统「文件 → 我的 iPhone → NLPP」目录后直接安装），程序将自动解压、校验并重新启动游戏。";
#else
            return "请选择完整资源包 " + expected + "，程序将自动解压、校验，并在完成后重新启动游戏。全程无需联网。";
#endif
        }

        private void InstallStagedPack()
        {
            if (busy) return;
            stagedPackPath = LovePlusOfflineContent.FindStagedPack(persistent, requiredVersion);
            if (string.IsNullOrEmpty(stagedPackPath) || !File.Exists(stagedPackPath))
            {
                stagedPackPath = null;
                message = "未在应用目录中找到资源包，请重新放入或点击「选择资源包」。";
                return;
            }
            cancelled = false;
            Interlocked.Exchange(ref completed, 0);
            Interlocked.Exchange(ref total, 0);
            ImportPack(stagedPackPath);
        }

        private void OnApplicationFocus(bool hasFocus)
        {
            if (!hasFocus || !visible || busy || string.IsNullOrEmpty(persistent)) return;
            var previousStaged = stagedPackPath;
            stagedPackPath = LovePlusOfflineContent.FindStagedPack(persistent, requiredVersion);
            if (!string.Equals(previousStaged, stagedPackPath, StringComparison.Ordinal) &&
                !string.IsNullOrEmpty(stagedPackPath))
            {
                message = BuildDefaultPromptMessage();
            }
        }

        private void PickPack()
        {
#if (UNITY_ANDROID || UNITY_IOS || UNITY_OPENHARMONY) && !UNITY_EDITOR
            busy = true;
            cancelled = false;
            message = "请选择 " + LovePlusOfflineContent.ExpectedPackFileName(requiredVersion) + " 文件。";
            Interlocked.Exchange(ref completed, 0);
            Interlocked.Exchange(ref total, 0);
#if UNITY_ANDROID
            using (var picker = new AndroidJavaClass("dev.loveplus.content.ContentPicker"))
                picker.CallStatic("choose", gameObject.name,
                    Path.Combine(Application.temporaryCachePath, "loveplus-import"));
#elif UNITY_OPENHARMONY
            try
            {
                var cache = Path.Combine(Application.temporaryCachePath, "loveplus-import");
                Directory.CreateDirectory(cache);
                using var bridge = new OpenHarmonyJSObject("LovePlusBridge");
                bridge.Call("choose", gameObject.name,
                    Path.Combine(cache, "selected-" + Guid.NewGuid().ToString("N") + ".lpk"));
            }
            catch (Exception e) { OnPackError("无法打开文件选择器：" + e.Message); }
#else
            lp_content_choose(gameObject.name, Path.Combine(Application.temporaryCachePath, "loveplus-import"));
#endif
#else
            message = "在手机上选择 .lpk 文件；编辑器使用 resource 目录。";
#endif
        }

        private async void LoadInstalledContent()
        {
            busy = true;
            message = "正在检查资源目录…";
            LovePlusOfflineContent.PreparedMount prepared = null;
            try
            {
                var chosen = Path.GetFullPath(folder.Trim());
                var timing = LovePlus.Models.LovePlusModelLoadTiming.Start();
                prepared = await Task.Run(() =>
                {
                    var result = LovePlusOfflineContent.ValidateRootAndPrepareMount(chosen);
                    try
                    {
                        LovePlusOfflineContent.ValidateInstalledPackVersion(chosen, requiredVersion);
                        return result;
                    }
                    catch
                    {
                        result.Dispose();
                        throw;
                    }
                });
                if (destroyed)
                {
                    prepared.Dispose();
                    return;
                }
                ValidatedScan = prepared.Scan;
                LovePlus.Models.LovePlusModelLoadTiming.Mark(timing, "startup/content-validation");
                // Only detached, verified file data may prepare here. Unity
                // resources and gameplay still wait for successful mounting.
                validated?.Invoke(ValidatedScan);
                var handoff = prepared;
                prepared = null;
                StartCoroutine(Mount(chosen, handoff));
            }
            catch (Exception exception)
            {
                prepared?.Dispose();
                if (destroyed) return;
                message = exception.Message; busy = false; visible = true;
            }
        }

        private IEnumerator Mount(string chosen, LovePlusOfflineContent.PreparedMount prepared)
        {
            var timing = LovePlus.Models.LovePlusModelLoadTiming.Start();
            message = "正在加载资源索引…";
            var operation = LovePlusResources.Mount(chosen, prepared);
            try
            {
                while (true)
                {
                    object current;
                    try
                    {
                        if (!operation.MoveNext()) break;
                        current = operation.Current;
                    }
                    catch (Exception exception)
                    {
                        message = exception.Message;
                        busy = false;
                        visible = true;
                        yield break;
                    }
                    yield return current;
                }
            }
            finally { operation.DisposeIfPossible(); }
            LovePlus.Models.LovePlusModelLoadTiming.Mark(timing, "startup/content-mount");
            LovePlusOfflineContent.SelectValidatedRoot(persistent, chosen);
            visible = false;
            busy = false;
            ready();
            Destroy(this);
        }

        public void RevealPresentation() => presentationEnabled = true;

        private void OnDestroy()
        {
            destroyed = true;
            cancelled = true;
            validated = null;
            ready = null;
        }

#if UNITY_STANDALONE_WIN && !UNITY_EDITOR
        private static string ResolveStandaloneContentRoot(string selectedRoot)
        {
            var envRoot = Environment.GetEnvironmentVariable("LOVEPLUS_EXTERNAL_CONTENT_ROOT");
            if (!string.IsNullOrWhiteSpace(envRoot))
            {
                var normalized = TryNormalizeStandaloneRoot(envRoot);
                if (!string.IsNullOrEmpty(normalized)) return normalized;
            }
            if (LovePlusResources.HasContentIndex(selectedRoot))
                return selectedRoot;
            var dir = Path.GetFullPath(Path.Combine(Application.dataPath, ".."));
            for (var depth = 0; depth <= 3 && !string.IsNullOrEmpty(dir); depth++)
            {
                var candidate = Path.Combine(dir, "resource");
                if (LovePlusResources.HasContentIndex(candidate))
                    return candidate;
                var parent = Path.GetDirectoryName(dir);
                if (string.Equals(parent, dir, StringComparison.Ordinal)) break;
                dir = parent;
            }
            return selectedRoot;
        }

        private static string TryNormalizeStandaloneRoot(string rawPath)
        {
            var full = Path.GetFullPath(rawPath.Trim());
            if (LovePlusResources.HasContentIndex(full)) return full;
            var parent = Path.GetDirectoryName(full);
            if (!string.IsNullOrEmpty(parent) && LovePlusResources.HasContentIndex(parent))
                return parent;
            return null;
        }
#endif

        private void OnGUI()
        {
            if (!visible || !presentationEnabled) return;
            if (font == null)
            {
                fontRequest ??= Resources.LoadAsync<Font>(LovePlusFonts.FallbackResource);
                if (fontRequest.isDone)
                {
                    font = fontRequest.asset as Font;
                    LovePlusFonts.Configure(LovePlusGameSettingsStore.Load(), font);
                }
            }
            font = LovePlusFonts.Current(LovePlusFontRole.Interface) ?? font;
            var previous = GUI.matrix;
            GUI.DrawTexture(new Rect(0, 0, Screen.width, Screen.height), Texture2D.whiteTexture);
#if UNITY_OPENHARMONY && !UNITY_EDITOR
            var view = LovePlusHarmonyDisplay.Viewport;
            var origin = new Vector3(view.xMin * Screen.width, (1f - view.yMax) * Screen.height, 0f);
            GUI.matrix = Matrix4x4.TRS(origin, Quaternion.identity, Vector3.one * (view.width * Screen.width / 480f));
#else
            GUI.matrix = Matrix4x4.Scale(Vector3.one * (Screen.width / 480f));
#endif
            var label = new GUIStyle(GUI.skin.label) { font = font, fontSize = 19, wordWrap = true };
            label.normal.textColor = new Color(0.15f, 0.3f, 0.3f);
            var button = new GUIStyle(GUI.skin.button) { font = font, fontSize = 20 };
            GUI.Label(new Rect(24, 70, 432, 55), "LovePlus 离线资源", label);
            GUI.Label(new Rect(24, 130, 432, 155), message, label);
            if (busy && Interlocked.Read(ref total) > 0)
                GUI.Label(new Rect(24, 285, 432, 40),
                    $"{Interlocked.Read(ref completed) / 1048576} / {Interlocked.Read(ref total) / 1048576} MiB", label);
            var nextY = 340f;
            GUI.enabled = !busy;
            if (!string.IsNullOrEmpty(stagedPackPath))
            {
                if (GUI.Button(new Rect(24, nextY, 432, 55), "直接安装应用目录内的资源包", button)) InstallStagedPack();
                nextY += 68f;
            }
            if (GUI.Button(new Rect(24, nextY, 432, 55), "选择资源包", button)) PickPack();
            nextY += 68f;
            GUI.enabled = true;
            if (busy && !restarting && GUI.Button(new Rect(24, nextY, 432, 50), "取消导入", button))
            {
                cancelled = true;
#if UNITY_ANDROID && !UNITY_EDITOR
                using (var picker = new AndroidJavaClass("dev.loveplus.content.ContentPicker")) picker.CallStatic("cancel");
#elif UNITY_IOS && !UNITY_EDITOR
                lp_content_cancel();
#elif UNITY_OPENHARMONY && !UNITY_EDITOR
                using var bridge = new OpenHarmonyJSObject("LovePlusBridge");
                bridge.Call("cancel");
#endif
            }
            GUI.matrix = previous;
        }
    }

    internal static class LovePlusEnumeratorDisposal
    {
        internal static void DisposeIfPossible(this IEnumerator value) => (value as IDisposable)?.Dispose();
    }
}
