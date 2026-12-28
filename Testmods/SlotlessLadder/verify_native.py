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

    directions = struct.unpack("<16i", pe.get_data(0x2D2E50, 64))
    expect(directions, (0, -1, 1, -1, 1, 0, 1, 1, 0, 1, -1, 1, -1, 0, -1, -1),
           "type-1 refresh orientation to tile offset")
    check_instructions([
        (0xD7DAA, "movsx", "rax, word ptr [rcx + r8 + 0x67e8d0c]"),
        (0xD7DC7, "mov", "eax, dword ptr [r8 + rax*8 + 0x2d2e50]"),
        (0xD7DE7, "mov", "ecx, dword ptr [r8 + rax*8 + 0x2d2e54]"),
    ], "placed-ladder orientation supplies the local ground and wall endpoints")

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

    # Any later record access would invalidate the scoped rebasing contract.
    # A full decode catches uses outside the entry snippets checked above.
    for name, start, length, record_operand, expected_reads in [
        ("arrival", 0x1988F0, 616, "[r12 + rbp + 0x60af", [
            0x19895C, 0x1989A1, 0x1989B2, 0x1989C7, 0x198A04, 0x198A38,
            0x198A42, 0x198A4A, 0x198A5C, 0x198A66, 0x198A6E, 0x198B08,
            0x198B18, 0x198B30, 0x198B40,
        ]),
        ("climb tick", 0x19AB10, 1642, "[r8 + r10 + 0x60af", [
            0x19AB4A, 0x19AB5F, 0x19AB6D,
        ]),
    ]:
        instructions = list(decoder.disasm_lite(pe.get_data(start, length), start))
        expect(sum(item[1] for item in instructions), length, f"{name} decode coverage")
        reads = [address for address, _, _, operands in instructions if record_operand in operands]
        expect(reads, expected_reads, f"{name} portal access sites")
    check_instructions([
        (0x185691, "cmp", "word ptr [r12 + rdi + 0x8ec], 0"),
        (0x1856B3, "call", "0x1988f0"),
        (0x185CC4, "cmp", "word ptr [r12 + rdi + 0x8ec], si"),
        (0x198948, "imul", "rbp, rax, 0x204"),
    ], "arrival has two native portal-ID checks and reuses one offset for its record reads")

    check_instructions([
        (0x8E866, "mov", "r8d, ebx"),
        (0x8E86D, "call", "0xe2610"),
        (0x8E879, "test", "eax, eax"),
        (0x8E87B, "jne", "0x8ef8f"),
        (0x8E8EA, "call", "0xe2610"),
        (0x8E8EF, "test", "eax, eax"),
        (0x8E8F1, "jne", "0x8ef78"),
        (0x8EF7F, "jmp", "0x8ef8f"),
        (0x8F1BC, "mov", "r8d, esi"),
        (0x8F1BF, "call", "0xe2610"),
        (0x8F1C4, "test", "eax, eax"),
        (0x8F1D2, "cmovne", "ebx, eax"),
    ], "wall and ground cursor reachability values are consumed as booleans")

    check_instructions([
        (0x8D568, "call", "0x182810"),
        (0x8D718, "call", "0xe2610"),
        (0x8D71D, "test", "eax, eax"),
        (0x8D71F, "jne", "0x8d769"),
        (0x11E9BE, "mov", "word ptr [r10 + rcx + 0x63c], si"),
        (0x11EBA9, "call", "0x119f90"),
        (0x11EBBB, "cmp", "word ptr [rdi + rbx + 0x6e4], 2"),
        (0x11EBCA, "cmp", "word ptr [rdi + rbx + 0x8f8], si"),
        (0x11EBD8, "cmp", "byte ptr [rdi + rbx + 0xa6b], sil"),
        (0x11EBE6, "cmp", "word ptr [rdi + rbx + 0x8f6], 1"),
        (0x11ED8E, "movsx", "eax, word ptr [rax + r12 + 0x5c]"),
        (0x11ED9D, "test", "ecx, ecx"),
        (0x11EDF0, "call", "0x118310"),
        (0x11EE64, "mov", "word ptr [r15 + r12 + 0x63c], r14w"),
        (0x11EF87, "movsxd", "rbp, dword ptr [r15 - 4]"),
        (0x11EF8D, "je", "0x11f11d"),
        (0x11F08A, "call", "0x196280"),
        (0x11AA43, "mov", "dword ptr [rsp + 0x28], 1"),
        (0x11AA5B, "call", "0x11e960"),
    ], "unit attack picks a hostile target and publishes its movement through the native unit move")
    expect(hashlib.sha256(pe.get_data(0x118310, 0x28C)).hexdigest(),
           "a97b053750f6c0823c1af591ec43690a513ca54489c92e5536a877c75c6ef2d6",
           "moving target prediction leaf")

    check_instructions([
        (0x8DFF6, "call", "0xb70c0"),
        (0xB7206, "cmp", "eax, 0x10"),
        (0xB720B, "test", "esi, esi"),
        (0xB7235, "call", "0xe2ca0"),
        (0x11FC2C, "mov", "word ptr [r10 + rbp + 0x64c], r14w"),
        (0x11FC38, "mov", "dword ptr [r10 + rbp + 0x650], r9d"),
        (0x11FF9A, "call", "0xda020"),
        (0x11FFA7, "call", "0x123090"),
        (0x11FFAC, "cmp", "dword ptr [rip + 0x5fa89f6], esi"),
        (0x1202B9, "call", "0x196280"),
        (0x147075, "call", "0x188340"),
        (0x188355, "cmp", "word ptr [rdx + rcx + 0x8ec], 0"),
        (0x18835E, "je", "0x188384"),
        (0x198A9A, "mov", "word ptr [rbx + 0x9ce], ax"),
        (0x19B031, "movzx", "eax, word ptr [rbx + 0x9ce]"),
        (0x19B038, "mov", "word ptr [rbx + 0x918], ax"),
    ], "building attack binds the effective target and consumes a paired melee approach")

    check_instructions([
        (0x8FE54, "call", "0x195e30"),
        (0x195E72, "mov", "dl, 0x11"),
        (0x10CAB, "call", "0x196100"),
        (0x19614F, "call", "0x11b520"),
        (0x8F83B, "mov", "r8d, 4"),
        (0x8F853, "call", "0x199c30"),
        (0x199C4B, "mov", "dl, 0x24"),
        (0x12BFC, "mov", "dword ptr [rip + 0x85e63ee], 0xf"),
        (0x12DA7, "call", "0x199c70"),
        (0x199C77, "jmp", "0x11e960"),
    ], "networked movement and target chores replay at the same native command entry points")

    check_instructions([
        (0x2B32B, "mov", "r8d, 0x3f4"),
        (0x2B331, "jmp", "0x122b40"),
        (0x122DBB, "call", "0x111c00"),
        (0x122EC9, "call", "0x196280"),
        (0xCF3C9, "mov", "dword ptr [rsp + 0x20], 0"),
        (0xCF3DE, "call", "0xe2610"),
        (0xCF469, "mov", "dword ptr [rsp + 0x20], 1"),
        (0xCF47E, "call", "0xe2610"),
    ], "AI ladder deployment and keep-access probes are separate native decisions")

    check_instructions([
        (0x30B61, "call", "0x30620"),
        (0x30620, "mov", "qword ptr [rsp + 8], rcx"),
        (0x30625, "push", "rsi"),
        (0x309A6, "call", "0x3e650"),
        (0x309C3, "call", "0x11dd10"),
        (0x30A33, "call", "0xda020"),
        (0x30ABC, "call", "0x3e650"),
        (0x30AD5, "call", "0x11dd10"),
        (0x3E66A, "xor", "ebx, ebx"),
        (0x3E66C, "mov", "dword ptr [rsp + 0x20], ebx"),
        (0x3E6A9, "call", "0xe2610"),
        (0x3E6AE, "test", "eax, eax"),
        (0xDA1F9, "call", "0xe2610"),
        (0xDA1FE, "test", "eax, eax"),
        (0xDA47C, "call", "0xe2610"),
        (0xDA481, "test", "eax, eax"),
    ], "outpost-only update, approach rings and leader admission")

    check_instructions([
        (0xCF38E, "movsxd", "rax, dword ptr [r8 + rcx + 0x12eda0]"),
        (0xCF3AB, "movsxd", "rax, dword ptr [r9 + rcx + 0x12eda0]"),
        (0xCF42E, "movsxd", "rax, dword ptr [r8 + rcx + 0x12eda0]"),
        (0xCF44B, "movsxd", "rax, dword ptr [r9 + rcx + 0x12eda0]"),
        (0x3C7B1, "call", "0xcf400"),
        (0x3C7B6, "test", "eax, eax"),
        (0x3C805, "call", "0x3b450"),
        (0x3C839, "call", "0xcf400"),
        (0x3C83E, "test", "eax, eax"),
        (0x3B5F8, "cmp", "r15d, 0xba"),
        (0x3B5FF, "je", "0x3b67c"),
        (0x3B634, "call", "0x11b520"),
        (0x3B639, "test", "eax, eax"),
        (0x3B766, "call", "0x11b520"),
    ], "AI keep access and the first Lord assault use separate call sites")
    expect(tuple(struct.iter_unpack("<ii", pe.get_data(0x2C80E0, 88))),
           ((192, 8), (190, 2), (12, 1), (11, 1), (186, 3), (189, 1), (15, 2),
            (17, 1), (18, 1), (14, 1), (13, 1)), "phase-six siege roster order")

    check_instructions([
        (0x85496, "call", "0x87d0"),
        (0x8549D, "jle", "0x85b4d"),
        (0x854C7, "call", "0xd0260"),
        (0x85533, "call", "0x71670"),
        (0x85551, "call", "0x186c50"),
        (0x8555D, "call", "0x19a500"),
        (0x87163, "lea", "rdx, [rip + 0x2af9b6]"),
        (0x8717E, "movzx", "r8d, bl"),
    ], "editor map restore reads the native records before folding and normalization")

    # Native geometry and the native portal table live in separate save sections.
    # The private ladder save has to complement these rather than replace them.
    for descriptor, source, size, archive_id in (
        (0x3371E0, 0x60AF684, 200 * 0x204, 1031),
        (0x336D30, 0x48F71B0, 320800 * 4, 3003),
        (0x336DC0, 0x4DDD350, 320800, 3005),
        (0x336EC8, 0x50EC690, 320800 * 2, 3021),
    ):
        address, flags, length, compressed, _, tag, _ = struct.unpack(
            "<QIIBBHI", pe.get_data(descriptor, 24)
        )
        expect((address - pe.OPTIONAL_HEADER.ImageBase, flags, length, compressed, tag),
               (source, 0, size, 1, archive_id), f"native save descriptor {descriptor:X}")
    print("PASS native save descriptors for portal slots and ladder geometry")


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
