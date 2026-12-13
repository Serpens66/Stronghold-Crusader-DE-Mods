import sys,json
from pathlib import Path
sys.path.insert(0,r'D:\CDesktopLink\Unterlagen\AI Agent Tools\Programme\BinaryNinja-MCP')
from client import Client
p=Path(__file__).parent
d=json.loads((p/'codec-evidence.json').read_text(encoding='utf-8'))
c=Client()
c.call('bn_binary_view_set_active',{'binaryView':d['open']['structuredContent']['activeBinaryView']['handle']})
extra={'analysisStatus':c.call('bn_analysis_status',{}),'retried':{},'unrecognizedThunkBytes':{}}
for key,entry in d['functions'].items():
    for tool,res in entry.items():
        if res.get('isError') and key not in ['0x9dd0','0x1eeb0']:
            extra['retried'][key+':'+tool]=c.call(tool,{'function':hex(0x180000000+int(key,16))})
for rva,size in [(0x9dd0,20),(0x1eeb0,27)]:
    extra['unrecognizedThunkBytes'][hex(rva)]=c.call('bn_memory_read',{'address':hex(0x180000000+rva),'length':size})
(p/'codec-supplement.json').write_bytes((json.dumps(extra,indent=2)+'\n').replace('\n','\r\n').encode())
print(json.dumps(extra,indent=2))
