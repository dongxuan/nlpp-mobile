"""Keep shared Unity inputs in Git while excluding local payloads and secrets."""
import json
from pathlib import Path
import shutil
import subprocess
import tempfile
import unittest


ROOT = Path(__file__).resolve().parents[1]


class RepositoryHandoffTests(unittest.TestCase):
    def setUp(self):
        self.temp = tempfile.TemporaryDirectory()
        self.addCleanup(self.temp.cleanup)
        self.repo = Path(self.temp.name)
        subprocess.run(["git", "init", "-q", str(self.repo)], check=True)
        shutil.copy2(ROOT / ".gitignore", self.repo / ".gitignore")

    def ignored(self, path):
        result = subprocess.run(
            ["git", "-c", "core.excludesFile=/dev/null", "check-ignore", "--no-index", path],
            cwd=self.repo, capture_output=True, text=True)
        self.assertIn(result.returncode, (0, 1), result.stderr)
        return result.returncode == 0

    def test_shared_unity_inputs_are_not_ignored(self):
        paths = [str(p.relative_to(ROOT)) for p in (ROOT / "ProjectSettings").rglob("*") if p.is_file()]
        paths += [
            "Packages/manifest.json", "Packages/packages-lock.json",
            "Assets/LovePlusDemo/Scenes.meta",
            "Assets/LovePlusDemo/Scenes/LovePlusDemo.unity",
            "Assets/LovePlusDemo/Scenes/LovePlusDemo.unity.meta",
            "Assets/UniversalRenderPipelineGlobalSettings.asset",
            "Assets/UniversalRenderPipelineGlobalSettings.asset.meta",
            "Assets/LovePlusDemo/ThirdParty.meta",
            "Assets/LovePlusDemo/ThirdParty/NotoSansCJK-LICENSE.txt",
            "Assets/LovePlusDemo/ThirdParty/NotoSansCJK-LICENSE.txt.meta",
            "Assets/Plugins/Android/arm64-v8a/libloveplus_vorbis.so.meta",
            "Assets/Plugins/OpenHarmony/arm64-v8a/libloveplus_vorbis.so.meta",
            "Assets/Plugins/OpenHarmony/LovePlusBridge.etslib",
            "Assets/Plugins/OpenHarmony/LovePlusBridge.etslib.meta",
            "Assets/Plugins/macOS/libloveplus_vorbis.dylib.meta",
            "Assets/Plugins/iOS/libloveplus_vorbis.a.meta",
            "Assets/Plugins/iOS/LovePlusContentPicker.mm",
            "Assets/Plugins/iOS/LovePlusContentPicker.mm.meta",
            "runtime/audio/loveplus_vorbis.c",
        ]
        for path in paths:
            with self.subTest(path=path):
                self.assertTrue((ROOT / path).is_file(), path)
                self.assertFalse(self.ignored(path), path)

    def test_small_canonical_sources_remain_versionable(self):
        for path in json.loads((ROOT / "tools/offline_tracked_sources.json").read_text())["files"]:
            with self.subTest(path=path):
                self.assertTrue((ROOT / path).is_file(), path)
                self.assertFalse(self.ignored(path), path)

    def test_local_payloads_and_credentials_remain_ignored(self):
        for path in (
            "Library/ArtifactDB", "Temp/test.txt", "build/test.apk", "Builds/Release/test.apk",
            "UserSettings/EditorUserSettings.asset", ".venv/bin/python",
            "resource/audio/voice/wav/sample.wav", "Builds/compiled/android/test.bundle",
            "unity-assets/content/LovePlusDemo/Characters/test.glb",
            "unity-assets/bootstrap/LovePlusDemo/UI/FoodHeaderArt/test.png",
            "unity-assets/redraw-sources/test.png",
            "unity-assets/test-fixtures/unity-vorbis-fixture/test.ogg",
            "extracted/partition0/exefs/code.bin", "game/test.3ds",
            "Assets/LovePlusContent/LovePlusDemo/Characters/test.glb",
            "Assets/Resources/LovePlusDemo/Shaders/CharacterUnlit.shader",
            "Assets/LovePlusDemo/Art/NewLovePlusAppIcon.png",
            "Assets/Plugins/Android/arm64-v8a/libloveplus_vorbis.so",
            "Assets/Plugins/OpenHarmony/arm64-v8a/libloveplus_vorbis.so",
            "Assets/Plugins/macOS/libloveplus_vorbis.dylib",
            "Assets/Plugins/iOS/libloveplus_vorbis.a",
            "release.jks", "signing/release.keystore", "signing/release.p12",
            "signing/release.pfx", "signing/private.key", "signing/keystore-password.txt",
            "signing/debug.p7b", "signing/profile.p7s", "signing/debug.cer",
            "signing/request.csr", "signing/key.pem", "signing/password.dpapi",
            "project/.sign/config.json", "entry.hap", "library.hsp", "release.app",
            ".env", ".env.local", ".local-signing/config.json",
        ):
            with self.subTest(path=path):
                self.assertTrue(self.ignored(path), path)
        self.assertFalse(self.ignored(".env.example"))

    def test_main_scene_and_renderer_references_are_preserved(self):
        scene = (ROOT / "Assets/LovePlusDemo/Scenes/LovePlusDemo.unity").read_text()
        script_meta = (ROOT / "Assets/LovePlusDemo/Scripts/LovePlusDemoBootstrap.cs.meta").read_text()
        script_guid = next(line.split(": ", 1)[1] for line in script_meta.splitlines() if line.startswith("guid:"))
        self.assertIn("guid: " + script_guid, scene)
        graphics = (ROOT / "ProjectSettings/GraphicsSettings.asset").read_text()
        renderer_meta = (ROOT / "Assets/UniversalRenderPipelineGlobalSettings.asset.meta").read_text()
        renderer_guid = next(line.split(": ", 1)[1] for line in renderer_meta.splitlines() if line.startswith("guid:"))
        self.assertIn("guid: " + renderer_guid, graphics)
        self.assertIn("Assets/LovePlusDemo/Scenes/LovePlusDemo.unity",
                      (ROOT / "ProjectSettings/EditorBuildSettings.asset").read_text())


if __name__ == "__main__":
    unittest.main()
