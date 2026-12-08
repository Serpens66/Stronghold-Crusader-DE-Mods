"""Offline DesyncTest format-2 reader. No game process, network or third-party packages required."""
import argparse
import collections
import json
import hashlib
import heapq
from pathlib import Path
import struct

HEADER = struct.Struct('<IHHqqqq10i')
NAMES = dict(enumerate(('Start','End','Arrival','Dispatch','Checksum','CategoryFlags','Field','Unit','UnitHash','WorldUnit','ForcedRun','DeepEnded','Fault','UnitChecksumTable','WorkerAssignment','BuildingChecksumTable','BuildingState','WorkerDecision','WorkerEntrance','WorkerInputs','TerrainDelta','TerrainCoverage','CommandBuildingDelta','CommandCoverage','FocusUnit','SimulationRandom'),1))
UNIT_CHECKSUMS = struct.Struct('<9999I')
BUILDING_CHECKSUMS = struct.Struct('<3999I')
BUILDING_SIZE = 0x32c
WORKER = struct.Struct('<II10H')
WORKER_DECISION = struct.Struct('<6i')
WRITE_FIELDS = {
    'WorkerInputs': ('candidate','selected','accessCalls','firstAccessResult','firstX','firstY','view','beforeUnitGlobal',
                     'beforeState','afterUnitGlobal','afterState','pendingRole','linkedBuilding','linkedBuildingGlobal'),
    'TerrainDelta': ('beforeFlags','afterFlags','beforeHeight','afterHeight','beforeSoil','afterSoil','beforeBuilding','afterBuilding','beforeView','afterView'),
    'TerrainCoverage': ('visited','sampled','limit'),
    'CommandCoverage': ('changedBuildings','savedBuildings','changedVegetation','savedVegetation'),
}
BUILDING_FIELDS=('global','stateAndType','owner','packedXY','tile','entranceXY','workerCounts','health','quarryPileSlot','stoneBlocks')
FOCUS_FIELDS=('alive','type','hp','aiState','projectileDeathMarker','tribe','worldX','worldY','elevation',
              'targetX','targetY','movementSubstep','pathIndex','pathLength','pathFlags','speed','speed2','speedBonus',
              'enemyDistance','attackSlot','attackGlobalId','rangedTargetSlot','pathDigest',
              'currentTile','currentRegion','currentFlags','currentHeight','nextTile','nextRegion','nextFlags','nextHeight',
              'targetTile','targetRegion','targetFlags','targetHeight')
FOCUS_UNIT=struct.Struct('<35i')
SIMULATION_RANDOM=struct.Struct('<2i')

def records(path, errors):
    if not path.exists():
        errors.append(f'missing: {path.name}')
        return
    with path.open('rb') as f:
        while True:
            header=f.read(HEADER.size)
            if not header:
                return
            if len(header)!=HEADER.size:
                errors.append(f'{path.name}: incomplete final header');return
            size,version,kind,seq,session,clock,utc,tick,phase,op,player,command,planned,unit,global_id,stage,length=HEADER.unpack(header)
            if version!=2 or kind not in NAMES or length<0 or length>256*1024*1024 or size!=80+length:
                errors.append(f'{path.name}: invalid frame at {f.tell()-80}');return
            payload=f.read(length)
            if len(payload)!=length:
                errors.append(f'{path.name}: incomplete final payload');return
            yield dict(kind=NAMES[kind],seq=seq,session=session,clock=clock,utcTicks=utc,tick=tick,phase=phase,opcode=op,player=player,command=command,
                       planned=planned,unit=unit,global_id=global_id,stage=stage,payload=payload,offset=f.tell()-length,filename=str(path))

def normalize_record(data):
    # Compare only the audited gameplay checksum inputs, not the preceding local animation/hover fields.
    if len(data)!=1168:
        raise ValueError('wire unit record must contain 1168 bytes')
    result=bytearray(data[0x8c:]);result[0x41c-0x8c:0x424-0x8c]=bytes(8)
    return bytes(result)+data[0x3c:0x48]

def validate_manifest(manifest):
    if not isinstance(manifest,dict) or type(manifest.get('format')) is not int or manifest['format']!=2:
        raise ValueError('unsupported or invalid manifest format')
    if type(manifest.get('session')) is not int or not isinstance(manifest.get('identity'),dict):
        raise ValueError('manifest requires an integer session and an identity object')
    if 'clockFrequency' in manifest and (type(manifest['clockFrequency']) is not int or manifest['clockFrequency']<=0):
        raise ValueError('clockFrequency must be a positive integer')
    coverage=manifest.get('coverage',{})
    if not isinstance(coverage,dict) or type(coverage.get('requestedUnitSlots',9999)) is not int or not 1<=coverage.get('requestedUnitSlots',9999)<=9999:
        raise ValueError('invalid coverage/requestedUnitSlots')
    for field in ('plugins','participants'):
        values=manifest['identity'].get(field,[])
        if not isinstance(values,list) or any(not isinstance(v,dict) for v in values):raise ValueError(f'identity.{field} must be an object array')
    for plugin in manifest['identity'].get('plugins',[]):
        if any(not isinstance(plugin.get(k),str) for k in ('guid','version','sha256')):raise ValueError('invalid component identity')
    for field in ('nativeHash','managedHash','startKind','file'):
        value=manifest['identity'].get(field)
        if value is not None and not isinstance(value,str):raise ValueError(f'identity.{field} must be a string or null')

