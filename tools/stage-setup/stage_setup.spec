# PyInstaller spec: python -m PyInstaller --distpath <dir> --workpath <dir> tools/stage-setup/stage_setup.spec
from importlib.metadata import distribution
from pathlib import Path
import sys

here = Path(SPECPATH)
root = here.parents[1]
# The steps of build.py are run from their files, so what they import has to be named here.
steps = sorted((root / "tools" / "enuo").glob("*.py"))
data = [(str(path), "tools/enuo") for path in steps]
data += [(str(root / "docs" / "evidence" / name), "docs/evidence") for name in ("packages.json", "a2fb-weather.json")]
pyinstaller = distribution("pyinstaller")
data += [(str(Path(sys.base_prefix) / "LICENSE.txt"), "licenses/python"),
         (str(pyinstaller.locate_file(f"pyinstaller-{pyinstaller.version}.dist-info/licenses/COPYING.txt")), "licenses/pyinstaller")]

a = Analysis([str(here / "stage_setup.py")], pathex=[str(root)], datas=data,
             hiddenimports=["argparse", "hashlib", "io", "json", "math", "re", "shutil", "struct", "zipfile", "zlib"],
             excludes=["tkinter", "numpy", "PIL", "_ssl", "_hashlib", "_bz2", "_lzma", "_socket", "_decimal"])
# Windows 10/11 supplies its Universal CRT.
a.binaries = [entry for entry in a.binaries if not Path(entry[0]).name.lower().startswith(("api-ms-win-", "ucrtbase"))]
pyz = PYZ(a.pure)
exe = EXE(pyz, a.scripts, [("X utf8=1", None, "OPTION")], exclude_binaries=True, name="GreenScreenStageSetup", console=True, upx=False)
collect = COLLECT(exe, a.binaries, a.datas, name="GreenScreenStageSetup", upx=False)
