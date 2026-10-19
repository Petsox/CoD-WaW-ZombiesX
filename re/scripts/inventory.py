"""Inventory of code that touches MAX_CLIENTS(=4)-sized data in the SP exe.

For each region, lists every referencing instruction, grouped by function.
Writes re/out/inventory.md.
"""
import collections
import os
import sys

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
from gh import program, addr, RE_DIR

SVS = 0x23D5C80
# name: (start, size) -- sizes are for the current 4-slot layout
REGIONS = {
    "g_clients[4] (game)": (0x18ED068, 4 * 0x2348),
    "level.maxclients": (0x18F5D88 + 0x1038, 4),
    "level.num_entities": (0x18F5D88 + 0xC, 4),
    "sv game data (num_entities/stride/clients)": (0x23D4AD8, 0x28),
    "svs.clients[4]": (SVS + 0x171410, 4 * 0x58D30),
    "svs.numSnapshot/next*[4]": (SVS + 0x2D48D4, 0x38),
    "svs.snapshotClients[4][64]": (SVS + 0x89290C, 0x9400),
    "svs.snapshotActors[4][512]": (SVS + 0x89BD0C, 0x3C000),
    "svs.snapshotAnimCmds[4]": (SVS + 0x917168, 0x2C0010),
    "svs.field_BD77E0/playerDeaths/playerScore[4]": (SVS + 0xBD77E0, 0x4C),
    "svsHeader snapshot ptrs[4]": (0x300DC40, 0x20),
}


def main():
    lines = ["# MAX_CLIENTS inventory (CoDWaW_sp.exe)\n"]
    with program() as (flat, prog):
        from ghidra.program.model.address import AddressSet

        rm = prog.getReferenceManager()
        fm = prog.getFunctionManager()
        listing = prog.getListing()
        total = 0
        for name, (start, size) in REGIONS.items():
            aset = AddressSet(addr(prog, start), addr(prog, start + size - 1))
            byfn = collections.defaultdict(list)
            it = rm.getReferenceDestinationIterator(aset, True)
            while it.hasNext():
                dst = it.next()
                for r in rm.getReferencesTo(dst):
                    src = r.getFromAddress()
                    fn = fm.getFunctionContaining(src)
                    ins = listing.getInstructionAt(src)
                    byfn[fn.getName() if fn else "?"].append(
                        (src.getOffset(), dst.getOffset() - start, str(ins) if ins else "", str(r.getReferenceType()))
                    )
            n = sum(len(v) for v in byfn.values())
            total += n
            lines.append("\n## %s  @ %08X (+0x%X): %d refs in %d functions\n" % (name, start, size, n, len(byfn)))
            for fname, refs in sorted(byfn.items(), key=lambda kv: -len(kv[1])):
                lines.append("- **%s** (%d)" % (fname, len(refs)))
                for src, off, ins, rt in sorted(refs)[:12]:
                    lines.append("    - `%08X` +0x%X %s `%s`" % (src, off, rt, ins))
        lines.insert(1, "\nTotal refs: %d\n" % total)
    out = os.path.join(RE_DIR, "out", "inventory.md")
    with open(out, "w", encoding="utf-8") as f:
        f.write("\n".join(lines) + "\n")
    print("wrote", out, "total", total)


if __name__ == "__main__":
    main()
