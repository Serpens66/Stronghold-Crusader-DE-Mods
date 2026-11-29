# Side HUD visibility [Scope: Vanilla]

Verified on 2026-11-08 against the installed `Assembly-CSharp.dll` with SHA-256
`BC8B6A395F01D48557DB413600C8DD8D1FDFD3ABDF97BFBBB68A3C56B04FD789` and the
managed and XAML exports of the current `FBCB9319` native baseline.

- [KeyManager](../managed/BC8B6A39/decompiled/KeyManager.cs#L1302) and the [leftward right-button gesture](../managed/BC8B6A39/decompiled/CrusaderDE/HUD_RightClick.cs#L159) call `MainControls.toggleUIVisibility`. The mode is set before calling `MainViewModel.SetVisibleState`, so `MainControls.IsUIVisible` already reflects the new mode when the property notifications run. The [force and conditional restore paths](../managed/BC8B6A39/decompiled/MainControls.cs#L332) converge on the same toggle.
- [`Show_InGameUI`](../managed/BC8B6A39/decompiled/CrusaderDE/MainViewModel.cs#L20300) notifies its own name and `Show_HUD_Extras`. The [extras getter and setter](../managed/BC8B6A39/decompiled/CrusaderDE/MainViewModel.cs#L21041) expose `_show_HUD_Extras && _show_InGameUI` and notify independently when the raw extras flag changes. Scene initialization clears the raw flag and objectives/goods initialization enables it. A false public getter during Hide HUD therefore says nothing about the independent flag.
- The [side HUD grid](../resources/xaml/Assets/GUI/XAML/IngameUIScreens.xaml#L105) binds its own visibility to `Show_HUD_Extras`. The [in-game root](../resources/xaml/Assets/GUI/XAML/MasterController.xaml#L61) separately binds to `Show_InGame`. The audited visibility chain is managed code and XAML.

## Calendar date

- [`OnScreenText.updateOST`](../managed/BC8B6A39/decompiled/OnScreenText.cs#L338) copies the month and year from the current `PlayState`, translates the month with `TEXT_MONTHS` and publishes the formatted string through `OST_Date_Text`. The regular `GameData.setGameState` path and the `Director` UI refresh with no new tick both reach this update. The date producer does not depend on the HUD display mode.
- `initOST` clears `OST_Date_Vis` at scene or map initialization. The active-date entry is prepared for game views outside the map editor. The [Vanilla date label](../resources/xaml/Assets/GUI/XAMLResources/HUD_Main.xaml#L5157) binds both properties inside `MainHUD`, whose parent collapses with `Show_InGameUI`. `ShowGameTime` belongs to the separate elapsed-time display.
- The in-game menu closes or hides itself when opening the embedded Help or Workshop uploader, and the Freebuild Events key opens its own menu while Hide HUD is active. These panels have independent visibility properties and do not restore the HUD mode on opening. [In-game menu](../managed/BC8B6A39/decompiled/CrusaderDE/HUD_IngameMenu.cs#L1053) · [Freebuild Events key](../managed/BC8B6A39/decompiled/KeyManager.cs#L1347)

## Calendar month cadence (2026-11-29)

The installed native and managed binaries matched the baseline SHA-256 identities `FBCB9319…` and `BC8B6A39…`. The regular native simulation path at RVA `0xCDE60` increments the simulation tick and calls `0xD1AD0` when simulation advances. At `0xD1D4F`–`0xD1D69`, that caller increments the phase counter and resets it at 200. It passes the zero-phase test in `edx` to the calendar routine at `0xCE330` after checking the game mode.

In the installed DLL, `0xCE388`–`0xCE39D` gate calendar progression on the two calendar-stop flags and the zero-phase test. `0xCE39F` increments the day field once per 200 ticks. The compare at `0xCE3A5` advances the month after four day steps, resets the day to zero, and rolls the year after 12 months. The separate modulo-50 check at `0xCE348`–`0xCE381` updates its own flag and counter. The native timeline arithmetic independently uses 800 ticks per month. The calendar date reaches the HUD through the exported play state.

A full calendar month during regular play is therefore **800 simulation ticks**. [Director.SetEngineFrameRate](../managed/BC8B6A39/decompiled/Director.cs#L240) sets the nominal interval to 1 divided by the game speed. At speed 40, the timer schedules a simulation step every 25 ms, for a nominal **20 seconds of real time** per month. Pauses and simulation delays can extend the real time between month changes. The result is confirmed by disassembly and managed code.
