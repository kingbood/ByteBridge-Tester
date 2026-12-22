"""Static PE checks only. This never loads or executes firmware code."""
from pathlib import Path
from struct import unpack_from
import sys


def require(condition, detail):
    if not condition:
        raise ValueError(detail)


def check(b):
    def u16(i):
        return unpack_from("<H", b, i)[0]

    def u32(i):
        return unpack_from("<I", b, i)[0]

    pe = u32(60)
    require(b[:2] == b"MZ" and b[pe:pe+4] == b"PE\0\0", "signature")
    require(u16(pe+4) == 0x8664, "expected x64")
    require((u16(pe+22) & 0x2003) == 2, "executable with relocations, no DLL")
    opt = pe + 24
    require(u16(opt) == 0x20B and u16(opt+68) == 10, "PE32+ EFI application")
    require(u32(opt+108) == 16 and u16(pe+20) >= 240, "data directories")
    require(u32(opt+32) == 4096 and u32(opt+56) % 4096 == 0, "image alignment")

    def directory(index):
        return unpack_from("<II", b, opt + 112 + index * 8)

    for index in (1, 4, 9, 12, 13, 14):
        require(directory(index) == (0, 0), f"unexpected PE directory {index}")
    reloc_rva, reloc_size = directory(5)
    require(reloc_rva and reloc_size >= 10, "no relocation directory")
    entry = u32(opt+16)
    entry_valid = False
    relocs = None
    for i in range(u16(pe+6)):
        section = opt + u16(pe+20) + i * 40
        size, rva, disk_size, disk_pos = unpack_from("<IIII", b, section+8)
        flags = u32(section+36)
        require(not (flags & 0x20000000 and flags & 0x80000000), "writable code section")
        require(rva % 4096 == 0 and rva + size <= u32(opt+56), "section range")
        require(disk_pos + disk_size <= len(b), "truncated section")
        if rva <= entry < rva + min(size, disk_size):
            entry_valid = bool(flags & 0x20000000)
        if rva <= reloc_rva and reloc_rva + reloc_size <= rva + min(size, disk_size):
            relocs = disk_pos + reloc_rva - rva
    require(entry_valid and relocs is not None, "entry or relocation range")
    end = relocs + reloc_size
    fixups = 0
    while relocs < end:
        page, count = unpack_from("<II", b, relocs)
        require(count >= 8 and count % 4 == 0 and relocs + count <= end, "relocation block")
        for i in range(relocs+8, relocs+count, 2):
            token = u16(i)
            require(token == 0 or token >> 12 == 10, "unexpected relocation type")
            if token:
                require(page + (token & 4095) + 8 <= u32(opt+56), "relocation range")
                fixups += 1
        relocs += count
    require(fixups > 0, "no DIR64 fixups")
    print(f"OK - PE32+ x64 EFI application, no imports, {fixups} DIR64 relocations")


if __name__ == "__main__":
    check(Path(sys.argv[1]).read_bytes())
