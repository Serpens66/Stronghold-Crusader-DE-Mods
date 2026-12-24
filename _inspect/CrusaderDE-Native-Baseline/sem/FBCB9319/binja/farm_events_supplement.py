import sys,json,datetime
from pathlib import Path
sys.path.insert(0,r'D:\CDesktopLink\Unterlagen\AI Agent Tools\Programme\BinaryNinja-MCP')
from client import Client
p=Path(__file__).parent
d=json.loads((p/'farm-events-evidence.json').read_text(encoding='utf-8'))
c=Client()
assert not c.call('bn_binary_view_set_active',{'binaryView':d['open']['structuredContent']['activeBinaryView']['handle']}).get('isError')
out={'capturedAt':datetime.datetime.now(datetime.timezone.utc).isoformat(),'binaryHash':d['binaryHash'],'functions':{}}
for rva in [0xB8D50,0xC3130,0xC2E30,0xC2C30,0xC5F70,0xA36D0,0xA3810,0xC8840,0xC8110,0xC5510,0xC5110]:
    out['functions'][hex(rva)]={tool:c.call(tool,{'function':hex(0x180000000+rva)}) for tool in ['bn_function_info','bn_function_decompile','bn_function_disassembly']}
    (p/'farm-events-supplement.json').write_bytes((json.dumps(out,indent=2,ensure_ascii=False)+'\n').replace('\n','\r\n').encode())
    print(hex(rva),{t:v.get('isError',False) for t,v in out['functions'][hex(rva)].items()},flush=True)
