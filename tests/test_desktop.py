"""The game fixture has only a PE signature. Tests never launch a game or download a file."""

import hashlib
import struct
import tempfile
import unittest
from io import BytesIO
from pathlib import Path
from unittest.mock import patch
from zipfile import ZipFile

import httpx
from fastapi.testclient import TestClient

from desktop import receipts
from desktop.game import checked, detect
from desktop.install import Install
from desktop.packages import LOADERS, TRANSLATORS, Package
from desktop.probe import Probe
from desktop.server import ASSETS, Session, create_app
from desktop.settings import decode, merge

BASE = "http://127.0.0.1:8080"
CONFIG = {
    "Endpoint": BASE + "/v1/chat/completions",
    "ApiModel": "sakura",
    "HistoryMode": "Story",
    "ModelName": "Sakura",
    "ModelVersion": "2.0beta1",
    "ProtectGameText": "True",
}
XUNITY = "BepInEx/plugins/XUnity.AutoTranslator/"
CORE = "XUnity.AutoTranslator.Plugin.Core.dll"


def write(path, data=b"sample"):
    path.parent.mkdir(parents=True, exist_ok=True)
    path.write_bytes(data)
    return path


def exe(code):
    return b"MZ" + bytes(58) + struct.pack("<I", 64) + b"PE\0\0" + struct.pack("<H", code)


def game(root, *, il=False, code=0x8664, name="旅店"):
    write(root / (name + ".exe"), exe(code))
    folder = root / (name + "_Data")
    if il:
        write(folder / "il2cpp_data/Metadata/global-metadata.dat")
        write(root / "GameAssembly.dll")
    else:
        write(folder / "Managed/UnityEngine.CoreModule.dll")


def loaded(root, *, il=False):
    game(root, il=il)
    write(root / "BepInEx/core" / ("BepInEx.Unity.IL2CPP.dll" if il else "BepInEx.dll"))
    write(root / XUNITY / CORE)
    name = "XUnity.AutoTranslator.Plugin.BepInEx" + ("-IL2CPP" if il else "") + ".dll"
    write(root / XUNITY / name)
    return detect(root)


def snapshot(root):
    return {
        p.relative_to(root).as_posix(): p.read_bytes() if p.is_file() else None
        for p in root.rglob("*")
        if ".sakura-backups" not in p.parts
    }


