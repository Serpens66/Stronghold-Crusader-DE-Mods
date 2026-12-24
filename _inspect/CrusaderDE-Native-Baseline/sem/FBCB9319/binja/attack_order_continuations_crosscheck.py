"""Read-only PE evidence for the bounded attack-order continuation contract."""
import hashlib
import json
import pathlib
import sqlite3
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
for rva in ['0x11A980', '0x11E960']:
    size, stored = db.execute('select size,raw_hash from functions where binary_hash=? and rva=?', (digest, rva)).fetchone()
    body = pe.get_data(int(rva, 16), size)
    body_hash = hashlib.sha256(body).hexdigest().upper()
    if rva == '0x11A980':
        assert body_hash == stored
    field_instructions = []
    selected_instructions = []
    for ins in decoder.disasm(body, int(rva, 16)):
        item = {'rva': hex(ins.address), 'bytes': ins.bytes.hex().upper(), 'assembly': ins.mnemonic + ' ' + ins.op_str}
        if any(f in ins.op_str for f in ['0x630', '0x63a', '0x63c', '0x640', '0x644', '0x64c', '0x650']):
            field_instructions.append(item)
        if rva == '0x11A980' and (0x11A9B8 <= ins.address <= 0x11AA6D or ins.mnemonic == 'call'):
            selected_instructions.append(item)
        if rva == '0x11E960' and (0x11ECF8 <= ins.address <= 0x11ED29 or 0x11EF6E <= ins.address <= 0x11EF87 or 0x11EE77 <= ins.address <= 0x11EEAA or ins.address == 0x11E9BE):
            selected_instructions.append(item)
    functions[rva] = {'selectedBytes': size, 'canonicalContiguousSha256': body_hash, 'selectedGhidraRawHash': stored, 'contiguousHashEqualsGhidraRawHash': body_hash == stored, 'fieldInstructions': field_instructions, 'selectedInstructions': selected_instructions}
output = {'binaryHash': digest, 'method': 'Read-only canonical PE, selected Ghidra pseudocode and field accesses, independent Capstone instruction decoding; no native execution.', 'functions': functions, 'limits': ['11E960 contains embedded switch data; its exported raw_hash is not asserted to hash the complete contiguous size span. The independently pinned contiguous PE hash is retained separately.', 'Tribe +0x630 derives from requested movement-target raw unit +0x744/+0x746, not queued Next +0x738/+0x73A; tribe +0x644 stores raw current packed +0x72C.', 'No whole-system target lifecycle or excluded-member persistence guarantee.', 'Only the documented field/access and branch slices are instruction evidence; linear decoding of embedded data is not a control-flow proof.']}
target = pathlib.Path(__file__).with_name('attack-order-continuations-crosscheck.json')
target.write_bytes((json.dumps(output, indent=2) + '\n').replace('\n', '\r\n').encode('utf-8'))
print(json.dumps({'binaryHash': digest, 'functions': list(functions), 'continuationBodyHashMatches': functions['0x11A980']['contiguousHashEqualsGhidraRawHash']}))
