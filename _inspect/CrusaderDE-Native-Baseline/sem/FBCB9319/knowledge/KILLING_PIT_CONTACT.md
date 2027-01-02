# Killing pit contact [Scope: Vanilla]

Canonical installed CrusaderDE.dll, SHA-256
FBCB93195FC7EFCA9BDAC5204852EFDD76F9818F59A6711750D77C9CEF2831E2.
RVA observations from the current xrefs.jsonl and x64 disassembly.

- The only direct code reference to C70B0 is 185BF6 in 1855A0 during
  actual movement. The speculative substep skips it. RCX is building
  manager 64CCBB0 and EDX the unit slot.
- C70D3 sets R8 to unit slot times 490h. C70DA loads the current tile
  from 67E8B2C + R8. C70E2 gets its building slot at 4B6AA50 + tile*2.
  C713F..C7148 makes R9 the building manager plus slot times 32Ch.
- The initial mode guards, unit types 2Ah/2Bh and player tests can
  skip the contact. C7149 requires type 43h, C7158 requires +174 zero.
  C7167..C71BC further checks +984 with type 57h exception, team
  equality via 37EDF3C, +8F8 and type 55h. No other building type
  reaches this subtraction.
- C71BD..C71D7 loads HP at 67E8E20 + R8, sets R10D to one,
  subtracts 18000 and stores. C71D8 tests the result before the death
  transition. Both paths refresh the health display and mark R9+174
  at C724B. R8 never holds a building offset at the subtraction.
  Resolve the source with the current tile, checking type, global
  identity and actual building owner.
