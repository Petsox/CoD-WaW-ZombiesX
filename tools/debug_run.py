"""Minimal debugger: launches testgame\\CoDWaW.exe under the Win32 debug API and reports access
violations (first chance) with registers, the faulting function and a heuristic call stack.

usage: python debug_run.py [--seconds 150] [--all] -- <game args>
  --all   report every access violation (default: stop after the first one in game code)
  --watchptr ptr+off[,off..]  watch [ptr]+off (up to 4) once the pointer at ptr is set (hex), e.g. a dvar's value
  --watch addr[,addr..]   hardware write watchpoints (up to 4, hex, 4 bytes each); every write
                          is logged with eip and stack, execution continues
"""
import bisect
import ctypes
import ctypes.wintypes as wt
import os
import re
import sys
import time

ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
GAME = os.path.join(ROOT, "testgame", "CoDWaW.exe")
CORPUS = os.path.join(ROOT, "re", "out", "decomp", "sp_all.c")

k32 = ctypes.WinDLL("kernel32", use_last_error=True)

DEBUG_ONLY_THIS_PROCESS = 0x2
EXCEPTION_DEBUG_EVENT = 1
CREATE_THREAD_DEBUG_EVENT = 2
CREATE_PROCESS_DEBUG_EVENT = 3
EXIT_PROCESS_DEBUG_EVENT = 5
LOAD_DLL_DEBUG_EVENT = 6
DBG_CONTINUE = 0x00010002
DBG_EXCEPTION_NOT_HANDLED = 0x80010001
EXCEPTION_ACCESS_VIOLATION = 0xC0000005
THREAD_ALL = 0x001F03FF
WOW64_CONTEXT_FULL = 0x0001000B
WOW64_CONTEXT_DEBUG_REGISTERS = 0x00010010
EXCEPTION_SINGLE_STEP = 0x80000004
STATUS_WX86_SINGLE_STEP = 0x4000001E


class EXCEPTION_RECORD(ctypes.Structure):
    pass


EXCEPTION_RECORD._fields_ = [("ExceptionCode", wt.DWORD), ("ExceptionFlags", wt.DWORD),
                             ("ExceptionRecord", ctypes.c_void_p), ("ExceptionAddress", ctypes.c_void_p),
                             ("NumberParameters", wt.DWORD), ("ExceptionInformation", ctypes.c_size_t * 15)]


class EXCEPTION_DEBUG_INFO(ctypes.Structure):
    _fields_ = [("ExceptionRecord", EXCEPTION_RECORD), ("dwFirstChance", wt.DWORD)]


class DEBUG_EVENT_UNION(ctypes.Union):
    _fields_ = [("Exception", EXCEPTION_DEBUG_INFO), ("raw", ctypes.c_byte * 160)]


class DEBUG_EVENT(ctypes.Structure):
    _fields_ = [("dwDebugEventCode", wt.DWORD), ("dwProcessId", wt.DWORD), ("dwThreadId", wt.DWORD),
                ("u", DEBUG_EVENT_UNION)]


class STARTUPINFO(ctypes.Structure):
    _fields_ = [("cb", wt.DWORD), ("lpReserved", wt.LPWSTR), ("lpDesktop", wt.LPWSTR), ("lpTitle", wt.LPWSTR),
                ("dwX", wt.DWORD), ("dwY", wt.DWORD), ("dwXSize", wt.DWORD), ("dwYSize", wt.DWORD),
                ("dwXCountChars", wt.DWORD), ("dwYCountChars", wt.DWORD), ("dwFillAttribute", wt.DWORD),
                ("dwFlags", wt.DWORD), ("wShowWindow", wt.WORD), ("cbReserved2", wt.WORD),
                ("lpReserved2", ctypes.c_void_p), ("hStdInput", wt.HANDLE), ("hStdOutput", wt.HANDLE),
                ("hStdError", wt.HANDLE)]


class PROCESS_INFORMATION(ctypes.Structure):
    _fields_ = [("hProcess", wt.HANDLE), ("hThread", wt.HANDLE), ("dwProcessId", wt.DWORD), ("dwThreadId", wt.DWORD)]


class WOW64_CONTEXT(ctypes.Structure):
    _fields_ = [("ContextFlags", wt.DWORD), ("Dr", wt.DWORD * 6), ("FloatSave", ctypes.c_byte * 112),
                ("SegGs", wt.DWORD), ("SegFs", wt.DWORD), ("SegEs", wt.DWORD), ("SegDs", wt.DWORD),
                ("Edi", wt.DWORD), ("Esi", wt.DWORD), ("Ebx", wt.DWORD), ("Edx", wt.DWORD),
                ("Ecx", wt.DWORD), ("Eax", wt.DWORD), ("Ebp", wt.DWORD), ("Eip", wt.DWORD),
                ("SegCs", wt.DWORD), ("EFlags", wt.DWORD), ("Esp", wt.DWORD), ("SegSs", wt.DWORD),
                ("ExtendedRegisters", ctypes.c_byte * 512)]


