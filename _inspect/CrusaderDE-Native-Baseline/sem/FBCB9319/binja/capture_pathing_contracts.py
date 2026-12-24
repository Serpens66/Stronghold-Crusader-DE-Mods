"""Static direction finalization and movement ownership-grid evidence; no native execution."""
import sys,json,re,hashlib,datetime
from pathlib import Path
sys.path.insert(0,r'D:\CDesktopLink\Unterlagen\AI Agent Tools\Programme\BinaryNinja-MCP')
from client import Client
p=Path(__file__).parent
base=p.parents[2]
current=json.loads((base/'CURRENT.json').read_text())
dll=Path(r'E:\ProgrammeE\Steam\steamapps\common\Stronghold Crusader Definitive Edition\Stronghold Crusader Definitive Edition_Data\Plugins\x86_64\CrusaderDE.dll')
h=hashlib.sha256(dll.read_bytes()).hexdigest().upper();assert h==current['currentNativeHash']
c=Client();opened=c.call('bn_open_item_open',{'path':str(dll),'kind':'file','setActive':True});assert not opened.get('isError'),opened
for name,rv in [('direction-finalize',[0xE04B0,0xDE6A0,0xD86F0,0xDAA50,0xD90D0,0xE0850,0x107160]),('path-owner-grid',[0x9C6B0,0x17FE50,0x182B00])]:
 out={'capturedAt':datetime.datetime.now(datetime.timezone.utc).isoformat(),'binaryHash':h,'open':opened,'functions':{}}
 for a in rv:
  fs={}
  for tool in ['bn_function_info','bn_function_decompile','bn_function_disassembly']:
   res=c.call(tool,{'function':hex(0x180000000+a)})
   t='\n'.join(v.get('text','') for v in res.get('content',[]))
   if 'needsUpdate: true' in t or res.get('isError'):
    res=c.call(tool,{'function':hex(0x180000000+a)})
   fs[tool]=res
   pages=[]
   while True:
    t='\n'.join(v.get('text','') for v in res.get('content',[]))
    m=re.search(r'^nextOffset: (\d+)$',t,re.M)
    if not m:break
    res=c.call(tool,{'function':hex(0x180000000+a),'offset':int(m[1])})
    pages.append(res)
   if pages:fs[tool+'_continuations']=pages
  out['functions'][hex(a)]=fs
  (p/(name+'-evidence.json')).write_bytes((json.dumps(out,indent=2,ensure_ascii=False)+'\n').replace('\n','\r\n').encode())
  print(name,hex(a),{t:r.get('isError',False) for t,r in fs.items() if isinstance(r,dict)},flush=True)
