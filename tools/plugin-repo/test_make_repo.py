"""python -m unittest tools/plugin-repo/test_make_repo.py"""
import json
import sys
import tempfile
import unittest
import zipfile
from pathlib import Path

sys.path.insert(0, str(Path(__file__).resolve().parent))
import make_repo

MANIFEST = {"Author": "a", "Name": "Tool / 工具", "InternalName": "Tool", "AssemblyVersion": "1.2.0.0", "DalamudApiLevel": 15,
            "ApplicableVersion": "any", "Punchline": "p", "Description": "d", "Tags": ["t"]}
URL = "https://github.com/BossNotFound404/tool/releases/download/v1.2.0/Tool-v1.2.0.zip"


class MakeRepo(unittest.TestCase):
    def setUp(self):
        temp = tempfile.TemporaryDirectory()
        self.addCleanup(temp.cleanup)
        self.root = Path(temp.name)

    def package(self, folder="", padding=0, **changes):
        path = self.root / "Tool-v1.2.0.zip"
        with zipfile.ZipFile(path, "w") as z:
            z.writestr(folder + "Tool.dll", b"dll")
            z.writestr(folder + "Tool.json", json.dumps(MANIFEST | changes, ensure_ascii=False))
            z.writestr("data.bin", b"\0" * padding)
        return path

    def test_the_entry_repeats_the_package_and_links_to_it(self):
        entry = make_repo.entry(self.package(), URL, 1798190987)
        self.assertEqual({k: entry[k] for k in MANIFEST if k != "Author"}, {k: v for k, v in MANIFEST.items() if k != "Author"})
        self.assertEqual(entry["Author"], "BossNotFound404")
        self.assertEqual((entry["DownloadLinkInstall"], entry["DownloadLinkUpdate"]), (URL, URL))
        self.assertEqual((entry["RepoUrl"], entry["LastUpdate"]), ("https://github.com/BossNotFound404/tool", "1798190987"))

    def test_packages_that_the_installer_would_refuse(self):
        for text, path in (("最外层", dict(folder="Tool/")), ("版本", dict(AssemblyVersion="1.3.0.0")), ("InternalName", dict(InternalName="Other"))):
            with self.assertRaisesRegex(ValueError, text):
                make_repo.entry(self.package(**path), URL, 0)

    def test_a_package_too_big_for_the_hundred_seconds_is_refused(self):
        with self.assertRaisesRegex(ValueError, "100 秒"):
            make_repo.entry(self.package(padding=make_repo.LARGEST + 1), URL, 0)

    def test_the_published_list_is_valid(self):
        for entry in json.loads(make_repo.LIST.read_text(encoding="utf-8")):
            self.assertRegex(entry["DownloadLinkInstall"], r"^https://github\.com/BossNotFound404/[\w-]+/releases/download/v[\d.]+/[\w.-]+\.zip$")
            self.assertEqual(entry["DownloadLinkInstall"], entry["DownloadLinkUpdate"])
            self.assertIn("/v" + entry["AssemblyVersion"].removesuffix(".0") + "/", entry["DownloadLinkInstall"])


if __name__ == "__main__":
    unittest.main()
