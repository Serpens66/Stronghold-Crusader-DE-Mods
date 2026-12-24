"""Capture only the caller-owned static view through the local session gateway."""
import datetime
import hashlib
import json
import pathlib
import re
import shutil
import sys
sys.path.insert(0, r'D:\CDesktopLink\Unterlagen\AI Agent Tools\Programme\BinaryNinja-MCP')
from client import Client

folder = pathlib.Path(__file__).resolve().parent
canonical = pathlib.Path(r'E:\ProgrammeE\Steam\steamapps\common\Stronghold Crusader Definitive Edition\Stronghold Crusader Definitive Edition_Data\Plugins\x86_64\CrusaderDE.dll')
digest = hashlib.sha256(canonical.read_bytes()).hexdigest().upper()
assert digest == 'FBCB93195FC7EFCA9BDAC5204852EFDD76F9818F59A6711750D77C9CEF2831E2'
source = folder / 'target-cache-view.dll'
assert not source.exists(), 'Do not reuse another analysis view/fixture.'
shutil.copyfile(canonical, source)
assert hashlib.sha256(source.read_bytes()).hexdigest().upper() == digest
client = Client()
opened = client.call('bn_open_item_open', {'path': str(source), 'kind': 'file', 'setActive': True})
assert not opened.get('isError'), opened
view = opened['structuredContent']['activeBinaryView']['handle']
item = opened['structuredContent']['openItem']['handle']
selection = client.call('bn_binary_view_set_active', {'binaryView': view})
assert not selection.get('isError'), selection
result = {'capturedAt': datetime.datetime.now(datetime.timezone.utc).isoformat(), 'binaryHash': digest, 'canonicalSource': str(canonical), 'temporaryCopy': {'purpose': 'A distinct path gave this agent a separate owned BinaryView while other chats used the canonical DLL; no source or analysis database was saved.', 'sha256': digest, 'identicalToCanonical': True}, 'open': opened, 'selection': selection, 'functions': {}}
target = folder / 'target-cache-lifecycle-evidence.json'
def save():
    target.write_bytes((json.dumps(result, indent=2, ensure_ascii=False) + '\n').replace('\n', '\r\n').encode('utf-8'))
for rva in [0x181340, 0xD1AD0, 0xCF8D0, 0xD3380, 0xD4820, 0xD4970, 0xD4A70, 0x15C60, 0x15710, 0x17FEF0, 0x7530, 0x8600, 0x1DECF4, 0x52B0, 0x87D0]:
    node = {}
    result['functions'][hex(rva)] = node
    for tool in ['bn_function_info', 'bn_function_decompile', 'bn_function_disassembly']:
        response = client.call(tool, {'function': hex(0x180000000 + rva)})
        node[tool] = response
        assert not response.get('isError'), (hex(rva), tool, response)
        pages = []
        while True:
            text = '\n'.join(x.get('text', '') for x in response.get('content', []) if x.get('type') == 'text')
            match = re.search(r'^nextOffset:\s*(\d+)\s*$', text, re.M)
            if not match:
                break
            offset = int(match.group(1))
            response = client.call(tool, {'function': hex(0x180000000 + rva), 'offset': offset, 'limit': 1000})
            assert not response.get('isError'), (hex(rva), tool, response)
            pages.append(response)
        if pages:
            node[tool + '_continuations'] = pages
        save()
    print(hex(rva), 'captured', flush=True)
result['close'] = client.call('bn_open_item_close', {'openItem': item, 'save': 'discard'})
save()
assert not result['close'].get('isError'), result['close']
source.unlink()
print('Closed only own view and removed temporary hash-identical DLL copy.', flush=True)
