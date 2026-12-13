import sys,json,datetime
from pathlib import Path
sys.path.insert(0,r'D:\CDesktopLink\Unterlagen\AI Agent Tools\Programme\BinaryNinja-MCP')
from client import Client
p=Path(__file__).parent
d=json.loads((p/'transport-evidence.json').read_text(encoding='utf-8'))
c=Client()
selected=c.call('bn_binary_view_set_active',{'binaryView':d['open']['structuredContent']['activeBinaryView']['handle']})
assert not selected.get('isError'),selected
out={'capturedAt':datetime.datetime.now(datetime.timezone.utc).isoformat(),'binaryHash':d['binaryHash'],'functions':{}}
for rva in [0x23C30,0x23620,0x211A0,0x86680,0x19CE70,0x19D010,0x1A3DA0]:
    out['functions'][hex(rva)]={tool:c.call(tool,{'function':hex(0x180000000+rva)}) for tool in ['bn_function_info','bn_function_decompile','bn_function_disassembly']}
    (p/'transport-supplement.json').write_bytes((json.dumps(out,indent=2,ensure_ascii=False)+'\n').replace('\n','\r\n').encode())
    print(hex(rva),{t:v.get('isError',False) for t,v in out['functions'][hex(rva)].items()},flush=True)
out['fifoEntryBytes']=c.call('bn_memory_read',{'address':'0x180023c30','length':88})
out['nearbyFunctions']=c.call('bn_function_list',{'start':'0x180023c00','end':'0x180023c90'})
(p/'transport-supplement.json').write_bytes((json.dumps(out,indent=2,ensure_ascii=False)+'\n').replace('\n','\r\n').encode())
