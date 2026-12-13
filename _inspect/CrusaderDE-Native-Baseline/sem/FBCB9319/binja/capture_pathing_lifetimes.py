"""Read-only Binary Ninja captures for pathfinding lifetimes; no native execution."""
import datetime, hashlib, json, re, sys
from pathlib import Path
sys.path.insert(0, r'D:\CDesktopLink\Unterlagen\AI Agent Tools\Programme\BinaryNinja-MCP')
from client import Client
folder = Path(__file__).parent
current = json.loads((folder.parents[2] / 'CURRENT.json').read_text(encoding='utf-8-sig'))
dll = Path(r'E:\ProgrammeE\Steam\steamapps\common\Stronghold Crusader Definitive Edition\Stronghold Crusader Definitive Edition_Data\Plugins\x86_64\CrusaderDE.dll')
digest = hashlib.sha256(dll.read_bytes()).hexdigest().upper()
assert digest == current['currentNativeHash']
client = Client()
opened = client.call('bn_open_item_open', {'path': str(dll), 'kind': 'file', 'setActive': True})
assert not opened.get('isError'), opened
result = {'capturedAt': datetime.datetime.now(datetime.timezone.utc).isoformat(), 'binaryHash': digest, 'open': opened, 'functions': {}}
groups = {
    'lifetimes': ('pathing-lifetimes-evidence.json', [0xCDE60,0xE2CA0,0xD84A0,0xE49D0,0xC0270,0xDA020,0xE3B90,0xE62F0,0xE6250,0x188340,0xD9C40]),
    'tribe': ('tribe-order-identity-evidence.json', [0x12BF0,0x199C70,0x119C00,0x118C70,0x1261F0,0x119F90,0x11D370,0x123EA0]),
    'geometry': ('wall-contact-geometry-evidence.json', [0x6CB20,0x77CF0,0xD86F0,0xDC3C0,0x6F230,0xE49D0]),
    'cursor-helper': ('cursor-selection-helper-evidence.json', [0x191C90]),
}
filename, addresses = groups[sys.argv[1] if len(sys.argv)>1 else 'lifetimes']
target = folder / filename
def write():
    target.write_bytes((json.dumps(result, indent=2, ensure_ascii=False) + '\n').replace('\n', '\r\n').encode('utf-8'))
try:
    for rva in addresses:
        captures = {}
        for tool in ['bn_function_info','bn_function_decompile','bn_function_disassembly']:
            reply = client.call(tool, {'function':hex(0x180000000+rva)})
            payload = '\n'.join(part.get('text','') for part in reply.get('content',[]))
            if reply.get('isError') or 'needsUpdate: true' in payload:
                reply = client.call(tool, {'function':hex(0x180000000+rva)})
            if reply.get('isError') and reply.get('structuredContent',{}).get('errorCode') == 'function_not_found':
                captures[tool]=reply
                captures['bn_memory_read']=client.call('bn_memory_read',{'address':hex(0x180000000+rva),'length':{0x188340:77,0x191C90:130}.get(rva,128)})
                assert not captures['bn_memory_read'].get('isError'),captures
                break
            assert not reply.get('isError'),reply
            captures[tool] = reply
            tails=[]
            while True:
                payload='\n'.join(part.get('text','') for part in reply.get('content',[]))
                match=re.search(r'^nextOffset: (\d+)$',payload,re.M)
                if not match: break
                reply=client.call(tool,{'function':hex(0x180000000+rva),'offset':int(match[1])})
                assert not reply.get('isError'),reply
                tails.append(reply)
            if tails: captures[tool+'_continuations']=tails
        result['functions'][hex(rva)]=captures
        write()
        print(hex(rva),'complete',flush=True)
finally:
    result['close']=client.call('bn_open_item_close',{'openItem':opened['structuredContent']['openItem']['handle'],'save':'discard'})
    write()
    print('own item close',not result['close'].get('isError'),flush=True)