class Games(unittest.TestCase):
    def setUp(self):
        tmp = tempfile.TemporaryDirectory()
        self.addCleanup(tmp.cleanup)
        self.base = Path(tmp.name)
        self.root = self.base / "ゲーム"
        self.root.mkdir()
        self.plugins = {
            k: write(self.base / k / "SakuraTranslate.dll", k.encode()) for k in ("Mono", "IL2CPP")
        }
        self.offline = self.base / "packages"
        storage = patch.object(receipts, "storage", return_value=self.base / "state")
        database = patch("desktop.projects.location", return_value=self.base / "state/projects.sqlite3")
        database.start()
        self.addCleanup(database.stop)
        storage.start()
        self.addCleanup(storage.stop)

    def plan(self):
        return Install(detect(self.root), self.plugins, self.offline)

    def test_architectures_and_variants(self):
        for il in (False, True):
            for code, arch in [(0x14C, "x86"), (0x8664, "x64")]:
                root = self.root / str(il) / arch
                game(root, il=il, code=code)
                before = snapshot(root)
                app = detect(root)
                self.assertEqual((app.arch, app.runtime), (arch, "IL2CPP" if il else "Mono"))
                self.assertEqual(len(app.packages), 2)
                self.assertIn(arch, app.packages[0].name)
                self.assertEqual(il, "IL2CPP" in app.packages[1].name)
                self.assertEqual(before, snapshot(root))

    def test_ambiguous_or_unknown_is_rejected(self):
        for code in (0, 0xAA64):
            game(self.root, code=code)
            self.assertRaises(ValueError, detect, self.root)
        game(self.root)
        game(self.root, name="另一个")
        self.assertRaisesRegex(ValueError, "多个", detect, self.root)
        write(self.base / "rpg/www/data/System.json")
        self.assertRaisesRegex(ValueError, "RPG Maker", detect, self.base / "rpg")
        self.assertRaises(ValueError, detect, self.base)

    def test_no_replacement_of_foreign_loaders(self):
        for i, path in enumerate(
            [
                "winhttp.dll",
                "version.dll",
                "doorstop_config.ini",
                "BepInEx/leftover",
                "MelonLoader/Other",
                "GameAssembly.dll",
                "BepInEx/core/BepInEx.Unity.IL2CPP.dll",
                "AutoTranslator/Config.ini",
            ]
        ):
            root = self.root / str(i)
            game(root)
            write(root / path)
            before = snapshot(root)
            with self.assertRaises(ValueError, msg=path):
                detect(root)
            self.assertEqual(snapshot(root), before)
        loaded(self.root)
        write(self.root / "winhttp.dll", exe(0x14C))
        self.assertRaisesRegex(ValueError, "位数", detect, self.root)

    def test_existing_reipatcher_and_il2cpp(self):
        game(self.root)
        write(self.root / "旅店_Data/Managed" / CORE)
        existing = detect(self.root)
        self.assertEqual(existing.loader, "ReiPatcher")
        self.assertEqual(existing.plugin, "旅店_Data/Managed/Translators/SakuraTranslate.dll")
        self.assertEqual(existing.config, "AutoTranslator/Config.ini")
        self.assertFalse(existing.packages)
        write(self.root / "BepInEx/marker")
        self.assertRaises(ValueError, detect, self.root)
        fixture = loaded(self.base / "new", il=True)
        self.assertFalse(fixture.packages)
        legacy = write(fixture.root / XUNITY / "Translators/SakuraTranslate_IL2CPP.dll")
        self.assertEqual(fixture.root / detect(fixture.root).plugin, legacy)
        write(fixture.root / fixture.plugin)
        self.assertRaises(ValueError, detect, fixture.root)

    def test_backup_restore_and_second_install(self):
        app = loaded(self.root)
        write(self.root / app.plugin, b"old")
        write(
            self.root / app.config,
            "[General]\r\nLanguage=en\r\n[Other]\r\n# 留下\r\nIgnore=1\r\n".encode("utf-16"),
        )
        write(self.root / "save/slot1")
        write(self.root / "BepInEx/plugins/Other.dll")
        before = snapshot(self.root)
        action = self.plan()
        changes = action.prepare(CONFIG)
        self.assertEqual([r["action"] for r in changes], ["更新", "更新"])
        self.assertEqual(snapshot(self.root), before)
        backup = self.root / action.apply()
        self.assertTrue(backup.exists())
        self.assertEqual((backup / (app.plugin + ".bak")).read_bytes(), b"old")
        self.assertIn("# 留下\r\nIgnore=1", decode(app.ini()))
        self.assertIn("Language=zh", decode(app.ini()))
        self.assertIn("HistoryMode=Story", decode(app.ini()))
        self.assertFalse(self.plan().prepare(CONFIG))
        action.undo()
        self.assertEqual(before, snapshot(self.root))
        self.assertTrue(backup.exists())

    def test_fresh_il2cpp_can_be_uninstalled_without_removing_later_files(self):
        app = loaded(self.root, il=True)
        action = self.plan()
        action.prepare(CONFIG)
        self.assertFalse(action.apply())
        self.assertEqual((self.root / app.plugin).read_bytes(), b"IL2CPP")
        other = write((self.root / app.plugin).parent / "user.txt")
        action.undo()
        self.assertFalse((self.root / app.plugin).exists())
        self.assertFalse((self.root / app.config).exists())
        self.assertTrue(other.exists())

    def test_component_profiles_and_button_labels_follow_install_undo(self):
        game = loaded(self.root)
        raw = b"[General]\nLanguage=fr\n[TextFrameworks]\nEnableTextMesh=False\nCustom=1\n"
        write(self.root / game.config, raw)
        before = snapshot(self.root)
        labels = '{"StartButton|StartImage":"开始游戏"}'
        options = dict(CONFIG, ImageButtonLabels=labels)
        self.assertIn("EnableTextMesh=False", decode(merge(raw, options)))
        self.assertNotIn("EnableIMGUI", decode(merge(raw, options)))
        job = self.plan()
        job.prepare(options, "text")
        self.assertEqual(before, snapshot(self.root))
        job.apply()
        ini = decode(game.ini())
        for line in ("EnableTextMesh=True", "EnableIMGUI=False", "EnableTextMeshPro=True",
                     "EnableFairyGUI=True", "Custom=1", "ImageButtonLabels=" + labels):
            self.assertIn(line, ini)
        self.assertFalse(self.plan().prepare(options, "text"))
        self.assertIn("EnableIMGUI=True", decode(merge(game.ini(), options, "imgui")))
        job.undo()
        self.assertEqual(before, snapshot(self.root))

    def test_image_rules_and_component_overrides_cannot_spill_into_other_settings(self):
        game = loaded(self.root, il=True)
        untouched = snapshot(self.root)
        with self.assertRaisesRegex(ValueError, "Mono"):
            self.plan().prepare(dict(CONFIG, ImageButtonLabels='{"A|B":"开始"}'), "imgui")
        self.assertEqual(snapshot(self.root), untouched)
        for invalid in ('{"a":"标签"}', '{"|B":"空"}', '{"A|B":"a","A|B":"b"}',
                        '{"A|B":"<color=x>"}', '[]', '{"A|B":null}', '{"A|B":"x\\nnew"}'):
            with self.assertRaises(ValueError):
                merge(game.ini(), dict(CONFIG, ImageButtonLabels=invalid))
        with self.assertRaises(ValueError):
            merge(b"[TextFrameworks]\nEnableUGUI=True\nenableugui=False", CONFIG, "core")
        with self.assertRaises(ValueError):
            merge(game.ini(), CONFIG, "untrusted")

    def test_recheck_before_applying_and_undoing(self):
        app = loaded(self.root)
        action = self.plan()
        action.prepare(CONFIG)
        original = write(self.root / app.config, b"[General]\nLanguage=en")
        self.assertRaises(ValueError, action.apply)
        self.assertFalse((self.root / app.plugin).exists())
        action = self.plan()
        action.prepare(CONFIG)
        action.apply()
        original.write_bytes(b"edited")
        before = snapshot(self.root)
        self.assertRaises(ValueError, action.undo)
        self.assertEqual(before, snapshot(self.root))

    def test_same_bitness_exe_update_invalidates_preview_and_old_receipt(self):
        loaded(self.root)
        program = self.root / "旅店.exe"
        action = self.plan()
        action.prepare(CONFIG)
        program.write_bytes(exe(0x8664) + b"version two")
        expected = snapshot(self.root)
        self.assertRaises(ValueError, action.apply)
        self.assertEqual(snapshot(self.root), expected)
        updated = self.plan()
        updated.prepare(CONFIG)
        updated.apply()
        self.assertTrue(receipts.save(updated))
        program.write_bytes(exe(0x8664) + b"version three")
        self.assertRaises(ValueError, updated.undo)
        self.assertIsNone(receipts.recover(detect(self.root)))

    def test_simulated_locked_ini_rolls_back_plugin(self):
        app = loaded(self.root)
        write(self.root / app.plugin, b"previous")
        before = snapshot(self.root)
        action = self.plan()
        action.prepare(CONFIG)
        store = action._store

        def interrupt(name, *args):
            if name == app.config:
                raise PermissionError()
            store(name, *args)

        with patch.object(action, "_store", side_effect=interrupt):
            self.assertRaises(PermissionError, action.apply)
        self.assertEqual(snapshot(self.root), before)
        self.assertFalse(action.applied)

    def test_no_arbitrary_paths_or_package_destinations(self):
        for path in ["", "D:/tmp", "BepInEx/temp. ", "/outside", "../other", r"folder\file", "a:b"]:
            self.assertRaises(ValueError, checked, self.root, path)
        for path in ["../abc", "/abc", "mygame.exe", "BepInEx/../mygame.exe", "foo:abc", r"BepInEx\file"]:
            data = BytesIO()
            with ZipFile(data, "w") as z:
                # zipfile changes Windows separators to '/' when creating archives.
                z.writestr(path.replace("\\", "!"), b"test")
            raw = data.getvalue().replace(b"BepInEx!file", rb"BepInEx\file")
            pkg = Package(
                "test", "https://example.test/file.zip", len(raw), hashlib.sha256(raw).hexdigest()
            )
            local = write(self.offline / pkg.name, raw)
            self.assertRaises(ValueError, list, pkg.files(self.offline))
            local.write_bytes(b"_" * len(raw))
            self.assertRaisesRegex(ValueError, "校验", pkg.read, self.offline)

    def test_missing_plugin_and_foreign_files(self):
        game(self.root)
        action = self.plan()
        self.plugins["Mono"].unlink()
        self.assertRaisesRegex(ValueError, "缺少", action.prepare, CONFIG)
        write(self.plugins["Mono"])
        write(self.root / "unrelated", b"keep")
        with patch.object(Package, "files", return_value=[("unrelated", b"changed")]):
            self.assertRaisesRegex(ValueError, "已存在", action.prepare, CONFIG)
        self.assertEqual((self.root / "unrelated").read_bytes(), b"keep")

    def test_reopen_to_restore_and_validate_receipt(self):
        app = loaded(self.root)
        write(self.root / app.plugin, b"old")
        write(self.root / app.config, b"[Service]\nEndpoint=prior\n[Other]\nGame=unrelated")
        original = snapshot(self.root)
        action = self.plan()
        action.prepare(CONFIG)
        action.apply()
        self.assertTrue(receipts.save(action))
        file = receipts._file(app)
        content = file.read_text("utf8")
        self.assertNotIn("unrelated", content)
        self.assertNotIn("localhost", content)
        self.assertNotIn("127.0.0.1", content)
        self.assertNotIn("ApiModel", content)
        self.assertNotIn(str(self.root), content)
        file.write_text(content.replace(app.config, "save/slot1.json"), encoding="utf8")
        self.assertIsNone(receipts.recover(app))
        file.write_text(content, encoding="utf8")
        session = Session(self.root, (self.plugins, self.offline))
        url = "http://127.0.0.1:41839"
        with TestClient(
            create_app(41839, "unit", session),
            base_url=url,
            headers={"Origin": url, "X-Sakura-Session": "unit"},
        ) as client:
            result = client.post("/api/select", json={"startup": True}).json()
            self.assertEqual(result["restored_files"], 2)
            response = client.post("/api/undo", json={"ticket": result["undo"]})
            self.assertEqual(response.status_code, 200, response.text)
        self.assertFalse(file.exists())
        self.assertEqual(snapshot(self.root), original)

    def test_receipt_does_not_allow_replacing_a_modified_file(self):
        app = loaded(self.root)
        action = self.plan()
        action.prepare(CONFIG)
        action.apply()
        self.assertTrue(receipts.save(action))
        write(self.root / app.config, b"[General]\nLanguage=user-edited")
        before = snapshot(self.root)
        restored = receipts.recover(app)
        self.assertRaises(ValueError, restored.undo)
        self.assertEqual(snapshot(self.root), before)
        with patch.object(receipts, "_file", side_effect=PermissionError):
            self.assertFalse(receipts.save(action))
            self.assertIsNone(receipts.recover(app))

    def test_read_only_cache_and_log_are_scoped_to_the_selected_game(self):
        app = loaded(self.root)
        write(self.root / app.config, b"[General]\nLanguage=zh\n[Files]\nDirectory=../save")
        cache = write(
            self.root / "BepInEx/Translation/zh/Text/_AutoGeneratedTranslations.txt",
            "おはよう=早安\n".encode("utf-16"),
        )
        write(self.root / "BepInEx/LogOutput.log", b"Sakura: Ready")
        before = snapshot(self.root)
        session = Session(self.root, (self.plugins, self.offline))
        url = "http://127.0.0.1:41839"
        with TestClient(
            create_app(41839, "token", session),
            base_url=url,
            headers={"Origin": url, "X-Sakura-Session": "token"},
        ) as client:

            def select():
                return client.post("/api/select", json={"startup": True}).json()["ticket"]

            ticket = select()

            def read(kind, **kwargs):
                return client.post("/api/game-output", json={"ticket": ticket, "kind": kind, **kwargs})

            self.assertEqual(read("cache").json()["text"], "おはよう=早安\n")
            self.assertEqual(read("log").json()["text"], "Sakura: Ready")
            self.assertEqual(read("log", path="save/slot1").status_code, 422)
            self.assertEqual(read("config").status_code, 422)
            self.assertEqual(snapshot(self.root), before)
            select()
            self.assertEqual(read("cache").status_code, 409)
            ticket = select()
            cache.unlink()
            self.assertEqual(read("cache").status_code, 422)

    def test_project_cache_is_local_and_survives_reopen(self):
        loaded(self.root)
        cache = write(
            self.root / "BepInEx/Translation/zh/Text/_AutoGeneratedTranslations.txt",
            "駅=站\n旅館=旅馆\n".encode(),
        )
        original = snapshot(self.root)
        session = Session(self.root, (self.plugins, self.offline))
        url = "http://127.0.0.1:41839"
        with TestClient(create_app(41839, "token", session), base_url=url) as client:

            def ask(op, **data):
                return client.post("/api/" + op, json=data)

            self.assertEqual(ask("projects/list").status_code, 403)
            client.headers.update({"Origin": url, "X-Sakura-Session": "token"})
            with patch("desktop.server.choose_game", return_value=self.base):
                p = ask("library").json()["games"][0]["project"]
            self.assertEqual(ask("select", project=p["id"], startup=True).status_code, 422)

            def reopen():
                chosen = ask("select", project=p["id"]).json()
                return ask("game-output", ticket=chosen["ticket"], kind="cache").json()

            doc = reopen()
            payload = {
                "ticket": doc["binding"]["ticket"],
                "rev": 0,
                "done": 2,
                "total": 2,
                "alerts": 0,
                "modified": 1,
                "edits": [["駅", "站", "车站", True], ["旅館", "旅馆", "旅馆", True]],
            }
            self.assertEqual(ask("projects/save", **payload, key="no").status_code, 422)
            self.assertEqual(ask("projects/save", **payload).json()["rev"], 1)
            self.assertEqual(ask("projects/save", **payload).status_code, 409)
            meta = ask(
                "projects/edit", id=p["id"], meta=0, note="三章", stage="paused", pinned=True
            ).json()
            self.assertEqual(meta["status"], "已暂停")
            self.assertEqual(ask("projects/edit", id=p["id"], meta=0, note="旧稿").status_code, 409)
            recovered = reopen()
            self.assertEqual(recovered["binding"]["project"]["note"], "三章")
            self.assertCountEqual(recovered["binding"]["edits"], payload["edits"])
            self.assertEqual(ask("projects/save", **dict(payload, rev=1)).status_code, 409)
            self.assertEqual(snapshot(self.root), original)
            cache.write_text("駅=驿站\n花=花\n", encoding="utf-8")
            updated = reopen()
            self.assertIn("駅=驿站", updated["text"])
            self.assertCountEqual(updated["binding"]["edits"], payload["edits"])

    def test_strategy_is_scoped_and_separate_from_review_and_model_settings(self):
        loaded(self.root)
        session = Session(self.root, (self.plugins, self.offline))
        url = "http://127.0.0.1:41839"
        with TestClient(
            create_app(41839, "token", session),
            base_url=url,
            headers={"Origin": url, "X-Sakura-Session": "token"},
        ) as client:

            def ask(op, **kwargs):
                return client.post("/api/" + op, json=kwargs)

            game = ask("select", startup=True).json()
            ticket = game["ticket"]
            options = {
                "HistoryMode": "Story",
                "HistorySize": 6,
                "HistoryChars": 1536,
                "HistoryTimeoutSeconds": 120,
                "ProtectGameText": True,
                "FixDegeneration": True,
                "EnableShortDelay": False,
                "DisableSpamChecks": False,
                "Debug": False,
                "KeepOriginal": ["开始游戏"],
                "DictMode": "MatchOriginalText",
                "Dict": {"駅": ["车站", "", "lock"]},
            }
            payload = {"ticket": ticket, "rev": 0, "options": options}
            save = "projects/strategy/save"
            for invalid in [
                {"Endpoint": "local"},
                {"UseApiKey": True},
                {"HistorySize": -1},
                {"ApiModel": "local"},
            ]:
                self.assertEqual(
                    ask(save, **dict(payload, options=dict(options, **invalid))).status_code, 422
                )
            stored = ask(save, **payload).json()
            self.assertEqual(stored["project"]["policy"], 1)
            self.assertFalse(stored["project"]["draft"])
            self.assertEqual(ask(save, **payload).status_code, 409)
            new = ask("select", project=game["project"]["id"]).json()
            self.assertEqual(ask("projects/strategy", ticket=ticket).status_code, 409)
            saved = ask("projects/strategy", ticket=new["ticket"]).json()
            self.assertEqual(saved, {"rev": 1, "options": options})

    def test_offline_guide_matches_the_pinned_packages(self):
        guide = (Path(__file__).resolve().parents[1] / "docs/official-packages.md").read_text("utf-8")
        for package in (*LOADERS.values(), *TRANSLATORS.values()):
            self.assertIn(f"[{package.name}]({package.url})", guide)
            self.assertIn(f"{package.length:,}", guide)
            self.assertIn(package.sha, guide)

    def test_partial_custom_bootstrap_shows_warning_without_replacing_components(self):
        fresh = self.root / "fresh"
        game(fresh)
        self.assertEqual(detect(fresh).describe(fresh)["missing_bootstrap"], [])
        ready = loaded(self.root)
        self.assertEqual(
            ready.describe(fresh)["missing_bootstrap"], ["winhttp.dll", "doorstop_config.ini"]
        )
        write(self.root / "winhttp.dll", exe(0x8664))
        write(self.root / "doorstop_config.ini")
        self.assertEqual(detect(self.root).describe(fresh)["missing_bootstrap"], [])

    def test_native_selection_and_one_use_install_tickets(self):
        loaded(self.root)
        session = Session(self.root, (self.plugins, self.offline))
        port = 41839
        url = f"http://127.0.0.1:{port}"
        headers = {"Origin": url, "X-Sakura-Session": "unit"}
        with TestClient(create_app(port, "unit", session), base_url=url) as client:
            for asset in ASSETS:
                self.assertEqual(client.get("/" + asset).status_code, 200, asset)
            self.assertEqual(client.get("/desktop.py").status_code, 404)
            self.assertEqual(client.post("/api/select", json={}).status_code, 403)
            client.headers.update(headers)

            def ask(op, **data):
                return client.post("/api/" + op, json=data)

            self.assertEqual(ask("select", path="unselected").status_code, 422)
            with patch("desktop.server.choose_game", return_value=None):
                self.assertIsNone(ask("select").json())
            result = ask("select", startup=True).json()
            self.assertEqual(result["name"], "旅店")
            self.assertNotIn(str(self.root), result.values())
            start = {"ticket": result["ticket"], "settings": CONFIG}
            self.assertEqual(ask("apply", ticket=result["ticket"]).status_code, 409)
            old = ask("prepare", **start).json()["ticket"]
            prepared = ask("prepare", **start).json()
            self.assertEqual(prepared["target"], str(self.root))
            current = prepared["ticket"]
            self.assertEqual(ask("apply", ticket=old).status_code, 409)
            done = ask("apply", ticket=current).json()
            self.assertTrue(done["project"]["installed"])
            self.assertTrue(ask("projects/list").json()[0]["installed"])
            self.assertEqual(done["files"], 2)
            self.assertEqual(ask("apply", ticket=current).status_code, 409)
            self.assertEqual(ask("undo", ticket=done["undo"]).json(), {"restored": True})
            self.assertFalse(ask("projects/list").json()[0]["installed"])
            self.assertEqual(ask("undo", ticket=done["undo"]).status_code, 409)
            client.headers["Origin"] = "http://other.example"
            self.assertEqual(ask("select", startup=True).status_code, 403)


