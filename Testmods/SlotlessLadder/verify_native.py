"""Verify the offline prerequisites for a slotless ladder against CrusaderDE.dll."""

import argparse
import hashlib
import json
import struct
from pathlib import Path

import pefile
from capstone import Cs, CS_ARCH_X86, CS_MODE_64


NATIVE_HASH = "FBCB93195FC7EFCA9BDAC5204852EFDD76F9818F59A6711750D77C9CEF2831E2"
PORTAL_ALLOCATOR = 0xD8510
LADDER_CLASS = 1
# Vanilla class table indexes from the audited Extender eChimps enum.
SPEARMAN = 0x18
KNIGHT = 0x1C


def expect(actual, expected, description):
    if actual != expected:
        raise ValueError(f"{description}: expected {expected!r}, got {actual!r}")


def verify(dll, baseline):
    current = json.loads((baseline / "CURRENT.json").read_text(encoding="utf-8"))
    manifest = json.loads(
        (baseline / current["databaseManifest"]).read_text(encoding="utf-8")
    )
    expect(current["currentNativeHash"], NATIVE_HASH, "CURRENT identity")
    expect(manifest["identities"]["currentNativeHash"], NATIVE_HASH, "semantic identity")

    image = dll.read_bytes()
    expect(hashlib.sha256(image).hexdigest().upper(), NATIVE_HASH, "native DLL SHA-256")
    pe = pefile.PE(data=image, fast_load=True)
    decoder = Cs(CS_ARCH_X86, CS_MODE_64)

    def check_instructions(witnesses, description):
        for rva, mnemonic, operands in witnesses:
            decoded = next(decoder.disasm_lite(pe.get_data(rva, 15), rva, 1), None)
            actual = decoded[2:] if decoded else None
            expect(actual, (mnemonic, operands), f"RVA {rva:X}")
        print(f"PASS {description}")

    check_instructions([
        (0x15FAF9, "call", "0x6d580"),
        (0x6DE82, "call", "0x76d40"),
        (0x76E14, "or", "dword ptr [rbx + rax*4 + 0x898400], 0x10000000"),
        (0xD8770, "and", "r14d, 0x10000000"),
        (0xD87E9, "lea", "rax, [r10 + 0x51890d0]"),
    ], "tower footprint feeds the ordinary tile-edge builder")

    check_instructions([
        (0x14A96A, "call", "0x6a560"),
        (0x6A5EC, "and", "edx, 0x400102"),
        (0x6A5F2, "cmp", "edx, 0x100"),
        (0x14A9B4, "call", "0x1950b0"),
        (0x1950E0, "or", "dword ptr [rdi + rax*4 + 0x48f71b0], 0x800000"),
        (0x1950F5, "lea", "edx, [rax + 1]"),
        (0x1950F8, "call", f"{PORTAL_ALLOCATOR:#x}"),
        (0x1950FD, "mov", "byte ptr [rbx + rdi + 0x67e8e51], 1"),
        (0xD853D, "cmp", "dword ptr [r10 + 0x2024], 0"),
        (0xD8549, "cmp", "ebx, 0xc8"),
    ], "ladder placement publishes a marker and allocates a bounded native record")

    text_section = next(section for section in pe.sections if section.Name.rstrip(b"\0") == b".text")
    decoder.skipdata = True
    allocator_transfers = [
        address for address, _, mnemonic, operand in
        decoder.disasm_lite(text_section.get_data(), text_section.VirtualAddress)
        if mnemonic in {"call", "jmp"} and operand == f"{PORTAL_ALLOCATOR:#x}"
    ]
    decoder.skipdata = False
    expect(allocator_transfers, [0x741FE, 0x743BE, 0x1950F8], "direct allocator transfers in .text")
    print("PASS direct allocator transfers are two gatehouse sites and the ladder site")

    handler = struct.unpack("<Q", pe.get_data(0x3125D0 + 8 * LADDER_CLASS, 8))[0]
    expect(handler - pe.OPTIONAL_HEADER.ImageBase, 0xD7D50, "type-1 refresh handler")
    check_instructions([
        (0xE26DD, "cmp", "dword ptr [r9 - 0x14], 1"),
        (0xE26FC, "cmp", "dword ptr [rax + rdx*4 + 0x37edf3c], ecx"),
        (0xF49C8, "call", "0xe2f60"),
        (0xE3004, "cmp", "dword ptr [r9 - 0x14], 1"),
        (0xE3009, "je", "0xe3047"),
        (0x18E3D6, "call", "0xdf720"),
        (0x18E455, "call", "0xf4930"),
        (0x196523, "call", "0xe2610"),
        (0x196548, "call", "0xdf720"),
        (0x19654D, "mov", "word ptr [rdi + 0x8ec], ax"),
        (0x19656A, "call", "0xf4630"),
        (0x19656F, "cmp", "eax, 1"),
        (0x196679, "call", "0xf4930"),
        (0xDF7BE, "call", "0x181e00"),
        (0xDF7C5, "je", "0xdf8bc"),
        (0x181E16, "imul", "rdx, rcx, 0x5a"),
    ], "probe and route executor have distinct paths through the native portal selector")

    for unit_type, permission in [(SPEARMAN, 1), (KNIGHT, 0)]:
        offset = 0x32BC48 + 4 * (90 * LADDER_CLASS + unit_type)
        actual = struct.unpack("<I", pe.get_data(offset, 4))[0]
        expect(actual, permission, f"Vanilla class permission for type {unit_type:#x}")
    print("PASS Vanilla ladder class admits Spearman and excludes Knight")

    check_instructions([
        (0xF464D, "imul", "r8, r10, 0x204"),
        (0xF466C, "cmp", "eax, 0x32"),
        (0xF468C, "mov", "eax, dword ptr [r8 + 0x202c]"),
        (0xF469E, "mov", "dword ptr [rbx + rdi + 0x8f0], eax"),
        (0x19890E, "movsx", "rax, word ptr [rbx + 0x8ec]"),
        (0x19894F, "mov", "eax, dword ptr [rbx + 0x8f0]"),
        (0x19AB3B, "movsx", "rax, word ptr [rbx + 0x8ec]"),
        (0x19AB43, "imul", "r8, rax, 0x204"),
        (0x19AB4A, "cmp", "dword ptr [r8 + r10 + 0x60af684], 0"),
        (0x19AB5F, "cmp", "dword ptr [r8 + r10 + 0x60af68c], eax"),
        (0x19AB87, "cmp", "word ptr [rbx + 0x9b4], 0x60"),
        (0x19AFEA, "cmp", "word ptr [rbx + 0x9bc], 5"),
        (0x19B02C, "call", "0x187110"),
        (0x19B13D, "movsx", "r9d, word ptr [rbx + 0x746]"),
        (0x19B147, "movsx", "r8d, word ptr [rbx + 0x744]"),
        (0x19B156, "call", "0x196280"),
    ], "registration, climb and continuation are bound to the native slot and serial")

    check_instructions([
        (0x18CE21, "mov", "ecx, 0x70"),
        (0xD7D84, "jne", "0xd7e6b"),
        (0xD7D94, "jne", "0xd7e6b"),
        (0xD7DA4, "jne", "0xd7e6b"),
        (0xD7E6B, "mov", "dword ptr [rdx + r8 + 0x60af684], 0"),
        (0xF45CC, "call", "0xde090"),
        (0x14A4A1, "call", "0x195110"),
        (0x19514C, "and", "dword ptr [rdi + r8*4 + 0x48f71b0], 0xff7fffff"),
        (0x19AB53, "je", "0x19b09b"),
        (0x19AB67, "jne", "0x19b09b"),
        (0x19B0FA, "mov", "eax, 0x70"),
    ], "removed ladders retire their records and active climbers check that retirement")


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("dll", type=Path, help="canonical, unmodified game DLL")
    args = parser.parse_args()
    baseline = Path(__file__).resolve().parents[2] / "_inspect" / "CrusaderDE-Native-Baseline"
    try:
        verify(args.dll, baseline)
    except (OSError, ValueError, pefile.PEFormatError) as error:
        parser.exit(1, f"FAIL {error}\n")


if __name__ == "__main__":
    main()
