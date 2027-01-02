"""Verify the Universal macOS QA player and bundled Steam API before reporting success."""

import argparse
import plistlib
import re
import struct
from pathlib import Path

FAT_LAYOUTS = {
    b"\xca\xfe\xba\xbe": (">", "IIIII"),
    b"\xbe\xba\xfe\xca": ("<", "IIIII"),
    b"\xca\xfe\xba\xbf": (">", "IIQQII"),
    b"\xbf\xba\xfe\xca": ("<", "IIQQII"),
}
UNIVERSAL_CPUS = {0x01000007, 0x0100000C}  # x86_64 and arm64


def require_universal(binary: Path) -> None:
    length = binary.stat().st_size
    with binary.open("rb") as stream:
        header = stream.read(8)
        if len(header) != 8 or header[:4] not in FAT_LAYOUTS:
            raise ValueError(f"{binary.name} is not a universal Mach-O binary")
        endian, layout = FAT_LAYOUTS[header[:4]]
        (count,) = struct.unpack(endian + "I", header[4:])
        entry = struct.Struct(endian + layout)
        table_end = len(header) + count * entry.size
        if not 2 <= count <= 32 or table_end >= length:
            raise ValueError(f"{binary.name} has an invalid architecture table")

        cpus = set()
        for _ in range(count):
            cpu, _, offset, size, *_ = entry.unpack(stream.read(entry.size))
            if offset < table_end or size == 0 or offset + size > length:
                raise ValueError(f"{binary.name} has an invalid Mach-O slice")
            cpus.add(cpu)

    if not UNIVERSAL_CPUS.issubset(cpus):
        raise ValueError(f"{binary.name} is missing Intel x64 or Apple Silicon arm64")


def main() -> None:
    parser = argparse.ArgumentParser()
    parser.add_argument("output", type=Path)
    args = parser.parse_args()

    contents = args.output / "TheDeveloper.app" / "Contents"
    with (contents / "Info.plist").open("rb") as info_file:
        executable = plistlib.load(info_file)["CFBundleExecutable"]
    if not isinstance(executable, str) or not executable or re.search(r"[/\\]", executable):
        raise ValueError("The macOS bundle executable name is invalid")
    require_universal(contents / "MacOS" / executable)

    steam_libraries = list(contents.rglob("libsteam_api.dylib"))
    if len(steam_libraries) != 1:
        raise ValueError("Expected exactly one libsteam_api.dylib in the macOS bundle")
    require_universal(steam_libraries[0])

    guid = (args.output / "build-guid.txt").read_text(encoding="utf-8").strip()
    if not re.fullmatch(r"[0-9a-fA-F]{32}", guid) or int(guid, 16) == 0:
        raise ValueError("Expected a valid Unity build GUID")
    print(guid)


if __name__ == "__main__":
    main()
