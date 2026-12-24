# RandomEvents

- Adds freely configurable positive and negative random events from singleplayer missions to skirmishes
- Customize the event interval, cooldown, individual probability and minimum/maximum strength of each event type
- One interval applies to all events by default. Enable **Separate intervals for positive and negative events** to set two intervals, such as a roll for positive events every 6 game months and for negative events every 12. Any event still depends on its chance and cooldown.
- Set a **Start delay** for all events or separately for positive and negative events. In a new game, a 12-month delay and a 3-month interval give the first roll in month 15. Loading a save continues its schedule.
- Under **At most one event per roll round**, choose **All**, **Negative**, or **Positive**. The mod rolls eligible events in random order. When both intervals fall in the same month, they share the limit. With individual multiplayer rolls, the limit applies per player.
- A host-controlled **Also affect AI players** option can include living AI opponents in all events; it is disabled by default
- Shared events use the same roll and strength for every eligible human and AI player, while individual events roll separately for each player
- Events are announced in your local chat with the affected Lord's name, including events for other humans and enabled AI players; each player can turn off **Show events in chat**, which is enabled by default
- Events that affect only AI players show no notification videos or minimap markers to human players; their chat messages follow your personal setting
- Chat announcements wait until the in-game chat is ready, so an event near map start is not announced twice or lost while the interface is opening

## Compatibility

This mod requires the Script Extender and **APIShared 0.100.0 or newer**. Subscribe to APIShared separately when using the Steam modpack. Mod settings indicate when gameplay changes are inactive for a direct mission or Trail launch. Use **Customize** where available to start with those changes; edits made while inactive are saved for later games.

The host chooses event settings for the match. All multiplayer participants need matching modpack and APIShared versions.

In the [Trail Maker](../Guides/ExtendedData/Custom%20Trail%20Mod%20Settings.md#english), choose **Author** to save the current value, **Host/Player** to use the player’s or host’s setting, or **Default** for the mod default. The top selector changes the whole mod. Select Author to edit a locked value. Your last author value is remembered until you close the mission.
