"""Silence the ambient loop that the mid-gray set in weather 44 still selects."""
import argparse
import io
import json
import struct
import zipfile
from pathlib import Path

from build_448_material_pair import encode, read_package
from build_448_quiet import SOUND_ENV


BASELINES = {
    "0.18.0": ("26c1d9a2052bd60477a31c47f8e0c3cf7b301d2adde3fac5f54bd4cd7a080b4f", "0.20", "Stable Stage"),
    "0.19.0": ("44673e8c18aa0b3f8477709c1278ff7fa77859d2ba0b6fb8b4bd37b43959a8f1", "0.21", "Capture Stage"),
}
COLORS = {45, 46, 47, 48, 56}


def ambient_slots(data):
    # Same row layout as quiet_weather in build_448_quiet. Yields the position
    # of the five string references and the path each one currently selects.
    assert data[:4] == b"ESSB" and data[12:16] == b"ENVS"
    offset, count = struct.unpack_from("<2I", data, 24)
    for i in range(count):
        entry = 20 + offset + i * 16
        start, channels, weather, end = struct.unpack_from("<4I", data, entry)
        key = entry + start
        assert channels == 1 and end - start == 48
        assert struct.unpack_from("<7I", data, key) == (12, 1, 20, 4, 0, 12, 5)
        slots = key + 28
        paths = [data[slots + at:data.index(0, slots + at)] for at in struct.unpack_from("<5I", data, slots)]
        yield weather, slots, paths


def quiet_gray(data):
    before = {weather: (slots, paths) for weather, slots, paths in ambient_slots(data)}
    assert all(before[w][1] == [b""] * 5 for w in COLORS)
    slots, paths = before[44]
    assert paths == [b"bgcommon/sound/zon/zon_z1e9_white_loop.scd", b"", b"", b"", b""]
    result = bytearray(data)
    struct.pack_into("<I", result, slots, struct.unpack_from("<I", data, slots + 4)[0])
    after = {weather: paths for weather, _, paths in ambient_slots(bytes(result))}
    assert after == {w: p for w, (_, p) in before.items()} | {44: [b""] * 5}
    return bytes(result)


def build(baseline):
    with zipfile.ZipFile(baseline) as archive:
        version = json.loads(archive.read("meta.json"))["Version"]
    if version not in BASELINES:
        raise ValueError("Expected Stable Stage v0.18 or Capture Stage v0.19")
    digest, version, name = BASELINES[version]
    assets = read_package(baseline, digest)
    local = json.loads(assets["default_mod.json"])["Files"][SOUND_ENV]
    assets[local] = quiet_gray(assets[local])
    meta = json.loads(assets["meta.json"])
    meta.update(Name=f"Round Table Studio - {name} v{version}", Version=f"{version}.0",
                Description="六色摄影棚。中灰棚与其余五色一样关闭场地环境声，布景和灯光沿用上一版。")
    assets["meta.json"] = encode(meta)
    return assets


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("baseline", type=Path)
    parser.add_argument("output", type=Path)
    args = parser.parse_args()
    assets = build(args.baseline)
    buf = io.BytesIO()
    with zipfile.ZipFile(buf, "w") as archive:
        for name, value in sorted(assets.items()):
            archive.writestr(zipfile.ZipInfo(name), value, zipfile.ZIP_DEFLATED, compresslevel=9)
    with zipfile.ZipFile(buf) as archive:
        assert archive.testzip() is None
    args.output.parent.mkdir(parents=True, exist_ok=True)
    with args.output.open("xb") as output:
        output.write(buf.getvalue())


if __name__ == "__main__":
    main()
