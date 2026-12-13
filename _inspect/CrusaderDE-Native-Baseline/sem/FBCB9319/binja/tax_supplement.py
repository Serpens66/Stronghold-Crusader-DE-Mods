import sys,json,datetime
from pathlib import Path
sys.path.insert(0,r'D:\CDesktopLink\Unterlagen\AI Agent Tools\Programme\BinaryNinja-MCP')
from client import Client
p=Path(__file__).parent
d=json.loads((p/'tax-evidence.json').read_text(encoding='utf-8'))
c=Client()
assert not c.call('bn_binary_view_set_active',{'binaryView':d['open']['structuredContent']['activeBinaryView']['handle']}).get('isError')
out={'capturedAt':datetime.datetime.now(datetime.timezone.utc).isoformat(),'binaryHash':d['binaryHash'],'functions':{}}
for rva in [0xCB9A0,0xCBCD0,0xCCBB0,0xCE330,0xD1AD0,0x26370,0xCD560,0xCD600,0x159C30]:
    out['functions'][hex(rva)]={tool:c.call(tool,{'function':hex(0x180000000+rva)}) for tool in ['bn_function_info','bn_function_decompile','bn_function_disassembly']}
    (p/'tax-supplement.json').write_bytes((json.dumps(out,indent=2,ensure_ascii=False)+'\n').replace('\n','\r\n').encode())
    print(hex(rva),{t:v.get('isError',False) for t,v in out['functions'][hex(rva)].items()},flush=True)
out['unitCounterResetBytes']=c.call('bn_memory_read',{'address':'0x180182b00','length':2048})
out['firemanHandlerPointer']=c.call('bn_memory_read',{'address':'0x180321e58','length':8})
out['hudPreviewCallBytes']=c.call('bn_memory_read',{'address':'0x18019ea5e','length':72})
(p/'tax-supplement.json').write_bytes((json.dumps(out,indent=2,ensure_ascii=False)+'\n').replace('\n','\r\n').encode())
