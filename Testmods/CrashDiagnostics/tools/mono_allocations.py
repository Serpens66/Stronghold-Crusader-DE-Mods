"""Decode the fixed-size Windows x64 Unity-Mono allocation journal offline."""
import argparse
from collections import Counter
from datetime import datetime, timedelta, timezone
from pathlib import Path
import re
import struct


_HEADER = struct.Struct("<QQII" + "Q" * 8 + "Q" * 18 + "24x")
_SAMPLE = struct.Struct("<QQQQIIII72s" + "108s" * 6)
_GC_EVENT = struct.Struct("<QQQIIII24x")
_SLOTS = 1536
_GC_SLOTS = 4096
_HEADER_PAGE = 4096
_GC_OFFSET = _HEADER_PAGE + 4 * _SLOTS * _SAMPLE.size
MAX_BYTES = _GC_OFFSET + _GC_SLOTS * _GC_EVENT.size
_FILETIME_EPOCH = datetime(1601, 1, 1, tzinfo=timezone.utc)
_SECTIONS = ("recent", "first", "strongest", "latest")


def _checksum(record):
    digest = 14695981039346656037
    for byte in record[8:]:
        digest = ((digest ^ byte) * 1099511628211) & ((1 << 64) - 1)
    return digest


def _record(data, at, schema):
    raw = data[at:at + schema.size]
    if len(raw) != schema.size:
        return None
    checksum, sequence = struct.unpack_from("<QQ", raw)
    if not sequence or checksum != _checksum(raw):
        return None
    return schema.unpack(raw)


