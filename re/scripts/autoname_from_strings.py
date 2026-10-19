"""Name FUN_xxxx functions after engine function names embedded in the strings they reference.

e.g. a function referencing "SV_DirectConnect: bad netchan" gets named SV_DirectConnect.
Only applies when exactly one candidate name is found for a function and that name isn't
already used elsewhere (or proposed for another function).
"""
import collections
import os
import re
import sys

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
from gh import program

NAME_RE = re.compile(r"^\^?\d?\s*(?:ERROR:\s*|WARNING:\s*)?([A-Z][A-Za-z0-9]{0,12}_[A-Za-z0-9_]{3,60})\s*(?:\(\))?\s*[:(]")
OUT = os.path.join(os.path.dirname(os.path.dirname(os.path.abspath(__file__))), "out", "autonames.tsv")


def main():
    with program() as (flat, prog):
        from ghidra.program.model.symbol import SourceType

        listing = prog.getListing()
        refman = prog.getReferenceManager()
        fm = prog.getFunctionManager()
        st = prog.getSymbolTable()

        cand = collections.defaultdict(set)  # function entry -> names
        for data in listing.getDefinedData(True):
            if not data.hasStringValue():
                continue
            s = str(data.getValue())
            m = NAME_RE.match(s)
            if not m:
                continue
            name = m.group(1)
            for ref in refman.getReferencesTo(data.getAddress()):
                fn = fm.getFunctionContaining(ref.getFromAddress())
                if fn is not None:
                    cand[fn.getEntryPoint()].add(name)

        by_name = collections.Counter(n for names in cand.values() if len(names) == 1 for n in names)
        tx = prog.startTransaction("autoname")
        applied = 0
        rows = []
        try:
            for ep, names in cand.items():
                fn = fm.getFunctionAt(ep)
                if len(names) != 1 or not fn.getName().startswith("FUN_"):
                    continue
                name = next(iter(names))
                if by_name[name] != 1 or list(st.getGlobalSymbols(name)):
                    continue
                fn.setName(name, SourceType.ANALYSIS)
                rows.append("%s\t%s" % (ep, name))
                applied += 1
        finally:
            prog.endTransaction(tx, True)
        with open(OUT, "w") as f:
            f.write("\n".join(sorted(rows, key=lambda r: r.split("\t")[1])) + "\n")
        print("functions with candidates:", len(cand), "named:", applied)


if __name__ == "__main__":
    main()
