"""Build the independent FullMatch9090 replay input described in section 7.1."""
import hashlib
import json
from pathlib import Path
from struct import pack
import xxhash

ROOT = Path(__file__).parent
DEST = ROOT / "Samples" / "FullMatch9090"
RELEASE = ROOT.parents[1] / "Client/2D Multiplayer Demo/Assets/Game/Config/Resources/BattleConfig"
S = 1 << 32
KEY = [1, 9090, 1, 1]
points = [(0,4), (2,4), (4,4), (0,-4), (2,-4), (4,-4)]
DEST.mkdir(parents=True, exist_ok=True)

def save(name, data):
    (DEST / name).write_bytes(data)
    return hashlib.sha256(data).hexdigest()

def vec(x, y):
    return pack("<qq", x * S, y * S)

map_data = b"BMAP" + pack("<HII", 1, KEY[1], 1) + vec(-16,-16) + vec(16,16)
map_data += b"".join(vec(*point) for point in points) + pack("<II", 1, 10) + vec(-8,0)
header = pack("<HqIIIIiBBiiHHIiIBB", 2, 9090, *KEY, 0, 1, 0, 90, 9090, 300, 300, 1, 240, 1, 63, 0)
initial = header + b"".join(pack("<BqqqqHiiB", 1 if seat < 3 else 2, x*S, y*S, 0,
                                  -S if seat < 3 else S, 10, 91, 0, 0)
                             for seat, (x,y) in enumerate(points)) + pack("<II", 0, 0)
commands = (("\n".join(json.dumps({"frame": frame, "retiredMask": 0,
                 "inputs":[[0,0,0,0,0,False]] * 6}, separators=(",",":"))
                 for frame in range(1, 9091))) + "\n").encode()

checkpoints = [
    {"frame":90, "phase":1, "outcome":0, "random":1, "nextPickup":240, "nextObject":1, "pickup":False, "event":0},
    {"frame":91, "phase":2, "outcome":0, "random":1, "nextPickup":240, "nextObject":1, "pickup":False, "event":0},
    {"frame":240, "phase":2, "outcome":0, "random":67634689, "nextPickup":390, "nextObject":2, "pickup":True, "event":4},
    {"frame":390, "phase":2, "outcome":0, "random":67634689, "nextPickup":540, "nextObject":2, "pickup":True, "event":0},
    {"frame":9090, "phase":3, "outcome":3, "random":67634689, "nextPickup":9240, "nextObject":2, "pickup":True, "event":9},
]
files = {
    "map.bytes": save("map.bytes", map_data),
    "rules.bytes": save("rules.bytes", (RELEASE/"rules-1.bytes").read_bytes()),
    "initial-state.bin": save("initial-state.bin", initial),
    "confirmed-commands.jsonl": save("confirmed-commands.jsonl", commands),
    "expected-checkpoints.json": save("expected-checkpoints.json", json.dumps(checkpoints, indent=2).encode())
}
manifest = {"sample":"FullMatch9090", "key":KEY, "schema":2, "matchId":9090, "initialFrame":0,
            "initialHash":xxhash.xxh64(initial).hexdigest(), "files":files}
(DEST/"manifest.json").write_text(json.dumps(manifest, indent=2) + "\n", encoding="utf-8")

