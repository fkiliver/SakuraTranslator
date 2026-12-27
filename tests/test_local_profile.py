import unittest
from pathlib import Path
from tempfile import TemporaryDirectory
from unittest.mock import patch

from desktop import local_profile
from desktop.local_profile import LocalProfile


class ProfileTests(unittest.TestCase):
    def setUp(self):
        temp = TemporaryDirectory()
        self.addCleanup(temp.cleanup)
        self.path = Path(temp.name) / "settings/model-profile.json"
        mock = patch.object(local_profile, "_location", return_value=self.path)
        mock.start()
        self.addCleanup(mock.stop)
        self.doc = {
            "endpoint": "http://localhost:8080/v1/chat/completions",
            "model": "model-id",
            "profile": "sakura:2.0beta1",
            "protocol": "chat_completions",
            "version": 1,
        }

    def test_only_explicit_save_creates_profile(self):
        read = LocalProfile(action="read")
        self.assertIsNone(read.run())
        self.assertFalse(self.path.parent.exists())
        for options in [{}, {"version": 2, "top_p": 0.3, "temperature": 0}]:
            expected = {**self.doc, **options}
            LocalProfile(action="save", profile=expected).run()
            self.assertEqual(read.run(), expected)
        LocalProfile(action="clear").run()
        self.assertFalse(self.path.exists())

    def test_reject_secrets_unrelated_fields_and_bad_numbers(self):
        saved = LocalProfile(action="save", profile=self.doc).run()
        for invalid in [
            {"api_key": "not accepted"},
            {"dict": {}},
            {"version": 2},
            {"model": "x\nx"},
            {"endpoint": "https://host/v1/chat/completions?access=xyz"},
            {"endpoint": "https://user:pass@host/v1/chat/completions"},
            {"version": 2, "top_p": 2, "temperature": 0},
            {"version": 2, "top_p": 0, "temperature": True},
        ]:
            test = LocalProfile(action="save", profile={**self.doc, **invalid})
            self.assertRaises(ValueError, test.run)
        self.assertEqual(LocalProfile(action="read").run(), saved)
