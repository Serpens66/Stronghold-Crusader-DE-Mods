"""Print the Engage phase-6 rejection rows from a test save without modifying it."""

import argparse
from pathlib import Path
import struct
import sys
import zipfile
import zlib


ENTRY = "_SE_ModData_engage-targets.msgpack"
HEADER = struct.Struct("<4s4H4iI")
ROW = struct.Struct("<iiIiiiIi")
COLUMNS = ("owner", "group", "groupGlobal", "victim", "attempt",
           "building", "buildingGlobal", "failureTick")


def read_rows(path):
    with zipfile.ZipFile(path) as archive:
        entries = [entry for entry in archive.infolist() if entry.filename == ENTRY]
        if len(entries) != 1:
            raise ValueError(f"expected one {ENTRY}, found {len(entries)}")
        # VersionedSaveRecordCodec's upper bound. Check before inflating.
        if entries[0].file_size > 8 * 1024 * 1024:
            raise ValueError("Engage record exceeds the APIShared limit")
        data = archive.read(entries[0])

    signature, envelope, oldest, header, _, version, reader, count, size, crc = HEADER.unpack_from(data)
    if (signature, envelope, oldest, header, version, reader, count) != (
        b"APSV", 1, 1, HEADER.size, 1, 1, 1
    ):
        raise ValueError("expected the Engage version-1 record with one entry")
    if size != len(data) - header or zlib.crc32(data[:28] + data[header:]) != crc:
        raise ValueError("incorrect Engage record length or checksum")

    name_size, = struct.unpack_from("<H", data, header)
    name_end = header + 2 + name_size
    if data[header + 2:name_end] != b"targets":
        raise ValueError("expected the targets entry")
    target_size, = struct.unpack_from("<i", data, name_end)
    target_rows = data[name_end + 4:]
    if target_size != len(target_rows) or target_size % ROW.size:
        raise ValueError("invalid length for the Engage target rows")
    return list(ROW.iter_unpack(target_rows))


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("save", type=Path)
    parser.add_argument("--group", type=int, help="expected group Global-ID")
    parser.add_argument("--building", type=int, help="expected failed building Global-ID")
    parser.add_argument("--failure-tick", type=int)
    args = parser.parse_args()

    try:
        rows = read_rows(args.save)
    except (OSError, ValueError, struct.error, zipfile.BadZipFile) as error:
        print(f"Save inspection failed: {error}", file=sys.stderr)
        return 2

    found = False
    expected = ((2, args.group), (6, args.building), (7, args.failure_tick))
    for row in rows:
        print(" ".join(f"{key}={value}" for key, value in zip(COLUMNS, row)))
        found |= all(value is None or row[index] == value for index, value in expected)
    if not found:
        print("No matching Engage target rejection is present.", file=sys.stderr)
        return 1
    return 0


if __name__ == "__main__":
    sys.exit(main())