def load(folder):
    folder=Path(folder)
    if not (folder/'manifest.json').exists():
        raise ValueError(f'Choose an explicit session directory containing manifest.json: {folder}')
    manifest=json.loads((folder/'manifest.json').read_text(encoding='utf-8-sig'))
    validate_manifest(manifest)
    errors=[];counts=collections.Counter();hashes={};snapshots={};checksums={};commands={};flags=[]
    last_seq={};duplicate=0;repair_groups=[];pending_repairs={};series={};incidents=[];active_incident=None;arrivals={};execution_clocks={}
    ambiguous_hashes=set();ambiguous_checksums=set();ambiguous_snapshots=set();ambiguous_tables=set();tables={};workers=[]
    building_tables={};ambiguous_building_tables=set();building_states={};decisions=[];custom_fields={};writes=[]
    focus_trace={};ambiguous_focus=set()
    filenames=['events.bin','snapshots.bin']
    for name in ('checkpoints.bin','checkpoints.previous.bin','markers.bin','evidence.bin'):
        if name in manifest.get('files',[]) or (folder/name).exists():
            filenames.append(name)
    streams=[records(folder/name,errors) for name in filenames]
    previous=None
    for r in heapq.merge(*streams,key=lambda row:row['seq']):
        filename=Path(r['filename']).name
        if previous is not None and r['seq']==previous['seq'] and filename=='evidence.bin':
            if any(r[k]!=previous[k] for k in r if k not in ('filename','offset')):
                errors.append('conflicting pinned checkpoint frame')
            continue
        previous=r
        counts[r['kind']]+=1
        if r['session']!=manifest['session']:errors.append('record session differs from manifest');continue
        if r['seq']<=last_seq.get(filename,0):errors.append(f'{filename}: non-monotonic sequence');continue
        last_seq[filename]=r['seq']
        key=(r['tick'],r['phase'],r['unit'],r['global_id'])
        if r['kind']=='Arrival' and r['command']!=-1:
            arrivals.setdefault((r['player'],r['command'],r['opcode']),[]).append((r['clock'],r['planned'],r['seq']))
        elif r['kind']=='Field' and (r['opcode'],r['phase'],r['global_id'])==(106,0,1):
            key=(r['tick'],r['player'],r['command'],r['planned'],r['stage'])
            custom_fields.setdefault(key,[]).append(hashlib.sha256(r['payload']).hexdigest())
        elif r['kind'] in ('FocusUnit','SimulationRandom'):
            is_unit=r['kind']=='FocusUnit'
            layout=FOCUS_UNIT if is_unit else SIMULATION_RANDOM
            if len(r['payload'])!=layout.size:
                errors.append('invalid focused trace payload');continue
            key=(r['tick'],r['opcode'],0 if is_unit else r['player'],r['command'],r['planned'],r['stage'],r['unit'])
            if key in focus_trace:ambiguous_focus.add(key)
            values=layout.unpack(r['payload'])
            focus_trace[key]=dict(owner=r['player'],globalId=r['global_id']&0xffffffff,**dict(zip(FOCUS_FIELDS,values))) if is_unit else dict(zip(('cursor','word'),values))
        elif r['kind']=='UnitHash':
            if len(r['payload'])!=12:errors.append('invalid unit hash length');continue
            if key in hashes:ambiguous_hashes.add(key)
            hashes[key]=r['payload']
        elif r['kind']=='Checksum':
            key=(r['tick'],r['phase'],r['planned'])
            if len(r['payload'])!=56:errors.append('invalid aggregate length');continue
            if key in checksums:ambiguous_checksums.add(key)
            checksums[key]=r['payload']
        elif r['kind']=='UnitChecksumTable':
            key=(r['tick'],r['phase'],r['planned'])
            if len(r['payload'])!=UNIT_CHECKSUMS.size or (r['phase'],r['stage']) not in ((10,0),(13,1)):
                errors.append('invalid unit checksum table');continue
            if key in tables:ambiguous_tables.add(key)
            tables[key]=(r['seq'],r['payload'])
        elif r['kind']=='BuildingChecksumTable':
            key=(r['tick'],r['phase'],r['planned'])
            if len(r['payload'])!=BUILDING_CHECKSUMS.size or (r['phase'],r['stage']) not in ((10,0),(13,1)):
                errors.append('invalid building checksum table');continue
            if key in building_tables:ambiguous_building_tables.add(key)
            building_tables[key]=r['payload']
        elif r['kind']=='BuildingState':
            key=(r['tick'],r['phase'],r['planned'])
            if len(r['payload'])!=BUILDING_SIZE or r['phase']!=10 or r['stage']!=0 or not 1<=r['unit']<=3999:
                errors.append('invalid building state');continue
            if struct.unpack_from('<I',r['payload'],0xd8)[0]!=(r['global_id']&0xffffffff):
                errors.append('building header and record identities differ');continue
            building_states.setdefault(r['unit'],[]).append((key,r['command']&0xffffffff,r['payload']))
        elif r['kind']=='WorkerAssignment':
            if len(r['payload'])!=WORKER.size or r['phase']!=11 or r['stage'] not in (0,1,2) or not 1<=r['player']<=8:
                errors.append('invalid worker assignment frame');continue
            global_id,work_global,kind,pending,workplace,state,work_mode,alive,x,y,tx,ty=WORKER.unpack(r['payload'])
            if not global_id or global_id!=(r['global_id']&0xffffffff) or not 1<=r['unit']<=9999:
                errors.append('invalid worker assignment identity');continue
            workers.append(dict(sequence=r['seq'],tick=r['tick'],player=r['player'],slot=r['unit'],globalId=global_id,
                transition=('enter','change','exit')[r['stage']],unitType=kind,pendingType=pending,workplace=workplace,
                workplaceGlobalId=work_global,state=state,workMode=work_mode,alive=alive,tile=[x,y],target=[tx,ty]))
        elif r['kind'] in ('WorkerDecision','WorkerEntrance'):
            if len(r['payload'])!=WORKER_DECISION.size or r['phase']!=11 or not 1<=r['unit']<=3999:
                errors.append('invalid native worker decision');continue
            result,requested,expansion,cursor,x,y=WORKER_DECISION.unpack(r['payload'])
            decisions.append(dict(sequence=r['seq'],tick=r['tick'],kind=r['kind'],player=r['player'],building=r['unit'],
                buildingGlobalId=r['global_id']&0xffffffff,role=r['command'],ordinal=r['planned'],calls=r['stage'],
                result=result,requested=requested,expansion=expansion,cursor=cursor,entrance=[x,y]))
        elif r['kind'] in WRITE_FIELDS or r['kind']=='CommandBuildingDelta':
            write=parse_write(r)
            if write is None:
                errors.append('invalid write observation');continue
            writes.append(write)
        elif r['kind'] in ('WorldUnit','Unit'):
            key=(r['kind'],)+key+(r['stage'],)
            if key in snapshots:duplicate+=1;ambiguous_snapshots.add(key)
            if r['stage'] not in ((0,1) if r['kind']=='WorldUnit' else (0,1,4,5)):
                errors.append('invalid unit snapshot stage');continue
            expected=1168 if r['stage']%2==0 else 1000
            if len(r['payload'])!=expected:errors.append('invalid unit snapshot length');continue
            if expected==1168 and struct.unpack_from('<i',r['payload'],0x98)[0]!=r['global_id']:
                errors.append('unit identity differs between header and copied record');continue
            value=normalize_record(r['payload']) if expected==1168 else r['payload']
            reference=(hashlib.sha256(value).digest(),r['filename'],r['offset'],len(r['payload']))
            snapshots[key]=reference
            if r['kind']=='Unit':
                repair_key=(r['tick'],r['phase'],r['unit'],r['player'],r['command'])
                if r['stage']==0 or repair_key not in pending_repairs:
                    group=dict(tick=r['tick'],unit=r['unit'],command=r['command'],startSequence=r['seq'],oldGlobal=r['global_id'] if r['stage']==0 else None,parts={})
                    pending_repairs[repair_key]=group;repair_groups.append(group)
                group=pending_repairs.get(repair_key)
                if group is not None:
                    group['parts'][r['stage']]=reference
                    if r['stage']==4:group['finalGlobal']=r['global_id']
                    if r['stage']==5:pending_repairs.pop(repair_key,None)
            else:series.setdefault(('WorldUnit',r['tick'],r['phase']),{}).setdefault(r['unit'],set()).add(r['stage'])
        elif r['kind']=='Dispatch' and r['phase']==0 and r['stage']==0:
            key=(r['player'],r['command'],r['opcode'])
            commands.setdefault(key,[]).append((r['tick'],r['planned']))
            execution_clocks.setdefault(key,[]).append(r['clock'])
            if r['opcode']==54:
                active_incident=dict(attempt=len(incidents)+1,startSequence=r['seq'],startTick=r['tick'],state='no-observed-end',units=[])
                incidents.append(active_incident)
        elif r['kind']=='Dispatch' and r['phase']==0 and r['stage']==1 and r['opcode'] in (67,89):
            if active_incident is not None:
                active_incident.update(endSequence=r['seq'],endTick=r['tick'],state='finished' if r['opcode']==67 else 'aborted')
                active_incident=None
        elif r['kind'] in ('ForcedRun','Fault','CategoryFlags'):
            flag={k:v for k,v in r.items() if k not in ('payload','filename','offset')}
            if r['kind']=='CategoryFlags':flag['categoryFlags']=list(r['payload'])
            flags.append(flag)
        if r['kind']=='UnitHash':series.setdefault(('UnitHash',r['tick'],r['phase']),{}).setdefault(r['unit'],set()).add(0)
    expected=manifest.get('coverage',{}).get('requestedUnitSlots',9999)
    coverage=[]
    for key,slots in sorted(series.items()):
        complete=sum((0 in stages and (key[0]=='UnitHash' or 1 in stages)) for stages in slots.values())
        all_slots=set(slots)==set(range(1,expected+1))
        coverage.append(dict(kind=key[0],tick=key[1],phase=key[2],slots=len(slots),completeSlots=complete,expectedSlots=expected,
                             allRequestedSlotsPresent=all_slots,allRequestedDataPresent=all_slots and complete==expected))
    repairs=[]
    for group in repair_groups:
        parts=group.pop('parts');group['recordEndpointsPresent']=0 in parts and 4 in parts
        group['pathEndpointsPresent']=1 in parts and 5 in parts
        if group['recordEndpointsPresent']:
            x,y=read_snapshot(parts[0]),read_snapshot(parts[4])
            offsets=gameplay_offsets(x,y)
            group.update(changedGameplayBytes=len(offsets),wireOffsets=[hex(i) for i in offsets[:64]],
                         byteChanges=[dict(wireOffset=hex(i),before=f'{x[i]:02x}',after=f'{y[i]:02x}') for i in offsets[:64]],
                         identityChanged=group['oldGlobal']!=group.get('finalGlobal'))
        if group['pathEndpointsPresent']:group['storedPathChanged']=parts[1][0]!=parts[5][0]
        for incident in reversed(incidents):
            if incident['startSequence']<=group['startSequence']<=incident.get('endSequence',float('inf')):
                group['resyncStartSequence']=incident['startSequence']
                if group['unit'] not in incident['units']:incident['units'].append(group['unit'])
                break
        repairs.append(group)
    matched=sorted(arrivals.keys()&commands.keys());frequency=manifest.get('clockFrequency')
    receipt_samples=[]
    for key in matched[:128]:
        first=min(arrivals[key]);executed=execution_clocks[key][0]
        receipt_samples.append(dict(sourceCommandOpcode=key,arrivalSequence=first[2],arrivalPlannedTick=first[1],execution=commands[key][0],
                                    localCaptureDeltaSeconds=(executed-first[0])/frequency if frequency else None))
    arrival_coverage=dict(matchedCommands=len(matched),arrivalWithoutObservedExecution=len(arrivals.keys()-commands.keys()),
                          executionWithoutObservedArrival=len(commands.keys()-arrivals.keys()),samples=receipt_samples,
                          limits='Only ordinary inner headers. Local sender normally has no wire receipt. Times are local capture points, not network latency; compression/special packets remain raw.')
    return dict(folder=str(folder),manifest=manifest,errors=errors,counts=dict(counts),hashes=hashes,snapshots=snapshots,
                checksums=checksums,tables=tables,workers=workers,commands=commands,flags=flags,duplicateSnapshots=duplicate,repairs=repairs,snapshotCoverage=coverage,incidents=incidents,arrivalCoverage=arrival_coverage,
                buildingTables=building_tables,buildingStates=building_states,workerDecisions=decisions,customFields=custom_fields,writes=writes,
                focusTrace=focus_trace,ambiguousFocus=ambiguous_focus,
                ambiguous=dict(hashes=ambiguous_hashes,checksums=ambiguous_checksums,snapshots=ambiguous_snapshots,tables=ambiguous_tables,buildingTables=ambiguous_building_tables))

