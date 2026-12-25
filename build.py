"""Build recording studio packages from a local FFXIV client."""
import argparse
import hashlib
import os
from pathlib import Path
import shutil
import subprocess
import sys
import tempfile


# Archived plugins and the six-color plugin verify the complete package bytes.
STABLE_STAGE = "RoundTable_StableStage_v0.16.pmp"
CAPTURE_STAGE = "RoundTable_CaptureStage_v0.17.pmp"
GRAY_STABLE = "RoundTable_StableStage_v0.18.pmp"
GRAY_CAPTURE = "RoundTable_CaptureStage_v0.19.pmp"
QUIET_STABLE = "RoundTable_StableStage_v0.20.pmp"
QUIET_CAPTURE = "RoundTable_CaptureStage_v0.21.pmp"
NEUTRAL_STABLE = "RoundTable_StableStage_v0.22.pmp"
NEUTRAL_CAPTURE = "RoundTable_CaptureStage_v0.23.pmp"
# Both deflaters used by Windows CPython produce the same unpacked resources.
# The second hash in each pair is the encoding used by the older archived DLLs.
STUDIO_HASHES = {
    STABLE_STAGE: ("3933e64834b5610f60dcf16faa65033324c99b9ac92c5c68efeefe7843b40c96",
                   "6556cbdc8cff5793aef80e900ce53a273b77ec5252fafd746d71066120388bfe"),
    CAPTURE_STAGE: ("d5ccb529137d8e2490fceec01b0aec98bccc202ca08daa4f4589544699d701c2",
                    "5824fe4a956ae8de59ddc3df65950686c4573e6ab3716c1d7c6f9351d452903b"),
    GRAY_STABLE: ("8130631105fd92b96474d44e4f44bea0e90525bb501a50498b960079a0133340",
                  "f2aae46b95b445cf6c1fc7688dd6b6248dd18787d16b6d2a41a2204d17ef3fb4"),
    GRAY_CAPTURE: ("13248e955989957c3b6282fc561951eb444f038be59b3ae23b17a96e97ac3b0b",
                   "24b47b21dbaac6dcffed0fce5648c103acbb50451fb7e87ce2f38ffddfd7054f"),
    QUIET_STABLE: ("5800baad73fe16d53303a3ab9b9f12a484295c904c3baca2296c39cdec207562",
                   "68696b99e0a2f2948e71204720ccafaa01eaf7a5cda137a0204da9d219a64668"),
    QUIET_CAPTURE: ("d6b861584644a0b4d200e62808223133c31203b0d08abc06315eabb0540f62eb",
                    "4f095062257ad78cd55cacc8192e9856b234750246322e8da5b9e8e74f76f36a"),
    NEUTRAL_STABLE: ("b9e57a1c3d67d3c4af3b50c749e010a78e114f8ebc1fcd4c4cffc430e0188856",
                     "67d77983feb3d95d341548a4e73577d57f026c294ca2795ffb631ac4253834bb"),
    NEUTRAL_CAPTURE: ("1f08a82a4cfb1b19738870df2772f52091f45295aa6eebec4dc2c365d6d2dd85",
                      "41516a55772f81f4b49efcc4cb6f1df37ada5c1969b5afd827402f3c6e1598be"),
}


