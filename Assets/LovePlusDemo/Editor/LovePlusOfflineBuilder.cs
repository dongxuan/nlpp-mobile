using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using LovePlus.Content;
using Newtonsoft.Json;
using UnityEditor;
using UnityEditor.Build.Reporting;
using UnityEngine;

namespace LovePlus.Demo.Editor
{
    public static class LovePlusOfflineBuilder
    {
        private const string Source = "Assets/LovePlusContent/";
        private static readonly string[] Boot = { "Shaders/", "Fonts/", "UI/Startup/", "HighDefinition/UI/Startup/" };
        private static readonly string[] GreenBaseCategories = { "typography" };
        private static readonly string[] OptionalHdCategories =
        {
            "highdefinition", "highdefinition-backgrounds", "highdefinition-eventsprites",
            "highdefinition-ui", "highdefinition-ui-schedule"
        };

        private static readonly string[] LooseExtraCategories =
        {
            "typography", "highdefinition", "highdefinition-backgrounds",
            "highdefinition-eventsprites", "highdefinition-ui", "highdefinition-ui-schedule"
        };

        internal static string DefaultBundleOutput(BuildTarget target) =>
            Path.Combine("Builds", "compiled", target == BuildTarget.iOS ? "ios" : "android");

        [MenuItem("LovePlus/Release/Build Offline Android Bundles")]
        public static void BuildBundles() => BuildBundles(BuildTarget.Android);

        [MenuItem("LovePlus/Release/Build Offline iOS Bundles")]
        public static void BuildIosBundles() => BuildBundles(BuildTarget.iOS);

        public static void BuildGreenBaseBundlesFromCommandLine()
        {
            var output = Environment.GetEnvironmentVariable("LOVEPLUS_RELEASE_OUTPUT");
            if (string.IsNullOrWhiteSpace(output))
                throw new InvalidOperationException("Set LOVEPLUS_RELEASE_OUTPUT for green-zone base bundle build.");
            var target = string.Equals(Environment.GetEnvironmentVariable("LOVEPLUS_BUILD_TARGET"), "iOS", StringComparison.OrdinalIgnoreCase)
                ? BuildTarget.iOS : BuildTarget.Android;
            BuildBundles(target, output, bundleProfile: "green-base");
        }

        public static void BuildOptionalHdBundlesFromCommandLine()
        {
            var output = Environment.GetEnvironmentVariable("LOVEPLUS_RELEASE_OUTPUT");
            if (string.IsNullOrWhiteSpace(output))
                throw new InvalidOperationException("Set LOVEPLUS_RELEASE_OUTPUT for optional HD bundle build.");
            var target = string.Equals(Environment.GetEnvironmentVariable("LOVEPLUS_BUILD_TARGET"), "iOS", StringComparison.OrdinalIgnoreCase)
                ? BuildTarget.iOS : BuildTarget.Android;
            BuildBundles(target, output, bundleProfile: "hd-optional");
        }

        internal static void BuildScheduleIconBundles(string output) =>
            BuildBundles(BuildTarget.Android, output, "HighDefinition/UI/Schedule/");

        public static void BuildScheduleIconBundlesFromCommandLine()
        {
            var output = Environment.GetEnvironmentVariable("LOVEPLUS_RELEASE_OUTPUT");
            if (string.IsNullOrWhiteSpace(output))
                throw new InvalidOperationException("Set LOVEPLUS_RELEASE_OUTPUT for the scoped Android schedule build.");
            BuildScheduleIconBundles(Path.Combine(output, "schedule-bundles"));
        }

        public static void BuildNativePresentationBundlesFromCommandLine()
        {
            var output = Environment.GetEnvironmentVariable("LOVEPLUS_RELEASE_OUTPUT");
            if (string.IsNullOrWhiteSpace(output))
                throw new InvalidOperationException("Set LOVEPLUS_RELEASE_OUTPUT for scoped Android presentation bundles.");
            BuildBundles(BuildTarget.Android, Path.Combine(output, "native-bundles"), categoryFilter: "native");
            BuildBundles(BuildTarget.Android, Path.Combine(output, "character-bundles"), "Characters/",
                bundleFilter: "unity/characters-000.bundle");
        }