def read_snapshot(reference):
    with Path(reference[1]).open('rb') as f:
        f.seek(reference[2]);data=f.read(reference[3])
        if len(data)!=reference[3]:raise ValueError('snapshot changed since indexing')
        return data

def parse_write(r):
    kind=r['kind']; stage=r['stage']; payload=r['payload']
    if kind in ('CommandCoverage','CommandBuildingDelta'):
        if (r['phase'],r['opcode'])!=(0,106):return None
    elif r['phase']!=11:return None
    if kind=='CommandBuildingDelta':
        if stage==0 and 1<=r['unit']<=3999:
            fields=tuple(prefix+name for prefix in ('before_','after_') for name in BUILDING_FIELDS)
        elif stage==1 and 0<=r['unit']<4000:
            fields=('beforeState','beforeProgress','afterState','afterProgress')
        else:return None
    else:fields=WRITE_FIELDS[kind]
    if len(payload)!=4*len(fields):return None
    values=dict(zip(fields,struct.unpack(f'<{len(fields)}i',payload)))
    if kind=='WorkerInputs':
        if values['selected']>0:outcome='assigned'
        elif values['accessCalls']==0:outcome='no-eligible-worker'
        elif values['firstX']==values['firstY']==0:outcome='no-valid-entrance'
        else:outcome='unclassified'
        values['outcome']=outcome
    return dict(sequence=r['seq'],kind=kind,tick=r['tick'],player=r['player'],command=r['command'],planned=r['planned'],
                slot=r['unit'],globalId=r['global_id']&0xffffffff,stage=stage,values=values)

