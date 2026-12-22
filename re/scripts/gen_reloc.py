"""Generate the relocation table that lets the SP exe hold N (runtime capacity) players instead of 4.

Two transformations:

T1  group relocation - standalone [4] arrays (and arrays that are adjacent in memory, kept in their
    order as a group) are moved to new N-slot arrays. Operands pointing into the old group are
    patched to the matching place in the new group.

T2  struct grow - a struct instance that embeds a [4] array is moved to a bigger allocation where the
    array has N slots in place and every field after it is shifted by delta = (N-4)*stride.
    Operands into the static instance are patched (new base + remapped offset), and pointer-relative
    displacements that address fields after the array are shifted by delta.

Classification of an operand value v for a group/instance:
  elem      inside the region: relocate
  end       == region end as an immediate, accepted per the group's end policy: loop bound
  endfield  just past a group's end in a `cmp` inside a loop stepping by the group's stride
            (pointer to a field of every slot): end + field offset
  (others)  next field of an enclosing struct / unrelated: left alone

Every reviewed false positive goes in SKIP. Output: re/out/reloc_report.txt, and with --emit
t4m/t4m/ZX_RelocTable.h.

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

OLD_COUNT = 4
SVS = 0x23D5C80

# ---------------------------------------------------------------------------------------------
# T1 groups: ordered (array name, old base, stride); options:
#   end:        "imm" - any immediate equal to the group end is a loop bound
#               "loop" - only an immediate near an add/lea/sub of the last stride
#   bases_only: arrays only ever referenced at exact slot bases (other values are coincidences)
#   only_in:    restrict to instructions inside these [start, end) ranges
#   endfield:   accept `cmp reg, end + fieldOffset` loop bounds
#   count:      old element count (default 4); the new count is count + (capacity - 4)
#   growth:     "players" (default): count + (players - 4); "actors": per-actor arrays (32 in the stock
#               exe) get the fixed maximum of actor slots; "sentients": count + (players - 4) + (actors - 32)
#   end "none": the value just past the array is something else (never a loop bound)
T1_GROUPS = {
    "clients": dict(arrays=[("svs_clients", SVS + 0x171410, 0x58D30)], end="imm", endfield=True),
    "snapshots": dict(arrays=[
        ("svs_nextSnapshotEntities", SVS + 0x2D48DC, 4),
        ("svs_nextSnapshotClients", SVS + 0x2D48EC, 4),
        ("svs_nextSnapshotActors", SVS + 0x2D48FC, 4),
        ("svs_snapshotEntities", SVS + 0x2D490C, 0x16F800),
        ("svs_snapshotClients", SVS + 0x89290C, 0x2500),
        ("svs_snapshotActors", SVS + 0x89BD0C, 0xF000),
    ], end="imm", bases_only={"svs_snapshotEntities", "svs_snapshotClients", "svs_snapshotActors"}),
    "animcmds": dict(arrays=[
        ("svs_nextSnapshotAnimCmds", SVS + 0x917168, 4),
        ("svs_snapshotAnimCmds", SVS + 0x917178, 0xB0000),
    ], end="imm", bases_only={"svs_snapshotAnimCmds"}),
    "deaths_score": dict(arrays=[
        ("svs_playerDeaths", SVS + 0xBD780C, 4),
        ("svs_playerScore", SVS + 0xBD781C, 4),
    ], end="loop"),
    # svsHeader (0x300DC00) per-client arrays; slots 4..N-1 are filled by a post-hook on its init.
    "hdr_snap": dict(arrays=[
        ("hdr_nextSnapshotEntities", 0x300DC20, 4),
        ("hdr_snapshotEntities", 0x300DC30, 4),
        ("hdr_snapshotClients", 0x300DC40, 4),
        ("hdr_snapshotActors", 0x300DC50, 4),
    ], end="loop"),
    "hdr_anim": dict(arrays=[("hdr_snapshotAnimCmds", 0x300DC88, 4)], end="loop"),
    # per-client C++ objects (0x808 each, a member object with a vtable at +0x154) used by player
    # movement / collision; constructed by 0x7E8A10, destroyed by 0x7EA4C0, reset in G_ShutdownGame.
    # level.actors (0x46E7DF8) starts 8 bytes after the array, so its end is only a loop bound.
    "pm_ctx": dict(arrays=[("g_pmCtx", 0x46E5DD0, 0x808)], end="loop"),
    # per-client "weapons used" bitmask (4 dwords = 128 weapons per client), indexed by ps.clientNum.
    # A per-weapon float table starts right at its end (0x8F6DB8), so the end is only a loop bound.
    # The two memset(.., 0x40) clears are redirected in ZX_Reloc.cpp; the save/load of 0x40 bytes
    # (0x511BBC, 0x513325) keeps the first 4 clients only.
    "weapon_bits": dict(arrays=[("g_weaponsUsedBits", 0x8F6D78, 0x10)], end="loop"),
    # sentients are shared by players and AI: 4 players + 32 actors. Grows with the capacity so every
    # player keeps a slot next to 32 AI (Sentient_Alloc 0x566030 takes the first free one).
    # Sentients are referenced by 1-based handles; the compiler folds that into the biased base
    # sentients - 0x88 (0x18E7338), used with a register (handles1). Plain absolute addresses just
    # below the table are other globals.
    "sentients": dict(arrays=[("g_sentients", 0x18E73C0, 0x88)], end="loop", count=36, handles1=True,
                      growth="sentients"),
    # per-sentient entity handle list heads (u16), right before the handle pool (0x1734240): a sentient
    # past 36 wrote its list head into the pool. Cleared by G_InitGame (memset 0x48 at 0x502073,
    # redirected in ZX_Actors.cpp).
    "sentient_heads": dict(arrays=[("g_sentientHandleHeads", 0x1734200, 2)], end="none", count=36,
                           growth="sentients"),
    # per-actor XAnim tree pointers (level.actors index); allocated / freed by G_InitGame helpers
    # 0x501990 / 0x501A90 with loops to 0x80 (patched in ZX_Actors.cpp). The corpse table follows.
    "actor_trees": dict(arrays=[("g_actorAnimTrees", 0x190B5C4, 4)], end="none", count=32, growth="actors"),
    # per-actor { entnum (0x3FF = none), value } pairs; the end is the start of a float table, and the
    # stride-0x2C table before it ends here (its loop bounds are in SKIP)
    "actor_pairs": dict(arrays=[("g_actorPairs", 0x1732100, 8)], end="none", endfield=True, count=32,
                        growth="actors"),
    # g_clients sits right before `level`, so only G_InitGame's own references are touched.
    "g_clients": dict(arrays=[("g_clients", 0x18ED068, 0x2348)], end="loop",
                      only_in=[(0x502020, 0x502900)]),
    # cgame overhead names (one local client in use, index localClient * 4 + clientNum):
    # a per-client time, the per-client name fade state (16 bytes) and the name cache (0x68 each,
    # 4 entries; 0x928800 is other data). Clients 4+ wrote into the next table (garbled names). The clears
    # (memset 0x40 / 0x1A0 at 0x66464A / 0x66465D) are redirected in ZX_Reloc.cpp.
    "ovh_time": dict(arrays=[("cg_overheadTime", 0x928610, 4)], end="loop"),
    "ovh_fade": dict(arrays=[("cg_overheadFade", 0x928620, 0x10)], end="loop"),
    "ovh_names": dict(arrays=[("cg_overheadNames", 0x928660, 0x68)], end="loop"),
}

CG = 0x34732B8   # cgArray (cg_s, a single local client)

# T3 anchored extraction: a [4] array embedded in a parent struct is moved to new memory located at
# the same distance D from every parent instance, so the parent layout stays untouched (neighbouring
# arrays, biased bases) and pointer-relative accesses only need disp + D.
#   instances:   absolute address of the array start in every static parent instance
#   rel_off:     offset of the array inside the parent (for pointer-relative accesses)
#   rel_exclude: functions whose matching displacements belong to other structures
#   count:       old element count (default 4)
#   rel_indexed: only pointer-relative accesses with an index register count (others are other fields)
#   rel_extra:   additional pointer-relative sites (e.g. a loop's base pointer `lea edi, [ebx + off]`
#                or an immediate `add edi, off`)
ACTORS = 0x46E7DF8   # level.actors: 32 x actor_s (0x31B8)
#   growth:      as for T1 groups
T3_ARRAYS = {
    "bgs_clientInfo": dict(stride=0x594, rel_off=0x87A28,
                           instances=[0x1855830 + 0x87A28, CG + 0xBD168 + 0x87A28],
                           rel_exclude={0x42A2D0, 0x6DEC70, 0x738750},
                           # cg-relative accesses: `lea r, [idx*0x594 + cgArray]` then [r + 0x144B90 + field]
                           # (cg.bgs is at cg+0xBD168); the anchor delta is the same, so they relocate like REL
                           rel_alt=0xBD168 + 0x87A28,
                           rel_alt_sites={0x403B36, 0x403B3E, 0x403B45, 0x43C1E9, 0x4423C4, 0x4423CA, 0x4423FA,
                                          0x442404, 0x44615A, 0x452613, 0x454D6F, 0x45840D, 0x458489}),
    "snap_parseClients": dict(stride=0x94, rel_off=0x544CC,
                              rel_extra={0x67360B},  # add edi, 0x5450C (CG_UpdateClientInfos source pointer)
                              instances=[CG + 0x2C + 0x544CC, CG + 0x2C + 0x55620 + 0x544CC]),
    "cg_scores": dict(stride=0x34, rel_off=0xB8150, instances=[CG + 0xB8150]),
    # every actor keeps per-sentient data (36 x 0x28 at +0x1A88), indexed by sentient number
    # bgs.actorInfo[32] follows clientInfo[4] in both bgs instances (game, cgame); indexed by the
    # actor number (entityState lerp.u.actor.index.actorNum)
    "bgs_actorInfo": dict(stride=0x458, rel_off=0x89078, count=32, growth="actors", rel_indexed=True,
                          instances=[0x1855830 + 0x89078, CG + 0xBD168 + 0x89078],
                          rel_alt=0xBD168 + 0x89078, rel_alt_sites={0x403B77, 0x42A492},
                          # sentient handle base 0x18E7338 lies in the game instance's last entry
                          abs_skip_range=(0x18E7338, 0x18E73A8),
                          rel_exclude={0x73D520}),  # renderer, other structure
    # cgame snapshot actors[32], the last member of snapshot_t (two snapshots in cg)
    "snap_actors": dict(stride=0x78, rel_off=0x5471C, count=32, growth="actors",
                        instances=[CG + 0x2C + 0x5471C, CG + 0x2C + 0x55620 + 0x5471C],
                        skip={0x665864},
                        # other structures share the displacement range (client_s fields on the server)
                        rel_only_funcs={0x63A490, 0x673030, 0x673380},
                        rel_extra={0x673903}),  # add ecx, 0x54724 (CG_SetNextSnap actor loop pointer)  # mov ecx, 0x351de9c; sub ecx, esi: pointer-difference trick for cg fields
    # every actor also keeps a short per sentient at its end (+0x3170, 36 x 2 = up to 0x31B8); a
    # sentient past 36 wrote into the next actor. Instances set at run time like actor_sentientInfo.
    "actor_sentientShorts": dict(stride=2, rel_off=0x3170, count=36, rel_indexed=True, growth="sentients",
                                 rel_only_funcs={0x4DEF20},
                                 instances=[ACTORS + k * 0x31B8 + 0x3170 for k in range(32)]),
    # instances are the actors of the new level.actors array (set at run time by ZX_Actors.cpp)
    "actor_sentientInfo": dict(stride=0x28, rel_off=0x1A88, count=36, rel_indexed=True, growth="sentients",
                               rel_extra={0x4DEC98},
                               # same displacement range, other structures (stack buffer, renderer)
                               rel_exclude={0x594CA0, 0x5E9BC0, 0x716CC0, 0x7580B0, 0x758280},
                               instances=[ACTORS + k * 0x31B8 + 0x1A88 for k in range(32)]),
}

SKIP = {
    0x0062E656: "challenge table loop bound in SV_DirectConnect (0x2CECDFC), not animCmds",
    # loop bounds of the stride-0x2C table that ends at 0x1732100 (g_actorPairs)
    0x004C156C: "0x2C table end", 0x004C1660: "0x2C table end", 0x004C16AD: "0x2C table end",
    0x004C1746: "0x2C table end", 0x004C18E5: "0x2C table end",
}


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


def operands(ins):
    """(value, source) for every imm/disp operand: source is imm, abs (no regs) or rel (base/index)."""
    for op in ins.operands:
        if op.type == x86.X86_OP_IMM:
            yield op.imm & 0xFFFFFFFF, "imm"
        elif op.type == x86.X86_OP_MEM:
            yield op.mem.disp & 0xFFFFFFFF, ("rel" if (op.mem.base or op.mem.index) else "abs")


def steps_by(insns, idx, stride, back=10):
    # capstone prints immediates below 10 in decimal
    toks = ("0x%x" % stride,) if stride >= 10 else (", %d" % stride, "+ %d]" % stride)
    return any(p.mnemonic in ("add", "lea", "sub", "imul") and any(t in p.op_str for t in toks)
               for p in insns[max(0, idx - back):idx + 3])


FUNCS = []


def load_funcs():
    corpus = os.path.join(RE_DIR, "out", "decomp", "sp_all.c")
    import re as _re
    with open(corpus, encoding="utf-8") as f:
        for line in f:
            if line.startswith("// ===== "):
                FUNCS.append(int(_re.match(r"// ===== \S+ @ ([0-9a-f]+)", line).group(1), 16))


def main():
    load_funcs()
    data, secs = load(sys.argv[1])
    va, raw, rsz = secs[0]
    md = capstone.Cs(capstone.CS_ARCH_X86, capstone.CS_MODE_32)
    md.detail = True
    md.skipdata = True
    insns = [i for i in md.disasm(data[raw:raw + rsz], va) if i.id != 0]

    sites = []   # (insn, pos, value, target, kind, offset, text)
    report = collections.defaultdict(list)

    # ---- T1
    for g, spec in T1_GROUPS.items():
        arrays = spec["arrays"]
        cnt = spec.get("count", OLD_COUNT)
        for (n1, b1, s1), (n2, b2, s2) in zip(arrays, arrays[1:]):
            assert b1 + s1 * cnt == b2, "%s does not end where %s begins" % (n1, n2)
        start = arrays[0][1]
        last = arrays[-1]
        end = last[1] + last[2] * cnt
        for idx, ins in enumerate(insns):
            if "only_in" in spec and not any(a <= ins.address < b for a, b in spec["only_in"]):
                continue
            if ins.address in SKIP:
                continue
            text = "%s %s" % (ins.mnemonic, ins.op_str)
            for v, src in operands(ins):
                pos = bytes(ins.bytes).find(struct.pack("<I", v))
                # (a cmp against such a value is the loop end of the array before the table)
                if (spec.get("handles1") and start - arrays[0][2] <= v < start and src != "abs"
                        and ins.mnemonic != "cmp"):
                    # biased base of a 1-based handle: element -1 (+ field)
                    name, base, stride = arrays[0]
                    sites.append((ins.address, pos, v, name, "ELEM", (v - base) & 0xFFFFFFFF, text))
                    report[g].append((ins.address, "handle", name, text))
                    continue
                if start <= v < end:
                    for name, base, stride in arrays:
                        if base <= v < base + stride * cnt:
                            break
                    if name in spec.get("bases_only", ()) and (v - base) % stride:
                        continue
                    sites.append((ins.address, pos, v, name, "ELEM", v - base, text))
                    report[g].append((ins.address, "elem", name, text))
                elif v == end and src == "imm" and spec["end"] != "none":
                    if spec["end"] == "imm" or steps_by(insns, idx, last[2]):
                        sites.append((ins.address, pos, v, last[0], "END", 0, text))
                        report[g].append((ins.address, "end", last[0], text))
                elif (spec.get("endfield") and src == "imm" and ins.mnemonic == "cmp"
                      and end < v < end + last[2] and steps_by(insns, idx, last[2])):
                    sites.append((ins.address, pos, v, last[0], "END", v - end, text))
                    report[g].append((ins.address, "endfield", last[0], text))

    # ---- T3
    import bisect as _b
    fstarts = sorted(FUNCS)
    def func_of(addr):
        i = _b.bisect_right(fstarts, addr) - 1
        return fstarts[i] if i >= 0 else 0
    for aname, spec in T3_ARRAYS.items():
        stride = spec["stride"]
        size = stride * spec.get("count", OLD_COUNT)
        roff = spec["rel_off"]
        for idx, ins in enumerate(insns):
            if ins.address in SKIP or ins.address in spec.get("skip", ()):
                continue
            text = "%s %s" % (ins.mnemonic, ins.op_str)
            for v, src in operands(ins):
                pos = bytes(ins.bytes).find(struct.pack("<I", v))
                lo_hi = spec.get("abs_skip_range")
                if lo_hi and lo_hi[0] <= v < lo_hi[1]:
                    continue
                if src == "imm" and ins.address in spec.get("rel_extra", ()) and roff <= v < roff + size:
                    src = "rel"  # e.g. `add edi, off` turning a parent pointer into an element pointer
                if src in ("imm", "abs") or (src == "rel" and v > 0x1000000):
                    for k, ibase in enumerate(spec["instances"]):
                        if ibase <= v < ibase + size:
                            note = "" if steps_by(insns, idx, stride, back=14) or src == "abs" else "  <-- REVIEW no 0x%x nearby" % stride
                            sites.append((ins.address, pos, v, aname, "ABS", v - ibase + k * 0x1000000, text))
                            report[aname].append((ins.address, "abs%d+%X%s" % (k, v - ibase, note), aname, text))
                        elif (src == "imm" and ibase + size <= v < ibase + size + stride
                              and (ins.mnemonic == "cmp" or v == ibase + size) and steps_by(insns, idx, stride, back=14)):
                            sites.append((ins.address, pos, v, aname, "ABSEND", k * 0x1000000 + (v - ibase - size), text))
                            report[aname].append((ins.address, "absend%d+%X" % (k, v - ibase - size), aname, text))
                elif src == "rel" and ins.address in spec.get("rel_alt_sites", ()):
                    alt = spec["rel_alt"]
                    if alt <= v < alt + size:
                        sites.append((ins.address, pos, v, aname, "REL", v - roff, text))
                        report[aname].append((ins.address, "relalt+%X" % (v - alt), aname, text))
                elif src == "rel":
                    if func_of(ins.address) in spec.get("rel_exclude", ()):
                        continue
                    if "rel_only_funcs" in spec and func_of(ins.address) not in spec["rel_only_funcs"]:
                        continue
                    if spec.get("rel_indexed") and ins.address not in spec.get("rel_extra", ()):
                        if not any(op.type == x86.X86_OP_MEM and op.mem.index and (op.mem.disp & 0xFFFFFFFF) == v
                                   for op in ins.operands):
                            continue
                    if roff <= v < roff + size:
                        sites.append((ins.address, pos, v, aname, "REL", v - roff, text))
                        report[aname].append((ins.address, "rel+%X" % (v - roff), aname, text))
                    elif v == roff + size and steps_by(insns, idx, stride):
                        sites.append((ins.address, pos, v, aname, "RELEND", 0, text))
                        report[aname].append((ins.address, "relend", aname, text))

    # ---- size constants: push 4*stride shortly before a call to memset/memcpy
    MEMFUNCS = {0x7AFF40, 0x7AFFC0}
    sized = {spec["stride"] * spec.get("count", OLD_COUNT): name for name, spec in T3_ARRAYS.items()}
    for idx, ins in enumerate(insns):
        if ins.mnemonic != "push" or ins.operands[0].type != x86.X86_OP_IMM:
            continue
        v = ins.operands[0].imm & 0xFFFFFFFF
        if v not in sized:
            continue
        nxt = insns[idx + 1:idx + 8]
        call = next((n for n in nxt if n.mnemonic == "call"), None)
        if call is None or call.operands[0].type != x86.X86_OP_IMM or (call.operands[0].imm & 0xFFFFFFFF) not in MEMFUNCS:
            continue
        pos = bytes(ins.bytes).find(struct.pack("<I", v))
        sites.append((ins.address, pos, v, sized[v], "SIZE", 0, "%s %s" % (ins.mnemonic, ins.op_str)))
        report[sized[v]].append((ins.address, "size", sized[v], "%s %s" % (ins.mnemonic, ins.op_str)))

    # Adjacent arrays: the end of one (a loop bound, ABSEND) is the start of the next (ABS). The
    # bound belongs to the earlier array.
    strong = {(s[0], s[1]) for s in sites if s[4] == "ABSEND"}
    dropped = [s for s in sites if s[4] == "ABS" and (s[0], s[1]) in strong]
    sites = [s for s in sites if not (s[4] == "ABS" and (s[0], s[1]) in strong)]
    for s_ in dropped:
        report[s_[3]] = [r for r in report[s_[3]] if r[0] != s_[0]]

    lines = []
    for g in list(T1_GROUPS) + list(T3_ARRAYS):
        c = collections.Counter(k.split("+")[0] for _, k, _, _ in report[g])
        lines.append("== %s: %d sites %s" % (g, len(report[g]), dict(c)))
        for a, k, n, t in report[g]:
            if not k.startswith(("elem", "rel+", "abs")) or "REVIEW" in k:
                lines.append("   %08X %-9s %-26s %s" % (a, k, n, t))
    bad = [s for s in sites if s[1] < 0]
    lines.append("operand bytes not found: %d" % len(bad))
    dup = [a for a, c in collections.Counter((s[0], s[1]) for s in sites).items() if c > 1]
    lines.append("duplicate sites: %d %s" % (len(dup), dup[:5]))
    out = os.path.join(RE_DIR, "out", "reloc_report.txt")
    open(out, "w").write("\n".join(lines) + "\n")
    print("\n".join(l for l in lines if not l.startswith("   ")))
    if "--emit" in sys.argv:
        emit(sites)


def emit(sites):
    targets = []
    for g, spec in T1_GROUPS.items():
        for name, base, stride in spec["arrays"]:
            targets.append((name, "T1", g, base, stride, 0, 0, spec.get("count", OLD_COUNT),
                            spec.get("growth", "players")))
    t3_instances = {}
    for aname, spec in T3_ARRAYS.items():
        targets.append((aname, "T3", aname, spec["instances"][0], spec["stride"], spec["rel_off"],
                        len(spec["instances"]), spec.get("count", OLD_COUNT), spec.get("growth", "players")))
        t3_instances[aname] = spec["instances"]
    hdr = os.path.join(ROOT, "t4m", "t4m", "ZX_RelocTable.h")
    with open(hdr, "w") as f:
        f.write("// Generated by re/scripts/gen_reloc.py - do not edit by hand.\n#pragma once\n\n")
        f.write("namespace zx\n{\n")
        f.write("\tenum RelocTarget\n\t{\n" + "".join("\t\tRT_%s,\n" % t[0] for t in targets) + "\t\tRT_COUNT\n\t};\n\n")
        f.write("\tenum RelocTargetType { T1_ARRAY, T3_ANCHORED };\n")
        f.write("\t// T3: base = first instance's array start, arrayOff = offset in parent, size = number of instances\n")
        f.write("\t// oldCount: element count in the stock exe; the new count depends on growth (ZX_Reloc.cpp NewCount)\n")
        f.write("\tenum RelocGrowth { GROW_PLAYERS, GROW_ACTORS, GROW_SENTIENTS };\n")
        f.write("\tstruct RelocTargetDef { const char* name; RelocTargetType type; const char* group; unsigned int base; unsigned int stride; unsigned int arrayOff; unsigned int size; unsigned int oldCount; RelocGrowth growth; };\n")
        f.write("\tstatic const RelocTargetDef relocTargets[RT_COUNT] =\n\t{\n")
        tt = {"T1": "T1_ARRAY", "T3": "T3_ANCHORED"}
        gr = {"players": "GROW_PLAYERS", "actors": "GROW_ACTORS", "sentients": "GROW_SENTIENTS"}
        for name, typ, g, base, stride, aoff, size, cnt, grow in targets:
            f.write('\t\t{ "%s", %s, "%s", 0x%08X, 0x%X, 0x%X, 0x%X, %d, %s },\n' % (name, tt[typ], g, base, stride, aoff, size, cnt, gr[grow]))
        f.write("\t};\n\n")
        f.write("\t// instance array starts of each T3 target, in RelocTarget order\n")
        f.write("\tstatic const unsigned int relocT3Instances[][32] =\n\t{\n")
        for name, typ, g, base, stride, aoff, size, cnt, grow in targets:
            if typ == "T3":
                inst = t3_instances[name] + [0] * (32 - len(t3_instances[name]))
                f.write("\t\t{ %s }, // %s\n" % (", ".join("0x%08X" % x for x in inst), name))
        f.write("\t};\n\n")
        f.write("\t// RK_ABS/RK_ABSEND offset: instance index * 0x1000000 + offset in the array\n")
        f.write("\tenum RelocKind { RK_ELEM, RK_END, RK_ABS, RK_ABSEND, RK_REL, RK_RELEND, RK_SIZE };\n")
        f.write("\tstruct RelocSite { unsigned int insn; unsigned char pos; unsigned char target; unsigned char kind; unsigned int oldValue; unsigned int offset; };\n")
        f.write("\tstatic const RelocSite relocSites[] =\n\t{\n")
        for addr, pos, v, target, kind, off, text in sorted(sites):
            if pos < 0:
                continue
            f.write("\t\t{ 0x%08X, %d, RT_%s, RK_%s, 0x%08X, 0x%X }, // %s\n" % (addr, pos, target, kind, v, off, text))
        f.write("\t};\n}\n")
    print("emitted %d sites to %s" % (len([s for s in sites if s[1] >= 0]), hdr))


if __name__ == "__main__":
    main()
