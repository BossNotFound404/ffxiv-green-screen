"""Write repo.json, the list that Dalamud reads to install and update these plugins from a link.

python tools/plugin-repo/make_repo.py <address of a release's zip> [<address> ...]

Each package is downloaded from its public address, so the list can only name what is really there.
"""
import json
import re
import sys
import tempfile
import time
import urllib.request
import zipfile
from pathlib import Path

LIST = Path(__file__).resolve().parents[2] / "repo.json"
# Dalamud gives the whole download 100 seconds. At 0.5 MB a second that is 50 MB.
LARGEST = 45_000_000
FIELDS = ("Name", "InternalName", "AssemblyVersion", "DalamudApiLevel", "CanUnloadAsync", "ApplicableVersion", "Punchline",
          "Description", "Tags")


def entry(package, url, updated):
    link = re.fullmatch(r"(https://github\.com/BossNotFound404/[\w-]+)/releases/download/v([\d.]+)/[\w.-]+\.zip", url)
    if not link:
        raise ValueError(f"不是发布页里的下载地址：{url}")
    if package.stat().st_size > LARGEST:
        raise ValueError(f"包太大，卫月只给 100 秒下载，网速慢的人装不上：{package.stat().st_size / 1e6:.0f} MB")
    with zipfile.ZipFile(package) as z:
        names = z.namelist()
        manifests = [n for n in names if n.endswith(".json") and n[:-5] + ".dll" in names]
        if len(manifests) != 1 or "/" in manifests[0]:
            raise ValueError("插件的 DLL 和 json 要在压缩包最外层。")
        manifest = json.loads(z.read(manifests[0]).decode("utf-8-sig"))
    if manifest["InternalName"] + ".json" != manifests[0]:
        raise ValueError(f"InternalName 和文件名不一致：{manifest['InternalName']}")
    if manifest["AssemblyVersion"] != link[2] + ".0":
        raise ValueError(f"包里的版本和地址不一致：{manifest['AssemblyVersion']}")
    return {"Author": "BossNotFound404", **{k: manifest[k] for k in FIELDS if k in manifest}, "RepoUrl": link[1],
            "LastUpdate": str(int(updated)), "DownloadLinkInstall": url, "DownloadLinkUpdate": url}


def main():
    entries = []
    for url in sys.argv[1:]:
        with tempfile.TemporaryDirectory() as work:
            package = Path(work) / "package.zip"
            request = urllib.request.Request(url, headers={"User-Agent": "make-repo"})
            with urllib.request.urlopen(request, timeout=30) as source:
                size = int(source.headers["Content-Length"])
                if size > LARGEST:
                    sys.exit(f"包太大，卫月只给 100 秒下载，网速慢的人装不上：{size / 1e6:.0f} MB  {url}")
                package.write_bytes(source.read())
            entries.append(entry(package, url, time.time()))
    if not entries:
        sys.exit(__doc__)
    LIST.write_text(json.dumps(entries, ensure_ascii=False, indent=2) + "\n", encoding="utf-8", newline="\n")
    print(f"{LIST}：{'、'.join(e['Name'] + ' ' + e['AssemblyVersion'] for e in entries)}")


if __name__ == "__main__":
    main()
