# Regular melee contact (FBCB9319)

Image SHA256 FBCB93195FC7EFCA9BDAC5204852EFDD76F9818F59A6711750D77C9CEF2831E2.
RVA observations from the canonical game image and the semantic C export.

* 182B00 advances the unit clock at 183CCF, independently advances the sprite
  timer through 183CE7, then calls 195170 at 184043 before type dispatch.
* 195170 checks melee eligibility and status, searches the local tiles, checks
  the existing target slot +996 and serial +998, compares height and calls
  188A20. New and retained contact converge at 195BAF. State 106 and a timer
  reset are conditional. The strike at 195C55 does not depend on frame +908
  or the +6A8 advance flag. Both entry branches target 195C40. No direct
  branch enters the interior of 195C40..195C59.
* RSI is the manager, RDI the offset of the actor (stride 490h).
  195C40 reads the signed target slot into R8D, clears R9D, reads the active
  slot at 9302C4 into EDX, copies RSI to RCX and calls 199110. The seven
  pushes and C0h frame leave RSP aligned. 195C5A jumps to the cookie check
  at 195C7A. No volatile result is used. Retain the damage entry detour for
  Script Extender events and the native body for fear and damage effects.
* 199110 uses the type-pair table at 323230 for a nonpositive argument,
  applies fear at 180560 where applicable and records the last attacker.
  199235 applies damage, positive HP returns zero. Death marks +8F8 before
  state handling. For repeats check serial +6F0, owner +6EE, living state
  +6E4, +8F8 and +A20 on both units and the actor's target again.
* Other callers are independent. 1AD64/1ADD4 and tail dispatch from 198ED0
  use forced damage. 1879D5 is the area loop called from 174F90 on a frame
  event. It passes a positive explicit amount for each qualifying victim.
  Direct API calls to 199110 are not ordinary contact ticks either.

Recheck these paths on a new DLL. Repeat the executable fixture, live duel
and MP repair. Neither a changed sprite speed nor a scaled damage number
demonstrates a changed frequency of contact events.