        public static void BuildTitleRuntimeBundlesFromCommandLine()
        {
            var output = Environment.GetEnvironmentVariable("LOVEPLUS_RELEASE_OUTPUT");
            if (string.IsNullOrWhiteSpace(output))
                throw new InvalidOperationException("Set LOVEPLUS_RELEASE_OUTPUT for the Title Runtime catalog build.");
            BuildBundles(BuildTarget.Android, Path.Combine(output, "title-runtime-bundles"), "Runtime/");
            LovePlusTitleRuntimeBundleSmokeTest.Run(Path.Combine(output, "title-runtime-bundles"));
        }

        public static void BuildHighDefinitionSceneBundlesFromCommandLine()
        {
            var output = Environment.GetEnvironmentVariable("LOVEPLUS_RELEASE_OUTPUT");
            if (string.IsNullOrWhiteSpace(output))
                throw new InvalidOperationException("Set LOVEPLUS_RELEASE_OUTPUT for the scoped Android background and CG build.");
            BuildBundles(BuildTarget.Android, Path.Combine(output, "hd-background-bundles"), "HighDefinition/Backgrounds/");
            BuildBundles(BuildTarget.Android, Path.Combine(output, "hd-event-sprite-bundles"), "HighDefinition/EventSprites/");
        }

        private static void BuildBundles(BuildTarget target, string output = null, string relativePrefix = null,
            string categoryFilter = null, string bundleFilter = null, string bundleProfile = null)
        {
            bundleProfile = bundleProfile ?? Environment.GetEnvironmentVariable("LOVEPLUS_BUNDLE_PROFILE") ?? "full";
            if (bundleProfile == "full")
            {
                if (LovePlusBuildPreflightAudit.VerifyExtractedSources)
                    LovePlusGalleryUiAssets.ValidateCapsuleSource();
                else
                    LovePlusGalleryUiAssets.ValidateStagedUnityAssets();
            }
            output = output ?? DefaultBundleOutput(target);
            if (target == BuildTarget.Android)
                EditorUserBuildSettings.androidBuildSubtarget = MobileTextureSubtarget.ASTC;
            if (!Directory.Exists(Source + "LovePlusDemo"))
                throw new InvalidOperationException("Run python3 -m tools.LovePlusOfflineRelease organize first.");
            if (EditorUserBuildSettings.activeBuildTarget != target &&
                !EditorUserBuildSettings.SwitchActiveBuildTarget(BuildPipeline.GetBuildTargetGroup(target), target))
                throw new InvalidOperationException("Cannot switch to " + target + "; check Unity platform support.");
            AssetDatabase.Refresh(ImportAssetOptions.ForceSynchronousImport);
            Directory.CreateDirectory(output);
            var pathPrefix = relativePrefix == null ? Source : Source + "LovePlusDemo/" + relativePrefix;
            var paths = AssetDatabase.GetAllAssetPaths().Where(p => p.StartsWith(pathPrefix, StringComparison.Ordinal) &&
                !Directory.Exists(p) && Path.GetExtension(p) != ".meta" && Path.GetExtension(p) != ".md" &&
                !p.Contains("/Samples/")).OrderBy(p => p, StringComparer.Ordinal).ToArray();
            var objectTextures = paths.Where(path => path.StartsWith(Source + "LovePlusDemo/TownMap/Objects/", StringComparison.Ordinal) &&
                path.EndsWith(".png", StringComparison.OrdinalIgnoreCase)).ToArray();
            foreach (var path in objectTextures)
                if (AssetDatabase.LoadAssetAtPath<Texture2D>(path) == null)
                    throw new InvalidDataException("Map object requires Texture2D: " + path +
                        "; imported as " + AssetDatabase.GetMainAssetTypeAtPath(path));
            Debug.Log("LOVEPLUS_TOWNMAP_TEXTURE_CONTRACT_OK: count=" + objectTextures.Length);
            var assets = new List<LovePlusUnityAsset>();
            var groups = new Dictionary<string, List<string>>();
            var shardSizes = new Dictionary<string, long>();
            var shardNumbers = new Dictionary<string, int>();
            foreach (var path in paths)
            {
                var relative = path.Substring((Source + "LovePlusDemo/").Length);
                if (Boot.Any(prefix => relative.StartsWith(prefix, StringComparison.Ordinal))) continue;
                var parts = relative.Split('/');
                var category = parts.Length == 1 ? "native" : parts[0].ToLowerInvariant();
                if (category == "highdefinition" && parts.Length > 2) category += "-" + parts[1].ToLowerInvariant();
                if (relative.StartsWith("HighDefinition/UI/Schedule/", StringComparison.Ordinal))
                    category = "highdefinition-ui-schedule";
                if (bundleProfile == "green-base" && !GreenBaseCategories.Contains(category)) continue;
                if (bundleProfile == "hd-optional" && !OptionalHdCategories.Contains(category)) continue;
                if (bundleProfile == "non-rom" && !GreenBaseCategories.Contains(category) && !OptionalHdCategories.Contains(category)) continue;
                // By default, skip bundling HD images and Typography fonts; they load directly as loose files under extra/.
                if (bundleProfile == "full" && categoryFilter == null &&
                    Environment.GetEnvironmentVariable("LOVEPLUS_BUNDLE_LOOSE_EXTRA") != "1" &&
                    LooseExtraCategories.Contains(category))
                {
                    continue;
                }
                if (categoryFilter != null && category != categoryFilter) continue;
                var prefix = category == "audio" ? "audio/unity/" : "unity/";
                var key = prefix + category;
                shardSizes.TryGetValue(key, out var size);
                shardNumbers.TryGetValue(key, out var number);
                var bytes = new FileInfo(path).Length;
                if (size > 0 && size + bytes > 64 * 1024 * 1024) { number++; size = 0; }
                shardSizes[key] = size + bytes;
                shardNumbers[key] = number;
                var bundle = key + "-" + number.ToString("000") + ".bundle";
                if (!groups.TryGetValue(bundle, out var list)) groups.Add(bundle, list = new List<string>());
                list.Add(path);
                var resource = path.Substring(Source.Length);
                resource = resource.Substring(0, resource.Length - Path.GetExtension(resource).Length);
                assets.Add(new LovePlusUnityAsset { resource = resource, bundle = bundle, address = path.ToLowerInvariant() });
            }
            if (bundleFilter != null)
            {
                // Classify the complete category first so its existing shard
                // boundaries and addresses remain stable, then build only the
                // requested shard. Filtering files before sharding would pack
                // a different asset set into an existing bundle identity.
                if (!groups.ContainsKey(bundleFilter))
                    throw new InvalidDataException("Requested bundle has no source assets: " + bundleFilter);
                foreach (var key in groups.Keys.Where(key => key != bundleFilter).ToArray()) groups.Remove(key);
                assets.RemoveAll(asset => asset.bundle != bundleFilter);
            }
            var duplicate = assets.GroupBy(a => a.resource).FirstOrDefault(g => g.Count() > 1);
            if (duplicate != null) throw new InvalidDataException("Duplicate logical resource ID: " + duplicate.Key);
            var builds = groups.Select(pair => new AssetBundleBuild { assetBundleName = pair.Key, assetNames = pair.Value.ToArray() }).ToArray();
            var manifest = BuildPipeline.BuildAssetBundles(output, builds,
                BuildAssetBundleOptions.ChunkBasedCompression | BuildAssetBundleOptions.StrictMode,
                target);
            if (manifest == null) throw new InvalidOperationException("AssetBundle build failed.");
            var records = groups.Keys.OrderBy(p => p).Select(p => new LovePlusUnityBundle {
                path = p, size = new FileInfo(Path.Combine(output, p)).Length, sha256 = Hash(Path.Combine(output, p))
            }).ToArray();
            var index = new LovePlusUnityIndex { schema = "loveplus-unity-index-v1", target = target.ToString(),
                unityVersion = Application.unityVersion, assets = assets.ToArray(), bundles = records };
            File.WriteAllText(Path.Combine(output, "unity-index.json"), JsonConvert.SerializeObject(index));
            Debug.Log($"LOVEPLUS_OFFLINE_BUNDLES_OK: assets={assets.Count}, bundles={records.Length}, bytes={records.Sum(r => r.size)}");
        }

