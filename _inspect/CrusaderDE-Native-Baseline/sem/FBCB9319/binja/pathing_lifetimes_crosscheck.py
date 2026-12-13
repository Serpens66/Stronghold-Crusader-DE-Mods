"""Canonical PE crosscheck of static cache, scratch and arrival contracts."""
import hashlib,json,pathlib,sqlite3,struct
import capstone,pefile
folder=pathlib.Path(__file__).parent
base=folder.parents[2]
current=json.loads((base/'CURRENT.json').read_text(encoding='utf-8-sig'))
manifest=json.loads((base/current['databaseManifest']).read_text(encoding='utf-8-sig'))
raw=pathlib.Path(r'E:\ProgrammeE\Steam\steamapps\common\Stronghold Crusader Definitive Edition\Stronghold Crusader Definitive Edition_Data\Plugins\x86_64\CrusaderDE.dll').read_bytes()
digest=hashlib.sha256(raw).hexdigest().upper()
assert digest==current['currentNativeHash']==manifest['identities']['currentNativeHash']
pe=pefile.PE(data=raw)
db=sqlite3.connect((base/manifest['database']['path']).resolve().as_uri()+'?mode=ro',uri=True)
decoder=capstone.Cs(capstone.CS_ARCH_X86,capstone.CS_MODE_64)
decoder.detail=True
output={'binaryHash':digest,'method':'Full paginated Binary Ninja capture plus selected Ghidra records and independent canonical PE/Capstone. No native execution.','functions':{},'indexedDirectReferences':{}}
for rva in [0xCDE60,0xE2CA0,0xD84A0,0xE49D0,0xC0270,0xDA020,0xE3B90,0xE62F0,0xE6250,0x188340,0xD9C40]:
    size,stored=db.execute('select size,raw_hash from functions where binary_hash=? and rva=?',(digest,f'0x{rva:X}')).fetchone()
    body=pe.get_data(rva,size)
    instructions=[]
    for ins in decoder.disasm(body,0x180000000+rva):
        riptargets=[ins.address+ins.size+op.mem.disp-0x180000000 for op in ins.operands if op.type==capstone.CS_OP_MEM and op.mem.base==capstone.x86_const.X86_REG_RIP]
        if rva in [0xD84A0,0x188340] or ins.mnemonic in ['call','ret'] or any(op.type==capstone.CS_OP_MEM and op.mem.disp in [0x90,0xbc,0x31b7d0,0x31b7d4] for op in ins.operands) or any(t in [0x60AD6F0,0x67E8380,0x67E8384] for t in riptargets):
            instructions.append({'rva':hex(ins.address-0x180000000),'bytes':ins.bytes.hex().upper(),'assembly':ins.mnemonic+' '+ins.op_str,'ripTargetRvas':[hex(t) for t in riptargets]})
    output['functions'][hex(rva)]={'selectedGhidraBodyByteCount':size,'canonicalContiguousSha256':hashlib.sha256(body).hexdigest().upper(),'exportRawBodySha256':stored,'selectedInstructions':instructions}
for rva in [0x60AD6F0,0x60AD71C,0x64C43EC,0x64C443C]:
    output['indexedDirectReferences'][hex(rva)]=[dict(zip(['fromRva','toRva','type','sourceFunction'],row)) for row in db.execute('select from_rva,to_rva,type,source_function from xrefs where binary_hash=? and to_rva=?',(digest,f'0x{rva:X}'))]
output['ringCounts']=[struct.unpack('<i',pe.get_data(0x2E8FD8+4*i,4))[0] for i in range(15)]
output['counterSearchCandidates']=[{'rva':r[0],'size':r[1],'matchingLines':[line for line in r[2].splitlines() if '0xbc' in line.lower()]} for r in db.execute('select rva,size,pseudocode from functions where binary_hash=? and pseudocode like ?',(digest,'%param_1 + 0xbc%'))]
capture=json.loads((folder/'pathing-lifetimes-evidence.json').read_text(encoding='utf-8'))
assert bytes.fromhex(capture['functions']['0x188340']['bn_memory_read']['structuredContent']['hex'])==pe.get_data(0x188340,77)
output['arrivalRawCaptureMatchesCanonical']=True
output['limits']=['Xref absence does not exclude computed/external aliases.','Context+BC is not automatically path-manager+BC; unrelated candidate contexts are retained for review.','Contiguous span hashes and Ghidra body-byte hashes differ when switch data/gaps are present; neither repins the other.','Observed historical causality is outside these static contracts.']
(folder/'pathing-lifetimes-crosscheck.json').write_bytes((json.dumps(output,indent=2)+'\n').replace('\n','\r\n').encode())
print(json.dumps({'functions':len(output['functions']),'ringCounts':output['ringCounts'],'arrivalRawMatches':True}))
