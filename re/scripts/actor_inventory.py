"""Inventory for raising the actor limit (32): functions that use level.actors ([0x18F5DA4]) or the
actor size 0x31B8, and the actor-count-like constants in them.
usage: py -3.13 -I re\\scripts\\actor_inventory.py re\\bin\\CoDWaW_sp.exe re\\out\\decomp\\sp_all.c > re\\out\\actor_inventory.txt"""
import bisect
import re
import sys
from collections import defaultdict

import pefile
from capstone import Cs, CS_ARCH_X86, CS_MODE_32
from capstone.x86 import X86_OP_IMM, X86_OP_MEM

LEVEL_ACTORS = 0x18F5DA4
ACTOR_SIZE = 0x31B8
COUNT_CONSTS = {0x20: "32", 0x1F: "31", 0x21: "33", 0x63700: "32*size", 0x24: "36 (sentients)", 0x40: "64?"}

exe, corpus = sys.argv[1], sys.argv[2]
pe = pefile.PE(exe)
text = next(s for s in pe.sections if s.Name.rstrip(b"\0") == b".text")
base = pe.OPTIONAL_HEADER.ImageBase + text.VirtualAddress
code = text.get_data()

heads = []
with open(corpus, encoding="utf-8", errors="replace") as f:
    for line in f:
        if line.startswith("// ===== "):
            m = re.match(r"// ===== (\S+) @ ([0-9a-f]+)", line)
            heads.append((int(m.group(2), 16), m.group(1)))
heads.sort()
starts = [h[0] for h in heads]


def func(a):
    i = bisect.bisect_right(starts, a) - 1
    return heads[i] if i >= 0 else (0, "?")


md = Cs(CS_ARCH_X86, CS_MODE_32)
md.detail = True
md.skipdata = True
uses = defaultdict(list)     # function -> instructions using level.actors / actor size
consts = defaultdict(list)   # function -> instructions with count-like immediates
for ins in md.disasm(code, base):
    if ins.id == 0:
        continue
    try:
        ops = ins.operands
    except Exception:
        continue
    f = func(ins.address)
    line = "%08X  %s %s" % (ins.address, ins.mnemonic, ins.op_str)
    for op in ops:
        if op.type == X86_OP_MEM and op.mem.disp == LEVEL_ACTORS:
            uses[f].append(line + "   ; level.actors")
        elif op.type == X86_OP_IMM and op.imm in (ACTOR_SIZE, ACTOR_SIZE * 32, LEVEL_ACTORS):
            uses[f].append(line + "   ; actor size / array")
        elif op.type == X86_OP_IMM and op.imm in COUNT_CONSTS and ins.mnemonic in ("cmp", "mov", "push", "lea", "sub", "add", "imul"):
            consts[f].append(line + "   ; " + COUNT_CONSTS[op.imm])

print("%d functions use level.actors or the actor size" % len(uses))
for f in sorted(uses):
    print("\n== %s @ %08X" % (f[1], f[0]))
    for l in uses[f][:8]:
        print("   ", l)
    for l in consts.get(f, [])[:10]:
        print("  #", l)