        public static void BuildFromCommandLine()
        {
            BuildBundles();
            BuildApkFromCommandLine();
        }

        public static void BuildIosFromCommandLine()
        {
            BuildIosBundles();
            BuildIosPlayerFromCommandLine();
        }

        [MenuItem("LovePlus/Release/Export Offline iOS Xcode Project")]
        public static void BuildIosPlayerFromCommandLine()
        {
            if (EditorUserBuildSettings.activeBuildTarget != BuildTarget.iOS)
                throw new InvalidOperationException("Select iOS before exporting; use -buildTarget iOS on the command line.");
            if (!File.Exists("Assets/Plugins/iOS/libloveplus_vorbis.a"))
                throw new FileNotFoundException("Build Vorbis first: python3 -m tools.LovePlusBuildVorbis --platform ios");
            var output = Environment.GetEnvironmentVariable("LOVEPLUS_RELEASE_OUTPUT") ?? "Builds/iOS/local";
            Directory.CreateDirectory(output);
            var androidVersionCode = PlayerSettings.Android.bundleVersionCode;
            LovePlusDemoBuilder.ApplyPlayerSettings();
            PlayerSettings.Android.bundleVersionCode = androidVersionCode;
            LovePlusDemoBuilder.ApplyIosDevelopmentSettings();
            PlayerSettings.bundleVersion = Environment.GetEnvironmentVariable("LOVEPLUS_RELEASE_VERSION") ?? "1.0.5";
            PlayerSettings.iOS.buildNumber = Environment.GetEnvironmentVariable("LOVEPLUS_RELEASE_VERSION_CODE") ?? "1050";
            var identifier = Environment.GetEnvironmentVariable("LOVEPLUS_IOS_BUNDLE_ID");
            if (!string.IsNullOrWhiteSpace(identifier))
                PlayerSettings.SetApplicationIdentifier(BuildTargetGroup.iOS, identifier);
            var development = Environment.GetEnvironmentVariable("LOVEPLUS_RELEASE_DEVELOPMENT") == "1";
            PlayerSettings.SetIl2CppCompilerConfiguration(BuildTargetGroup.iOS,
                development ? Il2CppCompilerConfiguration.Debug : Il2CppCompilerConfiguration.Release);
            PlayerSettings.SetIl2CppCodeGeneration(UnityEditor.Build.NamedBuildTarget.iOS,
                UnityEditor.Build.Il2CppCodeGeneration.OptimizeSpeed);
            BuildReport report = null;
            void RunIosBuild() => report = BuildPipeline.BuildPlayer(new BuildPlayerOptions {
                scenes = new[] { "Assets/LovePlusDemo/Scenes/LovePlusDemo.unity" },
                target = BuildTarget.iOS, locationPathName = Path.Combine(output, "Xcode"),
                options = development ? BuildOptions.Development | BuildOptions.AllowDebugging : BuildOptions.None
            });
            if (development) RunIosBuild();
            else LovePlusDemoBuilder.WithPresentationLogPolicy(RunIosBuild);
            if (report.summary.result != BuildResult.Succeeded)
                throw new InvalidOperationException("Offline iOS export failed.");
            var leaked = report.packedAssets.SelectMany(p => p.contents).Select(c => c.sourceAssetPath)
                .Where(p => !string.IsNullOrEmpty(p) && p.StartsWith(Source, StringComparison.Ordinal) &&
                    !Boot.Any(b => p.StartsWith(Source + "LovePlusDemo/" + b, StringComparison.Ordinal))).ToArray();
            if (leaked.Length > 0)
                throw new InvalidOperationException("External resource leaked into iOS player: " + string.Join(", ", leaked.Take(10)));
            Debug.Log("LOVEPLUS_OFFLINE_IOS_EXPORT_OK: " + Path.GetFullPath(Path.Combine(output, "Xcode")));
        }

#if UNITY_OPENHARMONY
        [MenuItem("LovePlus/Release/Export Offline OpenHarmony Project")]
        public static void BuildOpenHarmonyFromCommandLine()
        {
            const string output = "Builds/OpenHarmony/DevEco";
            const string plugin = "Assets/Plugins/OpenHarmony/arm64-v8a/libloveplus_vorbis.so";
            var target = BuildTarget.OpenHarmony;
            if (EditorUserBuildSettings.activeBuildTarget != target)
                throw new InvalidOperationException("Select OpenHarmony before exporting.");
            if (!File.Exists(plugin))
                throw new FileNotFoundException("Run python -m tools.LovePlusBuildVorbis --platform openharmony", plugin);
            Directory.CreateDirectory(output);
            var tools = Environment.GetEnvironmentVariable("LOVEPLUS_OHOS_TOOLS");
            if (!string.IsNullOrWhiteSpace(tools))
            {
                UnityEditor.OpenHarmony.OpenHarmonyExternalToolsSettings.sdkRootPath = Path.Combine(tools, "SDK");
                UnityEditor.OpenHarmony.OpenHarmonyExternalToolsSettings.jdkRootPath = Path.Combine(tools, "OpenJDK");
                UnityEditor.OpenHarmony.OpenHarmonyExternalToolsSettings.nodejsRootPath = Path.Combine(tools, "Nodejs");
            }
            var group = BuildPipeline.GetBuildTargetGroup(target);
            var identifier = Environment.GetEnvironmentVariable("LOVEPLUS_OHOS_BUNDLE_ID");
            var previousIdentifier = PlayerSettings.GetApplicationIdentifier(group);
            var previousVersion = PlayerSettings.bundleVersion;
            var orientation = PlayerSettings.defaultInterfaceOrientation;
            var landscapeLeft = PlayerSettings.allowedAutorotateToLandscapeLeft;
            var landscapeRight = PlayerSettings.allowedAutorotateToLandscapeRight;
            var resizable = PlayerSettings.OpenHarmony.resizableWindow;
            var previous = EditorUserBuildSettings.exportAsOpenHarmonyProject;
            BuildReport report = null;
            try
            {
                // Keep the HarmonyOS port version independent of the upstream mobile clients.
                PlayerSettings.bundleVersion = "0.1.0";
                PlayerSettings.SetApplicationIdentifier(group,
                    string.IsNullOrWhiteSpace(identifier) ? "org.example.nlppmobile" : identifier.Trim());
                // A tabletop hinge can be horizontal. The game remains portrait inside the window.
                PlayerSettings.defaultInterfaceOrientation = UIOrientation.AutoRotation;
                PlayerSettings.allowedAutorotateToLandscapeLeft = true;
                PlayerSettings.allowedAutorotateToLandscapeRight = true;
                PlayerSettings.OpenHarmony.resizableWindow = true;
                EditorUserBuildSettings.exportAsOpenHarmonyProject = true;
                LovePlusDemoBuilder.WithPresentationLogPolicy(() =>
                    report = BuildPipeline.BuildPlayer(new BuildPlayerOptions {
                        scenes = new[] { "Assets/LovePlusDemo/Scenes/LovePlusDemo.unity" },
                        target = target, locationPathName = output, options = BuildOptions.None
                    }));
            }
            finally
            {
                PlayerSettings.bundleVersion = previousVersion;
                PlayerSettings.SetApplicationIdentifier(group, previousIdentifier);
                EditorUserBuildSettings.exportAsOpenHarmonyProject = previous;
                PlayerSettings.OpenHarmony.resizableWindow = resizable;
                PlayerSettings.allowedAutorotateToLandscapeLeft = landscapeLeft;
                PlayerSettings.allowedAutorotateToLandscapeRight = landscapeRight;
                PlayerSettings.defaultInterfaceOrientation = orientation;
            }
            if (report == null || report.summary.result != BuildResult.Succeeded)
                throw new InvalidOperationException("OpenHarmony export failed.");
            var leaked = report.packedAssets.SelectMany(p => p.contents).Select(c => c.sourceAssetPath)
                .Where(p => !string.IsNullOrEmpty(p) && p.StartsWith(Source, StringComparison.Ordinal) &&
                    !Boot.Any(b => p.StartsWith(Source + "LovePlusDemo/" + b, StringComparison.Ordinal))).ToArray();
            if (leaked.Length > 0)
                throw new InvalidOperationException("External resource leaked into OpenHarmony: " + string.Join(", ", leaked.Take(10)));
            LovePlusHarmonyExport.Install(output, "tools/openharmony/LovePlusHost.ets");
            Debug.Log("LOVEPLUS_OPENHARMONY_EXPORT_OK: " + Path.GetFullPath(output));
        }
#endif

