"""Audit live x64 fragments captured by the isolated Orders probe."""
import sys, re, itertools
from pathlib import Path
from capstone import Cs, CS_ARCH_X86, CS_MODE_64
from capstone.x86 import X86_REG_RIP, X86_OP_MEM, X86_OP_REG, X86_OP_IMM

md=Cs(CS_ARCH_X86,CS_MODE_64)
md.detail=True
active,saved,pointer,resource=0x67e8414,0x67e8410,0x60ad548,0x60ad54c
reset={active:1,saved:1,pointer:0,resource:107}
cases=0

def simulate(code,inputs,exit_at,writes,expected_equal=None):
    global cases
    pc=min(code)
    changed={}
    eq=None
    for _ in range(len(code)+1):
        if pc not in code:
            break
        ins=code[pc]
        pc+=ins.size
        op=ins.mnemonic
        args=ins.operands
        def key(a):
            if a.type==X86_OP_REG: return ins.reg_name(a.reg)
            assert a.type==X86_OP_MEM
            m=a.mem
            if m.base==X86_REG_RIP: return pc+m.disp
            assert m.scale==1
            return (ins.reg_name(m.base),ins.reg_name(m.index),m.disp,a.size)
        def value(a):
            if a.type==X86_OP_IMM: return a.imm
            k=key(a)
            if k in changed:return changed[k]
            return inputs[k]
        if op=='mov':
            target=key(args[0])
            assert target in writes and target not in changed and args[0].size==4
            changed[target]=value(args[1])
        elif op=='cmp': eq=value(args[0])==value(args[1])
        elif op=='test': eq=(value(args[0])&value(args[1]))==0
        elif op=='jmp': pc=value(args[0])
        else:
            assert op in ('je','jne') and eq is not None
            if eq==(op=='je'): pc=value(args[0])
    assert pc==exit_at and writes==changed,(hex(pc),hex(exit_at),changed,writes)
    if expected_equal is not None:assert eq==expected_equal
    cases+=1

rows=re.findall(r'^stub (\w+) (\w+) (\w+)',Path(sys.argv[1]).read_text(encoding="utf-8-sig"),re.M)
assert len(rows)==4 and len({r[0] for r in rows})==4
for site,start,data in rows:
    site,start=int(site,16),int(start,16)
    raw=bytes.fromhex(data)
    code={i.address:i for i in md.disasm(raw,start)}
    assert sum(i.size for i in code.values())==len(raw)
    if site==0x186382:
        for ident,state,a,b,c in itertools.product((0,1),(3,7,108,109,110,111),(0,1,2),(0,1,2),(0,1,2)):
            regs={('rdx','rbp',k,w):v for k,w,v in [(0x6f0,4,42),(0x918,2,state),(0x922,2,a),(0x9ca,2,b),(0x987,1,c)]}
            regs['ecx']=42 if ident else 43
            drop=not ident or state==110 or (state==109 and a==b==c==1)
            simulate(code,regs,0x18639a if drop else 0x18638b,{})
        continue
    for m,n in itertools.product((0,1,5,20,22),repeat=2):
        fields={active:m,saved:n}
        force=m==n==5
        if site==0x90729:
            simulate(code,fields,0x9075b if force else 0x90733,reset if force else {active:5})
        elif site==0x8fc08:
            for cmd in (0,9,23,35,36):
                edits=dict(reset) if force and cmd==35 else {}
                edits['edx']=436
                simulate(code,dict(fields,ebx=cmd)|{0x7cc6720:436},0x8fc0e,edits)
        else:
            assert site==0x8fa31
            for cmd,slot,kind in itertools.product((0,9,23,35,36),(0,7),(1,68)):
                regs=dict(fields,ebx=slot)
                regs[('rsp',None,96,4)]=cmd
                regs[('rdi','r12',302,2)]=kind
                simulate(code,regs,0x8fa3f if slot else 0x8fa41,reset if force and cmd==36 else {},kind==68 if slot else True)
print("PASS",cases,"x64 input paths and write sets")
