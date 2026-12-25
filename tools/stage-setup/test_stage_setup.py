"""python -m unittest tools/stage-setup/test_stage_setup.py"""
import json
import subprocess
import sys
import tempfile
import unittest
from pathlib import Path
from unittest import mock

HERE = Path(__file__).resolve().parent
sys.path.insert(0, str(HERE))
import stage_setup


class StageSetup(unittest.TestCase):
    def setUp(self):
        temp = tempfile.TemporaryDirectory()
        self.addCleanup(temp.cleanup)
        self.root = Path(temp.name)

    def game(self, name):
        sqpack = self.root / name / "game" / "sqpack"
        for area in ("ffxiv", "ex1", "ex4"):
            (sqpack / area).mkdir(parents=True)
        return sqpack

    def test_any_folder_of_the_game_is_enough(self):
        sqpack = self.game("最终幻想 XIV")
        for given in (sqpack, sqpack.parent, sqpack.parent.parent, f'"{sqpack.parent}"', f" {sqpack.parent.parent}\\ "):
            self.assertEqual(stage_setup.find_sqpack(given), sqpack, given)

    def test_other_folders_are_refused(self):
        (self.root / "game" / "sqpack").mkdir(parents=True)   # without the area data
        for given in (self.root, self.root / "missing", ""):
            self.assertIsNone(stage_setup.find_sqpack(given), given)

    def test_games_known_to_the_launchers(self):
        sqpack = self.game("a")
        for launcher, text in (("XIVLauncher", json.dumps({"GamePath": str(self.root / "a")})),
                               ("XIVLauncherCN", json.dumps({"GamePath": str(self.root / "gone")})),
                               ("XIVLauncherKR", "{broken")):
            (self.root / "appdata" / launcher).mkdir(parents=True)
            (self.root / "appdata" / launcher / "launcherConfigV3.json").write_text(text, encoding="utf-8-sig")
        self.assertEqual(stage_setup.launcher_games(self.root / "appdata"), [sqpack])
        self.assertEqual(stage_setup.launcher_games(self.root / "nowhere"), [])

    def test_a_finished_stage_is_kept_and_a_failure_leaves_nothing(self):
        def built(*args, **kwargs):
            out = Path(sys.argv[sys.argv.index("--out") + 1])
            out.mkdir()
            (out / stage_setup.STAGE).write_bytes(b"stage")
        with mock.patch.object(stage_setup.build, "main", built):
            target = stage_setup.make(self.root, self.root / "out")
        self.assertEqual(target.read_bytes(), b"stage")
        with mock.patch.object(stage_setup.build, "main", side_effect=subprocess.CalledProcessError(1, "step")):
            with self.assertRaises(subprocess.CalledProcessError):
                stage_setup.make(self.root, self.root / "out2")
        self.assertEqual(target.read_bytes(), b"stage")
        self.assertEqual([p.name for p in (self.root / "out").iterdir()], [stage_setup.STAGE])
        self.assertEqual(list((self.root / "out2").iterdir()), [])

    def test_a_script_is_run_like_python_would(self):
        (self.root / "neighbour.py").write_text("VALUE = '棚'", encoding="utf-8")
        (self.root / "step.py").write_text("import sys, neighbour\nopen(sys.argv[1], 'w', encoding='utf-8').write(neighbour.VALUE)\n"
                                           "assert __name__ == '__main__'", encoding="utf-8")
        subprocess.run([sys.executable, str(HERE / "stage_setup.py"), str(self.root / "step.py"), str(self.root / "o.txt")], check=True)
        self.assertEqual((self.root / "o.txt").read_text(encoding="utf-8"), "棚")


if __name__ == "__main__":
    unittest.main()
