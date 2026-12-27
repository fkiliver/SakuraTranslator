import tempfile
import unittest
from pathlib import Path
from unittest.mock import patch

from desktop import library


class LibraryTests(unittest.TestCase):
    def setUp(self):
        temp = tempfile.TemporaryDirectory()
        self.addCleanup(temp.cleanup)
        self.root = Path(temp.name)
        for name in [
            "A/森/旅店.exe",
            "A/森/旅店_Data/Managed/UnityEngine.dll",
            "B/旅人/GameAssembly.dll",
            "B/旅人/星.exe",
            "B/旅人/星_Data/il2cpp_data/marker",
            "C/物語/www/data/System.json",
            "C/物語/www/img/fake/ManualTransFile.json",
            "D/塔/js/rmmz_core.js",
            "D/塔/data/System.json",
            "E/湖/ManualTransFile.json",
            "A/森/save/ManualTransFile.json",
            "F/ManualTransFile.progress.json",
            "一/二/三/四/ManualTransFile.json",
        ]:
            file = self.root / name
            file.parent.mkdir(parents=True, exist_ok=True)
            file.write_bytes(b"not an executable or valid JSON")

    def test_no_game_file_reads_or_traversal_of_children(self):
        with patch.object(Path, "open", side_effect=AssertionError("file read")):
            unity = library.scan(self.root, "unity")
            rpg = library.scan(self.root, "rpg")
        self.assertEqual({x["engine"] for x in rpg.labels}, {"MTool", "MV", "MZ"})
        self.assertEqual({x["engine"] for x in unity.labels}, {"Unity", "IL2CPP"})
        self.assertEqual((rpg.other, unity.other), (2, 3))
        self.assertNotIn(str(self.root), str(rpg.describe()))
        self.assertEqual(unity.resolve(unity.ticket, 0), self.root / "A/森")
        for idx in [None, 3, -1, True, "other"]:
            self.assertRaises(ValueError, unity.resolve, unity.ticket, idx)
        self.assertRaises(ValueError, rpg.resolve, unity.ticket, 0)
        self.assertFalse(unity.limited)

    def test_limits_and_stale_folders(self):
        with patch.object(library, "_MAX_DIRS", 2):
            result = library.scan(self.root, "unity")
            self.assertTrue(result.limited)
        self.assertRaises(ValueError, library.scan, Path(self.root.anchor), "unity")
        doc = library.scan(self.root, "unity")
        # Simulate a replaced parent that is no longer an ordinary directory.
        with patch.object(library, "_folder", side_effect=lambda p: p != self.root / "A"):
            self.assertRaises(ValueError, doc.resolve, doc.ticket, 0)