def gameplay_offsets(x,y):
    return ([i for i in range(0x8c,1168) if not 0x41c<=i<0x424 and x[i]!=y[i]]+
            [i for i in range(0x3c,0x48) if x[i]!=y[i]])

def compare_buildings(a,b):
    shared=sorted((a['buildingTables'].keys()&b['buildingTables'].keys())-a['ambiguous']['buildingTables']-b['ambiguous']['buildingTables'])
    details=[]
    def state(data,slot,key,checksum):
        candidates=[(tick,tag,value) for tick,tag,value in data['buildingStates'].get(slot,()) if tick<=key and
                    tick not in data['ambiguous']['buildingTables'] and tick in data['buildingTables']]
        if not candidates:return None,None
        tick,tag,value=candidates[-1]
        if tag!=checksum or any(struct.unpack_from('<I',table,(slot-1)*4)[0]!=tag
                               for point,table in data['buildingTables'].items() if tick<=point<=key):
            return None,None
        return tick,value
    def describe(key,row):
        if row is None:return None
        u16=lambda offset:struct.unpack_from('<H',row,offset)[0]
        return dict(sampleTick=key[0],globalId=struct.unpack_from('<I',row,0xd8)[0],buildingType=u16(0xd2),
                    owner=u16(0xd6),tile=[u16(0xee),u16(0xf0)],raw0192=u16(0x192))
    for key in shared:
        left,right=a['buildingTables'][key],b['buildingTables'][key]
        if left==right:continue
        differences=[(slot,x,y) for slot,(x,y) in enumerate(zip(BUILDING_CHECKSUMS.unpack(left),BUILDING_CHECKSUMS.unpack(right)),1) if x!=y]
        slots=[]
        for slot,x,y in differences[:64]:
            tk_a,row_a=state(a,slot,key,x);tk_b,row_b=state(b,slot,key,y)
            evidence=dict(slot=slot,hostChecksum=x,clientChecksum=y,host=describe(tk_a,row_a),client=describe(tk_b,row_b))
            if row_a is not None and row_b is not None:
                offsets=[i for i in (*range(0x10,0x14),*range(0x20,0x22),*range(0x48,0x5c),*range(0xd0,0x32c))
                         if not 0x2fc<=i<0x2fe and row_a[i]!=row_b[i]]
                evidence['changedChecksumBytes']=len(offsets)
                evidence['byteChanges']=[dict(offset=hex(i),host=row_a[i],client=row_b[i]) for i in offsets[:64]]
            slots.append(evidence)
        details.append(dict(type='native-building-checksum-table',identity=key,tick=key[0],differingSlotCount=len(differences),buildings=slots))
    return len(shared),details