class Settings(unittest.TestCase):
    def test_only_translation_options_can_change(self):
        for extra in [
            {"ApiKey": "no"},
            {"Foo": "a"},
            {"ApiModel": "v\nSetting=1"},
            {"Endpoint": "file:///local"},
            {"Endpoint": "https://user:x@localhost"},
            {"Endpoint": "http://localhost:0"},
            {"ApiModel": " "},
        ]:
            self.assertRaises(ValueError, merge, b"", {**CONFIG, **extra})
        for raw in [
            b"[General]\nLanguage=zh\nlanguage=en",
            b"[Service]\n[service]",
            b"junk",
            b"\0",
            b"\xff",
        ]:
            self.assertRaises(ValueError, merge, raw, CONFIG)
        raw = b"; comment\n[Service]\nEndpoint = Old\n[Other]\nExtra=3\n"
        result = merge(raw, CONFIG)
        self.assertIn(b"Endpoint = SakuraTranslate", result)
        self.assertIn(b"[Other]\nExtra=3\n", result)
        self.assertNotIn(b"\r", result)
        self.assertEqual(result, merge(result, CONFIG))

    def test_probe_fixed_input_and_sampler(self):
        probe = Probe(
            endpoint=CONFIG["Endpoint"], model="test", temperature=0, top_p=0.3, key="local-only"
        )
        body = probe.payload()
        self.assertEqual((body["temperature"], body["top_p"]), (0, 0.3))
        self.assertEqual(len(body["messages"]), 1)
        self.assertIn("こんにちは", body["messages"][0]["content"])
        self.assertNotIn("local-only", str(body))
        probe.protocol = "Responses"
        self.assertFalse(probe.payload()["store"])
        self.assertNotIn("temperature", probe.payload())
        self.assertNotIn("top_p", probe.payload())

    def test_probe_discovery_does_not_return_headers_or_provider_error(self):
        probe = Probe(endpoint=CONFIG["Endpoint"], model="test", key="not-logged")

        def mocked(data, status=200):
            return httpx.Response(status, json=data, request=httpx.Request("GET", BASE))

        with patch("desktop.probe.httpx.stream") as stream:
            stream.return_value.__enter__.return_value = mocked(
                {"data": [{"id": "a"}, {"id": "a"}, {"id": "b"}]}
            )
            self.assertEqual(probe.run(listing=True), {"models": ["a", "b"]})
            self.assertEqual(stream.call_args.args, ("GET", BASE + "/v1/models"))
            self.assertIsNone(stream.call_args.kwargs["json"])
            stream.return_value.__enter__.return_value = mocked({"detail": "not-logged"}, 401)
            with self.assertRaisesRegex(ValueError, "HTTP 401") as error:
                probe.run()
            self.assertNotIn("not-logged", str(error.exception))
            bad = {"choices": [{"finish_reason": "length", "message": {"content": "truncated"}}]}
            stream.return_value.__enter__.return_value = mocked(bad)
            self.assertRaises(ValueError, probe.run)
        probe.endpoint = BASE + "/custom"
        self.assertRaises(ValueError, probe.run, True)
