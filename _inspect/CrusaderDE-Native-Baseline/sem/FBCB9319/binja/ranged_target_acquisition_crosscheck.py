"""Read-only PE evidence for ranged target acquisition; no native execution."""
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
functions = {}
for rva in ['0x18E9A0', '0x199D50', '0x1867A0', '0xA0310', '0xA06F0']:
    size, stored = db.execute('select size,raw_hash from functions where binary_hash=? and rva=?', (digest, rva)).fetchone()
    body = pe.get_data(int(rva, 16), size)
    body_hash = hashlib.sha256(body).hexdigest().upper()
    selected = []
    for ins in decoder.disasm(body, int(rva, 16)):
        if rva != '0x18E9A0' or any(x in ins.op_str for x in ['0x99c', '0x6f8', '0x9b2', '0x9e2', '0x9f2', '0xa34', '0xa36', '0x716', '0x718', '0x71a', '0x9f4', '0x2da8f0', '0x748', '0x918']) or ins.mnemonic in ['call', 'ret']:
            selected.append({'rva': hex(ins.address), 'bytes': ins.bytes.hex().upper(), 'assembly': ins.mnemonic + ' ' + ins.op_str})
    functions[rva] = {'selectedBytes': size, 'canonicalContiguousSha256': body_hash, 'selectedGhidraRawHash': stored, 'contiguousMatchesExportBody': body_hash == stored, 'selectedInstructions': selected}
ranges = []
for cls in [1, 2, 3, 4, 7, 20, 33, 34, 37, 38]:
    rva = 0x2DA8F0 + cls * 4
    b = pe.get_data(rva, 4)
    ranges.append({'class': cls, 'rva': hex(rva), 'bytes': b.hex().upper(), 'value': struct.unpack('<i', b)[0]})
output = {'binaryHash': digest, 'method': 'CURRENT-selected complete Ghidra body reads, canonical PE full-span hashes and range-table data, independent Capstone field/call/return instructions, Binary Ninja target-orders-evidence.json. No native execution.', 'functions': functions, 'rangeTable': ranges, 'limits': ['Full contiguous PE spans and exported raw-body hashes are separate identities when embedded switch data is present.', '18E9A0 selected instruction list is not a standalone complete control-flow export; full paginated Binary Ninja evidence supplies it.', 'No runtime candidate-cache freshness, damage, path reachability or actual shot result established.']}
target = pathlib.Path(__file__).with_name('ranged-target-acquisition-crosscheck.json')
target.write_bytes((json.dumps(output, indent=2) + '\n').replace('\n', '\r\n').encode('utf-8'))
print(json.dumps({'binaryHash': digest, 'functions': len(functions), 'rangeRows': len(ranges)}))
