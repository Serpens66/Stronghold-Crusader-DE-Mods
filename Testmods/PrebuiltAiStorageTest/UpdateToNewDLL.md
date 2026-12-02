# Normal validator probe for the placement snapshot fixture

The `skirmish-placement-snapshots` test finds two vacant well footprints near the local player's live keep, independently of Snake2's AI construction. It calls the public Extender placement validator wrapper with the real player, mapper, footprint, and execution argument seven equal to zero. The test only reads the validator result. The subsequent ordinary prefab calls provide independent spawn evidence.

- Reference game DLL SHA-256 `FBCB93195FC7EFCA9BDAC5204852EFDD76F9818F59A6711750D77C9CEF2831E2`. The test verifies the loaded module file hash, address bounds, and the Extender tile-manager pointer at image RVA `0x405EDB0`.
- The native build body at `0x6D580` invokes the placement validator at `0x77E60` and rejects every nonzero Int32 at tile manager `+0x204E6FC` before construction. The Extender's bool getter only observes value 1. The test reads the complete Int32 to select each control footprint.
- For a changed native DLL, rederive the tile manager, validator output, argument order, and construction rejection branch from the installed binary and recheck the selected Extender method. Update the offsets and reference hash together. A failed check ends the test before the probe.
