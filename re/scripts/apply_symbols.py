"""Apply known names from symbols_sp.tsv (and our own findings) to the Ghidra database."""
import os
import sys

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
from gh import program, addr

HERE = os.path.dirname(os.path.abspath(__file__))

# Our own findings (see RESEARCH.md).
OWN = {
    0x6319A0: ("SV_ChangeMaxClients", "func"),
    0x5EEEA0: ("Dvar_RegisterInt", "func"),
    0x5EED90: ("Dvar_RegisterIntEx_5", "func"),
    0x23D5C30: ("sv_maxclients", "data"),
    0x23D5C80: ("svs", "data"),
    0x2547090: ("svs_clients", "data"),
    0x300DC40: ("svsHeader_snapshotClients", "data"),
    0x300DC50: ("svsHeader_snapshotActors", "data"),
}


def main():
    rows = []
    with open(os.path.join(HERE, "symbols_sp.tsv")) as f:
        for line in f:
            a, name, kind, _src = line.rstrip("\n").split("\t")
            rows.append((int(a, 16), name, kind))
    rows += [(a, n, k) for a, (n, k) in OWN.items()]

    with program() as (flat, prog):
        from ghidra.program.model.symbol import SourceType

        st = prog.getSymbolTable()
        fm = prog.getFunctionManager()
        tx = prog.startTransaction("apply symbols")
        named = created = 0
        try:
            for va, name, kind in rows:
                a = addr(prog, va)
                if kind == "func":
                    fn = fm.getFunctionAt(a)
                    if fn is None:
                        fn = flat.createFunction(a, name)
                        created += fn is not None
                    if fn is not None:
                        if fn.getName() != name:
                            try:
                                fn.setName(name, SourceType.USER_DEFINED)
                            except Exception:  # name already used by a label at this address
                                pass
                        named += 1
                        continue
                if not any(s.getName() == name for s in st.getSymbols(a)):
                    st.createLabel(a, name, SourceType.USER_DEFINED)
                named += 1
        finally:
            prog.endTransaction(tx, True)
        print("named", named, "created funcs", created, "total funcs", fm.getFunctionCount())


if __name__ == "__main__":
    main()
