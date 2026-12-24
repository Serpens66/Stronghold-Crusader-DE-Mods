"""Read-only bounded caller evidence; does not execute game/native code."""
import hashlib
import json
import pathlib
import sqlite3
import struct
import capstone
import pefile

semantic = pathlib.Path(__file__).resolve().parents[1]
baseline = semantic.parents[1]
manifest = json.loads((semantic / 'DATABASE_INFO.json').read_text(encoding='utf-8-sig'))
current = json.loads((baseline / 'CURRENT.json').read_text(encoding='utf-8-sig'))
raw = pathlib.Path(r'E:\ProgrammeE\Steam\steamapps\common\Stronghold Crusader Definitive Edition\Stronghold Crusader Definitive Edition_Data\Plugins\x86_64\CrusaderDE.dll').read_bytes()
digest = hashlib.sha256(raw).hexdigest().upper()
assert digest == current['currentNativeHash'] == manifest['identities']['currentNativeHash']
pe = pefile.PE(data=raw)
db = sqlite3.connect((baseline / manifest['database']['path']).resolve().as_uri() + '?mode=ro', uri=True)
decoder = capstone.Cs(capstone.CS_ARCH_X86, capstone.CS_MODE_64)
decoder.skipdata = True
edges = [r[0] for r in db.execute('select caller_rva from call_edges where binary_hash=? and callee_rva=?', (digest, '0x11E960'))]
branches = []
calls = {'0x13F540': 0x13FDC5, '0x141DA0': 0x1421F0, '0x167D40': 0x1682D1, '0x16B220': 0x16B6C9, '0x170570': 0x1709CC, '0x1768A0': 0x176E1D, '0x17A590': 0x17AA8D}
for rva, call in calls.items():
    size, stored = db.execute('select size,raw_hash from functions where binary_hash=? and rva=?', (digest, rva)).fetchone()
    body = pe.get_data(int(rva, 16), size)
    instructions = []
    for ins in decoder.disasm(body, int(rva, 16)):
        if call - 0xC0 <= ins.address <= call + 5:
            instructions.append({'rva': hex(ins.address), 'bytes': ins.bytes.hex().upper(), 'assembly': ins.mnemonic + ' ' + ins.op_str})
    assert any(i['rva'] == hex(call) and i['assembly'] == 'call 0x11e960' for i in instructions)
    assert any(i['assembly'] == 'mov r8d, 0x21' for i in instructions)
    branches.append({'function': rva, 'callsite': hex(call), 'selectedBytes': size, 'canonicalContiguousSha256': hashlib.sha256(body).hexdigest().upper(), 'selectedGhidraRawHash': stored, 'instructions': instructions})
types = []
for unit_type in range(100):
    address = struct.unpack('<Q', pe.get_data(0x321CB0 + unit_type * 8, 8))[0]
    rva = address - pe.OPTIONAL_HEADER.ImageBase
    if rva in [int(r, 16) for r in calls]:
        types.append({'type': unit_type, 'tableRva': hex(0x321CB0 + unit_type * 8), 'tableBytes': pe.get_data(0x321CB0 + unit_type * 8, 8).hex().upper(), 'handler': hex(rva)})
output = {'binaryHash': digest, 'method': 'CURRENT-selected read-only Ghidra direct-edge and complete-pseudocode inventory, canonical PE type-dispatch table, independent Capstone branch/call instructions; no native execution.', 'dispatcherDirectCallers': edges, 'command33Branches': branches, 'typeDispatch': types, 'limits': ['Known direct edges only, not indirect/external-call exhaustiveness.', 'Contiguous spans may include embedded switch data; their hashes are retained separately from selected Ghidra raw hashes.', 'The generic Chore command byte is not proven restricted to these literal producer domains.', 'Target selection inside 18E9A0 and runtime order frequency are not closed by this caller audit.']}
target = pathlib.Path(__file__).with_name('autonomous-attack-orders-crosscheck.json')
target.write_bytes((json.dumps(output, indent=2) + '\n').replace('\n', '\r\n').encode('utf-8'))
print(json.dumps({'binaryHash': digest, 'knownDirectCallers': len(edges), 'command33Callsites': len(branches), 'typeDispatchRows': len(types)}))
