"""Find and classify every instruction operand that points into MAX_CLIENTS-sized static arrays.

Arrays that are adjacent in memory are relocated as a *group* keeping their order, so an address
that is both "end of array A" and "start of array B" maps consistently.

For each operand value v in [group_start, group_end]:
  elem   - v < group_end: relocate piecewise (array i: new_base_i + (v - old_base_i))
  end    - v == group_end as an immediate: loop bound, becomes new group end
  field  - v == group_end as an absolute memory operand: next field of the struct, left alone
  ?      - anything else at group_end (needs review)

Every `cmp` against an immediate inside a group is also listed for manual review, because another
array's loop bound can land inside our range by coincidence. Sites listed in SKIP are excluded
after review.

Writes re/out/reloc_report.txt and, with --emit, t4m/t4m/ZX_RelocTable.h.
usage: python gen_reloc.py <exe> [--emit]
"""
import collections
import os
import struct
import sys

import capstone
from capstone import x86

HERE = os.path.dirname(os.path.abspath(__file__))
RE_DIR = os.path.dirname(HERE)
ROOT = os.path.dirname(RE_DIR)

SVS = 0x23D5C80

# group -> ordered list of (array name, old base, stride per client slot). Old count is 4 for all.
GROUPS = {
    "clients": [
        ("svs_clients", SVS + 0x171410, 0x58D30),
    ],
    "snapshots": [
        ("svs_nextSnapshotEntities", SVS + 0x2D48DC, 4),
        ("svs_nextSnapshotClients", SVS + 0x2D48EC, 4),
        ("svs_nextSnapshotActors", SVS + 0x2D48FC, 4),
        ("svs_snapshotEntities", SVS + 0x2D490C, 0x16F800),
        ("svs_snapshotClients", SVS + 0x89290C, 0x2500),
        ("svs_snapshotActors", SVS + 0x89BD0C, 0xF000),
    ],
    "animcmds": [
        ("svs_nextSnapshotAnimCmds", SVS + 0x917168, 4),
        ("svs_snapshotAnimCmds", SVS + 0x917178, 0xB0000),
    ],
    "deaths_score": [
        ("svs_playerDeaths", SVS + 0xBD780C, 4),
        ("svs_playerScore", SVS + 0xBD781C, 4),
    ],
}
OLD_COUNT = 4

# Reviewed false positives: instruction addresses whose operand only coincidentally falls in a group.
SKIP = {
    0x0062E656: "challenge table loop bound in SV_DirectConnect (0x2CECDFC), not animCmds",
}

# Per-client snapshot buffers are only ever referenced at their exact slot base addresses (through
# svsHeader pointers); other values in their range are collision-mask constants such as 0x280E833.
BASES_ONLY = {"svs_snapshotEntities", "svs_snapshotClients", "svs_snapshotActors", "svs_snapshotAnimCmds"}


def load(path):
    data = open(path, "rb").read()
    pe = struct.unpack_from("<I", data, 0x3C)[0]
    nsec = struct.unpack_from("<H", data, pe + 6)[0]
    off = pe + 24 + struct.unpack_from("<H", data, pe + 20)[0]
    secs = []
    for i in range(nsec):
        vsz, va, rsz, raw = struct.unpack_from("<IIII", data, off + 8)
        secs.append((0x400000 + va, raw, rsz))
        off += 40
    return data, secs


def group_bounds(arrays):
    start = arrays[0][1]
    last = arrays[-1]
    end = last[1] + last[2] * OLD_COUNT
    # sanity: consecutive arrays must be contiguous
    for (n1, b1, s1), (n2, b2, s2) in zip(arrays, arrays[1:]):
        assert b1 + s1 * OLD_COUNT == b2, "%s does not end where %s begins" % (n1, n2)
    return start, end


def array_of(arrays, v):
    """Index of the array containing v (v < group end)."""
    for i, (name, base, stride) in enumerate(arrays):
        if base <= v < base + stride * OLD_COUNT:
            return i
    raise ValueError


