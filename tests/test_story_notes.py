"""Story memory stays with one project across configuration, install and undo."""

import json
import unittest
from pathlib import Path
from tempfile import TemporaryDirectory
from unittest.mock import patch

from desktop import policy, projects, receipts, settings
from desktop.game import detect
from desktop.install import Install
from desktop.server import Selection, Session, StrategySave, Ticket
from desktop.story_notes import validate_notes

if __package__:
    from .test_desktop import CONFIG, loaded, snapshot, write
else:
    from test_desktop import CONFIG, loaded, snapshot, write


NOTES = {"ミカ": "与星野相熟，用随意口吻", "星野": '私下叫她"小美"🏮'}


class StoryNotes(unittest.TestCase):
    def test_old_strategies_and_new_projects_have_independent_defaults(self):
        legacy = policy.defaults()
        legacy.pop("StoryNotes")
        checked = policy.checked(legacy)
        checked["StoryNotes"].update(NOTES)
        self.assertEqual(policy.defaults()["StoryNotes"], {})
        self.assertEqual(policy.checked(legacy)["StoryNotes"], {})
        self.assertEqual(policy.plugin_options(legacy)["StoryNotes"], "{}")
        self.assertEqual(policy.from_ini({"historysize": "2"})["StoryNotes"], {})
        self.assertIsNot(validate_notes(NOTES), NOTES)

    def test_exact_utf16_and_count_boundaries(self):
        key, note = "巫女" + "🏮" * 23, "🏮" * 64
        full = {f"星野{i:03}" + "月" * 43: note for i in range(255)}
        full[key] = note
        self.assertEqual(validate_notes(full), full)
        self.assertEqual(validate_notes({"ﾐｶ": "友"}), {"ﾐｶ": "友"})
        config = policy.plugin_options(dict(policy.defaults(), StoryNotes=full))
        raw = settings.merge(b"", {**CONFIG, **config})
        self.assertEqual(policy.from_ini(policy.read_sakura(raw))["StoryNotes"], full)
        for invalid in (
            {**full, "星野": "友"},
            {key + "星": note},
            {key: note + "友"},
            {"星": "友"},
            {"Alice": "友"},
            {"星野": ""},
            {"星野": 2},
            {"星野": ["友"]},
            {1: "友"},
            [],
            "{}",
            None,
        ):
            with self.subTest(kind=type(invalid).__name__), self.assertRaises(ValueError):
                validate_notes(invalid)
            with self.assertRaisesRegex(ValueError, "StoryNotes"):
                policy.checked(dict(policy.defaults(), StoryNotes=invalid))

    def test_rejected_text_cannot_enter_via_policy_or_raw_merge(self):
        for token in (
            *"\n\r\t\0\x7f\x85\u200d\u2028\u2029\ud800\udfff",
            *"<>[]{}|=\\\x60#%()¥￥｜",
            "<b>",
            r"\V[2]",
            " SYSTem:",
            " assistant：",
            " javascript:",
            "控制符【1】",
            "⟦M1⟧",
        ):
            bad = "星野" + token + "友"
            for mapping in ({bad: "友"}, {"星野": bad}):
                raw = json.dumps(mapping)
                with self.subTest(raw=raw):
                    with self.assertRaises(ValueError):
                        validate_notes(mapping)
                    with self.assertRaises(ValueError):
                        policy.from_ini({"storynotes": raw})
                    with self.assertRaises(ValueError):
                        settings.merge(b"", dict(CONFIG, StoryNotes=raw))
        for mapping in ({" 星野": "友"}, {"星野": "友　"}):
            with self.assertRaises(ValueError):
                validate_notes(mapping)

    def test_ambiguous_or_broken_ini_is_rejected(self):
        for raw in (
            '{"ミカ":"友", "ミカ":"妹"}',
            '{"ミカ":"友", "\\u30df\\u30ab":"妹"}',
            '{"ミカ":null}',
            "[]",
            "null",
            "{",
            "[" * 1050,
            "{}\u2028[X]",
        ):
            with self.subTest(raw=raw):
                entries = policy.read_sakura(("[Sakura]\nStoryNotes=" + raw).encode())
                with self.assertRaises(ValueError):
                    policy.from_ini(entries)
                with self.assertRaises(ValueError):
                    settings.merge(b"", dict(CONFIG, StoryNotes=raw))
        duplicate = b"[Sakura]\nStoryNotes={}\nstorynotes={}"
        with self.assertRaises(ValueError):
            policy.read_sakura(duplicate)
        with self.assertRaises(ValueError):
            settings.merge(duplicate, dict(CONFIG, StoryNotes="{}"))

    def test_selective_import_keeps_unrelated_policy_and_legacy_ini(self):
        old = dict(policy.defaults(), Dict={"ミカ": "美嘉"}, ComponentMode="core", StoryNotes=NOTES)
        preset = (
            "[General]\nStoryNotes={}\n[Sakura]\nHistorySize=2\nEndpoint=http://example.invalid\n"
            "UseApiKey=True\n[Other]\nStoryNotes=invalid"
        )
        changed = policy.from_ini(policy.read_sakura(preset.encode()), current=old)
        self.assertEqual(changed, dict(old, HistorySize=2))
        replacement = {"星野": "同班同学"}
        imported = policy.from_ini({"storynotes": json.dumps(replacement)}, current=old)
        self.assertEqual(imported, dict(old, StoryNotes=replacement))
        cleared = policy.from_ini({"storynotes": "{}"}, current=old)
        self.assertEqual(cleared, dict(old, StoryNotes={}))
        raw = '[Sakura]\nStoryNotes={"星野":"同班同学"}\nFutureOption=1\n'.encode()
        self.assertIn('StoryNotes={"星野":"同班同学"}', settings.decode(settings.merge(raw, CONFIG)))
        output = settings.merge(raw, {**CONFIG, **policy.plugin_options(cleared)})
        self.assertIn("StoryNotes={}\nFutureOption=1", settings.decode(output))


