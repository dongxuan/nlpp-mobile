import tempfile
import unittest
from pathlib import Path
from unittest.mock import Mock

from tools.LovePlusRomRebuild import export_minigame_layouts


class MinigameLayoutsTest(unittest.TestCase):
    def test_layouts_are_preserved_and_separate_from_images(self):
        archive = Mock()
        archive.raw_entries.return_value = [
            ("Scene.l2rg", b"L2RG"), ("Blank.l2rg", b"L2RG"), ("other.l2rg", b"TEXI")
        ]
        archive.read.side_effect = [b"sample", b""]
        with tempfile.TemporaryDirectory() as directory:
            root = Path(directory)
            self.assertEqual(export_minigame_layouts(archive, 115, root), 1)
            target = root / "ui/minigames/Package_00115/Scene.l2rg"
            self.assertEqual(list(root.rglob("*.l2rg")), [target])
            self.assertEqual(target.read_bytes(), b"sample")

    def test_rejects_unsafe_member(self):
        archive = Mock()
        archive.raw_entries.return_value = [("../bad.l2rg", b"L2RG")]
        with tempfile.TemporaryDirectory() as directory, self.assertRaises(ValueError):
            export_minigame_layouts(archive, 115, Path(directory))
        archive.read.assert_not_called()
