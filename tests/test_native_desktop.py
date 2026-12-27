"""Native Unity workflow. These tests do not require the other repository or Qt."""

import json
import tempfile
import unittest
from pathlib import Path

from desktop import policy
from desktop import translation_cache as cache


class CacheFormat(unittest.TestCase):
    def test_lossless_roundtrip(self):
        src = "星%3Dの鍵=// 空\r\n\\n🏮"
        dst = "钥匙=///%3D/🌟\r\n\\V[1]"
        raw = cache.patch([(src, dst)])
        self.assertEqual(cache.parse(raw.decode()), ({src: dst}, 0))
        self.assertEqual(cache.pair(r"\ud83c\udfee=\u706f"), ("🏮", "灯"))

    def test_reject_bad_and_ambiguous_records(self):
        rows, skipped = cache.parse("\ufeff甲=1\nr:foo=abc\n甲=2\n#x=y\n乙=2// comment\n丙=3=4")
        self.assertEqual(rows, {"乙": "2"})
        self.assertEqual(skipped, 5)
        for line in ("", " =x", "a=x\\", "b=y=z", r"bad=\u123Z", r"\ud800=b", "a=\0"):
            with self.subTest(line=line):
                self.assertIsNone(cache.pair(line))

    def test_reject_scopes_ini_and_no_changes(self):
        for raw in ("[General]\na=b", "#set level 2\na=b", "#if foo\na=b", "sr:a=b"):
            with self.assertRaises(ValueError):
                cache.parse(raw)
        for changes in ([], [("s", "")], [("sr:a", "规则")]):
            with self.assertRaises(ValueError):
                cache.patch(changes)

    def test_safe_read(self):
        with tempfile.TemporaryDirectory() as tmp:
            path = Path(tmp) / "翻译.txt"
            path.write_text("商人=商人", encoding="utf-16")
            self.assertEqual(cache.read_text(path), "商人=商人")
            path.write_bytes(b"\x00bad")
            with self.assertRaises(ValueError):
                cache.read_text(path)

    def test_diagnostic_keeps_log_private(self):
        result = cache.diagnose(
            "Sakura: HTTP 403 mykey\nSakura: HTTP 403...\nSakura: Numeric rule mismatch 日本語"
        )
        self.assertEqual([n for _, n in result], [2, 1])
        self.assertNotIn("mykey", str(result))
        self.assertNotIn("日本語", str(result))


class GamePolicy(unittest.TestCase):
    def test_existing_choices_and_unknown_options(self):
        ini = (
            "[Sakura]\nprotectgametext=false\nFixDegeneration=False\nHistorySize=3\n"
            'HistoryMode=smart\nDict={"ミカ":["美嘉","","lock"]}\nKeepOriginal=["继续"]\n'
            "Endpoint=http://example.invalid\nUnrelated=ignored\n[General]\nHistorySize=30"
        )
        data = policy.from_ini(policy.read_sakura(ini.encode()))
        self.assertFalse(data["ProtectGameText"])
        self.assertFalse(data["FixDegeneration"])
        self.assertEqual((data["HistorySize"], data["HistoryMode"]), (3, "Smart"))
        settings = policy.plugin_options(data)
        self.assertNotIn("Endpoint", settings)
        self.assertNotIn("ComponentMode", settings)
        self.assertNotIn("Unrelated", settings)
        self.assertEqual(json.loads(settings["Dict"])["ミカ"][-1], "lock")
        self.assertEqual(json.loads(settings["KeepOriginal"]), ["继续"])

    def test_defaults_and_invalid_labels(self):
        self.assertTrue(policy.defaults()["ProtectGameText"])
        self.assertTrue(policy.defaults()["FixDegeneration"])
        with self.assertRaises(ValueError):
            policy.read_sakura(b"[Sakura]\nHistorySize=0\nhistorysize=1")
        for entries in (
            {"historysize": "70"},
            {"dict": '{"a":"b","a":"c"}'},
            {"keeporiginal": '["x\\ny"]'},
            {"imagebuttonlabels": '{"a":"b"}'},
        ):
            with self.assertRaises(ValueError):
                policy.from_ini(entries)
        with self.assertRaises(ValueError):
            policy.checked({**policy.defaults(), "Endpoint": "invalid"})


if __name__ == "__main__":
    unittest.main()
