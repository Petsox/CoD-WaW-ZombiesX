"""Cross-check the generated relocation sites against Ghidra's reference database.

For every address range given, list instructions that Ghidra says reference the range but that are
not in t4m/t4m/ZX_RelocTable.h (i.e. sites the linear-sweep generator may have missed).

usage: python crosscheck_refs.py name:start:size [name:start:size ...]
"""
import os
import re
import sys

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
from gh import program, addr, RE_DIR

ROOT = os.path.dirname(RE_DIR)


def main():
    table = open(os.path.join(ROOT, "t4m", "t4m", "ZX_RelocTable.h")).read()
    known = {int(m.group(1), 16) for m in re.finditer(r"\{ 0x([0-9A-F]{8}), \d+, RT_", table)}
    with program() as (flat, prog):
        from ghidra.program.model.address import AddressSet

        rm = prog.getReferenceManager()
        listing = prog.getListing()
        fm = prog.getFunctionManager()
        for spec in sys.argv[1:]:
            name, start, size = spec.split(":")
            start, size = int(start, 16), int(size, 16)
            aset = AddressSet(addr(prog, start), addr(prog, start + size - 1))
            missing = {}
            total = 0
            it = rm.getReferenceDestinationIterator(aset, True)
            while it.hasNext():
                dst = it.next()
                for r in rm.getReferencesTo(dst):
                    src = r.getFromAddress().getOffset()
                    ins = listing.getInstructionAt(r.getFromAddress())
                    if ins is None:
                        continue
                    total += 1
                    raw = bytes(b & 0xFF for b in ins.getBytes())
                    has_addr = any(start <= int.from_bytes(raw[i:i + 4], "little") <= start + size
                                   for i in range(len(raw) - 3))
                    if src not in known and has_addr:
                        fn = fm.getFunctionContaining(r.getFromAddress())
                        missing[src] = "%s  (%s) -> +%X" % (ins, fn.getName() if fn else "?", dst.getOffset() - start)
            print("== %s: %d Ghidra refs, %d instructions with an embedded address not in table" % (name, total, len(missing)))
            for a in sorted(missing):
                print("   %08X %s" % (a, missing[a]))


if __name__ == "__main__":
    main()
