"""Samples a running game: used script variables (server VM) and live actors.

usage: py -3.13 -I tools/scr_vars.py <pid> [seconds] [interval]
Reads the actor array address from testgame/zx_startup.log ("actors: N at ADDR").

Script VM (instance 0): one array of 16-byte entries at 0x3914710, 0x6000 objects then
0x10000 values ("child" variables, at 0x3974700). An entry is free when (flags at +8) & 0x60 == 0.
"""
import ctypes
import os
import re
import struct
import sys
import time

k32 = ctypes.WinDLL("kernel32", use_last_error=True)
ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))

OBJECTS, OBJ_COUNT = 0x3914710, 0x6000
VALUES, VAL_COUNT = 0x3974700, 0x10000
ACTOR_SIZE, ACTOR_INUSE = 0x31B8, 0x2140


def main():
    pid = int(sys.argv[1])
    seconds = float(sys.argv[2]) if len(sys.argv) > 2 else 0
    interval = float(sys.argv[3]) if len(sys.argv) > 3 else 5
    log = open(os.path.join(ROOT, "testgame", "zx_startup.log")).read()
    m = re.search(r"actors: (\d+) at ([0-9A-F]+)", log)
    nact, abase = (int(m.group(1)), int(m.group(2), 16)) if m else (32, None)
    h = k32.OpenProcess(0x0410, False, pid)

    def read(addr, n):
        buf = ctypes.create_string_buffer(n)
        got = ctypes.c_size_t()
        if not k32.ReadProcessMemory(h, ctypes.c_void_p(addr), buf, n, ctypes.byref(got)):
            raise OSError(ctypes.get_last_error())
        return buf.raw

    def used(base, count):
        data = read(base, count * 16)
        return sum(1 for i in range(count) if struct.unpack_from("<I", data, i * 16 + 8)[0] & 0x60)

    end = time.time() + seconds
    while True:
        actors = None
        if abase:
            a = read(abase, nact * ACTOR_SIZE)
            actors = sum(1 for k in range(nact) if struct.unpack_from("<I", a, k * ACTOR_SIZE + ACTOR_INUSE)[0])
        print("%s actors=%s values=%d/%d objects=%d/%d" % (time.strftime("%H:%M:%S"), actors,
              used(VALUES, VAL_COUNT), VAL_COUNT, used(OBJECTS, OBJ_COUNT), OBJ_COUNT), flush=True)
        if time.time() >= end:
            break
        time.sleep(interval)


if __name__ == "__main__":
    main()
