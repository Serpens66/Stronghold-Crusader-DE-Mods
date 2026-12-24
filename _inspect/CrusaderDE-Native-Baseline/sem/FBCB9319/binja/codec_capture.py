"""Hash-bound, static MCP evidence capture; does not execute the game DLL."""
import sys, json, hashlib, datetime
from pathlib import Path
sys.path.insert(0, r'D:\CDesktopLink\Unterlagen\AI Agent Tools\Programme\BinaryNinja-MCP')
from client import Client
root=Path(__file__).parent
dll=Path(r'E:\ProgrammeE\Steam\steamapps\common\Stronghold Crusader Definitive Edition\Stronghold Crusader Definitive Edition_Data\Plugins\x86_64\CrusaderDE.dll')
digest=hashlib.sha256(dll.read_bytes()).hexdigest().upper()
assert digest=='FBCB93195FC7EFCA9BDAC5204852EFDD76F9818F59A6711750D77C9CEF2831E2'
c=Client()
result={'capturedAt':datetime.datetime.now(datetime.timezone.utc).isoformat(),'binaryHash':digest,'path':str(dll),'server':c.server,'functions':{}}
opened=c.call('bn_open_item_open',{'path':str(dll),'kind':'file','setActive':True})
assert not opened.get('isError'),opened
result['open']=opened
for rva in [0x4D70,0x4DC0,0x4F50,0x4F90,0x5040,0x9DD0,0x9DF0,0x1EEB0,0x1F690,0x23620,0x7140]:
    addr=hex(0x180000000+rva)
    entry={}
    for tool in ['bn_function_info','bn_function_decompile','bn_function_disassembly']:
        response=c.call(tool,{'function':addr})
        entry[tool]=response
    result['functions'][hex(rva)]=entry
    root.joinpath('codec-evidence.json').write_bytes((json.dumps(result,indent=2,ensure_ascii=False)+'\n').replace('\n','\r\n').encode('utf-8'))
    print(hex(rva),{k:v.get('isError',False) for k,v in entry.items()},flush=True)
