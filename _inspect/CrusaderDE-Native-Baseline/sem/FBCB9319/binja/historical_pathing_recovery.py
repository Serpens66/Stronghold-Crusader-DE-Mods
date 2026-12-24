"""Offline re-evaluation of retained pathfinding observations; never starts the game."""
import hashlib
import json
import re
import subprocess
import struct
from pathlib import Path
import pefile

workspace = Path(__file__).resolve().parents[5]
folder = Path(__file__).parent
archive = workspace / '.work/a/moat-retired/001'
retention = json.loads((archive / 'retention.json').read_text(encoding='utf-8-sig'))
source = archive / 'local/runs/ai-lag-se-1_LogOutput.log'
raw = source.read_bytes()
digest = hashlib.sha256(raw).hexdigest().upper()
record = next(row for row in retention['Files'] if row['Path'].replace('\\', '/') == 'runs/ai-lag-se-1_LogOutput.log')
assert len(raw) == record['Length'] and digest == record['Sha256']
lines = raw.decode('utf-8-sig').splitlines()
start = next(i+1 for i, line in enumerate(lines) if 'phase=RunHold unpaused' in line)
end = next(i+1 for i, line in enumerate(lines) if 'phase=run-end ran=' in line)
events = []
seen = set()
for number, line in enumerate(lines, 1):
    if not all(token in line for token in ['DEVDIAG: spikeSample', 'thread=sim ', 'name=sim:EngineInterface.run ', ' self: ']):
        continue
    match = re.search(r'event=(\d+).*?durationMs=([0-9.]+).*?samples=(\d+)', line)
    if not match or match[1] in seen:
        continue
    seen.add(match[1])
    samples = int(match[3])
    native = [{'label': label, 'samples': int(count), 'reportedPercent': float(percent)}
              for label, count, percent in re.findall(r'CDE:(~?0x[0-9A-Fa-f]+)=(\d+)\(([0-9.]+)%\)', line)]
    events.append({'event': int(match[1]), 'line': number, 'durationMs': float(match[2]),
                   'samples': samples, 'betweenLoggedRunMarkers': start < number < end,
                   'nativeSelf': native, 'observerWindow': line.split(' self: ')[0]})

def git_show(spec):
    return subprocess.check_output(['git', 'show', spec], cwd=workspace).decode('utf-8')

watch_spec = 'af1c76ef4:Testmods/MoatMove/src/AnchorRouting.cs'
watch = git_show(watch_spec)
watch_blob = subprocess.check_output(['git', 'rev-parse', watch_spec], cwd=workspace).decode().strip()
begin = watch.index('        private void WatchNativeDirections()')
finish = watch.index('        // Access/gate changes', begin)
watch_body = watch[begin:finish]
watch_lines = [dict(line=i+1, text=line.strip()) for i, line in enumerate(watch.splitlines())
               if any(word in line for word in ['private void WatchNativeDirections()', 'AnchorWatchNodesPerTick =',
                   'byte current = masks[tile]', 'anchorWatchBytes[node] = current', 'nativeByteChanges='])]
current = json.loads((folder.parents[2] / 'CURRENT.json').read_text(encoding='utf-8-sig'))
binary = Path(r'E:\ProgrammeE\Steam\steamapps\common\Stronghold Crusader Definitive Edition\Stronghold Crusader Definitive Edition_Data\Plugins\x86_64\CrusaderDE.dll').read_bytes()
binary_hash = hashlib.sha256(binary).hexdigest().upper()
assert binary_hash == current['currentNativeHash']
pe = pefile.PE(data=binary)
unwind_mappings = []
for label in [0xD9C40, 0x119F90, 0xDA5EF, 0xDAB1D]:
    entry = next(row.struct for row in pe.DIRECTORY_ENTRY_EXCEPTION if row.struct.BeginAddress <= label < row.struct.EndAddress)
    begin_rva, end_rva, unwind_rva = entry.BeginAddress, entry.EndAddress, entry.UnwindData
    chain = []
    visited = set()
    while unwind_rva not in visited:
        visited.add(unwind_rva)
        header = pe.get_data(unwind_rva, 4)
        flags = header[0] >> 3
        chain.append({'begin': hex(begin_rva), 'end': hex(end_rva), 'unwind': hex(unwind_rva), 'flags': flags})
        if not flags & 4:
            break
        chain_offset = 4 + ((header[2] + 1) & ~1) * 2
        begin_rva, end_rva, unwind_rva = struct.unpack('<III', pe.get_data(unwind_rva + chain_offset, 12))
    unwind_mappings.append({'sampleLabel': hex(label), 'currentImageUnwindChain': chain, 'owningBegin': hex(begin_rva)})
output = {
    'reviewDate': '2026-12-13',
    'method': 'Read-only existing log, retention-manifest digest, historical Git observer source and previously hash-verified Binary Ninja/Ghidra mapping. No game/native function executed.',
    'runSource': {'path': str(source.relative_to(workspace)), 'sha256': digest, 'bytes': len(raw),
                  'retentionSourceHead': retention['SourceHead'], 'runStartLine': start, 'runEndLine': end,
                  'logContainsNativeDllDigest': any('FBCB9319' in line.upper() for line in lines)},
    'uniqueSimulationRunEvents': len(events),
    'eventsLoggedBetweenRunMarkers': sum(row['betweenLoggedRunMarkers'] for row in events),
    'events': events,
    'currentReferenceImageHash': binary_hash,
    'currentImageNativeLabelMapping': unwind_mappings,
    'phaseCounterLines': [dict(line=i+1, text=line) for i, line in enumerate(lines)
                         if 'nativecounters phase=run-' in line or 'tickstats phase=run ' in line],
    'historicalDirectionObserver': {'gitSpec': watch_spec, 'blob': watch_blob,
        'bodySha256': hashlib.sha256(watch_body.encode()).hexdigest().upper(), 'anchors': watch_lines,
        'records': ['Compared tile byte versus cached byte in fixed chunks', 'Aggregate change count', 'Topology mark'],
        'notRecordedByThisObserver': ['Actual native store instruction address', 'Writer call stack', 'Exact store timestamp', 'Intervening byte changes between visits']},
    'limits': ['Run-log native labels are sampling observations, not exact call/node counts.',
               'The log does not independently pin its original DLL digest; current-image static mapping must not invent that provenance.',
               'Between logged markers is a log-order classification, not a proof every sample interval is wholly within the run phase.',
               'The retired observer source does not prove which native instruction caused the prior pf-iter-10 transition.',
               'Different historical saves, plugin sets and runs are not merged into one causal event.']}
target = folder / 'historical-pathing-recovery.json'
target.write_bytes((json.dumps(output, ensure_ascii=False, indent=2)+'\n').replace('\n', '\r\n').encode())
print(json.dumps({'events': len(events), 'betweenRunMarkers': output['eventsLoggedBetweenRunMarkers'], 'logHashVerified': True, 'watchBlob': watch_blob}))
