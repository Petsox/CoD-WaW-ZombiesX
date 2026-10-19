"""Decompile functions to stdout or a file.

usage: python decomp.py <addr|name> [<addr|name> ...] [-o out.c] [--rename addr=Name ...]
"""
import os
import sys

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
from gh import program, addr


def main(argv):
    out = None
    renames = []
    targets = []
    it = iter(argv)
    for a in it:
        if a == "-o":
            out = next(it)
        elif a == "--rename":
            renames.append(next(it))
        else:
            targets.append(a)

    with program() as (flat, prog):
        from ghidra.app.decompiler import DecompInterface
        from ghidra.program.model.symbol import SourceType

        fm = prog.getFunctionManager()
        if renames:
            tx = prog.startTransaction("rename")
            try:
                for r in renames:
                    va, name = r.split("=")
                    a = addr(prog, int(va, 16))
                    fn = fm.getFunctionAt(a)
                    if fn is not None:
                        fn.setName(name, SourceType.USER_DEFINED)
                    else:
                        prog.getSymbolTable().createLabel(a, name, SourceType.USER_DEFINED)
            finally:
                prog.endTransaction(tx, True)

        di = DecompInterface()
        di.openProgram(prog)
        chunks = []
        for t in targets:
            if t.lower().startswith("0x") or all(c in "0123456789abcdefABCDEF" for c in t):
                fn = fm.getFunctionContaining(addr(prog, int(t, 16)))
            else:
                fn = next(iter(f for f in fm.getFunctions(True) if f.getName() == t), None)
            if fn is None:
                chunks.append("// %s: no function\n" % t)
                continue
            res = di.decompileFunction(fn, 120, None)
            chunks.append("// ===== %s @ %s\n%s" % (fn.getName(), fn.getEntryPoint(), res.getDecompiledFunction().getC()))
        text = "\n".join(chunks)
        if out:
            with open(out, "w", encoding="utf-8") as f:
                f.write(text)
            print("wrote", out)
        else:
            print(text)


if __name__ == "__main__":
    main(sys.argv[1:])
