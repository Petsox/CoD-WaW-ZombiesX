"""Shows every `cmp reg, 0x20` / `cmp reg, 0x63700` / `mov reg, 0x20` in the functions that use
level.actors, with the instructions before it, to decide which ones are actor loop bounds.
usage: py -3.13 -I re\\scripts\\actor_bounds.py re\\bin\\CoDWaW_sp.exe re\\out\\actor_inventory.txt"""
import re
import sys

import pefile
from capstone import Cs, CS_ARCH_X86, CS_MODE_32

pe = pefile.PE(sys.argv[1])
ib = pe.OPTIONAL_HEADER.ImageBase
funcs = [int(m.group(1), 16) for m in re.finditer(r"^== \S+ @ ([0-9A-F]+)", open(sys.argv[2]).read(), re.M)]
md = Cs(CS_ARCH_X86, CS_MODE_32)
for f in funcs:
    if f >= 0x7E0000:
        continue  # CRT init/exit of the static array
    insns = []
    for ins in md.disasm(pe.get_data(f - ib, 0x2000), f):
        insns.append(ins)
        if ins.mnemonic == "int3" and len(insns) > 3 and insns[-2].mnemonic in ("ret", "int3", "jmp"):
            break
    for i, ins in enumerate(insns):
        s = ins.op_str
        if (ins.mnemonic == "cmp" and re.search(r", (0x20|0x63700)$", s)) or (ins.mnemonic == "mov" and s.endswith(", 0x20") and "esp" not in s):
            ctx = " | ".join("%s %s" % (p.mnemonic, p.op_str) for p in insns[max(0, i - 4):i])
            print("%08X  %-28s <- %s" % (ins.address, "%s %s" % (ins.mnemonic, s), ctx))
