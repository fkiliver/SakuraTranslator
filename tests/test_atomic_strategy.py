"""An assistant may update a Unity policy and cache draft in a single save."""

import sqlite3
import unittest
from concurrent.futures import ThreadPoolExecutor
from contextlib import closing
from pathlib import Path
from tempfile import TemporaryDirectory
from unittest.mock import patch

from desktop import projects


class AtomicStrategyTests(unittest.TestCase):
    def setUp(self):
        temp = TemporaryDirectory()
        self.addCleanup(temp.cleanup)
        self.home = Path(temp.name)
        self.db = self.home / "state" / "projects.sqlite3"
        mock = patch.object(projects, "location", return_value=self.db)
        mock.start()
        self.addCleanup(mock.stop)
        self.project = projects.register(self.home / "星桥", "unity", "Mono")["id"]
        self.key = (self.project, "cache", "unity")

    def save(self, rev, policy_rev, name):
        return projects.save(
            *self.key,
            rev,
            [("ミカ", "米卡", name, True)],
            done=1,
            total=2,
            alerts=0,
            modified=1,
            options={"view": "checked"},
            strategy_rev=policy_rev,
            strategy_options={"Dict": {"ミカ": [name, "", "lock"]}, "StoryNotes": {"ミカ": "旅店店主"}},
        )

    def snapshot(self):
        return projects.read(*self.key), projects.strategy(self.project), projects.catalog()

    def test_combined_save_keeps_versions_independent_and_legacy_calls_compatible(self):
        projects.strategy(self.project, rev=0, options={"Dict": {}})
        result = self.save(0, 1, "美嘉")
        self.assertEqual((result["rev"], result["strategy_rev"]), (1, 2))
        draft, strategy, cards = self.snapshot()
        self.assertEqual(cards, [result["project"]])
        self.assertEqual((cards[0]["policy"], cards[0]["modified"]), (2, 1))
        self.assertEqual(draft["options"], {"view": "checked"})
        self.assertEqual(draft["edits"], [("ミカ", "米卡", "美嘉", True)])
        self.assertEqual(strategy["options"]["StoryNotes"], {"ミカ": "旅店店主"})
        self.assertEqual(strategy["options"]["Dict"]["ミカ"][0], "美嘉")
        self.assertEqual(strategy["rev"], 2)

        legacy = projects.save(*self.key, 1, [], done=1, total=2, alerts=0)
        self.assertEqual(set(legacy), {"rev", "project"})
        self.assertEqual(legacy["rev"], 2)
        self.assertEqual(projects.strategy(self.project), strategy)
        policy = projects.strategy(self.project, rev=2, options={})
        self.assertEqual(policy["rev"], 3)
        self.assertEqual(projects.read(*self.key), {**draft, "rev": 2})

    def test_stale_policy_or_cache_revision_never_partially_saves(self):
        self.save(0, 0, "美嘉")
        expected = self.snapshot()
        for rev, policy_rev in ((1, 0), (0, 1), (0, 0), (1, True), (True, 1)):
            with self.subTest(rev=rev, policy_rev=policy_rev):
                with self.assertRaises(projects.Conflict):
                    self.save(rev, policy_rev, "冲突")
                self.assertEqual(self.snapshot(), expected)
        self.save(1, 1, "美佳")
        self.assertEqual(projects.read(*self.key)["rev"], 2)
        self.assertEqual(projects.strategy(self.project)["rev"], 2)

    def test_bad_edit_rolls_back_initial_strategy_draft_and_rows(self):
        before = self.snapshot()
        with self.assertRaises(ValueError):
            projects.save(
                *self.key,
                0,
                [("駅", "站", "车站", True), (None, "", "invalid", True)],
                done=2,
                total=2,
                alerts=0,
                strategy_rev=0,
                strategy_options={"Dict": {}},
            )
        self.assertEqual(self.snapshot(), before)
        self.assertEqual(self.save(0, 0, "美嘉")["strategy_rev"], 1)

    def test_check_only_prevents_stale_cache_edits_without_rewriting_policy(self):
        counts = {"done": 1, "total": 1, "alerts": 0}
        entries = [("ミカ", "米卡", "美嘉", True)]
        first = projects.save(*self.key, 0, entries, **counts, expected_strategy_rev=0)
        self.assertEqual(set(first), {"rev", "project"})
        self.assertEqual(projects.strategy(self.project), {"rev": 0, "options": None})
        projects.strategy(self.project, rev=0, options={"Dict": {"ミカ": ["美香", "", "lock"]}})
        before = self.snapshot()
        for stale in (0, 2, True):
            with self.assertRaises(projects.Conflict):
                projects.save(*self.key, 1, entries, **counts, expected_strategy_rev=stale)
            self.assertEqual(self.snapshot(), before)
        with self.assertRaises(projects.Conflict):
            projects.save(
                *self.key, 1, entries, **counts, strategy_rev=1, strategy_options={}, expected_strategy_rev=0
            )
        self.assertEqual(self.snapshot(), before)
        latest = [("ミカ", "米卡", "美香", True)]
        result = projects.save(*self.key, 1, latest, **counts, expected_strategy_rev=1)
        self.assertEqual(result["rev"], 2)
        self.assertEqual(result["project"]["policy"], 1)
        self.assertEqual(projects.strategy(self.project), before[1])
        self.assertEqual(projects.read(*self.key)["edits"], latest)
        other = projects.register(self.home / "RPG", "rpg", "MV")["id"]
        with self.assertRaises(ValueError):
            projects.save(other, "native", "v1", 0, latest, **counts, expected_strategy_rev=0)
        self.assertEqual(projects.read(other, "native", "v1")["rev"], 0)

    def test_late_database_failure_rolls_back_both_updates(self):
        self.save(0, 0, "美嘉")
        before = self.snapshot()
        # The project card is published after the policy, draft and edits are all written.
        with closing(sqlite3.connect(self.db)) as db:
            db.execute(
                """CREATE TRIGGER fail_card BEFORE UPDATE OF active ON projects
                BEGIN SELECT RAISE(ABORT, 'simulated write failure'); END"""
            )
        with self.assertRaisesRegex(ValueError, "工程库"):
            self.save(1, 1, "无法写入")
        self.assertEqual(self.snapshot(), before)

    def test_rejects_incomplete_pairs_invalid_policies_and_non_unity_projects(self):
        other = projects.register(self.home / "RPG", "rpg", "MV")["id"]
        before = self.snapshot()
        for kwargs in (
            {"strategy_options": {}},
            {"strategy_rev": 0},
            {"strategy_rev": 0, "strategy_options": []},
            {"strategy_rev": 0, "strategy_options": {"bad": float("nan")}},
            {"strategy_rev": 0, "strategy_options": {"bad": object()}},
        ):
            with self.assertRaises(ValueError):
                projects.save(*self.key, 0, [], done=0, total=0, alerts=0, **kwargs)
        with self.assertRaises(ValueError):
            projects.save(
                other,
                "native",
                "v1",
                0,
                [],
                done=0,
                total=0,
                alerts=0,
                strategy_rev=0,
                strategy_options={},
            )
        self.assertEqual(self.snapshot(), before)
        self.assertEqual(projects.read(other, "native", "v1")["rev"], 0)

    def test_utf8_size_limit_applies_to_both_policy_entry_points(self):
        before = self.snapshot()
        oversized = {"text": "字" * (8 * 1024**2 // 3 + 1)}
        with self.assertRaisesRegex(ValueError, "8 MiB"):
            projects.strategy(self.project, rev=0, options=oversized)
        with self.assertRaisesRegex(ValueError, "8 MiB"):
            projects.save(
                *self.key, 0, [], done=0, total=0, alerts=0, strategy_rev=0, strategy_options=oversized
            )
        self.assertEqual(self.snapshot(), before)

    def test_two_windows_cannot_mix_proposals(self):
        def apply(name):
            try:
                self.save(0, 0, name)
                return name
            except projects.Conflict:
                return None

        with ThreadPoolExecutor(max_workers=4) as pool:
            winners = [name for name in pool.map(apply, ["美嘉", "美佳", "美香", "美华"]) if name]
        self.assertEqual(len(winners), 1)
        draft, strategy, _ = self.snapshot()
        self.assertEqual((draft["rev"], strategy["rev"]), (1, 1))
        self.assertEqual(draft["edits"][0][2], winners[0])
        self.assertEqual(strategy["options"]["Dict"]["ミカ"][0], winners[0])
