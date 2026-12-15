"""Add a neutral option for the baked ambient light and reflection of the 448 arena.

The arena's one environment location carries spherical-harmonic ambient light and a
reflection cube rendered from the original encounter, whose green dome tints every
surface lit from below or glossy enough to reflect it. The option keeps the luminance
and removes the color: each ambient coefficient becomes a gray of equal luminance, and
each cube face becomes a flat gray at the luminance of that face.
"""
import argparse
import hashlib
import io
import json
import struct
import zipfile
import zlib
from pathlib import Path

from audit_448 import load_ex1_indices, probe
from build_448_material_pair import encode, read_package


BASELINES = {
    "0.20.0": ("ef3a626c7a981464deb7b466da2881ec5f7846717c4d07bb99011099d51c9129", "0.22", "Stable Stage"),
    "0.21.0": ("d13f9b902ad5028ce3a4196b8707044c05b3720135586ec77abebd1e287b62d6", "0.23", "Capture Stage"),
}
LOCATION = "bg/ex1/03_abr_a2/fld/a2fb/level/envl/evl5898207."
AMBIENT_SHA256 = "a6f1045865cca32607e4701dc7554da5cc8b08e286de5ac068a524d4f246dc90"
CUBE_SHA256 = "5a98956a11833b6c545fa4cfa0407e5b834fa2c6236a3180368c6d5b5e74d579"
# Mean sRGB luminance of each top-level face of the audited cube, rounded to odd values
# so that a BC7 mode 6 block reproduces them exactly with an opaque alpha.
FACE_GRAYS = (127, 117, 189, 93, 105, 117)
GROUP = "环境反射"
ORIGINAL, NEUTRAL = "原副本", "中性"


def read_texture(path):
    # SqPack type 4 entries store a texture header and compressed mip blocks.
    hits = probe.INDEX.get(zlib.crc32(path.lower().encode()) ^ 0xFFFFFFFF, [])
    (index, value), = dict.fromkeys(hits)
    position = (value & ~15) * 8
    with index.with_suffix(".dat" + str((value & 14) >> 1)).open("rb") as f:
        f.seek(position)
        header, kind, length, _, _, lods = struct.unpack("<6I", f.read(24))
        assert kind == 4
        entries = [struct.unpack("<5I", f.read(20)) for _ in range(lods)]
        sizes = struct.unpack(f"<{sum(e[4] for e in entries)}H", f.read(2 * sum(e[4] for e in entries)))
        f.seek(position + header)
        data = bytearray(f.read(entries[0][0]))
        block = 0
        for offset, _, _, _, count in entries:
            at = position + header + offset
            for _ in range(count):
                f.seek(at)
                size, _, compressed, raw = struct.unpack("<4I", f.read(16))
                assert size == 16
                data += f.read(raw) if compressed == 32000 else zlib.decompress(f.read(compressed), -15)
                at += sizes[block]
                block += 1
    assert len(data) == length
    return bytes(data)


def neutral_ambient(data):
    assert hashlib.sha256(data).hexdigest() == AMBIENT_SHA256 and data[:4] == b"AMB\0"
    result = bytearray(data)
    # From offset 172: keyframes of nine coefficients for each of R, G and B, then a time of day.
    start, stride = 172, 28 * 4
    assert (len(data) - start) % stride == 0
    for key in range(start, len(data), stride):
        time, = struct.unpack_from("<f", data, key + 27 * 4)
        assert 0 <= time < 86400 and time % 3600 == 0
        r, g, b = (struct.unpack_from("<9f", data, key + 36 * c) for c in range(3))
        gray = [0.2126 * x + 0.7152 * y + 0.0722 * z for x, y, z in zip(r, g, b)]
        for c in range(3):
            struct.pack_into("<9f", result, key + 36 * c, *gray)
    return bytes(result)


def solid_bc7(value):
    # Mode 6: both endpoints equal, every index zero. Each channel is (7-bit value << 1) | p.
    assert value % 2 == 1
    channel = value >> 1
    bits = 1 << 6
    for i, endpoint in enumerate([channel] * 6 + [127] * 2):
        bits |= endpoint << (7 + 7 * i)
    bits |= 1 << 63 | 1 << 64
    return bits.to_bytes(16, "little")


def neutral_cube(data):
    assert hashlib.sha256(data).hexdigest() == CUBE_SHA256
    attribute, form, width, height, depth, mips, faces = struct.unpack_from("<IIHHHBB", data)
    assert (attribute, form, width, height, depth, mips, faces) == (0x2000000, 0x6432, 256, 256, 1, 9, 6)
    offsets = struct.unpack_from("<13I", data, 28)[:mips]
    result = bytearray(data[:80])
    for level, offset in enumerate(offsets):
        assert offset == len(result)
        side = max(1, (width >> level) + 3 >> 2)
        for gray in FACE_GRAYS:
            result += solid_bc7(gray) * (side * side)
    assert len(result) == len(data)
    return bytes(result)


def build(baseline):
    with zipfile.ZipFile(baseline) as archive:
        version = json.loads(archive.read("meta.json"))["Version"]
    if version not in BASELINES:
        raise ValueError("Expected Stable Stage v0.20 or Capture Stage v0.21")
    digest, version, name = BASELINES[version]
    assets = read_package(baseline, digest)
    load_ex1_indices()
    ambient = probe.read(LOCATION + "amb")
    assert (LOCATION.rsplit("/", 1)[1] + "amb").encode() not in b"".join(assets.values())
    assets["environment/neutral.amb"] = neutral_ambient(ambient)
    assets["environment/neutral_cube.tex"] = neutral_cube(read_texture(LOCATION + "tex"))
    options = [dict(Name=ORIGINAL, Files={}, FileSwaps={}, Manipulations=[]),
               dict(Name=NEUTRAL, Files={LOCATION + "amb": "environment/neutral.amb",
                                         LOCATION + "tex": "environment/neutral_cube.tex"},
                    FileSwaps={}, Manipulations=[])]
    assets["group_002_environment.json"] = encode(dict(
        Name=GROUP, Type="Single", Version=0, Priority=2, DefaultSettings=0, Options=options,
        Description="中性：把原副本烘焙的环境光和反射换成同样亮度的灰色。进棚前选择。"))
    meta = json.loads(assets["meta.json"])
    meta.update(Name=f"Round Table Studio - {name} v{version}", Version=f"{version}.0",
                Description="六色摄影棚。可选中性的环境光与反射，其余与上一版相同。")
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