        public static void BuildApkFromCommandLine()
        {
            if (!File.Exists("Assets/Plugins/Android/arm64-v8a/libloveplus_vorbis.so"))
                throw new FileNotFoundException("Build Vorbis first: python3 -m tools.LovePlusBuildVorbis");
            var output = Environment.GetEnvironmentVariable("LOVEPLUS_RELEASE_OUTPUT") ?? "Builds/Release/single-pack-v1";
            Directory.CreateDirectory(output);
            // Reuse verified player configuration without rebuilding or overwriting source assets.
            LovePlusDemoBuilder.ApplyPlayerSettings();
            LovePlusDemoBuilder.ApplyAndroidDevelopmentSettings();
            var development = Environment.GetEnvironmentVariable("LOVEPLUS_RELEASE_DEVELOPMENT") == "1";
            PlayerSettings.SetIl2CppCompilerConfiguration(BuildTargetGroup.Android,
                development ? Il2CppCompilerConfiguration.Debug : Il2CppCompilerConfiguration.Release);
            PlayerSettings.SetIl2CppCodeGeneration(UnityEditor.Build.NamedBuildTarget.Android,
                UnityEditor.Build.Il2CppCodeGeneration.OptimizeSpeed);
            PlayerSettings.bundleVersion = Environment.GetEnvironmentVariable("LOVEPLUS_RELEASE_VERSION") ?? "1.0.5";
            PlayerSettings.Android.bundleVersionCode = int.Parse(
                Environment.GetEnvironmentVariable("LOVEPLUS_RELEASE_VERSION_CODE") ?? "1050");
            BuildReport report = null;
            void RunAndroidBuild() => report = BuildPipeline.BuildPlayer(new BuildPlayerOptions {
                scenes = new[] { "Assets/LovePlusDemo/Scenes/LovePlusDemo.unity" },
                target = BuildTarget.Android, locationPathName = Path.Combine(output, "LovePlus.apk"),
                options = development ? BuildOptions.Development : BuildOptions.None
            });
            if (development) RunAndroidBuild();
            else LovePlusDemoBuilder.WithPresentationLogPolicy(RunAndroidBuild);
            if (report.summary.result != BuildResult.Succeeded) throw new InvalidOperationException("Offline APK build failed.");
            var sources = report.packedAssets.SelectMany(p => p.contents).Select(c => c.sourceAssetPath)
                .Where(p => !string.IsNullOrEmpty(p)).Distinct().OrderBy(p => p).ToArray();
            File.WriteAllText(Path.Combine(output, "apk-assets.json"), JsonConvert.SerializeObject(sources, Formatting.Indented));
            var leaked = sources.Where(p => p.StartsWith(Source, StringComparison.Ordinal) &&
                !Boot.Any(b => p.StartsWith(Source + "LovePlusDemo/" + b, StringComparison.Ordinal))).ToArray();
            if (leaked.Length > 0) throw new InvalidOperationException("External resource leaked into APK: " + string.Join(", ", leaked.Take(10)));
            var apk = Path.Combine(output, "LovePlus.apk");
            File.WriteAllText(Path.Combine(output, "apk-build.json"), JsonConvert.SerializeObject(new {
                version = PlayerSettings.bundleVersion, versionCode = PlayerSettings.Android.bundleVersionCode,
                development, fpsOverlay = true, customKeystore = PlayerSettings.Android.useCustomKeystore,
                size = new FileInfo(apk).Length, sha256 = Hash(apk), unityVersion = Application.unityVersion
            }, Formatting.Indented));
            Debug.Log($"LOVEPLUS_OFFLINE_APK_OK: bytes={new FileInfo(apk).Length}, development={development}");
        }

