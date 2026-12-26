# Run bonus and movement timing [Scope: Vanilla]

Canonical installed CrusaderDE.dll, SHA-256
FBCB93195FC7EFCA9BDAC5204852EFDD76F9818F59A6711750D77C9CEF2831E2.
RVA observations from the current semantic export and x64 disassembly.
Fields relative to manager 67E8400 + slot * 490 (hex).

## State and movement

- Signed word +916 is a task value. Knight 14966E writes -1 during
  a hold, 14969E and 1496E1 clear it. 1496A9 selects animation 81
  and 1496B5 supplies 2 to the store at 1496BA. Other configurable
  immediates occur at 16E7E1, 1734B1 and 17A8A4 with corresponding
  stores at 16E7ED, 1734C2 and 17A8B0.
- Unit tick 182B00 routes +8F6 != 0 through 19AB10 separately.
  At 1841E6 it increments +9AC. 184203..184237 compares elapsed
  (+9AC minus +9A8) against signed +916 plus +9A2 plus +74C.
  A step requires strict greater-than. 184238 updates +9A8.
- 184271..184280 reads the bonus for 184284, the actual call to
  1855A0. The fourth parameter is zero. 1844D5..1844E5 finishes
  the unit snapshot copy and reads it again before 1844EC, the
  speculative call with flag one. These are the only two direct
  calls. 1857AA adds +A2A independently. The inclusive substep loop
  can stop early on terrain, obstruction or a change of state.
- 184571..18458D writes the sum of +9A2, +916 and +74C as a word to
  manager + slot * 12h + B23F66 for interpolation. Tile delay comes
  from 19B260. No interior xrefs to the four read spans in the export.

## Independent readers

- 18069A tests whether a moving target is running. On the other
  terrain branch 1806D9 adds the target bonus to its step delay for
  leading a shot. Neither is the movement tick.
- 1183C7 and 118423 compare manager-relative +916 against zero for
  combat. 195208 uses the positive state to select distance 270
  before the checks leading to the independent +A2A write.
- Reproduce by scanning the canonical .text displacements 916 and
  67E8D16, checking the decoded operands and their containing functions,
  then comparing calls to 1855A0 and branch destinations in xrefs.jsonl.