def checksum_windows(a,b,shared):
    attempts_a=collections.Counter(v['startTick'] for v in a['incidents'])
    attempts_b=collections.Counter(v['startTick'] for v in b['incidents'])
    unique_b={v['startTick']:v for v in b['incidents'] if attempts_b[v['startTick']]==1}
    def lower_bounds(incidents):
        boundary=0;result={}
        for incident in incidents:
            result[incident['startSequence']]=boundary
            boundary=incident.get('endSequence',incident['startSequence'])
        return result
    bounds_a,bounds_b=lower_bounds(a['incidents']),lower_bounds(b['incidents'])
    windows=[]
    for left in a['incidents']:
        tick=left['startTick'];right=unique_b.get(tick)
        if right is None or attempts_a[tick]!=1:
            continue
        # Never reuse a checkpoint from before an intervening repair on either peer.
        lower_a=bounds_a[left['startSequence']];lower_b=bounds_b[right['startSequence']]
        checkpoints=[key for key in shared if key[1]==10 and
                     lower_a<a['tables'][key][0]<left['startSequence'] and lower_b<b['tables'][key][0]<right['startSequence']]
        repaired=set(left['units'])|set(right['units'])
        checksum_only=set()
        if checkpoints:
            key=checkpoints[-1]
            host=UNIT_CHECKSUMS.unpack(a['tables'][key][1])
            client=UNIT_CHECKSUMS.unpack(b['tables'][key][1])
            checksum_only={slot for slot,(x,y) in enumerate(zip(host,client),1) if x!=y and slot not in repaired}
        units=[]
        checksum_slots=[]
        for slot in (sorted(repaired)+sorted(checksum_only))[:128]:
            if not 1<=slot<=UNIT_CHECKSUMS.size//4:continue
            last_equal=first_different=None
            offset=(slot-1)*4
            for key in checkpoints:
                av=struct.unpack_from('<I',a['tables'][key][1],offset)[0]
                bv=struct.unpack_from('<I',b['tables'][key][1],offset)[0]
                if av!=bv:
                    first_different=key[0];break
                last_equal=key[0]
            entry=dict(slot=slot,lastMatchingTick=last_equal,firstDifferentTick=first_different)
            (units if slot in repaired else checksum_slots).append(entry)
        window=dict(resyncTick=tick,comparedRegularCheckpoints=len(checkpoints),repairedSlots=units)
        if checksum_only:
            window.update(checksumOnlySlots=checksum_slots,checksumOnlySlotCount=len(checksum_only))
        if a.get('workers') or b.get('workers'):
            window['workerTrace']=worker_trace(a,b,left,right,units+checksum_slots)
        decisions=compare_worker_decisions(a,b,left,right,window.get('workerTrace'))
        if decisions:
            window['nativeWorkerDecisionDifferences']=decisions
        writes=compare_writes(a,b,left,right)
        if writes:
            window['writeObservations']=writes
        windows.append(window)
    return windows