        [MenuItem("LovePlus/Release/Build Offline Windows Player")]
        public static void BuildWindowsFromCommandLine()
        {
            if (!File.Exists("Assets/Plugins/x86_64/loveplus_vorbis.dll"))
                throw new FileNotFoundException("Build Vorbis first: python -m tools.LovePlusBuildVorbis --platform windows");
            var output = Environment.GetEnvironmentVariable("LOVEPLUS_RELEASE_OUTPUT") ?? "Builds/Windows";
            Directory.CreateDirectory(output);
            LovePlusDemoBuilder.ApplyPlayerSettings();
            PlayerSettings.fullScreenMode = FullScreenMode.Windowed;
            PlayerSettings.defaultScreenWidth = 540;
            PlayerSettings.defaultScreenHeight = 960;
            PlayerSettings.resizableWindow = true;
            PlayerSettings.runInBackground = true;
            PlayerSettings.bundleVersion = Environment.GetEnvironmentVariable("LOVEPLUS_RELEASE_VERSION") ?? "1.0.5";
            var development = Environment.GetEnvironmentVariable("LOVEPLUS_RELEASE_DEVELOPMENT") == "1";
            var exePath = Path.Combine(output, "NewLovePlus.exe");
            BuildReport report = null;
            void RunWindowsBuild() => report = BuildPipeline.BuildPlayer(new BuildPlayerOptions {
                scenes = new[] { "Assets/LovePlusDemo/Scenes/LovePlusDemo.unity" },
                target = BuildTarget.StandaloneWindows64,
                locationPathName = exePath,
                options = development ? BuildOptions.Development : BuildOptions.None
            });
            if (development) RunWindowsBuild();
            else LovePlusDemoBuilder.WithPresentationLogPolicy(RunWindowsBuild);
            if (report.summary.result != BuildResult.Succeeded)
                throw new InvalidOperationException("Offline Windows build failed: " + report.summary.result);
            var leaked = report.packedAssets.SelectMany(p => p.contents).Select(c => c.sourceAssetPath)
                .Where(p => !string.IsNullOrEmpty(p) && p.StartsWith(Source, StringComparison.Ordinal) &&
                    !Boot.Any(b => p.StartsWith(Source + "LovePlusDemo/" + b, StringComparison.Ordinal))).ToArray();
            if (leaked.Length > 0)
                throw new InvalidOperationException("External resource leaked into Windows player: " + string.Join(", ", leaked.Take(10)));
            Debug.Log("LOVEPLUS_OFFLINE_WINDOWS_OK: " + Path.GetFullPath(exePath));
        }

        private static string Hash(string path)
        {
            using var stream = File.OpenRead(path);
            using var hash = SHA256.Create();
            return BitConverter.ToString(hash.ComputeHash(stream)).Replace("-", "").ToLowerInvariant();
        }
    }
}
