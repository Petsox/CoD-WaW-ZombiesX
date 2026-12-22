"""Lists, per function, the instructions that use any of the given values as an immediate or a
displacement. A function is shown only if it uses at least --min different values.
usage: py -3.13 -I re\\scripts\\imm_scan.py re\\bin\\CoDWaW_sp.exe re\\out\\decomp\\sp_all.c [--min 2] [--range lo-hi] v1 v2 ...
(values hex; --range limits the function addresses)"""
import bisect
import re
import sys
from collections import defaultdict

import pefile
from capstone import Cs, CS_ARCH_X86, CS_MODE_32
from capstone.x86 import X86_OP_IMM, X86_OP_MEM

args = sys.argv[1:]
exe, corpus = args[0], args[1]
rest = args[2:]
min_values, lo, hi = 1, 0, 0xFFFFFFFF
if "--min" in rest:
    i = rest.index("--min")
    min_values = int(rest[i + 1])
    del rest[i:i + 2]
if "--range" in rest:
    i = rest.index("--range")
    a, b = rest[i + 1].split("-")
    lo, hi = int(a, 16), int(b, 16)
    del rest[i:i + 2]
values = {int(v, 16) for v in rest}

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
hits = defaultdict(list)
for ins in md.disasm(code, base):
    if ins.id == 0 or not (lo <= ins.address < hi):
        continue
    try:
        ops = ins.operands
    except Exception:
        continue
    for op in ops:
        v = op.imm & 0xFFFFFFFF if op.type == X86_OP_IMM else (op.mem.disp & 0xFFFFFFFF if op.type == X86_OP_MEM else None)
        if v in values:
            hits[func(ins.address)].append((v, "%08X  %s %s" % (ins.address, ins.mnemonic, ins.op_str)))
            break

for f in sorted(hits):
    used = {v for v, _ in hits[f]}
    if len(used) < min_values:
        continue
    print("== %s @ %08X  (%s)" % (f[1], f[0], ", ".join("%X" % v for v in sorted(used))))
    for _, l in hits[f][:14]:
        print("   ", l)
