"""Encode the T01 frame-240 test states directly from the design tables."""
from pathlib import Path
from struct import pack

OUTPUT = Path(__file__).parent / "Short"
S = 1 << 32
UPPER, LOWER = 1, 2
SCORE, HEALTH = 1, 2
DEFAULT_FIRE = 91


def player(team=0, x=0, y=0, hp=0, fire=0, respawn=0, held=0, facing=(0, 0)):
    return pack("<BqqqqHiiB", team, x, y, *facing, hp, fire, respawn, held)


def upper(x=0, y=4 * S, hp=10, fire=DEFAULT_FIRE, respawn=0, held=0, facing=(0, -S)):
    return player(UPPER, x, y, hp, fire, respawn, held, facing)


def lower(x=0, y=-4 * S, hp=10, fire=DEFAULT_FIRE, facing=(0, S)):
    return player(LOWER, x, y, hp, fire, 0, 0, facing)


def bullet(object_id, seat, spawn, origin_x, direction, distance):
    return pack("<IBiqqqqqqq", object_id, seat, spawn, origin_x, 0,
                origin_x + direction * distance, 0, direction * S, 0, distance)


def save(name, players, bullets=(), pickup=0, score=300, frame=240, next_pickup=390):
    roster = sum(1 << seat for seat in players)
    next_id = 1 + max([0] + [len(bullets)] + ([1] if pickup else []))
    header = pack("<HqIIIIiBBiiHHIiIBB", 2, 1, 1, 1, 1, 1, frame, 2, 0, 90, 9090,
                  score, score, 1, next_pickup, next_id, roster, 0)
    objects = pack("<I", len(bullets)) + b"".join(bullets) + pack("<I", int(bool(pickup)))
    if pickup:
        objects += pack("<IIBqq", 1, 10, pickup, 0, 0)
    snapshot = header + b"".join(players.get(seat, player()) for seat in range(6)) + objects
    (OUTPUT / f"{name}.bin").write_bytes(snapshot)


def main():
    OUTPUT.mkdir(exist_ok=True)
    save("use-then-collect", {0: upper(y=0, hp=6, held=HEALTH), 3: lower()}, pickup=SCORE)
    save("pickup-tie", {0: upper(-S // 2, 0), 1: upper(S // 2, 0), 3: lower()}, pickup=HEALTH)
    save("pickup-full", {0: upper(-S // 2, 0, held=SCORE), 1: upper(S // 2, 0), 3: lower()}, pickup=HEALTH)
    distance = 10 * S * 23 // 30
    for name, outside in (("range-endpoint", 0), ("range-outside", 1)):
        save(name, {0: upper(y=0, fire=248, facing=(S, 0)), 3: lower(8 * S + 1202590842 + outside, 0)},
             bullets=(bullet(1, 0, 218, 0, 1, distance),))
    distance = 10 * S // 30
    right_x = 7 * S // 8
    save("simultaneous-zero",
         {0: upper(y=0, hp=1, fire=270, facing=(S, 0)), 3: lower(right_x, 0, 1, 270, (-S, 0))},
         bullets=(bullet(1, 0, 240, 0, 1, distance), bullet(2, 3, 240, right_x, -1, distance)), score=20)
    save("retire-before-respawn", {0: upper(hp=0, held=HEALTH, respawn=241), 3: lower()})
    save("all-points-full", {0: upper(), 3: lower()}, pickup=HEALTH, frame=389)


if __name__ == "__main__":
    main()