def compare_writes(a,b,left,right):
    def collect(data,incident):
        start=incident['startTick']-1200
        groups={}
        for row in data.get('writes',[]):
            if not (start<=row['tick']<=incident['startTick'] and row['sequence']<incident['startSequence']):continue
            key=tuple(row[k] for k in ('tick','kind','player','command','planned','slot','stage'))
            groups.setdefault(key,[]).append(dict(row['values'],globalId=row['globalId']))
        return groups
    host,client=collect(a,left),collect(b,right)
    def comparable(values):
        return [{k:v for k,v in row.items() if k not in ('view','beforeView','afterView')} for row in values]
    output=collections.defaultdict(list)
    for key in sorted(host.keys()|client.keys()):
        x,y=host.get(key,[]),client.get(key,[])
        limited=(key[1]=='TerrainCoverage' and any(v['limit']!=0 for v in x+y)) or (
            key[1]=='CommandCoverage' and any(v['changedBuildings']!=v['savedBuildings'] or
                                                v['changedVegetation']!=v['savedVegetation'] for v in x+y))
        if not limited and comparable(x)==comparable(y):
            continue
        if len(output[key[1]])>=64:continue
        output[key[1]].append(dict(tick=key[0],player=key[2],command=key[3],planned=key[4],slot=key[5],
                                   stage=key[6],host=x,client=y,missingObservation=not x or not y))
    return dict(output)

def compare_worker_decisions(a,b,left,right,trace):
    start=trace['fromTick'] if trace else left['startTick']-200
    def collect(data,incident):
        groups={}
        for row in data.get('workerDecisions',[]):
            if not (start<=row['tick']<=incident['startTick'] and row['sequence']<incident['startSequence']):
                continue
            key=tuple(row[name] for name in ('tick','player','buildingGlobalId','building','role','ordinal'))
            groups.setdefault(key,[]).append({k:row[k] for k in ('kind','calls','result','requested','expansion','cursor','entrance')})
        return groups
    host,client=collect(a,left),collect(b,right)
    focused=set(trace['workplaceGlobalIds']) if trace else set()
    keys=sorted(host.keys()|client.keys(), key=lambda k:(k[2] not in focused,k))
    return [dict(tick=k[0],player=k[1],buildingGlobalId=k[2],building=k[3],role=k[4],ordinal=k[5],
                 host=host.get(k,[]),client=client.get(k,[]),missingObservation=k not in host or k not in client)
            for k in keys if host.get(k)!=client.get(k)][:128]

def worker_trace(a,b,left,right,units):
    candidates={v['slot'] for v in units}
    previous=[v['lastMatchingTick'] for v in units if v['lastMatchingTick'] is not None]
    start=min(previous) if previous else left['startTick']-200
    def nearby(data,incident):
        return [v for v in data['workers'] if v['sequence']<incident['startSequence'] and v['tick']<=incident['startTick']]
    history_a,history_b=nearby(a,left),nearby(b,right)
    # Include the other candidates linked to a repaired unit's workplace.
    def linked_workplaces(history):
        before={};during=set()
        for row in history:
            if row['slot'] not in candidates:continue
            if row['tick']<start:before[row['slot']]=row
            elif row['workplaceGlobalId']:during.add((row['player'],row['workplaceGlobalId']))
        return during|{(v['player'],v['workplaceGlobalId']) for v in before.values() if
                       v['transition']!='exit' and v['workplaceGlobalId']}
    workplaces=linked_workplaces(history_a)|linked_workplaces(history_b)
    def entries(history):
        prior={};recent=[]
        for row in history:
            if row['slot'] not in candidates and (row['player'],row['workplaceGlobalId']) not in workplaces:
                continue
            if row['tick']<start:prior[row['slot']]=row
            else:recent.append(row)
        return dict(beforeWindow=list(prior.values())[-128:],transitions=recent[:256],omittedTransitions=max(0,len(recent)-256))
    return dict(fromTick=start,workplaceGlobalIds=sorted({workplace for _,workplace in workplaces}),
                host=entries(history_a),client=entries(history_b))

def compare_focus(a,b):
    left,right=a.get('focusTrace',{}),b.get('focusTrace',{})
    shared=left.keys()&right.keys()
    ambiguous=a.get('ambiguousFocus',set())|b.get('ambiguousFocus',set())
    matched={}; first={}; commands=[]
    for key in sorted(shared-ambiguous):
        tick,opcode,player,command,planned,stage,slot=key
        x,y=left[key],right[key]
        changes={field:{'host':x[field],'client':y[field]} for field in x if x[field]!=y[field]}
        subject=('unit',slot) if slot else ('random',stage)
        if changes and subject not in first:
            first[subject]=dict(tick=tick,opcode=opcode,player=player,command=command,scheduledTick=planned,
                                stage=stage,slot=slot,lastMatchingTick=matched.get(subject),changes=changes)
        elif not changes:
            matched[subject]=tick
        if opcode in (25,28,41,106) and stage==2 and len(commands)<256:
            before=key[:5]+(1,slot)
            if before in shared and before not in ambiguous:
                commands.append(dict(tick=tick,opcode=opcode,player=player,command=command,
                                     hostBefore=left[before],hostAfter=x,clientBefore=right[before],clientAfter=y))
    return dict(compared=len(shared-ambiguous),onlyHost=len(left.keys()-right.keys()),onlyClient=len(right.keys()-left.keys()),
                ambiguous=len(shared&ambiguous),firstDifferences=list(first.values()),commandRandom=commands)


