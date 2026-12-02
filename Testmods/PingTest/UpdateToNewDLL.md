# PingTest radar lookup

The test mod reads radar state for SHA-256 `FBCB93195FC7EFCA9BDAC5204852EFDD76F9818F59A6711750D77C9CEF2831E2`. The radar object is at RVA `0x3496220`. `DLL_RunTick` calls the radar pass at `0x86B9B` with that object. The pass at `0xF5A40` writes packed tile IDs to `*(radar + 0x70)[row * width + pairColumn]` and writes the image with an inverted texture row and two pixels per pair. `0xF6F80` initializes the width at `+0x44` and allocates 0x271000 bytes. `0xF6F20` confirms the row/column lookup with X divided by two.

The managed capture runs after `DLL_RunTick` before the engine monitor is released and joins the exact buffer projected by `GameMap.ApplyRadarMap`. The capture validates dimensions, packed tile ID decoding, and independent projection samples. The mod does not call RadarClicked or patch the native pass. Unsupported hashes, invalid samples and incompatible managed code leave the world marker available and omit the affected radar projection. There is no pattern fallback for the read-only structure.

For a new DLL, re-audit the radar pass and lookup allocation, the packed tile ID contract, both colouring branches, texture orientation, camera rotation, zoom and the managed buffer handoff. Compare world and radar points on a fixed map before accepting a new hash.
