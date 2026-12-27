"""Cross-tool project format and game-library invariants."""

import json
import sqlite3
import unittest
from concurrent.futures import ThreadPoolExecutor
from pathlib import Path
from tempfile import TemporaryDirectory
from unittest.mock import patch

from pydantic import ValidationError

from desktop import projects
from desktop.library import scan


class ProjectTests(unittest.TestCase):
    def setUp(self):
        temp = TemporaryDirectory()
        self.addCleanup(temp.cleanup)
        self.home = Path(temp.name)
        self.db = self.home / "local" / "projects.sqlite3"
        self.root = self.home / "我的游戏"
        self.first = self.root / "原版" / "星桥"
        self.second = self.root / "重制" / "星桥"
        self.unity = self.root / "Unity"
        for rp in self.first, self.second:
            data = rp / "www/data"
            data.mkdir(parents=True)
            (data / "System.json").write_text("not parsed during scan")
        (self.unity / "shop_Data").mkdir(parents=True)
        (self.unity / "shop.exe").write_bytes(b"not a program")
        mock = patch.object(projects, "location", return_value=self.db)
        mock.start()
        self.addCleanup(mock.stop)

    def test_scan_is_repeatable_and_scoped(self):
        initial = set(self.root.rglob("*"))
        library = scan(self.root, "both")
        with (
            patch.object(Path, "read_bytes", side_effect=AssertionError),
            patch.object(Path, "read_text", side_effect=AssertionError),
        ):
            rows = projects.remember(library)
        self.assertEqual(len(rows), 3)
        self.assertEqual([r["project"] for r in library.describe()["games"]], rows)
        self.assertNotIn(str(self.home), json.dumps(rows, ensure_ascii=False))
        self.assertEqual(len(projects.catalog("rpg")), 2)
        self.assertEqual(len(projects.catalog("unity")), 1)
        again = projects.remember(scan(self.root, "both"))
        self.assertEqual(rows, again)
        self.assertEqual(initial, set(self.root.rglob("*")))
        one = projects.register(self.first, "rpg", "MV")
        two = projects.register(self.second, "rpg", "MV")
        self.assertEqual(one["name"], two["name"])
        self.assertNotEqual(one["id"], two["id"])
        self.assertNotEqual(one["folder"], two["folder"])
        self.assertEqual(projects.resolve(one["id"], "rpg"), self.first)
        with self.assertRaises(ValueError):
            projects.resolve(one["id"], "unity")
        self.first.rename(self.first.with_name("moved"))
        with self.assertRaises(ValueError):
            projects.resolve(one["id"], "rpg")
        self.assertEqual(len(projects.catalog()), 3)

    def test_metadata_survives_rescan_and_is_independent_of_progress(self):
        p = projects.register(self.unity, "unity", "Mono", False)
        change = projects.ProjectEdit(
            id=p["id"], meta=0, stage="paused", pinned=True, archived=True, note="  第二章  "
        )
        with self.assertRaises(ValueError):
            projects.edit(change, "rpg")
        saved = projects.edit(change, "unity")
        self.assertEqual(saved["note"], "第二章")
        self.assertEqual(saved["status"], "已暂停")
        with self.assertRaises(projects.Conflict):
            projects.edit(change)
        projects.connected(p["id"], True)
        projects.remember(scan(self.root, "unity"))
        row = projects.catalog("unity")[0]
        self.assertEqual(row["engine"], "Mono")
        self.assertTrue(row["archived"] and row["pinned"] and row["installed"])
        restored = projects.edit(projects.ProjectEdit(id=p["id"], meta=1, archived=False, stage="auto"))
        self.assertFalse(restored["archived"])
        self.assertEqual(restored["status"], "已接入")
        self.assertEqual(restored["note"], "第二章")
        for extra in [{"path": "x"}, {"stage": "partial"}, {"pinned": 2}, {"note": "长" * 501}]:
            with self.assertRaises(ValidationError):
                projects.ProjectEdit(id=p["id"], meta=2, **extra)

    def test_drafts_isolate_revisions_games_and_sources(self):
        one = projects.register(self.first, "rpg", "MV")["id"]
        two = projects.register(self.second, "rpg", "MV")["id"]
        key = (one, "native", "v1")
        pairs = [("駅", None, "车站", False), ("花", None, "花", True)]
        opts = {"terms": {"駅": "车站"}}
        saved = projects.save(*key, 0, pairs, done=2, total=5, alerts=1, options=opts, exported=True)
        self.assertGreater(saved["project"]["exported"], 0)
        self.assertEqual(saved["project"]["done"], 2)
        self.assertEqual(projects.read(*key)["options"], opts)
        for variant in [
            (two, "native", "v1"),
            (one, "ManualTransFile.json", "v1"),
            (one, "native", "v2"),
        ]:
            self.assertEqual(projects.read(*variant)["edits"], [])
        with self.assertRaises(projects.Conflict):
            projects.save(*key, 0, [], done=0, total=5, alerts=0)
        self.assertCountEqual(projects.read(*key)["edits"], pairs)
        projects.save(one, "native", "v2", 0, [], done=0, total=6, alerts=0)
        self.assertEqual(projects.prior_version(one, "native", "v2"), {"options": opts})
        self.assertIsNone(projects.prior_version(two, "native", "v2"))
        self.assertIsNone(projects.prior_version(one, "ManualTransFile.json", "v2"))
        self.assertCountEqual(projects.read(one, "native", "v2", previous=True)["edits"], pairs)
        progress = projects.save(*key, 1, [("花", None, None, False)], done=1, total=5, alerts=0)
        self.assertEqual(projects.read(*key)["edits"], pairs[:1])
        self.assertEqual(progress["project"]["exported"], saved["project"]["exported"])
        self.assertEqual(projects.read(*key)["options"], opts)

    def test_atomic_rollback_and_schema_guard(self):
        one = projects.register(self.first, "rpg", "MV")["id"]
        key = (one, "native", "v1")
        with self.assertRaises(ValueError):
            projects.save(*key, 0, [], done=3, total=2, alerts=0)
        with self.assertRaises(ValueError):
            projects.save(
                *key,
                0,
                [("ok", None, "test", False), (None, None, "invalid", False)],
                done=1,
                total=2,
                alerts=0,
            )
        self.assertEqual(projects.read(*key)["rev"], 0)
        self.assertFalse(projects.catalog()[0]["draft"])
        with sqlite3.connect(self.db) as db:
            db.execute("PRAGMA user_version=99")
        db.close()
        with self.assertRaisesRegex(ValueError, "版本"):
            projects.catalog()

    def test_two_windows_cannot_overwrite_a_newer_revision(self):
        def add(_):
            return projects.register(self.unity, "unity", "Mono")["id"]

        with ThreadPoolExecutor(max_workers=4) as pool:
            ids = set(pool.map(add, range(8)))
            self.assertEqual(len(ids), 1)
            key = (ids.pop(), "cache", "unity")

            def write(i):
                try:
                    projects.save(
                        *key, 0, [("駅", "站", str(i), True)], done=1, total=1, alerts=0, modified=1
                    )
                    return True
                except projects.Conflict:
                    return False

            self.assertEqual(sum(pool.map(write, range(4))), 1)
        self.assertEqual(projects.read(*key)["rev"], 1)
        self.assertEqual(len(projects.read(*key)["edits"]), 1)

    def test_consistent_backup_never_replaces_an_existing_file(self):
        p = projects.register(self.first, "rpg", "MV")
        key = (p["id"], "native", "v1")
        previous = [("駅", None, "车站", False)]
        projects.save(*key, 0, previous, done=1, total=2, alerts=0)
        exported = self.home / "工程备份.sqlite3"
        projects.backup(exported)
        projects.save(*key, 1, [("駅", None, "站", False)], done=1, total=2, alerts=0)
        with self.assertRaises(ValueError):
            projects.backup(exported)
        with self.assertRaises(ValueError):
            projects.backup(self.home / "wrong.txt")
        with patch.object(projects, "location", return_value=exported):
            self.assertEqual(projects.read(*key)["edits"], previous)
            self.assertEqual(len(projects.catalog()), 1)
        self.assertEqual(projects.read(*key)["rev"], 2)

    def test_database_failure_leaves_game_untouched(self):
        self.db.parent.mkdir()
        self.db.write_bytes(b"not a sqlite database")
        with self.assertRaisesRegex(ValueError, "工程库"):
            projects.remember(scan(self.root, "both"))
        self.assertEqual(self.db.read_bytes(), b"not a sqlite database")
        self.assertEqual((self.unity / "shop.exe").read_bytes(), b"not a program")