DUMPS = []  # (lo, hi) memory ranges printed on an access violation (--dump lo-hi, hex)
WATCH = []  # hardware write watchpoints (--watch)
import collections
RECENT = collections.deque(maxlen=60)  # last watch hits, printed with an access violation
DUMPBIN = []  # (lo, hi, file) raw memory saved on an access violation (--dumpbin lo-hi file)


def load_functions():
    heads = []
    with open(CORPUS, encoding="utf-8") as f:
        for line in f:
            if line.startswith("// ===== "):
                m = re.match(r"// ===== (\S+) @ ([0-9a-f]+)", line)
                heads.append((int(m.group(2), 16), m.group(1)))
    heads.sort()
    return heads


def main():
    args = sys.argv[1:]
    seconds = 150
    report_all = False
    if "--seconds" in args:
        i = args.index("--seconds")
        seconds = int(args[i + 1])
        del args[i:i + 2]
    if "--all" in args:
        report_all = True
        args.remove("--all")
    while "--dump" in args:
        i = args.index("--dump")
        lo, hi = args[i + 1].split("-")
        DUMPS.append((int(lo, 16), int(hi, 16)))
        del args[i:i + 2]
    while "--dumpbin" in args:
        i = args.index("--dumpbin")
        lo, hi = args[i + 1].split("-")
        DUMPBIN.append((int(lo, 16), int(hi, 16), args[i + 2]))
        del args[i:i + 3]
    watchptr = None
    if "--watchptr" in args:
        i = args.index("--watchptr")
        p, o = args[i + 1].split("+")
        watchptr = (int(p, 16), [int(x, 16) for x in o.split(",")][:4])
        del args[i:i + 2]
    if "--watch" in args:
        i = args.index("--watch")
        WATCH.extend(int(a, 16) for a in args[i + 1].split(",")[:4])
        del args[i:i + 2]
    if "--" in args:
        args = args[args.index("--") + 1:]

    heads = load_functions()
    starts = [h[0] for h in heads]

    def name(eip):
        if not (0x401000 <= eip < 0x7EB000):
            return "(outside exe)"
        i = bisect.bisect_right(starts, eip) - 1
        return "%s+%X" % (heads[i][1], eip - heads[i][0])

    si = STARTUPINFO()
    si.cb = ctypes.sizeof(si)
    pi = PROCESS_INFORMATION()
    cmd = '"%s" %s' % (GAME, " ".join(args))
    if not k32.CreateProcessW(None, ctypes.create_unicode_buffer(cmd), None, None, False, DEBUG_ONLY_THIS_PROCESS,
                              None, os.path.dirname(GAME), ctypes.byref(si), ctypes.byref(pi)):
        print("CreateProcess failed", ctypes.get_last_error())
        return
    print("started pid", pi.dwProcessId)
    hproc = pi.hProcess

    def read(addr, size):
        buf = ctypes.create_string_buffer(size)
        n = ctypes.c_size_t()
        k32.ReadProcessMemory(hproc, ctypes.c_void_p(addr), buf, size, ctypes.byref(n))
        return buf.raw[:n.value]

    def stack(esp):
        data = read(esp, 0x800)
        res = []
        for i in range(0, len(data) - 3, 4):
            v = int.from_bytes(data[i:i + 4], "little")
            if 0x401005 <= v < 0x7EB000:
                pre = read(v - 6, 6)
                if len(pre) == 6 and (pre[1] == 0xE8 or (pre[0] == 0xFF and (pre[1] & 0x38) == 0x10)
                                      or (pre[4] == 0xFF and (pre[5] & 0x38) == 0x10)):
                    res.append(v)
        return res

    def arm(tid):
        h = k32.OpenThread(THREAD_ALL, False, tid)
        ctx = WOW64_CONTEXT()
        ctx.ContextFlags = WOW64_CONTEXT_DEBUG_REGISTERS
        k32.Wow64GetThreadContext(h, ctypes.byref(ctx))
        dr7 = 0
        for n, a in enumerate(WATCH):
            ctx.Dr[n] = a
            dr7 |= (1 << (2 * n)) | (0xD << (16 + 4 * n))  # local enable, write, 4 bytes
        ctx.Dr[5] = dr7
        ctx.Dr[4] = 0
        k32.Wow64SetThreadContext(h, ctypes.byref(ctx))
        k32.CloseHandle(h)

    threads = set()

    def arm_all():
        for tid in list(threads):
            h = k32.OpenThread(THREAD_ALL, False, tid)
            if not h:
                threads.discard(tid)
                continue
            k32.Wow64SuspendThread(h)
            k32.CloseHandle(h)
            arm(tid)
            h = k32.OpenThread(THREAD_ALL, False, tid)
            k32.ResumeThread(h)
            k32.CloseHandle(h)

    watch_hits = 0
    watched_ptr = 0
    deadline = time.time() + seconds
    ev = DEBUG_EVENT()
    reported = 0
    while time.time() < deadline:
        if watchptr:
            raw = read(watchptr[0], 4)
            ptr = int.from_bytes(raw, "little") if len(raw) == 4 else 0
            if ptr and ptr != watched_ptr:
                watched_ptr = ptr
                WATCH[:] = [ptr + off for off in watchptr[1]]
                print("watching %s (pointer %08X)" % (", ".join("%08X" % w for w in WATCH), ptr))
                arm_all()
        if not k32.WaitForDebugEvent(ctypes.byref(ev), 200):
            continue
        status = DBG_CONTINUE
        code = ev.dwDebugEventCode
        if code == EXCEPTION_DEBUG_EVENT:
            rec = ev.u.Exception.ExceptionRecord
            exc = rec.ExceptionCode & 0xFFFFFFFF
            addr = rec.ExceptionAddress or 0
            if exc == EXCEPTION_ACCESS_VIOLATION and ev.u.Exception.dwFirstChance:
                in_exe = 0x401000 <= addr < 0x7EB000
                if report_all or in_exe or reported == 0:
                    h = k32.OpenThread(THREAD_ALL, False, ev.dwThreadId)
                    ctx = WOW64_CONTEXT()
                    ctx.ContextFlags = WOW64_CONTEXT_FULL
                    k32.Wow64GetThreadContext(h, ctypes.byref(ctx))
                    k32.CloseHandle(h)
                    kind = {0: "read", 1: "write", 8: "execute"}.get(rec.ExceptionInformation[0], "?")
                    print("ACCESS VIOLATION at %08X %s: %s of %08X (thread %d)" % (
                        addr, name(addr), kind, rec.ExceptionInformation[1], ev.dwThreadId))
                    print("  eax=%08X ebx=%08X ecx=%08X edx=%08X esi=%08X edi=%08X ebp=%08X esp=%08X" % (
                        ctx.Eax, ctx.Ebx, ctx.Ecx, ctx.Edx, ctx.Esi, ctx.Edi, ctx.Ebp, ctx.Esp))
                    print("  code: " + read(addr, 16).hex())
                    print("  stack: " + " <- ".join(name(r) for r in stack(ctx.Esp)[:10]))
                    for lo, hi in DUMPS:
                        blob = read(lo, hi - lo)
                        words = [int.from_bytes(blob[i:i + 4], "little") for i in range(0, len(blob) - 3, 4)]
                        print("  dump %08X..%08X:" % (lo, hi))
                        for i in range(0, len(words), 8):
                            print("    %08X: %s" % (lo + i * 4, " ".join("%08X" % w for w in words[i:i + 8])))
                    if RECENT:
                        print("  last %d watch hits (oldest first):" % len(RECENT))
                        for eip, esp, vals in RECENT:
                            print("    %s by %08X %s; esp=%08X" % (vals, eip, name(eip), esp))
                    for lo, hi, path in DUMPBIN:
                        with open(path, "wb") as f:
                            f.write(read(lo, hi - lo))
                        print("  saved %08X..%08X to %s" % (lo, hi, path))
                    reported += 1
                    if in_exe and not report_all:
                        break
                status = DBG_EXCEPTION_NOT_HANDLED
            elif exc in (EXCEPTION_SINGLE_STEP, STATUS_WX86_SINGLE_STEP) and (WATCH or watchptr):
                h = k32.OpenThread(THREAD_ALL, False, ev.dwThreadId)
                ctx = WOW64_CONTEXT()
                ctx.ContextFlags = WOW64_CONTEXT_FULL | WOW64_CONTEXT_DEBUG_REGISTERS
                k32.Wow64GetThreadContext(h, ctypes.byref(ctx))
                dr6 = ctx.Dr[4]
                ctx.Dr[4] = 0
                k32.Wow64SetThreadContext(h, ctypes.byref(ctx))
                k32.CloseHandle(h)
                watch_hits += 1
                which = [WATCH[n] for n in range(len(WATCH)) if dr6 & (1 << n)]
                RECENT.append((ctx.Eip, ctx.Esp, " ".join("%08X=%s" % (a, read(a, 4)[::-1].hex()) for a in which)))
                if watch_hits <= 20:
                    which = [WATCH[n] for n in range(len(WATCH)) if dr6 & (1 << n)]
                    vals = " ".join("%08X=%s" % (a, read(a, 4)[::-1].hex()) for a in which)
                    print("WATCH %s by %08X %s; esp=%08X stack: %s" % (vals, ctx.Eip, name(ctx.Eip), ctx.Esp,
                          " <- ".join(name(r) for r in stack(ctx.Esp)[:6])))
                    sys.stdout.flush()
            elif exc not in (0x80000003, 0x4000001F):  # breakpoints (incl. WOW64 initial) are continued
                status = DBG_EXCEPTION_NOT_HANDLED
        elif code in (CREATE_PROCESS_DEBUG_EVENT, CREATE_THREAD_DEBUG_EVENT):
            threads.add(ev.dwThreadId)
            if WATCH:
                arm(ev.dwThreadId)
        elif code == EXIT_PROCESS_DEBUG_EVENT:
            print("process exited")
            return
        k32.ContinueDebugEvent(ev.dwProcessId, ev.dwThreadId, status)
    k32.TerminateProcess(hproc, 0)
    print("done; reported", reported)


if __name__ == "__main__":
    main()