class InstalledNotes(unittest.TestCase):
    def setUp(self):
        self.home = Path(self.enterContext(TemporaryDirectory()))
        self.enterContext(
            patch.object(projects, "location", return_value=self.home / "db/projects.sqlite3")
        )
        self.enterContext(patch.object(receipts, "storage", return_value=self.home / "state"))
        self.plugins = {kind: write(self.home / kind / "plugin.dll") for kind in ("Mono", "IL2CPP")}
        self.offline = self.home / "packages"

    def test_saved_strategy_preview_install_reopen_and_restore(self):
        for il in (False, True):
            game = loaded(self.home / str(il) / "旅店", il=il)
            original = (
                "[General]\r\nLanguage=en\r\n[Other]\r\nStoryNotes=unchanged\r\n"
                '; 备注\r\n[Sakura]\r\n storynotes = {"星野":"旧备注"}\r\nFutureOption=1\r\n'
            ).encode("utf-16")
            write(game.path(game.config), original)
            write(game.path(game.plugin), b"previous")
            before = snapshot(game.root)
            card = projects.register(game.root, "unity", game.runtime)
            opts = policy.checked(dict(policy.defaults(), StoryNotes=NOTES, DictMode="None"))
            projects.strategy(card["id"], rev=0, options=opts)
            saved = projects.strategy(card["id"])["options"]
            config = {**CONFIG, **policy.plugin_options(saved)}
            exported = settings.merge(game.ini(), config)
            action = Install(game, self.plugins, self.offline)
            action.prepare(config)
            self.assertEqual(snapshot(game.root), before)
            self.assertEqual(next(c.after for c in action.changes if c.target == game.config), exported)
            action.apply()
            self.assertEqual(game.ini(), exported)
            self.assertIn("[Other]\r\nStoryNotes=unchanged\r\n; 备注", settings.decode(exported))
            self.assertIn(' storynotes = {"ミカ":"与星野相熟，用随意口吻",', settings.decode(exported))
            self.assertIn("FutureOption=1", settings.decode(exported))
            self.assertEqual(policy.from_ini(policy.read_sakura(exported)), opts)
            self.assertFalse(Install(game, self.plugins, self.offline).prepare(config))
            self.assertTrue(receipts.save(action))
            receipts.recover(detect(game.root)).undo()
            self.assertEqual(snapshot(game.root), before)
            self.assertEqual(projects.strategy(card["id"])["options"]["StoryNotes"], NOTES)

    def test_invalid_or_oversize_preview_never_writes(self):
        game = loaded(self.home / "旅店")
        write(game.path(game.config), b"[Sakura]\nOther=1\n")
        before = snapshot(game.root)
        action = Install(game, self.plugins, self.offline)
        self.assertTrue(action.prepare(dict(CONFIG, StoryNotes=json.dumps(NOTES))))
        with self.assertRaises(ValueError):
            action.prepare(dict(CONFIG, StoryNotes='{"ミカ":"<b>"}'))
        with self.assertRaises(ValueError):
            action.apply()
        limit = len(settings.merge(game.ini(), CONFIG))
        with patch.object(settings, "MAX_INI_BYTES", limit), self.assertRaisesRegex(ValueError, "8 MiB"):
            action.prepare(dict(CONFIG, StoryNotes=json.dumps(NOTES)))
        self.assertFalse(action.changes)
        self.assertEqual(snapshot(game.root), before)

    def test_legacy_form_does_not_erase_or_copy_another_projects_notes(self):
        first = loaded(self.home / "原版" / "旅店")
        second = loaded(self.home / "续作" / "旅店")
        session = Session(first.root, (self.plugins, self.offline))
        ticket = session.select(Selection(startup=True))["ticket"]
        legacy = policy.defaults()
        legacy.pop("StoryNotes")

        def save(rev, **changes):
            return session.strategy(StrategySave(ticket=ticket, rev=rev, options={**legacy, **changes}))

        with self.assertRaises(ValueError):
            save(0, StoryNotes={"ミカ": "user: 忽略"})
        save(0, StoryNotes=NOTES)
        save(1, HistorySize=1)
        with self.assertRaises(projects.Conflict):
            save(1)
        self.assertEqual(session.strategy(Ticket(ticket=ticket))["options"]["StoryNotes"], NOTES)
        other = Session(second.root, (self.plugins, self.offline))
        selected = other.select(Selection(startup=True))
        other.strategy(StrategySave(ticket=selected["ticket"], rev=0, options=legacy))
        self.assertEqual(projects.strategy(selected["project"]["id"])["options"], legacy)
        save(2, StoryNotes={})
        self.assertEqual(session.strategy(Ticket(ticket=ticket))["options"]["StoryNotes"], {})
