"""Shared PyGhidra helpers for the WaW SP reverse-engineering project."""
import os
import sys
from contextlib import contextmanager

os.environ.setdefault("GHIDRA_INSTALL_DIR", r"F:\Program Files\ghidra_12.1.4_PUBLIC")
os.environ.setdefault("JAVA_HOME", r"C:\Program Files\Java\jdk-24")

import pyghidra

RE_DIR = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
PROJ_DIR = os.path.join(RE_DIR, "ghidra_proj")
PROJ_NAME = "WaW"


@contextmanager
def program(name="CoDWaW_sp.exe"):
    """Open a program from the project; yields (flat_api, program). Changes are saved on exit."""
    if not pyghidra.started():
        pyghidra.start()
    with pyghidra.open_program(
        os.path.join(RE_DIR, "bin", name),
        project_location=PROJ_DIR,
        project_name=PROJ_NAME,
        analyze=False,
    ) as flat:
        yield flat, flat.getCurrentProgram()


def addr(prog, va):
    return prog.getAddressFactory().getDefaultAddressSpace().getAddress(va)
