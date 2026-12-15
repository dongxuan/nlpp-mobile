"""Guards against reverting to the engine icon during a fresh export."""
import io
import unittest
import zipfile

from tools.openharmony import deveco


class HarmonyIconTests(unittest.TestCase):
    def setUp(self):
        self.app = {"icon": "$media:app_icon"}
        self.ability = {"name": "Main", "icon": "$media:icon", "startWindowIcon": "$media:start_icon"}
        self.module = {"mainElement": "Main", "abilities": [self.ability]}

    def test_export_skips_local_signing_inputs(self):
        private = {".sign", "profile.P7B", "debug.cer", "key.p12", "key.PEM", "request.csr",
                   "password.dpapi", "local.properties", ".env", ".env.local"}
        names = private | {"app.json5", "start_icon.png", "LovePlusHost.ets"}
        self.assertEqual(deveco.private_files(".", names), private)

    def check_archive(self, wrong=None):
        with zipfile.ZipFile(io.BytesIO(), "w") as archive:
            for name in ("app_icon", "icon", "start_icon"):
                data = b"engine icon" if wrong == name else deveco.ICON.read_bytes()
                archive.writestr(f"resources/base/media/{name}.png", data)
            deveco.check_icons(archive, self.app, self.module)

    def test_android_artwork_at_all_three_locations(self):
        self.check_archive()
        for name in ("app_icon", "icon", "start_icon"):
            with self.subTest(name=name), self.assertRaisesRegex(ValueError, "Packaged"):
                self.check_archive(name)

    def test_launcher_cannot_point_at_a_different_resource(self):
        self.ability["icon"] = "$media:layeredIcon"
        with self.assertRaisesRegex(ValueError, "references"):
            self.check_archive()
