"""Build the pixel surfaces used by the approved mission UI."""

import re
import struct
import uuid
import zlib
from pathlib import Path


ROOT = Path(__file__).resolve().parents[2]
DESTINATION = ROOT / "Assets/Resources/Core/MissionUi"
ASSET_NAMESPACE = uuid.UUID("b65511c5-0333-4d3f-9368-c7a09117d0a9")
TRANSPARENT = (0, 0, 0, 0)


def rgba(rgb):
    return (*bytes.fromhex(rgb), 255)


def png_chunk(kind, contents):
    return (struct.pack(">I", len(contents)) + kind + contents
            + struct.pack(">I", zlib.crc32(kind + contents)))


def write_sprite(name, width, height, draw, border=0):
    rows = []
    for y in range(height):
        rows.append(b"\0" + bytes(channel for x in range(width) for channel in draw(x, y)))
    header = struct.pack(">IIBBBBB", width, height, 8, 6, 0, 0, 0)
    (DESTINATION / f"{name}.png").write_bytes(
        b"\x89PNG\r\n\x1a\n" + png_chunk(b"IHDR", header)
        + png_chunk(b"IDAT", zlib.compress(b"".join(rows), 9)) + png_chunk(b"IEND", b"")
    )
    meta_path = DESTINATION / f"{name}.png.meta"
    if meta_path.exists():
        return
    text = (ROOT / "Assets/Art/UI/HudV6/weapon_surface.png.meta").read_text(encoding="utf-8")
    text = re.sub(r"(?m)^guid: .+", f"guid: {uuid.uuid5(ASSET_NAMESPACE, name).hex}", text)
    text = re.sub(r"(?m)^    filterMode: \d+", "    filterMode: 0", text)
    text = re.sub(r"(?m)^  spriteBorder: .+",
                  f"  spriteBorder: {{x: {border}, y: {border}, z: {border}, w: {border}}}", text)
    text = re.sub(r"(?m)^    textureCompression: \d+", "    textureCompression: 0", text)
    meta_path.write_text(text, encoding="utf-8", newline="\n")


def plate(x, y, size, cut, colors):
    upper, face, lower, edge = colors
    side = max(0, cut - min(y, size - 1 - y))
    if x < side or x >= size - side:
        return TRANSPARENT
    if x == side or x == size - side - 1 or y == size - 1:
        return edge
    if y < 3:
        return upper
    return lower if y >= size - 6 else face


def empty_skill(x, y):
    dx, dy = abs(x - 11.5), abs(y - 11.5)
    if min(dx, dy) < 1 and max(dx, dy) < 4:
        return rgba("D5C797")
    if 7 <= max(dx, dy) < 9 and min(dx, dy) >= 4:
        return rgba("90A9A9")
    return TRANSPARENT


def map_mark(x, y):
    if not 3 <= x <= 20:
        return TRANSPARENT
    fold, step = divmod(x - 3, 6)
    top = 4 + step // 2 if fold == 1 else 7 - step // 2
    if y in (top, top + 1, top + 11, top + 12) or top < y < top + 12 and x in (3, 9, 15, 20):
        return rgba("FFF4D8")
    return TRANSPARENT


def player_locator(x, y):
    dx, dy = x - 19.5, y - 19.5
    distance = dx * dx + dy * dy
    if distance >= 17.5 ** 2 and not (abs(dx) + abs(dy + 17) < 4.5):
        return TRANSPARENT
    if abs(dx) + abs(dy + 16.5) < 3:
        return rgba("FFF4D8")
    if distance >= 14.5 ** 2:
        return rgba("101E25")
    if distance >= 12 ** 2:
        return rgba("8DE7E8")
    if abs(dx) <= 7 and -7 <= dy <= 6 and abs(dx) + abs(dy) <= 12:
        if abs(dx) <= 4.5 and -4.5 <= dy <= 1.5:
            return rgba("426875")
        return rgba("FFF4D8")
    return rgba("152831")


def main():
    DESTINATION.mkdir(parents=True, exist_ok=True)
    folder_meta = DESTINATION.with_suffix(".meta")
    if not folder_meta.exists():
        folder_meta.write_text(
            f"fileFormatVersion: 2\nguid: {uuid.uuid5(ASSET_NAMESPACE, 'folder').hex}\n"
            "folderAsset: yes\nDefaultImporter:\n  externalObjects: {}\n"
            "  userData: \n  assetBundleName: \n  assetBundleVariant: \n",
            encoding="utf-8", newline="\n")
    for name, colors in {
        "steel-key": ("647982", "394D55", "182931", "142127"),
        "selected-key": ("C0DED9", "90BCC1", "3B646D", "233D47"),
        "brass-key": ("FFE8AB", "EACA87", "805D31", "42291C"),
        "panel-shell": ("62716B", "26373D", "141D23", "0E171B"),
        "meter-well": ("66777B", "23363C", "141E23", "131C20"),
    }.items():
        palette = tuple(rgba(color) for color in colors)
        write_sprite(name, 40, 40, lambda x, y: plate(x, y, 40, 7, palette), border=9)

    rail_palette = tuple(map(rgba, ("98AFAD", "55787D", "243C46", "101C22")))
    write_sprite("slider-handle", 22, 32, lambda x, y: (
        TRANSPARENT if min(x, 21 - x) + min(y, 31 - y) < 4 else
        rail_palette[0] if y < 4 else rail_palette[2] if y >= 26 else
        rail_palette[3] if x in (0, 21) else rail_palette[1]
    ))
    pixel = rgba("FCEFD1")
    write_sprite("control-unit-mark", 20, 20, lambda x, y: (
        pixel if ((x in (8, 11) and 7 <= y <= 12) or (y in (7, 12) and 8 <= x <= 11)
                  or (x in (9, 10) and (3 <= y <= 5 or 14 <= y <= 16))
                  or (y in (9, 10) and (3 <= x <= 6 or 13 <= x <= 16))) else TRANSPARENT
    ))
    write_sprite("turret-mark", 20, 20, lambda x, y: (
        pixel if ((6 <= x <= 13 and 9 <= y <= 13) or (9 <= x <= 10 and 3 <= y <= 9)
                  or (4 <= x <= 15 and 14 <= y <= 16) or (6 <= x <= 7 and 6 <= y <= 8))
        else TRANSPARENT
    ))
    write_sprite("turret-selection", 40, 40, lambda x, y: (
        pixel if ((min(x, 39 - x) < 2 and min(y, 39 - y) < 8)
                  or (min(y, 39 - y) < 2 and min(x, 39 - x) < 8)) else TRANSPARENT
    ), border=9)
    write_sprite("return-shade", 4, 128, lambda x, y: (
        13, 23, 24, round(247 * min(1, (y / 86) ** 1.65))
    ))
    write_sprite("empty-skill", 24, 24, empty_skill)
    write_sprite("map-shortcut", 24, 24, map_mark)
    write_sprite("player-locator", 40, 40, player_locator)


if __name__ == "__main__":
    main()
