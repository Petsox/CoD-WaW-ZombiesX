"""Sample the EIP of every thread of a running 32-bit CoDWaW.exe a few times and map the addresses
to functions from the decompiled corpus. Useful for finding where the game hangs.

usage: python sample_threads.py [samples=5]
"""
import bisect
import ctypes
import ctypes.wintypes as wt
import os
import re
import subprocess
import sys
import time

ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
CORPUS = os.path.join(ROOT, "re", "out", "decomp", "sp_all.c")

k32 = ctypes.WinDLL("kernel32", use_last_error=True)
TH32CS_SNAPTHREAD = 0x4
THREAD_ALL = 0x001F03FF
WOW64_CONTEXT_CONTROL = 0x00010001


class THREADENTRY32(ctypes.Structure):
    _fields_ = [("dwSize", wt.DWORD), ("cntUsage", wt.DWORD), ("th32ThreadID", wt.DWORD),
                ("th32OwnerProcessID", wt.DWORD), ("tpBasePri", wt.LONG), ("tpDeltaPri", wt.LONG),
                ("dwFlags", wt.DWORD)]


class WOW64_CONTEXT(ctypes.Structure):
    _fields_ = [("ContextFlags", wt.DWORD), ("Dr", wt.DWORD * 6), ("FloatSave", ctypes.c_byte * 112),
                ("SegGs", wt.DWORD), ("SegFs", wt.DWORD), ("SegEs", wt.DWORD), ("SegDs", wt.DWORD),
                ("Edi", wt.DWORD), ("Esi", wt.DWORD), ("Ebx", wt.DWORD), ("Edx", wt.DWORD),
                ("Ecx", wt.DWORD), ("Eax", wt.DWORD), ("Ebp", wt.DWORD), ("Eip", wt.DWORD),
                ("SegCs", wt.DWORD), ("EFlags", wt.DWORD), ("Esp", wt.DWORD), ("SegSs", wt.DWORD),
                ("ExtendedRegisters", ctypes.c_byte * 512)]


def game_pid():
    out = subprocess.run(["tasklist", "/FI", "IMAGENAME eq CoDWaW.exe", "/FO", "CSV", "/NH"],
                         capture_output=True, text=True).stdout
    m = re.search(r'"CoDWaW.exe","(\d+)"', out)
    return int(m.group(1)) if m else None


def threads(pid):
    snap = k32.CreateToolhelp32Snapshot(TH32CS_SNAPTHREAD, 0)
    te = THREADENTRY32()
    te.dwSize = ctypes.sizeof(te)
    ok = k32.Thread32First(snap, ctypes.byref(te))
    res = []
    while ok:
        if te.th32OwnerProcessID == pid:
            res.append(te.th32ThreadID)
        ok = k32.Thread32Next(snap, ctypes.byref(te))
    k32.CloseHandle(snap)
    return res


def load_functions():
    heads = []
    with open(CORPUS, encoding="utf-8") as f:
        for line in f:
            if line.startswith("// ===== "):
                m = re.match(r"// ===== (\S+) @ ([0-9a-f]+)", line)
                heads.append((int(m.group(2), 16), m.group(1)))
    heads.sort()
    return heads


PROCESS_VM_READ = 0x0010
PROCESS_QUERY_INFORMATION = 0x0400


def read(hproc, addr, size):
    buf = ctypes.create_string_buffer(size)
    n = ctypes.c_size_t()
    if not k32.ReadProcessMemory(hproc, ctypes.c_void_p(addr), buf, size, ctypes.byref(n)):
        return b""
    return buf.raw[:n.value]


def stack_returns(hproc, esp, depth=0x1000):
    """Heuristic call stack: dwords on the stack that point just after a call instruction in .text."""
    data = read(hproc, esp, depth)
    res = []
    for i in range(0, len(data) - 3, 4):
        v = int.from_bytes(data[i:i + 4], "little")
        if 0x401005 <= v < 0x7EB000:
            pre = read(hproc, v - 6, 6)
            if len(pre) == 6 and (pre[1] == 0xE8 or (pre[0] == 0xFF and (pre[1] & 0x38) == 0x10) or
                                  (pre[4] == 0xFF and (pre[5] & 0x38) == 0x10)):
                res.append(v)
    return res


def main():
    samples = int(sys.argv[1]) if len(sys.argv) > 1 and sys.argv[1].isdigit() else 5
    pid = game_pid()
    if not pid:
        print("game not running")
        return
    heads = load_functions()
    starts = [h[0] for h in heads]

    def name(eip):
        if not (0x401000 <= eip < 0x7EB000):
            return "(outside exe)"
        i = bisect.bisect_right(starts, eip) - 1
        return "%s+%X" % (heads[i][1], eip - heads[i][0])

    tids = threads(pid)
    print("pid", pid, "threads", len(tids))
    hproc = k32.OpenProcess(PROCESS_VM_READ | PROCESS_QUERY_INFORMATION, False, pid)
    want_stacks = "--stacks" in sys.argv
    for tid in tids:
        h = k32.OpenThread(THREAD_ALL, False, tid)
        seen = []
        for _ in range(samples):
            k32.SuspendThread(h)
            ctx = WOW64_CONTEXT()
            ctx.ContextFlags = WOW64_CONTEXT_CONTROL
            if k32.Wow64GetThreadContext(h, ctypes.byref(ctx)):
                seen.append((ctx.Eip, ctx.Esp))
            k32.ResumeThread(h)
            time.sleep(0.05)
        k32.CloseHandle(h)
        eips = sorted({e for e, _ in seen})
        print("tid %6d: %s" % (tid, ", ".join("%08X %s" % (e, name(e)) for e in eips[:4])))
        if want_stacks and seen:
            rets = stack_returns(hproc, seen[-1][1])
            if rets:
                print("        stack: " + " <- ".join(name(r) for r in rets[:8]))


if __name__ == "__main__":
    main()
