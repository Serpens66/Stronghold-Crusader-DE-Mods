"""Read-only canonical PE/table/body crosscheck; never loads native code."""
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
source = pathlib.Path(r'E:\ProgrammeE\Steam\steamapps\common\Stronghold Crusader Definitive Edition\Stronghold Crusader Definitive Edition_Data\Plugins\x86_64\CrusaderDE.dll')
raw = source.read_bytes()
digest = hashlib.sha256(raw).hexdigest().upper()
assert digest == current['currentNativeHash'] == manifest['identities']['currentNativeHash']
image = pefile.PE(data=raw)
db = sqlite3.connect((baseline / manifest['database']['path']).resolve().as_uri() + '?mode=ro', uri=True)
decoder = capstone.Cs(capstone.CS_ARCH_X86, capstone.CS_MODE_64)
spans = []
critical = []
for rva in ['0x190CA0', '0xCCF30', '0xD4040', '0xD69A0', '0xC8D90', '0xA49E0', '0xC4110', '0xCA480', '0x186D10', '0xD5250', '0xB7D80']:
    size, stored = db.execute('select size,raw_hash from functions where binary_hash=? and rva=?', (digest, rva)).fetchone()
    body = image.get_data(int(rva, 16), size)
    bodyhash = hashlib.sha256(body).hexdigest().upper()
    assert bodyhash == stored, (rva, bodyhash, stored)
    spans.append({'rva': rva, 'bytes': size, 'sha256': bodyhash, 'matchesSelectedGhidraBody': True})
    for ins in decoder.disasm(body, int(rva, 16)):
        if (rva in ['0x190CA0', '0xD69A0'] and any(x in ins.op_str for x in ['0x311c', '0x3219', '0x650', '0x654', '0xa2e', '0xa38'])) or (rva == '0xD4040' and 0xD40C1 <= ins.address <= 0xD40E2) or (rva == '0xA49E0' and '0x226' in ins.op_str):
            critical.append({'function': rva, 'rva': hex(ins.address), 'bytes': ins.bytes.hex().upper(), 'assembly': ins.mnemonic + ' ' + ins.op_str})
tables = []
for index in range(7):
    gold_rva = 0x311CF0 + index * 4
    goods_rva = 0x3219F0 + index * 16
    tables.append({'type': 22 + index, 'goldRva': hex(gold_rva), 'gold': struct.unpack('<i', image.get_data(gold_rva, 4))[0], 'goodsRva': hex(goods_rva), 'goods': list(struct.unpack('<4i', image.get_data(goods_rva, 16))), 'goldBytes': image.get_data(gold_rva, 4).hex().upper(), 'goodsBytes': image.get_data(goods_rva, 16).hex().upper()})
output = {'binaryHash': digest, 'method': 'Read-only PE mapping, SHA-256 full-body comparison to CURRENT-selected Ghidra records, actual immutable cost table bytes, independent Capstone instruction checks. No native/game execution.', 'tools': {'capstone': capstone.__version__, 'pefile': pefile.__version__}, 'functionSpans': spans, 'tableRows': tables, 'criticalInstructions': critical, 'limits': ['Table defaults are disk bytes, not runtime patched values.', 'No gameplay or hook validation.', 'Selected full-body hashes may include embedded data.']}
target = pathlib.Path(__file__).with_name('recruit-cost-crosscheck.json')
target.write_bytes((json.dumps(output, indent=2, ensure_ascii=False) + '\n').replace('\n', '\r\n').encode('utf-8'))
print(json.dumps({'binaryHash': digest, 'verifiedFunctionSpans': len(spans), 'tableRows': len(tables), 'criticalInstructions': len(critical)}))
