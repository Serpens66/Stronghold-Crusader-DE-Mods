"""Static native farm-event contracts used by RandomEvents; no game execution."""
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
for rva in [0xB8D50,0xC3130,0xC2E30,0xC2C30,0xC5F70]:
    d['functions'][hex(rva)]={tool:c.call(tool,{'function':hex(0x180000000+rva)}) for tool in ['bn_function_info','bn_function_decompile','bn_function_disassembly']}
    (p/'farm-events-evidence.json').write_bytes((json.dumps(d,indent=2,ensure_ascii=False)+'\n').replace('\n','\r\n').encode())
    print(hex(rva),{t:v.get('isError',False) for t,v in d['functions'][hex(rva)].items()},flush=True)
