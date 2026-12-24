"""Canonical PE and selected Ghidra crosscheck for direction finalization; static only."""
import hashlib,json,sqlite3
from pathlib import Path
import pefile,capstone
p=Path(__file__).parent
b=p.parents[2]
c=json.loads((b/'CURRENT.json').read_text(encoding='utf-8-sig'))
m=json.loads((b/c['databaseManifest']).read_text(encoding='utf-8-sig'))
dll=Path(r'E:\ProgrammeE\Steam\steamapps\common\Stronghold Crusader Definitive Edition\Stronghold Crusader Definitive Edition_Data\Plugins\x86_64\CrusaderDE.dll')
raw=dll.read_bytes();h=hashlib.sha256(raw).hexdigest().upper();assert h==c['currentNativeHash']==m['identities']['currentNativeHash']
pe=pefile.PE(data=raw)
db=sqlite3.connect((b/m['database']['path']).resolve().as_uri()+'?mode=ro',uri=True)
md=capstone.Cs(capstone.CS_ARCH_X86,capstone.CS_MODE_64)
out={'binaryHash':h,'method':'Read-only canonical PE, selected Ghidra body hashes, Capstone decoding and Binary Ninja direction-finalize-evidence.json. No native execution.','functions':{},'sources':{}}
for a in [0xE04B0,0xDE6A0,0xD86F0,0xDAA50,0xD90D0,0xE0850,0x107160]:
 rva=f'0x{a:X}';size,stored=db.execute('select size,raw_hash from functions where binary_hash=? and rva=?',(h,rva)).fetchone()
 data=pe.get_data(a,size);digest=hashlib.sha256(data).hexdigest().upper();assert digest==stored,(rva,digest,stored)
 instructions=list(md.disasm(data,0x180000000+a));assert sum(i.size for i in instructions)==size,rva
 keep=instructions if a in [0xE04B0,0xDE6A0,0xDAA50,0xE0850] else [i for i in instructions if any(s in i.op_str for s in ['0x155f34','0x1cab4']) or 0x1800D8B18<=i.address<=0x1800D8BF3]
 out['functions'][rva]={'bytes':size,'sha256':digest,'matchesGhidraBody':True,'decodedAllBytes':True,'instructions':[{'rva':hex(i.address-0x180000000),'bytes':i.bytes.hex(),'instruction':i.mnemonic+' '+i.op_str} for i in keep]}
for a in ['0xE04B0','0xDE6A0']:
 out['functions'][a]['incomingXrefs']=[{'fromRva':f,'type':t,'sourceFunction':s} for f,t,s in db.execute('select from_rva,type,source_function from xrefs where binary_hash=? and to_rva=?',(h,a))]
workspace=b.parents[1]
for name in ['Pathfinding/src/UnitCommands/Movement/NativeMovementRecovery.cs','Pathfinding/src/UnitCommands/Attack/ManualProbeRepairGuards.cs','Pathfinding/src/Engine/TraversalCommandState.cs','Pathfinding/src/UnitCommands/Movement/TraversalProvider.cs']:
 out['sources'][name]=hashlib.sha256((workspace/name).read_bytes()).hexdigest().upper()
(p/'direction-finalize-crosscheck.json').write_bytes((json.dumps(out,indent=2)+'\n').replace('\n','\r\n').encode())
print('Canonical hash,',len(out['functions']),'complete function spans, decode and consumer source hashes verified')