def studio_steps():
    five_color = "output/EnuoStudio_FiveColor_v0.4/EnuoStudio_FiveColor_v0.4.pmp"
    return [
        ("build_448_floor_probe", five_color, "floors.pmp", "--light-off-floors"),
        ("build_448_material_pair", "floors.pmp", five_color, "materials.pmp"),
        ("build_448_rgb_probe", "floors.pmp", "red.pmp", "--solid-red-probe", "materials.pmp"),
        ("build_448_rgb_probe", "red.pmp", "projected.pmp", "--floor-decals"),
        ("build_448_sky_light", "projected.pmp", "sky.pmp"),
        ("build_448_quiet", "sky.pmp", "quiet.pmp"),
        ("build_448_matched", "quiet.pmp", "matched.pmp"),
        ("build_448_stable", "matched.pmp", "quiet.pmp", STABLE_STAGE),
        ("build_448_capture", STABLE_STAGE, CAPTURE_STAGE),
        ("build_448_gray", STABLE_STAGE, GRAY_STABLE),
        ("build_448_gray", CAPTURE_STAGE, GRAY_CAPTURE),
        ("build_448_gray_quiet", GRAY_STABLE, QUIET_STABLE),
        ("build_448_gray_quiet", GRAY_CAPTURE, QUIET_CAPTURE),
        ("build_448_neutral_env", QUIET_STABLE, NEUTRAL_STABLE),
        ("build_448_neutral_env", QUIET_CAPTURE, NEUTRAL_CAPTURE),
    ]


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--sqpack", default=os.environ.get("FFXIV_SQPACK"), help="Local FFXIV game/sqpack folder")
    mode = parser.add_mutually_exclusive_group()
    mode.add_argument("--studio", action="store_true", help="Build the six-color and archived five-color studio packages")
    mode.add_argument("--all", action="store_true", help="Also build the archived 171, 169 and NativeBW experiments")
    parser.add_argument("--out", type=Path, help="New output folder (defaults to output/studio for --studio, otherwise output/packages)")
    args = parser.parse_args()
    if not args.sqpack:
        parser.error("Use --sqpack or set FFXIV_SQPACK.")
    sqpack = Path(args.sqpack).resolve()
    if not all(any((sqpack / folder).glob(pattern)) for folder, pattern in
               [("ex4", "02*.index2"), ("ffxiv", "01*.index2")]):
        parser.error("Expected a game/sqpack directory containing the ex4 and ffxiv indices.")
    if args.studio and not any((sqpack / "ex1").glob("02*.index2")):
        parser.error("The studio also requires the ex1 area data in game/sqpack.")
    repo = Path(__file__).resolve().parent
    default_output = repo / "output" / ("studio" if args.studio else "packages")
    destination = (args.out or default_output).resolve()
    if destination.exists():
        parser.error("Output folder already exists. Choose a new folder with --out.")
    destination.parent.mkdir(parents=True, exist_ok=True)
    steps = [("build_white_probe",), ("build_stage_probe",), ("build_cloud_probe",), ("build_five_color",)]
    if args.all:
        steps.extend([("build_weather171_probe",), ("build_weather171_environment",),
                      ("build_weather169_probe",), ("build_weather169_probe", "--control"),
                      ("build_weather169_probe", "--layer-test"), ("layouts",), ("build_native_dual",)])
    env = dict(os.environ, FFXIV_SQPACK=str(sqpack), PYTHONIOENCODING="utf-8", PYTHONUTF8="1")
    env.pop("PYTHONOPTIMIZE", None)
    with tempfile.TemporaryDirectory(dir=destination.parent) as staging:
        root = Path(staging)
        tools = root / "tools" / "enuo"
        shutil.copytree(repo / "tools" / "enuo", tools)
        if args.studio:
            evidence = root / "docs" / "evidence"
            evidence.mkdir(parents=True)
            for filename in ("packages.json", "a2fb-weather.json"):
                shutil.copy2(repo / "docs" / "evidence" / filename, evidence)
            steps.extend(studio_steps())
        for name, *flags in steps:
            print("Building", name, *flags, flush=True)
            subprocess.run([sys.executable, str(tools / (name + ".py")), *flags], env=env, cwd=root,
                           check=True, stdout=subprocess.DEVNULL)
        if args.studio:
            packages = [root / name for name in STUDIO_HASHES]
            for package in packages:
                digest = hashlib.sha256(package.read_bytes()).hexdigest()
                if digest not in STUDIO_HASHES[package.name]:
                    raise RuntimeError(f"{package.name} does not match the plugin's required SHA-256. Got {digest}.")
        else:
            packages = sorted((root / "output").glob("*/*.pmp"))
            expected = 10 if args.all else 4
            if len(packages) != expected:
                raise RuntimeError(f"Expected {expected} packages, got {len(packages)}.")
        ready = root / "packages"
        ready.mkdir()
        for package in packages:
            shutil.copy2(package, ready / package.name)
        ready.rename(destination)
    print(f"{len(packages)} packages in {destination}")


if __name__ == "__main__":
    main()
