"""Exercise the alternate entries with private copies of native ladder routines."""

import argparse
import ctypes
import hashlib
import os
import struct
import subprocess
from pathlib import Path

import pefile

from verify_native import NATIVE_HASH, expect


PAGE = 0x1000
READ_WRITE = 0x04
EXECUTE_READ = 0x20
UNIT_STRIDE = 0x490
MANAGER_BYTES = 0x2000
ENTRY_RVA = 0x1988F0
TICK_RVA = 0x19AB10
FOOT_TILE = 100
CREST_TILE = 101
LADDER_ID = 3
SERIAL = 12345


def native_api():
    api = ctypes.WinDLL("kernel32", use_last_error=True)
    api.VirtualAlloc.argtypes = [ctypes.c_void_p, ctypes.c_size_t, ctypes.c_uint, ctypes.c_uint]
    api.VirtualAlloc.restype = ctypes.c_void_p
    api.VirtualProtect.argtypes = [
        ctypes.c_void_p, ctypes.c_size_t, ctypes.c_uint, ctypes.POINTER(ctypes.c_uint)
    ]
    api.GetCurrentProcess.restype = ctypes.c_void_p
    api.FlushInstructionCache.argtypes = [ctypes.c_void_p, ctypes.c_void_p, ctypes.c_size_t]
    api.VirtualFree.argtypes = [ctypes.c_void_p, ctypes.c_size_t, ctypes.c_uint]
    return api


def emit_fixture(plugin, extender, shell, module):
    env = dict(os.environ, LADDER_BRIDGE_ASSEMBLY=str(plugin.resolve()), LADDER_BRIDGE_BASE=str(module),
               LADDER_BRIDGE_EXTENDER=str(extender.resolve()),
               LADDER_BRIDGE_FIELDS=f"{FOOT_TILE},{CREST_TILE},{LADDER_ID},{SERIAL}")
    command = """
        $ErrorActionPreference = 'Stop'
        $null = [Reflection.Assembly]::LoadFrom($env:LADDER_BRIDGE_EXTENDER)
        $assembly = [Reflection.Assembly]::LoadFrom($env:LADDER_BRIDGE_ASSEMBLY)
        $type = $assembly.GetType('SlotlessLadder.NativeLadderBridge', $true)
        foreach ($name in 'BuildPlacement','BuildEnter','BuildTick') {
            $method = $type.GetMethod($name, [Reflection.BindingFlags]'Static,NonPublic')
            [Convert]::ToHexString([byte[]]$method.Invoke($null, @([long]$env:LADDER_BRIDGE_BASE)))
        }
        $foot,$crest,$unitId,$serial = $env:LADDER_BRIDGE_FIELDS.Split(',')
        $geometryType = $assembly.GetType('SlotlessLadder.SlotlessLadderGeometry', $true)
        $ctor = $geometryType.GetConstructors([Reflection.BindingFlags]'Instance,NonPublic')[0]
        $geometry = $ctor.Invoke([object[]]@([int]$foot,[int]$crest,1,7,9,4,5,5,5,2))
        $create = $geometryType.GetMethod('CreateClimbRecord', [Reflection.BindingFlags]'Instance,NonPublic')
        $record = $create.Invoke($geometry,[object[]]@([int]$unitId,[uint32]4321,[uint32]$serial))
        $size = [Runtime.InteropServices.Marshal]::SizeOf([object]$record)
        $address = [Runtime.InteropServices.Marshal]::AllocHGlobal($size)
        try {
            [Runtime.InteropServices.Marshal]::StructureToPtr($record,$address,$false)
            $data = [byte[]]::new($size)
            [Runtime.InteropServices.Marshal]::Copy($address,$data,0,$size)
            [Convert]::ToHexString($data)
        } finally { [Runtime.InteropServices.Marshal]::FreeHGlobal($address) }
    """
    results = subprocess.check_output(
        [shell, "-NoProfile", "-NonInteractive", "-Command", command], env=env, text=True
    ).splitlines()
    return tuple(bytes.fromhex(value) for value in results)


