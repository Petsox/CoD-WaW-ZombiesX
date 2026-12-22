"""Lists instructions whose imm/disp falls in [lo, hi) (hex), with the function name.
usage: py -3.13 -I re\\scripts\\range_refs.py re\\bin\\CoDWaW_sp.exe re\\out\\decomp\\sp_all.c lo hi [max]"""
import bisect
import re
import sys

import pefile
from capstone import Cs, CS_ARCH_X86, CS_MODE_32
from capstone.x86 import X86_OP_IMM, X86_OP_MEM

exe, corpus, lo, hi = sys.argv[1], sys.argv[2], int(sys.argv[3], 16), int(sys.argv[4], 16)
limit = int(sys.argv[5]) if len(sys.argv) > 5 else 200
pe = pefile.PE(exe)
text = next(s for s in pe.sections if s.Name.rstrip(b"\0") == b".text")
base = pe.OPTIONAL_HEADER.ImageBase + text.VirtualAddress
heads = []
for line in open(corpus, encoding="utf-8", errors="replace"):
    if line.startswith("// ===== "):
        m = re.match(r"// ===== (\S+) @ ([0-9a-f]+)", line)
        heads.append((int(m.group(2), 16), m.group(1)))
heads.sort()
starts = [h[0] for h in heads]
md = Cs(CS_ARCH_X86, CS_MODE_32)
md.detail = True
md.skipdata = True
n = 0
for ins in md.disasm(text.get_data(), base):
    if ins.id == 0:
        continue
    try:
        ops = ins.operands
    except Exception:
        continue
    for op in ops:
        v = op.imm & 0xFFFFFFFF if op.type == X86_OP_IMM else (op.mem.disp & 0xFFFFFFFF if op.type == X86_OP_MEM else None)
        if v is not None and lo <= v < hi:
            f = heads[bisect.bisect_right(starts, ins.address) - 1][1]
            print("%08X  %-34s %-22s +%X" % (ins.address, "%s %s" % (ins.mnemonic, ins.op_str), f, v - lo))
            n += 1
            break
    if n >= limit:
        break
