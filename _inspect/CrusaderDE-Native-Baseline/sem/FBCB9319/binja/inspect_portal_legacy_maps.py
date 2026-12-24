"""Read-only portal1031 inventory; run from workspace root. No game execution or input-file writes."""
import collections, hashlib, importlib.util, json, pathlib, struct, sys
sys.dont_write_bytecode = True
BASE = pathlib.Path('_inspect/CrusaderDE-Native-Baseline/sem/FBCB9319/binja')
HD = pathlib.Path(r'D:\CDesktopLink\Unterlagen\Mods\Stronghold Crusader DE\HD sources\Stronghold Crusader HD reversed')
ROOTS = [('DE-user-Maps', pathlib.Path(r'C:\Users\Serpens66\AppData\LocalLow\Firefly Studios\Stronghold Crusader Definitive Edition\Maps')), ('DE-user-Saves', pathlib.Path(r'C:\Users\Serpens66\AppData\LocalLow\Firefly Studios\Stronghold Crusader Definitive Edition\Saves')), ('DE-shipped-Maps', pathlib.Path(r'E:\ProgrammeE\Steam\steamapps\common\Stronghold Crusader Definitive Edition\Stronghold Crusader Definitive Edition_Data\StreamingAssets\Maps')), ('HD-source-maps', HD.parent), ('workspace', pathlib.Path.cwd())]

def sha(data): return hashlib.sha256(data).hexdigest().upper()
def preamble_end(data):
    first = struct.unpack_from('<i', data)[0]
    if first >= 0: return 0
    if first not in (-1, -2): raise ValueError('unsupported file magic')
    off = 4
    for _ in range(6):
        n = struct.unpack_from('<I', data, off)[0]
        off += 4 + n
        if off > len(data): raise ValueError('preamble block outside file')
    if n:
        restart = struct.unpack_from('<I', data, off)[0]
        off += 4
        if restart:
            if restart >= 2000000: raise ValueError('unsupported restart block')
            off += restart + 4
    return off

def main():
    parser = HD / 'shc_map_parser.py'
    spec = importlib.util.spec_from_file_location('offline_map_parser', parser)
    mod = importlib.util.module_from_spec(spec); spec.loader.exec_module(mod)
    sources = [parser, HD / 'stronghold_map(S1-SCDE).ksy', pathlib.Path(__file__)]
    out = {'method': 'Read-only targeted1031 scan. Six independent length-prefixed preamble blocks and optional restart block from unifiedKSY, capacities100/150/200, header thirdDWORD=formatVersion. Only PKWARE decoder reused from old parser. No file edits or game/native execution.', 'sources': [{'path': str(x), 'sha256': sha(x.read_bytes())} for x in sources], 'roots': [{'scope': a, 'path': str(b)} for a,b in ROOTS], 'filesSeen': 0, 'skippedNonContainer': 0, 'distinctContainers': [], 'errors': []}
    seen, counts, hits = {}, collections.Counter(), []
    for origin, root in ROOTS:
        files = [p for p in root.rglob('*') if p.is_file() and p.suffix.lower() in ('.map', '.sav', '.msv')]
        print('scope', origin, len(files), flush=True)
        for p in files:
            out['filesSeen'] += 1
            ident = None
            try:
                with p.open('rb') as f: head = f.read(4)
                if len(head) != 4: out['skippedNonContainer'] += 1; continue
                first = struct.unpack('<i', head)[0]
                if first >= 0 and first not in (2036,3036,4036): out['skippedNonContainer'] += 1; continue
                data = p.read_bytes(); ident = sha(data)
                if ident in seen: seen[ident]['paths'].append(str(p)); continue
                off = preamble_end(data)
                size = struct.unpack_from('<I', data, off)[0]
                if size not in (2036,3036,4036): raise ValueError('unsupportedDirectoryTag '+hex(size))
                slots = (size-36)//20; body = data[off+4:off+size]
                payload_size, n, version = struct.unpack_from('<III', body)
                if n > slots: raise ValueError('invalidDirectoryCount')
                arrays = [struct.unpack_from('<'+str(slots)+'I',body,28+4*slots*j) for j in range(5)]
                if off+size+payload_size > len(data): raise ValueError('payloadOutsideFile')
                if any(arrays[3][i] not in (0,1) or arrays[4][i]+arrays[1][i]>payload_size for i in range(n)): raise ValueError('invalidDirectoryFlagsOrOffsets')
                item = {'sha256': ident, 'origin': origin, 'paths': [str(p)], 'directoryTag': size, 'formatVersion': version, 'sectionCount': n, 'portalSection': False}
                seen[ident] = item; out['distinctContainers'].append(item)
                if 1031 not in arrays[2][:n]: continue
                i = arrays[2].index(1031); usz, csz, sid, comp, pos = [a[i] for a in arrays]
                blob = data[off+size+pos:off+size+pos+csz]
                buf = mod.decode_section_blob(blob) if comp else blob
                if len(buf) != 103200: raise ValueError('unexpectedPortalLength '+str(len(buf)))
                item['portalSection'] = True; item['portalSectionSha256'] = sha(buf)
                active, found = collections.Counter(), []
                for rec in range(200):
                    state, typ, serial, bid, uid, identity = struct.unpack_from('<6i', buf, rec*516)
                    if not state: continue
                    active[typ] += 1; counts[typ] += 1
                    if typ in (5,7): found.append({'record': rec, 'state': state, 'type': typ, 'serial': serial, 'buildingId': bid, 'unitId': uid, 'identity': identity, 'owner': struct.unpack_from('<i',buf,rec*516+484)[0]})
                item['activeTypes'] = dict(active)
                if found: item['class5or7'] = found; hits.append(item); print('FOUND',p,found,flush=True)
            except Exception as e: out['errors'].append({'path': str(p), 'sha256': ident, 'origin': origin, 'error': str(e)})
    out['activeRecordTypeTotals'] = dict(counts)
    out['containersWith5or7'] = len(hits)
    out['uniqueContainerCount'] = len(out['distinctContainers'])
    out['containersWith1031'] = sum(x['portalSection'] for x in out['distinctContainers'])
    out['errorCounts'] = dict(collections.Counter(x['error'] for x in out['errors']))
    out['uniqueErrorContents'] = len(set(x['sha256'] for x in out['errors']))
    (BASE/'portal-legacy-map-corpus.json').write_bytes((json.dumps(out,ensure_ascii=False,indent=2)+'\n').replace('\n','\r\n').encode())
    print('SUMMARY',out['filesSeen'],out['skippedNonContainer'],out['uniqueContainerCount'],'errors',len(out['errors']),'hits',len(hits),'types',dict(counts),flush=True)
if __name__ == '__main__': main()
