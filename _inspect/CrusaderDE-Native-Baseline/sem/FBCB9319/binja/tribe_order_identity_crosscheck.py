"""Read-only PE and selected Ghidra proof for queued tribe-slot identity."""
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
functions = {}
for rva in ['0x12BF0', '0x199C70', '0x119C00', '0x118C70', '0x1261F0', '0x119F90', '0x11D370', '0x123EA0', '0x11A020', '0x23990', '0x1F7E0', '0x11E960']:
    size, stored, pseudocode = db.execute('select size,raw_hash,pseudocode from functions where binary_hash=? and rva=?', (digest, rva)).fetchone()
    body = pe.get_data(int(rva, 16), size)
    selected = body[:0x110] if rva == '0x11E960' else body
    instructions = [{'rva': hex(i.address), 'bytes': i.bytes.hex().upper(), 'assembly': i.mnemonic + ' ' + i.op_str} for i in decoder.disasm(selected, int(rva, 16))]
    hashed = hashlib.sha256(body).hexdigest().upper()
    functions[rva] = {'selectedBytes': size, 'canonicalContiguousSha256': hashed, 'selectedGhidraRawHash': stored, 'contiguousMatchesExportBody': hashed == stored, 'instructionSelection': 'entry 0x110 bytes' if rva == '0x11E960' else 'complete selected span', 'canonicalInstructions': instructions}
    if rva not in ['0x11E960', '0x1F7E0', '0x23990']:
        functions[rva]['selectedGhidraPseudocode'] = pseudocode
size = db.execute('select size from functions where binary_hash=? and rva=?', (digest, '0xCDE60')).fetchone()[0]
cleanup_calls = [{'rva': hex(i.address), 'bytes': i.bytes.hex().upper(), 'assembly': i.mnemonic + ' ' + i.op_str} for i in decoder.disasm(pe.get_data(0xCDE60, size), 0xCDE60) if i.mnemonic == 'call' and i.op_str == '0x1261f0']
pointer_rva = 0x2C7A30 + 36 * 8
pointer = struct.unpack('<Q', pe.get_data(pointer_rva, 8))[0]
assert pointer == 0x180012BF0
capture = json.loads(pathlib.Path(__file__).with_name('tribe-order-identity-evidence.json').read_text(encoding='utf-8-sig'))
assert capture['binaryHash'] == digest
raw_reply = capture['functions']['0x118c70']['bn_memory_read']
raw_text = next(block['text'] for block in raw_reply['content'] if block.get('type') == 'text')
raw_capture = bytes.fromhex(json.loads(raw_text)['hex'])
helper_bytes = functions['0x118C70']['selectedBytes']
assert raw_capture[:helper_bytes] == pe.get_data(0x118C70, helper_bytes)
page_checks = []
for rva, function_capture in capture['functions'].items():
    for tool in ['bn_function_decompile', 'bn_function_disassembly']:
        if tool not in function_capture:
            continue
        text = '\n'.join(block.get('text', '') for block in function_capture[tool].get('content', []))
        complete = 'nextOffset: null' in text and 'truncated: false' in text
        assert complete, (rva, tool)
        page_checks.append({'rva': rva, 'tool': tool, 'completeSinglePage': complete})
output = {'binaryHash': digest, 'binaryNinjaCrosscheck': {'rawHelperRva': '0x118C70', 'matchingCanonicalBytes': helper_bytes, 'completePages': page_checks}, 'method': 'Read-only canonical PE, CURRENT-selected Ghidra bodies and independent Capstone decoding. No native execution, no DLL copy.', 'functions': functions, 'opcode36Handler': {'pointerRva': hex(pointer_rva), 'pointerVA': hex(pointer)}, 'knownSimulationCleanupCalls': cleanup_calls, 'limits': ['The selected-size contiguous span can differ from Ghidra exported body order; hashes remain distinct when unequal.', 'No runtime demonstration of a queued order surviving tribe-slot retirement/reallocation.', 'No complete received-payload authorization or arbitrary computed caller claim.']}
pathlib.Path(__file__).with_name('tribe-order-identity-crosscheck.json').write_bytes((json.dumps(output, indent=2) + '\n').replace('\n', '\r\n').encode())
print(json.dumps({'binaryHash': digest, 'functions': len(functions), 'matchingBodyHashes': sum(f['contiguousMatchesExportBody'] for f in functions.values()), 'cleanupCalls': cleanup_calls}))