def main():
    data, secs = load(sys.argv[1])
    va, raw, rsz = secs[0]
    md = capstone.Cs(capstone.CS_ARCH_X86, capstone.CS_MODE_32)
    md.detail = True
    md.skipdata = True

    bounds = {g: group_bounds(a) for g, a in GROUPS.items()}
    hits = collections.defaultdict(list)  # group -> [(addr, pos, value, kind, arrayIdx, text, is_cmp_imm)]
    insns = [i for i in md.disasm(data[raw:raw + rsz], va) if i.id != 0]
    for idx, ins in enumerate(insns):
        # loop bound just past a group's end: cmp reg, end + fieldOffset, in a loop stepping by the
        # group's last stride (pointer to a field of every slot)
        if ins.mnemonic == "cmp" and ins.operands[-1].type == x86.X86_OP_IMM:
            v = ins.operands[-1].imm & 0xFFFFFFFF
            claimed = False
            for g, (start, end) in bounds.items():
                stride = GROUPS[g][-1][2]
                if end < v < end + stride and stride >= 0x100:
                    steps = [p for p in insns[max(0, idx - 8):idx]
                             if p.mnemonic in ("add", "lea") and ("0x%x" % stride) in p.op_str]
                    if steps:
                        pos = bytes(ins.bytes).find(struct.pack("<I", v))
                        hits[g].append((ins.address, pos, v, "endfield", len(GROUPS[g]) - 1,
                                        "%s %s" % (ins.mnemonic, ins.op_str), True))
                        claimed = True
            if claimed:
                continue
        for op in ins.operands:
            if op.type == x86.X86_OP_IMM:
                v, src = op.imm & 0xFFFFFFFF, "imm"
            elif op.type == x86.X86_OP_MEM:
                v, src = op.mem.disp & 0xFFFFFFFF, ("mem" if (op.mem.base or op.mem.index) else "abs")
            else:
                continue
            for g, (start, end) in bounds.items():
                if not (start <= v <= end):
                    continue
                if v < end:
                    kind, ai = "elem", array_of(GROUPS[g], v)
                    name, base, stride = GROUPS[g][ai]
                    if name in BASES_ONLY and (v - base) % stride:
                        continue
                elif src == "imm":
                    kind, ai = "end", len(GROUPS[g]) - 1
                elif src == "abs":
                    kind, ai = "field", -1
                else:
                    kind, ai = "?", -1
                pos = bytes(ins.bytes).find(struct.pack("<I", v))
                is_cmp_imm = ins.mnemonic == "cmp" and src == "imm"
                hits[g].append((ins.address, pos, v, kind, ai, "%s %s" % (ins.mnemonic, ins.op_str), is_cmp_imm))

    lines = []
    for g, arrays in GROUPS.items():
        start, end = bounds[g]
        h = hits.get(g, [])
        c = collections.Counter(x[3] for x in h)
        lines.append("== group %s %08X..%08X: %d refs %s" % (g, start, end, len(h), dict(c)))
        for addr, pos, v, kind, ai, text, is_cmp_imm in h:
            notes = []
            if pos < 0:
                notes.append("operand bytes not found")
            if is_cmp_imm and kind == "elem":
                notes.append("REVIEW cmp-imm inside group")
            if addr in SKIP:
                notes.append("SKIP: " + SKIP[addr])
            if kind != "elem" or notes:
                lines.append("   %08X %-5s %-10s %s%s" % (addr, kind, GROUPS[g][ai][0] if ai >= 0 else "-", text,
                                                      ("  <-- " + "; ".join(notes)) if notes else ""))
    out = os.path.join(RE_DIR, "out", "reloc_report.txt")
    open(out, "w").write("\n".join(lines) + "\n")
    print("\n".join(l for l in lines if l.startswith("==") or "REVIEW" in l or "?" in l.split()[1:2]))
    print("wrote", out)

    if "--emit" in sys.argv:
        emit(hits)


def emit(hits):
    arrays = [(g, a) for g, arrs in GROUPS.items() for a in arrs]
    index = {a[0]: i for i, (g, a) in enumerate(arrays)}
    rows = []
    for g, h in hits.items():
        for addr, pos, v, kind, ai, text, _ in h:
            if kind not in ("elem", "end") or pos < 0 or addr in SKIP:
                continue
            name, base, stride = GROUPS[g][ai]
            rows.append("\t{ 0x%08X, %d, RA_%s, %s, 0x%X }, // %s" % (
                addr, pos, name, "RELOC_END" if kind == "end" else "RELOC_ELEM", v - base, text))
    hdr = os.path.join(ROOT, "t4m", "t4m", "ZX_RelocTable.h")
    with open(hdr, "w") as f:
        f.write("// Generated by re/scripts/gen_reloc.py - do not edit by hand.\n#pragma once\n\n")
        f.write("enum ZX_RelocArray\n{\n" + "".join("\tRA_%s,\n" % a[0] for g, a in arrays) + "\tRA_COUNT\n};\n\n")
        f.write("struct ZX_RelocArrayDef { const char* name; const char* group; unsigned int base; unsigned int stride; };\n")
        f.write("static const ZX_RelocArrayDef zx_relocArrays[RA_COUNT] =\n{\n")
        for g, (name, base, stride) in arrays:
            f.write('\t{ "%s", "%s", 0x%08X, 0x%X },\n' % (name, g, base, stride))
        f.write("};\n\nenum ZX_RelocKind { RELOC_ELEM, RELOC_END };\n")
        f.write("struct ZX_RelocSite { unsigned int insn; int operandPos; ZX_RelocArray array; ZX_RelocKind kind; unsigned int oldOffset; };\n")
        f.write("static const ZX_RelocSite zx_relocSites[] =\n{\n" + "\n".join(rows) + "\n};\n")
    print("emitted", len(rows), "sites to", hdr)


if __name__ == "__main__":
    main()
