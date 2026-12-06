import unittest

import mono_allocations as mono


_RUN = b"ab" * 16
_TIME = 134000000000000000


def _committed(schema, *fields):
    raw = schema.pack(0, *fields)
    return schema.pack(mono._checksum(raw), *fields)


class MonoJournalTests(unittest.TestCase):
    def test_torn_latest_header_and_stale_incident_samples(self):
        data = bytearray(mono._GC_OFFSET)
        data[:41] = b"CDMONO1," + _RUN + b"\n"
        incidents = (7, _TIME, 1, 2, 300 * 1024 * 1024, _TIME) + (0,) * 12
        header = _committed(
            mono._HEADER, 1, mono.MAX_BYTES, 308, _TIME, 2, 0, 3, 0, 0, 0, 0, *incidents
        )
        data[64 + mono._HEADER.size:64 + 2 * mono._HEADER.size] = header
        torn = bytearray(_committed(
            mono._HEADER, 2, mono.MAX_BYTES, 999, _TIME, 2, 0, 3, 0, 0, 0, 0, *incidents
        ))
        torn[64] ^= 0x80
        data[64:64 + mono._HEADER.size] = torn
        for section, epoch in ((0, 0), (1, 7)):
            at = mono._HEADER_PAGE + section * mono._SLOTS * mono._SAMPLE.size
            sample = _committed(
                mono._SAMPLE, 1, epoch, _TIME, 9, 512, 1, 1, b"Mono!System.Byte[]",
                b"Example!Example.Namespace.Feature:Allocate", b"", b"", b"", b"", b"",
            )
            data[at:at + mono._SAMPLE.size] = sample
            stale = _committed(
                mono._SAMPLE, 2, 9, _TIME, 9, 512, 1, 1, b"wrong",
                b"Wrong:Method", b"", b"", b"", b"", b"",
            )
            data[at + mono._SAMPLE.size:at + 2 * mono._SAMPLE.size] = stale

        report = mono.read_allocations(data)
        self.assertEqual(report["windowsPid"], 308)
        self.assertEqual(report["windows"]["recent"]["samples"], 1)
        self.assertEqual(report["windows"]["first"]["unreadableOrOverwritten"], 1)
        self.assertEqual(report["windows"]["first"]["top"][0]["frames"],
                         ("Example!Example.Namespace.Feature:Allocate",))
        self.assertNotIn("Wrong", mono.render_allocations(report))

    def test_rejects_missing_committed_header(self):
        with self.assertRaisesRegex(ValueError, "No complete"):
            mono.read_allocations(b"CDMONO1," + _RUN + b"\n" + b"\0" * 23)
