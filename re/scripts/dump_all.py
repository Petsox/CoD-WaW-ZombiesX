"""Decompile every function into re/out/decomp/sp_all.c (one big greppable corpus)."""
import os
import sys
import time

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
from gh import program, RE_DIR

OUT_DIR = os.path.join(RE_DIR, "out", "decomp")


def main():
    os.makedirs(OUT_DIR, exist_ok=True)
    with program() as (flat, prog):
        from ghidra.app.decompiler import DecompInterface, DecompileOptions

        di = DecompInterface()
        di.setOptions(DecompileOptions())
        di.openProgram(prog)
        fns = list(prog.getFunctionManager().getFunctions(True))
        t0 = time.time()
        failed = 0
        with open(os.path.join(OUT_DIR, "sp_all.c"), "w", encoding="utf-8") as f:
            for i, fn in enumerate(fns):
                res = di.decompileFunction(fn, 60, None)
                df = res.getDecompiledFunction() if res is not None else None
                if df is None:
                    failed += 1
                    f.write("// ===== %s @ %s  (decompile failed)\n\n" % (fn.getName(), fn.getEntryPoint()))
                    continue
                f.write("// ===== %s @ %s\n%s\n" % (fn.getName(), fn.getEntryPoint(), df.getC()))
                if i % 1000 == 0:
                    print("%d/%d  %.0fs" % (i, len(fns), time.time() - t0), flush=True)
        print("done", len(fns), "failed", failed, "%.0fs" % (time.time() - t0))


if __name__ == "__main__":
    main()
