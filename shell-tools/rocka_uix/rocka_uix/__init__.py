"""rocka_uix: read, list, rebuild and check the compiled Iris pages (UIB revision 1292) of Windows 10 Mobile. Works on copies; never writes to a DLL."""
from .reader import read_page, read_table, load_module
from .assembler import build_page, build_table, insert, retarget, link_lines
from .disassembler import listing
from .validator import validate_page, validate_table, check
