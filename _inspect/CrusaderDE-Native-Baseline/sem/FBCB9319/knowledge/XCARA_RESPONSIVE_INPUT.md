# xCara Responsive Input DE 0.4.1 source review [Scope: External component]

Reviewed 2026-12-13, upstream commit [4a2cfd44157a](https://github.com/CrynCara/CrusaderDE/commit/4a2cfd44157ac8fcb0b6e78880afc805b036a9d1).
Installed reference pair: native SHA-256 `FBCB93195FC7EFCA9BDAC5204852EFDD76F9818F59A6711750D77C9CEF2831E2`,
managed SHA-256 `BC8B6A395F01D48557DB413600C8DD8D1FDFD3ABDF97BFBBB68A3C56B04FD789`.
Static review of upstream and existing workspace source/exports. Author
measurements are identified below.

## Mechanisms and expected effect

- `EarlyTick` can skip the wait for the next timer callback when a mouse
  edge is pending or `Input.anyKeyDown` is true and the queue is empty. It
  records a one-step debt and skips a subsequent eligible timer callback.
  `SameFrameMs` (default 8) polls for an empty queue and an idle worker.
  A completed run can reach the same frame through a second full
  `Director.Update`; the early handoff path instead waits before the
  regular update. A wait timeout or busy tick can still miss the frame.
  [EarlyTick.cs](https://github.com/CrynCara/CrusaderDE/blob/4a2cfd44157ac8fcb0b6e78880afc805b036a9d1/xCara_ResponsiveInputDE/src/EarlyTick.cs#L40-L87)
- `WaitAtFrameStart` postpones the managed radar upload to the next
  `EarlyUpdate`, after Unity's input sampling. With no pending pixels it
  still calls `radarTexture.Apply()`. Any wait moved by this change is
  setup-dependent. The native radar generation budget remains independent
  of the managed upload scheduling. Our MinimapRefreshThrottle reduces
  generation at 0xF5A40 and our RadarRebindOptimization suppresses redundant
  Noesis rebinding. Forced empty uploads can incur work on frames where
  the throttle produces no image. [FrameStart.cs](https://github.com/CrynCara/CrusaderDE/blob/4a2cfd44157ac8fcb0b6e78880afc805b036a9d1/xCara_ResponsiveInputDE/src/FrameStart.cs#L79-L104),
  [radar evidence](RADAR_PASS_F5A40.md), [workspace minimap throttle](mods/presentation.md#minimap-throttle).
- `MaxQueuedFrames=1` can shorten the graphics queue when it would
  otherwise fill. Reflex uses device-local DX11 NVAPI sleep mode and a
  focused-window sleep before Unity input, without latency markers.
  Both affect presentation timing and their benefits depend on GPU load
  and driver configuration. [Plugin.cs](https://github.com/CrynCara/CrusaderDE/blob/4a2cfd44157ac8fcb0b6e78880afc805b036a9d1/xCara_ResponsiveInputDE/src/Plugin.cs#L100-L105),
  [Reflex.cs](https://github.com/CrynCara/CrusaderDE/blob/4a2cfd44157ac8fcb0b6e78880afc805b036a9d1/xCara_ResponsiveInputDE/src/Reflex.cs#L35-L99),
  [Unity 2021.3](https://docs.unity3d.com/2021.3/Documentation/ScriptReference/QualitySettings-maxQueuedFrames.html),
  [NVIDIA NVAPI](https://docs.nvidia.com/nvapi/group__dx.html).

## Source-level limits and workspace compatibility

- The Windows route and Unity frame-start route accelerate only left-down
  in managed actions 0 and 5, with a two-pixel tolerance against the last
  cursor sample. They reuse prior hover/target state. A stationary mouse
  can point at a different tile after keyboard scrolling, or lie under a
  newly displayed overlay. The direct setter also misses the
  `IgnoreNextMouseDown` gate in `EditorDirector.Update`. A 250 ms one-shot
  filter suppresses the next state-1 setter, without matching an event ID;
  if the original Unity setter is absent, a subsequent distinct press
  within the window can be the suppressed one. [FrameStart.cs](https://github.com/CrynCara/CrusaderDE/blob/4a2cfd44157ac8fcb0b6e78880afc805b036a9d1/xCara_ResponsiveInputDE/src/FrameStart.cs#L107-L150),
  [Vanilla handoff](ENGINE_PRESENTATION_BRIDGE.md#2026-12-13-tick-scheduling-input-snapshot-and-render-buffer-ownership).
- BugfixesAndQoL AreaConstruction's `PlacementInput.Primary` defers to the
  original setter off the Unity main thread. Thus a stationary left-down
  with build action 5 can reach Vanilla from the Windows hook without
  entering the area-construction handler, and the later main-thread setter can
  be suppressed by xCara. The area gesture can therefore start through
  the Vanilla path. Turning off only the Windows route still allows
  the main-thread early handoff to record a duplicate-suppression window
  and queue a tick even when another Harmony prefix consumes the press.
  The actual result depends on active features and patch ordering.
  Paths: `BugfixesAndQoL/src/AreaConstruction/PlacementInput.cs:185-214`,
  [FrameStart.cs](https://github.com/CrynCara/CrusaderDE/blob/4a2cfd44157ac8fcb0b6e78880afc805b036a9d1/xCara_ResponsiveInputDE/src/FrameStart.cs#L107-L138).
- The whole timer callback is skipped to repay the debt, including pending
  period changes. The debt update, queue update and Vanilla counters do
  not form a single atomic transition. For example, EarlyTick observes an
  empty queue, a timer callback that passed its prefix adds a request, and
  the worker loads that count to decrement it. If EarlyTick increments
  before the worker stores its decrement, the worker can overwrite the
  borrowed increment while a later callback still repays the debt.
  Stable long-run cadence under contention is unverified. The speed-90
  guard exists only on the early left-down handoff; the ordinary input
  postfix can also accelerate above 90. Both admission paths check
  `Director.MultiplayerGame`. The per-frame cached unit-list scan still
  runs in MP in action 0 when early input is configured. Each scan walks
  the managed unit dictionary and sorts/allocates the visible list.
  [EarlyTick.cs](https://github.com/CrynCara/CrusaderDE/blob/4a2cfd44157ac8fcb0b6e78880afc805b036a9d1/xCara_ResponsiveInputDE/src/EarlyTick.cs#L40-L87),
  [FrameStart.cs](https://github.com/CrynCara/CrusaderDE/blob/4a2cfd44157ac8fcb0b6e78880afc805b036a9d1/xCara_ResponsiveInputDE/src/FrameStart.cs#L107-L150),
  `GameMap.cs:4048-4136`.
- Moving the radar upload keeps a pooled array live by reference across
  frame boundaries. Example: the worker produces and the renderer returns
  slot 0, the worker chooses slot 0 again before the next `EarlyUpdate`,
  and the upload reads the earlier reference while it contains newer or
  in-flight data. Visible impact depends on timing. The BFQoL throttle
  and MapPings' radar projection tracking both rely on freshness of the
  displayed radar snapshot. No shared native hook is needed for this
  interaction. [FrameStart.cs](https://github.com/CrynCara/CrusaderDE/blob/4a2cfd44157ac8fcb0b6e78880afc805b036a9d1/xCara_ResponsiveInputDE/src/FrameStart.cs#L90-L104),
  [Vanilla radar array lifetime](RADAR_PASS_F5A40.md#2026-12-13-managed-lifetime-of-the-selected-radar-pixels).
- `FreezeGuard` can free a stable orphan after two distinct Unity frames
  and plausibly avert pool exhaustion after draw errors. Its check reads
  and changes buffer flags without synchronization with the producer.
  A producer stalled across two frames immediately after setting `locked`
  can satisfy the same predicate before setting `beingFilled` and changing
  `frameID`. The guard recovers capacity, with rendering state still
  affected by the original exception. [BufferGuard.cs](https://github.com/CrynCara/CrusaderDE/blob/4a2cfd44157ac8fcb0b6e78880afc805b036a9d1/xCara_ResponsiveInputDE/src/BufferGuard.cs#L30-L56),
  [Vanilla buffer states](ENGINE_PRESENTATION_BRIDGE.md#2026-12-13-tick-scheduling-input-snapshot-and-render-buffer-ownership).

- The sibling True Game Speed mod shares the guard's AppDomain key, so
  only one guard scans per frame. Above 90.5, True Game Speed's active
  elapsed-time credit prefix targets the same timer as Responsive Input's
  debt prefix. The latter can still borrow through its ordinary input
  postfix. Depending on prefix order, a debt callback may delay the
  sibling's pending timer work or the sibling may suppress the debt
  prefix. Shared guard coordination gives no timer coordination.
  [True Game Speed timer](https://github.com/CrynCara/CrusaderDE/blob/4a2cfd44157ac8fcb0b6e78880afc805b036a9d1/xCara_TrueGameSpeedDE/src/Plugin.cs#L250-L278),
  [shared guard](https://github.com/CrynCara/CrusaderDE/blob/4a2cfd44157ac8fcb0b6e78880afc805b036a9d1/xCara_TrueGameSpeedDE/src/BufferGuard.cs#L19-L39).

## Published measurements

Upstream 0.3.0 author measurements at about 58 FPS (59 limit), three AI
lords, 105 simulated clicks per reported figure and Reflex disabled:
mean time from the input-reading frame start to the end of the drawing
`Director.Update` was 36-49 ms in the comparison and 2-3 ms with 0.3.0
across game speeds 40/60/90. From the Windows event to that same endpoint,
the author reports 43-56 ms versus 10-11 ms. The endpoint precedes GPU
presentation and display scanout. The reported roughly 13 ms wait at
`Texture2D.Apply` belongs to the author's configuration. These measurements
give no standalone gain for Reflex or the frame queue, and upstream lists
MP, AMD, Intel and the standalone mod as untested. [Upstream README](https://github.com/CrynCara/CrusaderDE/blob/4a2cfd44157ac8fcb0b6e78880afc805b036a9d1/xCara_ResponsiveInputDE/README.md#measured-2026-12-12-version-030).