def run(pe, plugin, extender, shell):
    api = native_api()
    # Reserve the address range, but leave the native portal table inaccessible.
    module = api.VirtualAlloc(None, 0x6800000, 0x2000, 0x01)
    if not module:
        raise ctypes.WinError(ctypes.get_last_error())
    code_pages = set()

    def write(rva, data, executable=False):
        first = rva & -PAGE
        last = (rva + len(data) + PAGE - 1) & -PAGE
        if not api.VirtualAlloc(module + first, last - first, 0x1000, READ_WRITE):
            raise ctypes.WinError(ctypes.get_last_error())
        ctypes.memmove(module + rva, data, len(data))
        if executable:
            code_pages.update(range(first, last, PAGE))

    try:
        place_bridge, enter_bridge, tick_bridge, seed_record = emit_fixture(plugin, extender, shell, module)
        expect(len(seed_record), 0x204, "compiled external record size")
        expect(struct.unpack_from("<i", seed_record, 0x1E4)[0], 1, "external record owner")
        expect(struct.unpack_from("<iii", seed_record, 0x34), (7, 9, 0), "external component and count fields")
        for rva, data in [(0x1950FD, pe.get_data(0x1950FD, 19)),
                          (0x195110, pe.get_data(0x195110, 96)),
                          (ENTRY_RVA, pe.get_data(ENTRY_RVA, 616)),
                          (TICK_RVA, pe.get_data(TICK_RVA, 1642)),
                          (0x1000, enter_bridge), (0x1100, tick_bridge), (0x1200, place_bridge)]:
            write(rva, data, executable=True)
        write(0x32CB88, pe.get_data(0x32CB88, 0x30))  # animation displacement tables
        write(0x4C559B0 + 2 * FOOT_TILE, struct.pack("<h", 2))  # head of the foot tile unit list
        write(0x402FF2C, bytes(12 * 8))  # row bases for the fake map
        write(0x4DDD350, bytes(4) + bytes([28, 100]))  # foot and crest elevations

        calls = (ctypes.c_int * 9)()

        def capture(index, instructions=b""):
            return (b"\x49\xbb" + struct.pack("<Q", ctypes.addressof(calls) + index * 4)
                    + b"\x41\xff\x03" + instructions + b"\xb8\x01\x00\x00\x00\xc3")

        # Engine-owned effects are stubs. The replan stub records the actual Win64 arguments.
        write(0x185190, capture(0), executable=True)
        write(0x187110, capture(1), executable=True)
        write(0x196280, capture(2, bytes.fromhex("418953044589430845894b0c8b44242841894310")), executable=True)
        write(0x196810, capture(7), executable=True)
        write(0xE0850, capture(8), executable=True)

        subject_row = LADDER_ID * UNIT_STRIDE
        tile_mark = 0x48F71B0 + 4 * FOOT_TILE
        installed_mark = 0x67E8E51 + subject_row
        subject_portal_id = 0x67E8CEA + subject_row
        write(0x67E8B2C + subject_row, struct.pack("<i", FOOT_TILE))
        write(tile_mark, struct.pack("<I", 0x8000))
        write(installed_mark, b"\0")

        for page in code_pages:
            previous = ctypes.c_uint()
            if not api.VirtualProtect(module + page, PAGE, EXECUTE_READ, ctypes.byref(previous)):
                raise ctypes.WinError(ctypes.get_last_error())
            if not api.FlushInstructionCache(api.GetCurrentProcess(), module + page, PAGE):
                raise ctypes.WinError(ctypes.get_last_error())

        signature = ctypes.WINFUNCTYPE(ctypes.c_int, ctypes.c_void_p, ctypes.c_int, ctypes.c_void_p)
        enter, tick = signature(module + 0x1000), signature(module + 0x1100)
        placement_delegate = ctypes.WINFUNCTYPE(None, ctypes.c_int)
        placement_delegate(module + 0x1200)(LADDER_ID)
        expect(ctypes.c_uint32.from_address(module + tile_mark).value, 0x808000, "allocation-free foot marker")
        expect(ctypes.c_uint8.from_address(module + installed_mark).value, 1, "original installation tail")
        expect(ctypes.c_uint16.from_address(module + subject_portal_id).value, 0, "no assigned native portal")
        placement_delegate(module + 0x195110)(LADDER_ID)
        expect(ctypes.c_uint32.from_address(module + tile_mark).value, 0x8000, "original foot cleanup")
        expect(ctypes.c_uint8.from_address(module + installed_mark).value, 0, "original ladderman cleanup")
        expect(calls[8], 1, "original path refresh on removal")
        print("PASS allocation-free placement and native removal with the portal table inaccessible")

        manager = ctypes.create_string_buffer(MANAGER_BYTES)
        record = ctypes.create_string_buffer(0x204)

        def unit(offset, value=None, unit_id=1, fmt="<h"):
            at = unit_id * UNIT_STRIDE + offset
            if value is None:
                return struct.unpack_from(fmt, manager, at)[0]
            struct.pack_into(fmt, manager, at, value)

        def prepare(descending=False):
            ctypes.memset(manager, 0, len(manager))
            ctypes.memmove(record, seed_record, len(record))
            unit(0x8FA, LADDER_ID, unit_id=2)  # real entrance must follow a linked occupant
            unit(0x90C, 2, unit_id=LADDER_ID)
            unit(0x8F0, SERIAL, fmt="<I")
            unit(0x8F4, int(descending))
            unit(0x72C, CREST_TILE if descending else FOOT_TILE, fmt="<i")
            unit(0x712, 100 if descending else 28)
            unit(0x918, 42)

        for descending in (False, True):
            prepare(descending)
            expect(enter(manager, 1, record), 1, "private record accepted")
            expect((unit(0x8EC), unit(0x8F6), unit(0x918), unit(0x738), unit(0x9CE)),
                   (0, 1, 0x68, 4 if descending else 5, 42), "native entrance fields")
            unit(0x9B4, 95)
            tick(manager, 1, record)
            expect((unit(0x9BC), unit(0x712)), (1, 45 if descending else 43), "native climb progress")
        print("PASS real entrance and climb ticks ascend and descend with native portal ID zero")

        prepare()
        unit(0x8FA, 0, unit_id=2)
        expect(enter(manager, 1, record), 0, "missing subject in occupancy chain")
        expect(unit(0x8F6), 0, "failed entrance cannot enter the climb phase")
        prepare()
        unit(0x8F0, SERIAL + 1, fmt="<I")
        expect(enter(manager, 1, record), 0, "stale registration serial")
        prepare()
        struct.pack_into("<i", record, 0, 0)
        expect(enter(manager, 1, record), 0, "retired record with a retained serial")
        expect(unit(0x8F6), 0, "retired record cannot enter the climb phase")
        print("PASS entrance rejects an absent ladderman, mismatched serial and retired record")

        for invalidation in ("inactive", "reused"):
            prepare()
            expect(enter(manager, 1, record), 1, "entrance before invalidation")
            unit(0x9BC, 1)
            struct.pack_into("<I", record, 0 if invalidation == "inactive" else 8,
                             0 if invalidation == "inactive" else SERIAL + 1)
            tick(manager, 1, record)
            expect((unit(0x918), unit(0x8F8), unit(0x8F6)), (0x70, 1, 0),
                   f"native fall after the record became {invalidation}")
        print("PASS real tick uses the native falling branch on removal and serial replacement")

        prepare()
        expect(enter(manager, 1, record), 1, "entrance before aborted progress")
        unit(0x9BC, -1)
        struct.pack_into("<i", record, 0, 0)
        tick(manager, 1, record)
        expect((unit(0x918), unit(0x8F8), unit(0x8F6)), (0, 0, 0), "negative progress cancels without a fall")
        print("PASS real tick cancels before nonnegative climb progress")

        prepare()
        expect(enter(manager, 1, record), 1, "entrance before completion")
        unit(0x9BC, 4)
        unit(0x9B4, 95)
        unit(0x744, 90)
        unit(0x746, 91)
        tick(manager, 1, record)
        expect(tuple(calls[:8]), (0, 1, 1, 1, 90, 91, 0, 1), "native exit and original destination arguments")
        expect(unit(0x918), 42, "original action restored on completion")
        print("PASS real climb body exits and passes the original coordinates to the replan call")
    finally:
        api.VirtualFree(module, 0, 0x8000)


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("dll", type=Path)
    parser.add_argument("plugin", type=Path)
    parser.add_argument("--shell", default="pwsh")
    parser.add_argument("--extender", type=Path)
    arguments = parser.parse_args()
    image = arguments.dll.read_bytes()
    expect(hashlib.sha256(image).hexdigest().upper(), NATIVE_HASH, "native DLL SHA-256")
    extender = arguments.extender or arguments.dll.resolve().parents[3] / "BepInEx/plugins/000shcdese/SHCDESE.dll"
    run(pefile.PE(data=image, fast_load=True), arguments.plugin, extender, arguments.shell)


if __name__ == "__main__":
    main()
