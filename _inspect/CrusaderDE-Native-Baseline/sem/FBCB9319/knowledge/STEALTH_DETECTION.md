# Stealth detection and combat distance [Scope: Vanilla]

Canonical installed CrusaderDE.dll, SHA-256
FBCB93195FC7EFCA9BDAC5204852EFDD76F9818F59A6711750D77C9CEF2831E2.
RVA observations from the current semantic export and x64 disassembly.
Unit fields below are relative to manager + slot * 0x490.

- 181340 builds opponent lists by allegiance. At 18C485..18C4D3 the list
  provides the observer slot (signed word, R11) and global ID ([RBX]).
  R10 points to the observer record. RSI is the manager.
- 183A63..183AC5 checks mask +A94 against timestamp +9DC and clock.
  The 18C040 branch only writes +8FE. The 18C160 branch and 19A21F
  store AX at +8FE and the manager scratch dword +1C at +A90.
- 18C209 seeds the latter minimum with 100000. 18C4D6..18C557 computes
  distance from +70E/+710 as max + floor(floor(2*min/5)*min/max),
  zero on coincidence. 18C557 keeps the raw minimum in EDI. ECX still
  carries the original distance at 18C64F for the attack order check.
- 18C569 filters the scanning subject to assassin or Bedouin ambusher
  (73 or 81). 18C57B checks observer +8FC. The switch at 18C58E uses
  bytes 18CC78..18CC9E inclusive to require a positive signed word +A0C
  for types 39,40,41,58,59,60,61,77. 18C5C0 updates only the stealth
  minimum. All exits rejoin at 18C5C8.
- +A90 belongs to the hidden unit. There is no viewer index in this
  reduction. Compare 18C674 (ambusher threshold 80), 18E9A0 and the
  display routine 41D60 (43C7B and 43CB9, 160 and 120). See also 7B060,
  EE640, F4DF0, F5A40 and 1A13C0. State 106/107, +A9C and allegiance
  matter on individual paths. Changing a display immediate alone cannot
  change all of these consumers.
