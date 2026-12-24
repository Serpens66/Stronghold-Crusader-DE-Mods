"""Static scenario-action editor audit. Never executes native game code."""
import sys, json, hashlib, datetime
from pathlib import Path
sys.path.insert(0,r'D:\CDesktopLink\Unterlagen\AI Agent Tools\Programme\BinaryNinja-MCP')
from client import Client
p=Path(__file__).parent
dll=Path(r'E:\ProgrammeE\Steam\steamapps\common\Stronghold Crusader Definitive Edition\Stronghold Crusader Definitive Edition_Data\Plugins\x86_64\CrusaderDE.dll')
h=hashlib.sha256(dll.read_bytes()).hexdigest().upper()
assert h=='FBCB93195FC7EFCA9BDAC5204852EFDD76F9818F59A6711750D77C9CEF2831E2'
c=Client()
d={'capturedAt':datetime.datetime.now(datetime.timezone.utc).isoformat(),'binaryHash':h,'server':c.server,'functions':{}}
d['open']=c.call('bn_open_item_open',{'path':str(dll),'kind':'file','setActive':True})
assert not d['open'].get('isError'),d['open']
for rva in [0x81370,0x84330,0x81060,0x817A0,0x87C10,0x84490,0x103C10,0x103CE0,0xFF1B0,0x80FC0,0x81140,0x843E0,0xFCDA0]:
    d['functions'][hex(rva)]={tool:c.call(tool,{'function':hex(0x180000000+rva)}) for tool in ['bn_function_info','bn_function_decompile','bn_function_disassembly']}
    (p/'scenario-evidence.json').write_bytes((json.dumps(d,indent=2,ensure_ascii=False)+'\n').replace('\n','\r\n').encode())
    print(hex(rva),{t:v.get('isError',False) for t,v in d['functions'][hex(rva)].items()},flush=True)