def compare(a,b):
    identity_a=a['manifest']['identity'];identity_b=b['manifest']['identity']
    # Session IDs are LOCAL. Never equate them across machines.
    warnings=[]
    if not a['manifest'].get('complete') or not b['manifest'].get('complete'):warnings.append('at least one package is incomplete or completion is unknown')
    if a['errors'] or b['errors']:warnings.append('input errors: compare only validated captured frames')
    if any(a['ambiguous'].values()) or any(b['ambiguous'].values()):warnings.append('repeated observation identity: ambiguous state comparisons are skipped; individual repairs remain listed')
    for field in ('nativeHash','managedHash','startKind','file'):
        if not identity_a.get(field) or not identity_b.get(field) or identity_a.get(field)!=identity_b.get(field):warnings.append(f'different or unresolved identity: {field}')
    def participant_map(identity):
        return sorted(tuple(json.dumps(v.get(k),sort_keys=True) for k in ('player','steam','ai')) for v in identity.get('participants',[]))
    if not identity_a.get('participants') or not identity_b.get('participants'):warnings.append('participant mapping unavailable')
    elif participant_map(identity_a)!=participant_map(identity_b):warnings.append('participant mapping differs; source-player command identities may not be comparable')
    plugins_a={v['guid']:(v['version'],v['sha256']) for v in identity_a.get('plugins',[])}
    plugins_b={v['guid']:(v['version'],v['sha256']) for v in identity_b.get('plugins',[])}
    if plugins_a!=plugins_b:warnings.append('component sets differ; local-only mods can legitimately differ')
    incompatible=not identity_a.get('nativeHash') or identity_a.get('nativeHash')!=identity_b.get('nativeHash')
    for field in ('unitWirePrefix','unitRecord','pathBytes'):
        va=a['manifest'].get('coverage',{}).get(field);vb=b['manifest'].get('coverage',{}).get(field)
        if va is not None and vb is not None and va!=vb:incompatible=True
    if incompatible:
        return dict(verdict='incompatible-capture-contracts',earliestObservedTick=None,warnings=warnings,mismatches=[],focusUnitIds=[],
                    limits='No state comparison across different or unresolved native/layout contracts.')
    mismatches=[]
    compared=0
    compared_buildings,building_differences=compare_buildings(a,b)
    compared+=compared_buildings
    mismatches.extend(building_differences)
    shared_tables=sorted((a['tables'].keys()&b['tables'].keys())-a['ambiguous']['tables']-b['ambiguous']['tables'])
    compared+=len(shared_tables)
    for key in shared_tables:
        av,bv=a['tables'][key][1],b['tables'][key][1]
        if av==bv:continue
        slots=[i for i,(x,y) in enumerate(zip(UNIT_CHECKSUMS.unpack(av),UNIT_CHECKSUMS.unpack(bv)),1) if x!=y]
        mismatches.append(dict(type='native-unit-checksum-table',identity=key,tick=key[0],differingSlotCount=len(slots),slots=slots[:128]))
    def unit_identities(data):
        result={}
        for key in data['hashes']:
            if key not in data['ambiguous']['hashes']:result.setdefault(key[:3],set()).add(key[3])
        for key in data['snapshots']:
            if key[0]=='WorldUnit' and key[-1]==0 and key not in data['ambiguous']['snapshots']:
                result.setdefault(key[1:4],set()).add(key[4])
        return result
    ids_a,ids_b=unit_identities(a),unit_identities(b)
    ambiguous_slots={k for data in (ids_a,ids_b) for k,values in data.items() if len(values)!=1}
    if ambiguous_slots:warnings.append('multiple unit identities at one tick/phase: affected slots are not comparable')
    for label,field in (('unit-hash','hashes'),('category-checksum','checksums'),('command-execution','commands')):
        shared=a[field].keys()&b[field].keys()
        shared-=a['ambiguous'].get(field,set())|b['ambiguous'].get(field,set())
        if field=='hashes':shared={k for k in shared if k[:3] not in ambiguous_slots}
        compared+=len(shared)
        for k in sorted(shared):
            if a[field][k]!=b[field][k]:
                tick=min(v[0] for values in (a[field][k],b[field][k]) for v in values) if field=='commands' else k[0]
                mismatches.append(dict(type=label,identity=k,tick=tick))
    missing={field:dict(onlyA=len(a[field].keys()-b[field].keys()),onlyB=len(b[field].keys()-a[field].keys())) for field in ('hashes','checksums','commands')}
    fields_a,fields_b=a.get('customFields',{}),b.get('customFields',{})
    shared_fields=fields_a.keys()&fields_b.keys()
    comparable_fields=[k for k in sorted(shared_fields) if len(fields_a[k])==len(fields_b[k])==1]
    compared+=len(comparable_fields)
    mismatches.extend(dict(type='executed-custom-chore-field',identity=k,tick=k[0]) for k in comparable_fields if fields_a[k]!=fields_b[k])
    # Different Global-IDs in the same comparable slot are evidence themselves. Including
    # Global-ID in the primary key must not hide the divergence as merely absent coverage.
    for key in sorted(ids_a.keys()&ids_b.keys()):
        if key in ambiguous_slots:continue
        compared+=1
        if len(ids_a[key])==len(ids_b[key])==1 and ids_a[key]!=ids_b[key]:
            mismatches.append(dict(type='unit-identity',identity=key,tick=key[0],globalA=sorted(ids_a[key]),globalB=sorted(ids_b[key])))
    shared_snapshots=a['snapshots'].keys()&b['snapshots'].keys()
    shared_snapshots-=a['ambiguous']['snapshots']|b['ambiguous']['snapshots']
    # Repair endpoints are operation-local, not common world checkpoints. Single-package
    # repair differences remain available, but same-tick repairs are not peer snapshots.
    shared_snapshots={k for k in shared_snapshots if k[0]=='WorldUnit' and k[1:4] not in ambiguous_slots}
    compared+=len(shared_snapshots)
    for key in sorted(shared_snapshots):
        if a['snapshots'][key][0]==b['snapshots'][key][0]:continue
        x=read_snapshot(a['snapshots'][key]);y=read_snapshot(b['snapshots'][key])
        if key[-1]%2==0:
            if len(x)!=1168 or len(y)!=1168:continue
            nx,ny=normalize_record(x),normalize_record(y)
            if nx!=ny:
                offsets=gameplay_offsets(x,y)
                mismatches.append(dict(type='unit-record',identity=key,tick=key[1],wireOffsets=[hex(i) for i in offsets[:64]],
                                       note='Extender GameUnit offset = wire offset - 4; remaining differences may be truncated'))
        elif x!=y:mismatches.append(dict(type='stored-path',identity=key,tick=key[1]))
    earliest=min((v['tick'] for v in mismatches),default=None)
    focus=set()
    for value in mismatches:
        if value['type'] in ('unit-hash','unit-identity'):focus.add(value['identity'][2])
        elif value['type'] in ('unit-record','stored-path'):focus.add(value['identity'][3])
        elif value['type']=='native-unit-checksum-table':focus.update(value['slots'])
    earliest_state=min((v['tick'] for v in mismatches if v['type'] not in ('command-execution','executed-custom-chore-field')),default=None)
    first_state_writes={}
    if earliest_state is not None and (a.get('writes') or b.get('writes')):
        boundary=dict(startTick=earliest_state,startSequence=float('inf'))
        first_state_writes=compare_writes(a,b,boundary,boundary)
    return dict(verdict='observed-difference' if mismatches else ('no-difference-in-comparable-captured-data' if compared else 'insufficient-comparable-data'),
                earliestObservedTick=earliest,warnings=warnings,coverageDifferences=missing,
                earliestObservedWorldStateTick=earliest_state,
                firstWorldDifferenceEvidence=first_state_writes,
                comparedNativeUnitTables=len(shared_tables),comparedNativeBuildingTables=compared_buildings,unitChecksumWindows=checksum_windows(a,b,shared_tables),
                mismatches=mismatches,focusUnitIds=sorted(focus),comparedObservations=compared,
                focusedTrace=compare_focus(a,b),
                customChoreFields=dict(compared=len(comparable_fields),onlyHost=len(fields_a.keys()-fields_b.keys()),
                                      onlyClient=len(fields_b.keys()-fields_a.keys()),ambiguous=len(shared_fields)-len(comparable_fields)),
                limits='No automatic root-cause proof. Explicit folder choice does not prove same mission. Host is the repair source, not necessarily correct.')