def _time(filetime):
    try:
        return (_FILETIME_EPOCH + timedelta(microseconds=filetime // 10)).isoformat()
    except OverflowError:
        return None


def _label(raw):
    return raw.split(b"\0", 1)[0].decode("utf-8", "replace")


def read_allocations(data):
    """Validate torn records and return small per-window summaries for the report."""
    data = memoryview(data)
    if len(data) > MAX_BYTES:
        raise ValueError("Mono allocation journal exceeds its schema limit")
    match = re.fullmatch(rb"CDMONO1,([a-f0-9]{32})\n\0{23}", data[:64])
    if not match:
        raise ValueError("Unrecognized Mono allocation journal identity")
    headers = [
        h for offset in (64, 64 + _HEADER.size)
        if (h := _record(data, offset, _HEADER)) and h[2] == MAX_BYTES and h[3]
    ]
    if not headers:
        raise ValueError("No complete Mono allocation journal header")
    header = max(headers, key=lambda h: h[1])
    summary = {
        "run": match[1].decode("ascii"),
        "windowsPid": header[3],
        "savedUtc": _time(header[4]),
        "candidates": header[7],
        "rateLimited": header[8],
        "callbackContentionDrops": header[9],
        "stackFailures": header[10],
        "ioError": header[11],
        "windows": {},
    }
    for index, key in enumerate(_SECTIONS):
        event = header[12 + 6 * (index - 1):12 + 6 * index] if index else None
        if index:
            epoch, trigger, first, last, growth, _ = event
            if not epoch:
                continue
        else:
            epoch, last = 0, header[5]
            first = max(1, last - _SLOTS + 1)
        # A corrupt header must never turn a small fixed journal into a long loop.
        if last < first - 1 or last - first >= _SLOTS:
            continue
        samples = []
        lost = 0
        for sequence in range(first, last + 1):
            slot = sequence - first if index else (sequence - 1) % _SLOTS
            offset = _HEADER_PAGE + (index * _SLOTS + slot) * _SAMPLE.size
            record = _record(data, offset, _SAMPLE)
            if not record or record[1:3] != (sequence, epoch) or record[6] > 6:
                lost += 1
                continue
            frames = tuple(filter(None, map(_label, record[9:9 + record[6]])))
            samples.append((record[3], record[5], _label(record[8]), frames))
        sizes = Counter()
        counts = Counter()
        for _, size, obj, frames in samples:
            site = (obj, frames)
            sizes[site] += size
            counts[site] += 1
        window = {
            "samples": len(samples),
            "withStack": sum(bool(sample[3]) for sample in samples),
            "unreadableOrOverwritten": lost,
            "fromUtc": _time(samples[0][0]) if samples else None,
            "untilUtc": _time(samples[-1][0]) if samples else None,
            "top": [{
                "type": obj, "frames": frames, "sampledObjectBytes": count,
                "samples": counts[(obj, frames)],
            } for (obj, frames), count in sizes.most_common(8)],
        }
        if index:
            window.update(triggerUtc=_time(trigger), heapGrowthBytes=growth)
        summary["windows"][key] = window
    events = []
    lost_gc = 0
    for sequence in range(max(1, header[6] - _GC_SLOTS + 1), header[6] + 1):
        offset = _GC_OFFSET + (sequence - 1) % _GC_SLOTS * _GC_EVENT.size
        record = _record(data, offset, _GC_EVENT)
        if not record or record[1] != sequence or record[3] not in (0, 5):
            lost_gc += 1
            continue
        events.append({
            "utc": _time(record[2]), "phase": "start" if not record[3] else "end",
            "generation": record[4], "threadId": record[5],
        })
    summary["gc"] = {
        "starts": sum(event["phase"] == "start" for event in events),
        "ends": sum(event["phase"] == "end" for event in events),
        "unreadableOrOverwritten": lost_gc,
        "firstUtc": events[0]["utc"] if events else None,
        "lastUtc": events[-1]["utc"] if events else None,
        "lastStartUtc": next((e["utc"] for e in reversed(events) if e["phase"] == "start"), None),
        "lastEndUtc": next((e["utc"] for e in reversed(events) if e["phase"] == "end"), None),
    }
    return summary


def render_allocations(summary):
    lines = [
        f"Mono allocations, run={summary['run']}, Windows PID={summary['windowsPid']}",
        f"  Last write {summary['savedUtc']}, I/O status={summary['ioError']}",
        f"  Candidates={summary['candidates']}, rate-limited={summary['rateLimited']}, "
        f"contention drops={summary['callbackContentionDrops']}, stack failures={summary['stackFailures']}",
        f"  GC starts={summary['gc']['starts']}, ends={summary['gc']['ends']}, "
        f"last start={summary['gc']['lastStartUtc']}, last end={summary['gc']['lastEndUtc']}",
    ]
    for name, window in summary["windows"].items():
        lines.append(
            f"  {name}: {window['samples']} samples ({window['withStack']} with stack), "
            f"{window['unreadableOrOverwritten']} unavailable, {window['fromUtc']} to {window['untilUtc']}"
        )
        if window.get("triggerUtc"):
            lines.append(f"    Trigger at {window['triggerUtc']}, heap increase {window['heapGrowthBytes']} bytes")
        for site in window["top"]:
            lines.append(f"    {site['samples']} samples, {site['sampledObjectBytes']} sampled bytes of {site['type']}")
            lines.extend(f"      {frame}" for frame in site["frames"])
    lines.append("  Sample counts and object sizes show allocation paths. They cannot establish object retention.")
    return "\n".join(lines)


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("journal", type=Path)
    parser.add_argument("--verify-probe", action="store_true", help=argparse.SUPPRESS)
    args = parser.parse_args()
    with args.journal.open("rb") as file:
        summary = read_allocations(file.read(MAX_BYTES + 1))
    print(render_allocations(summary))
    if args.verify_probe:
        if summary["ioError"] or summary["gc"]["starts"] < 1 or summary["gc"]["ends"] < 1:
            parser.exit(1, "The test run lacks persisted GC events or reports an I/O failure.\n")
        for name in _SECTIONS:
            window = summary["windows"].get(name, {})
            if not any(frame.endswith("CrashDiagnostics.Tests.MonoProbe:Allocate")
                       for site in window.get("top", []) for frame in site["frames"]):
                parser.exit(1, f"The {name} window lacks the known allocation call stack.\n")


if __name__ == "__main__":
    main()
