# Ranged aim and random deviation [Scope: Vanilla]

Canonical installed CrusaderDE.dll, SHA-256
FBCB93195FC7EFCA9BDAC5204852EFDD76F9818F59A6711750D77C9CEF2831E2.
RVA observations from the current semantic export and x64 disassembly.
Fields relative to manager 67E8400 + shooter or target slot * 490 (hex).

- 180590 (24 calls in 15 functions, including 13F540, 141DA0, 1520D0
  and 1535F0) takes the manager, shooter slot, target slot and speed.
  Target -1 passes +716/+718/+71A to 1971A0. Otherwise state +74E=2
  selects movement prediction including +9A2. Stationary targets use
  +71C/+71E multiplied by eight plus four, with height +712 plus +714.
- 180800 compares shooter +712 with intended height +71A. Ordinary
  downhill and level shots bypass the elevation draw. Weapon exceptions
  include downhill penalties 20 (39/61), 50 (40), 60 (41), 10 (77).
  Uphill difference above 75 adds half the difference before the final
  cap of 280. At 1808A8 EDI is the positive penalty and RBX the shooter.
- 1808A8 reads the signed word at 856A6D2. 1808B6 advances the stream
  via 7530 (cursor 856A6D0+9C48, wraps at 20000, replaces that word).
  1808CC..1808DD finishes a signed remainder modulo 300. Remainder
  >= penalty exits at 1809C1. Otherwise 1808DE uses low bits to select
  lateral or vertical error. EDI still affects magnitude after comparison.
- 1971A0 has two direct callers (1805E4, 18FD18). It consumes a separate
  draw at 197212. Weapon-specific offsets, height clamp to [8,250] and
  distance corrections precede 19754F. RBP points to the shooter, EDI
  and EBX hold requested X/Y, R8D/R9D signed offsets and R11D height.
  Original height is the fifth argument at RSP+50. Facing +90C selects
  rotation for octants 0..7. 197664 stores final +716/+718/+71A.
- Neither aim step covers projectile creation at 9B2B0, including
  additional coordinate variation for projectile types 27 and 32.
