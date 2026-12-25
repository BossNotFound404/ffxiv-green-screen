"""Make the studio's stage from the reader's own game: a program to double-click, without Python.

The stage is made of game files, so it cannot be handed out. What is handed out is this program; it runs
build.py, which reads the game folder and never writes to it, and checks the result.
"""
import contextlib
import io
import json
import os
import runpy
import sys
import tempfile
from pathlib import Path

if not getattr(sys, "frozen", False):
    sys.path.insert(0, str(Path(__file__).resolve().parents[2]))
import build

STAGE = build.NEUTRAL_STABLE


def find_sqpack(given):
    """The game's sqpack folder, from any of the folders above it."""
    text = str(given).strip().strip('"')
    if not text:
        return None
    for path in (Path(text), Path(text) / "sqpack", Path(text) / "game" / "sqpack"):
        if path.name == "sqpack" and all((path / area).is_dir() for area in ("ffxiv", "ex1", "ex4")):
            return path
    return None


def launcher_games(appdata):
    """The games that the launchers of Dalamud know about."""
    found = []
    for config in sorted(Path(appdata).glob("XIVLauncher*/launcherConfigV3.json")):
        try:
            sqpack = find_sqpack(json.loads(config.read_text(encoding="utf-8-sig")).get("GamePath") or "")
        except (AttributeError, OSError, ValueError):
            continue
        if sqpack and sqpack not in found:
            found.append(sqpack)
    return found


def make(sqpack, folder):
    folder.mkdir(parents=True, exist_ok=True)
    with tempfile.TemporaryDirectory() as work:
        before, sys.argv = sys.argv, ["build.py", "--studio", "--sqpack", str(sqpack), "--out", str(Path(work) / "studio")]
        try:
            with contextlib.redirect_stdout(io.StringIO()):   # names of its steps, and a folder that is gone soon
                build.main()
        finally:
            sys.argv = before
        target = folder / STAGE
        target.write_bytes((Path(work) / "studio" / STAGE).read_bytes())
    return target


def choose(given):
    if given:
        if sqpack := find_sqpack(given):
            return sqpack
        print(f"这个文件夹里没有找到游戏数据：{given}\n")
    games = launcher_games(os.environ.get("APPDATA", ""))
    if len(games) == 1:
        print(f"找到游戏：{games[0].parent}")
        return games[0]
    for number, game in enumerate(games, 1):
        print(f"  {number}  {game.parent}")
    while True:
        answer = input("输入要用的编号，按回车：" if games else "把游戏文件夹（里面有 game 的那个）拖到这个窗口，按回车：").strip()
        if answer.isdigit() and 0 < int(answer) <= len(games):
            return games[int(answer) - 1]
        if sqpack := find_sqpack(answer):
            return sqpack
        print("没有找到游戏数据，请再试一次。")


def main():
    print("绿幕棚包生成程序\n用你自己的游戏文件生成摄影棚的布景，只读取，不会改动游戏。\n")
    code = 1
    try:
        sqpack = choose(sys.argv[1] if len(sys.argv) > 1 else "")
        print("\n正在生成，一般不到一分钟……\n")
        target = make(sqpack, Path(sys.executable if getattr(sys, "frozen", False) else __file__).resolve().parent)
        print(f"\n做好了：{target}\n\n下一步：把它放到 RoundTableStudio.dll 旁边，进棚时会自动导入 Penumbra。")
        code = 0
    except (EOFError, KeyboardInterrupt):
        print("\n没有生成。")
    except (Exception, SystemExit) as error:
        print(f"\n没有生成：{error}\n\n如果游戏刚更新过，可能是布景用到的文件变了，要等绿幕出新版。")
    try:
        input("\n按回车关闭。")
    except (EOFError, KeyboardInterrupt):
        pass
    return code


if __name__ == "__main__":
    # build.py starts its steps with sys.executable, which is this program once it is packed.
    if len(sys.argv) > 1 and sys.argv[1].endswith(".py") and Path(sys.argv[1]).is_file():
        script = sys.argv[1]
        sys.argv = sys.argv[1:]
        sys.path.insert(0, str(Path(script).parent))
        runpy.run_path(script, run_name="__main__")
    else:
        sys.exit(main())
