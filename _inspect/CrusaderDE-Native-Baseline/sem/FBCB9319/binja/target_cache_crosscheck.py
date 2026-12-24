"""Read-only canonical evidence for candidate caches and seed transport domains."""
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
for rva in ['0x181340', '0xD1AD0', '0xCF8D0', '0xD3380', '0xD4820', '0xD4970', '0xD4A70', '0x15C60', '0x15710', '0x17FEF0', '0x7530', '0x8600', '0x1DECF4', '0x52B0', '0x87D0', '0x86F80']:
    size, stored = db.execute('select size,raw_hash from functions where binary_hash=? and rva=?', (digest, rva)).fetchone()
    body = pe.get_data(int(rva, 16), size)
    decoded = list(decoder.disasm(body, int(rva, 16)))
    selected = []
    for index, ins in enumerate(decoded):
        selected_call = rva == '0xD1AD0' and ins.mnemonic == 'call' and ins.op_str == '0x181340'
        relevant = any(x in ins.op_str for x in ['0x99c', '0x9dc', '0x6f0', '0x38c19e8', '0x38ed908', '0x379ce58', '0x270e', '0x270f', '0x9b0', '0x6e4', '0x8f8', '0x490', '0x4e20', '0x9c40', '0x1388', '0x1770'])
        if selected_call:
            for preceding in decoded[max(0, index - 6):index]:
                selected.append({'rva': hex(preceding.address), 'bytes': preceding.bytes.hex().upper(), 'assembly': preceding.mnemonic + ' ' + preceding.op_str})
        if relevant or selected_call or rva in ['0x7530', '0x8600', '0x1DECF4']:
            selected.append({'rva': hex(ins.address), 'bytes': ins.bytes.hex().upper(), 'assembly': ins.mnemonic + ' ' + ins.op_str})
    hashed = hashlib.sha256(body).hexdigest().upper()
    functions[rva] = {'selectedBytes': size, 'canonicalContiguousSha256': hashed, 'selectedGhidraRawHash': stored, 'contiguousMatchesExportBody': hashed == stored, 'criticalInstructions': selected}
descriptors = []
for index in [52, 53, 54, 63, 135]:
    rva = 0x336B20 + index * 24
    b = pe.get_data(rva, 24)
    pointer, skip, length, flags_tag, reserved = struct.unpack('<Q4I', b)
    descriptors.append({'index': index, 'rva': hex(rva), 'bytes': b.hex().upper(), 'pointer': hex(pointer), 'skipField': skip, 'byteLength': length, 'compressionWord': flags_tag & 0xFFFF, 'sectionTag': flags_tag >> 16, 'reserved': reserved})
references = {}
for rva in ['0x38C19E8', '0x38ED908', '0x379CE58', '0x67E8DDC']:
    references[rva] = [{'instruction': a, 'type': t, 'sourceFunction': f} for a, t, f in db.execute('select from_rva,type,source_function from xrefs where binary_hash=? and upper(to_rva)=?', (digest, rva.upper()))]
output = {'binaryHash': digest, 'method': 'CURRENT-selected complete Ghidra bodies, independent canonical PE body hashes and descriptor bytes, Capstone critical accesses/calls, separate Binary Ninja owned-view capture. No native execution.', 'functions': functions, 'saveDescriptors': descriptors, 'knownDirectReferences': references, 'seedInFullRecord': {'rawSeedOffset': '0x9DC', 'transferRawRecordOrigin': '0x658', 'seedOffsetInTransferredRecord': '0x384', 'transferredRecordBytes': '0x490'}, 'limits': ['Direct references and the inspected known native paths do not enumerate arbitrary computed/external writes.', 'Save descriptor byte values are canonical disk defaults; runtime descriptor mutation is not universally excluded.', 'No network payload acceptance or runtime list freshness guarantee.']}
target = pathlib.Path(__file__).with_name('target-cache-lifecycle-crosscheck.json')
target.write_bytes((json.dumps(output, indent=2) + '\n').replace('\n', '\r\n').encode('utf-8'))
print(json.dumps({'binaryHash': digest, 'functionSpans': len(functions), 'saveDescriptorRows': len(descriptors), 'matchingContiguousBodyHashes': sum(f['contiguousMatchesExportBody'] for f in functions.values())}))