def summary(a):
    result={k:a[k] for k in ('folder','manifest','errors','counts','flags','duplicateSnapshots','repairs','snapshotCoverage','incidents','arrivalCoverage')}
    result['repairInterpretation']='Observed correction, not proof of the original faulty write. Raw wire offsets use a four-byte prefix before GameUnit.'
    result['nativeUnitTables']=len(a['tables'])
    result['workerTransitions']=len(a['workers'])
    result['nativeBuildingTables']=len(a['buildingTables'])
    return result

def main():
    p=argparse.ArgumentParser(description=__doc__)
    p.add_argument('session',nargs='+',help='One explicit session folder, or host and client folders')
    p.add_argument('--output',help='Write JSON report to this separate file; default stdout')
    args=p.parse_args()
    if len(args.session) not in (1,2):p.error('choose exactly one or two explicit session folders')
    try:
        loaded=[load(v) for v in args.session]
        result=dict(sessions=[summary(v) for v in loaded])
        if len(loaded)==2:result['comparison']=compare(*loaded)
        text=json.dumps(result,indent=2,ensure_ascii=False)+'\n'
        if args.output:
            output=Path(args.output).resolve()
            for folder in map(lambda v:Path(v).resolve(),args.session):
                if output==folder or folder in output.parents:raise ValueError('report must be outside input session folders')
            if output.exists():raise ValueError('refusing to overwrite an existing report')
            output.write_text(text,encoding='utf-8')
        else:print(text,end='')
    except (ValueError,OSError,json.JSONDecodeError) as ex:p.exit(2,str(ex)+'\n')

if __name__=='__main__':main()
