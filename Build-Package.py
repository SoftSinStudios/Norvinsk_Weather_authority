"""Build a private distribution candidate from the two Release DLLs and verified assets."""
import argparse
import hashlib
import json
from pathlib import Path
from zipfile import ZIP_DEFLATED, ZipFile, ZipInfo

root = Path(__file__).resolve().parent
name = "Norvinsk_Weather_Authority"
parser = argparse.ArgumentParser()
parser.add_argument("--assets", type=Path, required=True, help="Verified SeasonTextures directory")
parser.add_argument("--output", type=Path, required=True)
args = parser.parse_args()
manifest = json.loads((root / "RuntimeDependencies.json").read_text(encoding="utf-8"))
client = f"BepInEx/plugins/{name}/"
server = f"SPT_Runtime/user/mods/{name}/"
files = {
    client + name + ".Client.dll": root / f"Client/bin/Release/net10.0/{name}.Client.dll",
    server + name + ".dll": root / f"Server/bin/Release/net10.0/{name}.dll",
    client + "snow-weather.json": root / "Inputs/Client/snow-weather.json",
    server + "config.json": root / "Inputs/Server/config.json",
    server + "README.md": root / "README.md",
    server + "LICENSE": root / "LICENSE",
    server + "THIRD-PARTY-NOTICES.txt": root / "THIRD-PARTY-NOTICES.txt",
    server + "CHANGELOG.md": root / "CHANGELOG.md",
}
def digest(data):
    return hashlib.sha256(data).hexdigest()

for path, metadata in manifest["seasonalAssets"].items():
    source = args.assets / Path(path).name
    if source.stat().st_size != metadata["bytes"] or digest(source.read_bytes()) != metadata["sha256"]:
        raise ValueError(f"Unexpected seasonal input: {path}")
    files[path] = source

args.output.parent.mkdir(parents=True, exist_ok=True)
with ZipFile(args.output, "x", ZIP_DEFLATED) as archive:
    for path, source in sorted(files.items()):
        info = ZipInfo(path, (2026, 1, 1, 0, 0, 0))
        info.compress_type = ZIP_DEFLATED
        archive.writestr(info, source.read_bytes())

with ZipFile(args.output) as archive:
    if sorted(archive.namelist()) != sorted(files):
        raise ValueError("Inventory mismatch")
    for path, source in files.items():
        if digest(archive.read(path)) != digest(source.read_bytes()):
            raise ValueError(path)
print(digest(args.output.read_bytes()), args.output.name)
