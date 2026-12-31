"""PE resources: list, or extract to a folder.  python pe_res.py FILE [OUTDIR]"""
import sys, os, pefile
def resources(path):
    pe = pefile.PE(path, fast_load=True); pe.parse_data_directories([2]); r = []
    for t in getattr(pe, 'DIRECTORY_ENTRY_RESOURCE', type('x', (), {'entries': []})).entries:
        for n in t.directory.entries:
            for l in n.directory.entries:
                s = l.data.struct
                r.append((str(t.name or t.id), str(n.name or n.id), l.id, pe.get_offset_from_rva(s.OffsetToData), pe.get_data(s.OffsetToData, s.Size)))
    return r
if __name__ == '__main__':
    for t, n, l, o, d in resources(sys.argv[1]):
        print('%-10s %-44s off=%#8x size=%7d %s' % (t, n, o, len(d), d[:12].hex(' ')))
        if len(sys.argv) > 2:
            os.makedirs(sys.argv[2], exist_ok=True); open(os.path.join(sys.argv[2], n.replace('/', '_')), 'wb').write(d)
