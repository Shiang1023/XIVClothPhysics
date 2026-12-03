"""Validate the published plugin package against its pinned Release digest."""
import hashlib, io, json, urllib.request, zipfile
from pathlib import Path
entries = json.loads(Path("repo.json").read_text(encoding="utf-8"))
lock = json.loads(Path("release-lock.json").read_text(encoding="utf-8"))
assert len(entries) == 1
e = entries[0]
assert e["InternalName"] == "XIVClothPhysics"
assert e["DalamudApiLevel"] == 13
assert e["TestingDalamudApiLevel"] == 13
assert e["AssemblyVersion"] == e["TestingAssemblyVersion"] == lock["version"]
url = lock["url"]
assert url == f"https://github.com/Shiang1023/XIVClothPhysics/releases/download/v{lock['version']}/XIVClothPhysics-{lock['version']}-api13.zip"
assert all(e[k] == url for k in ("DownloadLinkInstall", "DownloadLinkUpdate", "DownloadLinkTesting"))
with urllib.request.urlopen(urllib.request.Request(url, headers={"User-Agent":"XIVClothPhysics-CI"}), timeout=60) as response:
    data = response.read(10_000_001)
assert len(data) == lock["size"]
assert hashlib.sha256(data).hexdigest() == lock["sha256"]
with zipfile.ZipFile(io.BytesIO(data)) as z:
    assert z.testzip() is None
    assert set(z.namelist()) == {"XIVClothPhysics.dll", "XIVClothPhysics.json"}
    assert z.read("XIVClothPhysics.dll").startswith(b"MZ")
    m = json.loads(z.read("XIVClothPhysics.json").decode("utf-8-sig"))
    for k in ("InternalName", "AssemblyVersion", "DalamudApiLevel"):
        assert m[k] == e[k], k
print("Published package SHA256, ZIP and manifest verified.")
