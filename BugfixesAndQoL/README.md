# BugfixesAndQoL

BugfixesAndQoL fixes several problems in Stronghold Crusader Definitive Edition and adds optional quality-of-life improvements. Every fix and feature can be configured in the mod settings.

Settings are grouped into collapsible topics with search and recommendation markers. The host controls gameplay fixes, while each player can independently enable or disable personal interface and control features.

Unit commands, pathfinding, formations, Shift queues, gate routing, Assassin climbing and troop movement now belong to the separate [Pathfinding mod](../Pathfinding/README.md). Install it alongside BugfixesAndQoL to keep these improvements. Pathfinding imports the previous settings once; existing Pathfinding choices take precedence.

## Fixes

### Prevent Lord teleport exploits

This enabled-by-default host fix prevents human-controlled Lords from teleporting back to their Keep when their return path is blocked. AI Lords and rescue from invalid terrain remain unchanged.

### Fix Tree Blight decay

This enabled-by-default, Recommended host fix starts woodland trees killed by Tree Blight at the beginning of their normal dead phase and lets them decay even if they were previously damaged or felled. It covers both Vanilla events and events triggered by RandomEvents, and repairs stalled dead trees from existing saves during normal simulation updates. The trees stop blocking construction when they disappear; they cannot be built over before then. The setting is under **Host → Economy → Fixes**.

### Apply workshop production choices in prebuilt AI castles

Complete AI starting castles use the configured "Both" production choices for their workshops.

### Complete storage sections in prebuilt AI castles
In new games with complete AI starting castles, Vanilla leaves out some stockpile, granary, and armoury sections planned in the AIV. This enabled-by-default host fix adds them once the neighbouring storage section is ready, using the normal placement rules; blocked spots stay empty. Loaded games and storage buildings destroyed later are not affected.

### AI buys missing goods

This host setting is on by default and is most useful when you change building costs. It also covers custom goods required for recruitment. With APIShared 0.118.1 or newer, the AI uses existing stock first and pays for any shortfall directly when placing the order. The purchased goods never enter storage, so even an AI set to sell everything can use them.

The AI needs a working market, enough gold and an active buy offer for any missing mod goods. It cannot use this feature to buy the materials for its first market. High prices or unavailable goods can still stall construction or recruitment. The AI keeps its usual building plans and equipment requirements.

### Snake2 stockpile

Moves the second stockpile in the built-in Snake2 castle one tile so it touches the starting stockpile and can be built. The fix is on by default. The host can toggle it under **AIV Fixes** and the change takes effect in the next game.

### Keep AI Engage groups attacking reachable targets

When an AI melee Engage group cannot reach its chosen building in the final stage of a siege, it can try another building. This also works in multiplayer. The host can control this behavior with **Keep AI Engage groups attacking reachable targets**.

### Skip inaccessible AI raid targets

This enabled-by-default host fix makes AI melee raiding groups try another building when Vanilla finds no usable melee attack position for their selected target. It preserves Vanilla's building priorities and does not add proximity scoring. Reachable granaries remain valid targets. Manual attack orders are unchanged.

### Let AI tunnelers join raids

When an AI lord recruits tunnelers for raids, they join the group and fight above ground. Siege tunnelers still dig tunnels. If there is no tunneler guild, the AI can recruit the next available unit in its raid lineup. The host option is on by default.

### Restore the tannery rack fade
The enabled-by-default host fix makes the tannery rack animation fade in smoothly instead of remaining almost invisible during its first phase.

### Reduce Arabian swordsmen's idle sound

A local slider adjusts only the idle sword-draw sound from **0-100%**, defaulting to **25%**. Zero silences it; combat sounds remain unchanged.

### Optional baker and miller breaks
The off-by-default host option lets bakers and all three mill workers occasionally take a positive-fear break after delivering bread or flour, even when more ingredients are available. It uses the game's existing break decision and destination. This Vanilla difference may be intentional, so the option is separate from the established fixes. Wheat and hops farmers retain their Vanilla behavior.

### Remove poleturner and tanner idle delays
The optional host setting skips the extra waiting animation when a poleturner has wood or a tanner has workshop hides or an eligible cow available. Production times and normal positive-fear breaks remain unchanged. Disabled by default, because it is unknown whether the Vanilla delay is intentional.

### Correct demolition cursor near enemies
The demolition cursor changes to the blocked icon when an enemy is close enough to prevent demolition, as in the HD version, so the game does not appear to accept an action that it will reject.

### Restore HD-style minimap controls
Left-clicking the minimap can move the camera even while a building is selected for placement, without cancelling that building. While the minimap is dragged, the camera also follows the mouse position directly instead of retaining an unwanted offset. Together, these changes restore the convenient and precise minimap navigation known from the HD version.

### Fix the Attack Here command mode

An accepted attack order closes Attack Here targeting. Click **Attack Here** again to close targeting while the unit keeps its order. **Stop** closes targeting and stops the order. The unit stays selected.

### Cancel building placement without moving troops
In DE control mode, right-clicking while any building is selected for placement only cancels the placement. Selected troops, including engineers placing siege tents and tunnelers placing tunnels, are not ordered to move to the clicked location.

### Return to the main market menu with the market hotkey
Pressing the market hotkey while a market is already selected returns its interface to the main trading menu, so you do not need to close or reselect the market after opening a sub-menu.

### Preserve the selected display resolution
In borderless fullscreen mode, the game can automatically replace the resolution loaded from `settings.cfg` during startup or focus changes. This fix preserves that resolution while still respecting display changes explicitly applied by the user.

### Siege engine crews

Under **Host → Gates and siege rules → Fixes**, the host can switch these two options independently. Both are enabled by default.

- **Prevent duplicate engineers** keeps engineers assigned when they finish building a catapult, trebuchet or fire ballista, and prevents all eight siege engine types from taking engineers who already operate another engine or man a tent. AI harassment groups wait until their engineers have finished recruitment before building, helping the AI keep sending siege engines instead of accumulating unused engineers near the guild. Engineers become available again after dismounting. This enabled-by-default host fix also protects new assignments after loading a save; it does not repair crews already duplicated in that save.
- **Crew loss in fires** makes engineers die with their siege engine when it burns down while they are operating it. It covers catapults, trebuchets, mangonels, siege towers, battering rams, portable shields, ballistas and fire ballistas.

### Place tower weapons on occupied towers

In Vanilla, you cannot place a mangonel or ballista on a tower when units stand on every tile of its roof. With this fix, you can place it without moving the units away first. The units stay on the tower. All other rules remain: the weapon still needs a large tower of your own without another weapon, and it costs the same.

The host option **Tower weapons on occupied towers** is enabled by default under **Host → Gates and siege rules → Fixes**.

### Restore stone and iron after wall removal

When a wall or stair is removed or destroyed, this fix reveals the stone or iron deposit it covered. It works for player and AI walls, in multiplayer, and in the map editor. The host option is enabled by default under **Host → Gates and siege rules → Fixes**, directly below **Restore terrain after moat removal**.

Older walls need deposit data recorded when they were built. Saves and editor maps created with the former Deposit Restoration test mod can still use that data. Saving with this option turned off clears the recorded deposits in the new file.

### Fix diagonal crenel rows

In Vanilla, crenels along a diagonal wall look as if they alternate between high and low, but the game treats every one of them as high. Ladders cannot be placed against them, Assassins cannot climb them and siege towers cannot unload onto them, so such walls cannot be stormed. With this fix, diagonal crenel rows really alternate between high and low, and attackers can use the low ones.

The fix applies to all players, including the AI, in every game mode and in the map editor. It also corrects diagonal crenels in existing savegames and maps when they are loaded. The host option **Fix diagonal crenel rows** is enabled by default under **Host → Gates and siege rules → Fixes**. It works independently of **Keep crenels crossable**. All players in a multiplayer match need the mod.

### Keep crenels crossable

In Vanilla, crenels on corners, junctions, wall ends and double rows often end up high. High crenels cannot be climbed with ladders, entered by Assassins or reached from siege towers, so such walls can become impossible to storm. When enabled for the wall's owner, the fix makes newly built crenels alternate between high and low, including on diagonal walls. Attackers can find low crenels, and units on a wall can step diagonally from one low crenel to the next. Low crenels are drawn as normal straight crenels, so corners and wall ends look clean.

Under **Host → Gates and siege rules → Fixes**, **Human** is on by default and **AI (+Editor)** is off. All walls in the map editor use **AI (+Editor)**, regardless of player color. All players in a multiplayer match need the mod.

The options under **Also align existing crenels** apply the pattern to walls in the selected owner groups when opening a map in the editor, loading a savegame or starting a map with pre-placed walls. Aligned crenels keep their new heights after the option is switched off. Settings apply from the next match or editor session.

### Keep stairs behind pitch fields accessible

In some castle designs, pitch fields at the foot of a staircase could make the game treat it as impassable, especially after loading a saved game. This fix restores the route up those stairs for all units, so both player-controlled and AI-controlled units can find their way to the buildings beyond them. The host option is enabled by default.

### Keep Healers out of melee attack groups
When a mixed selection is ordered to attack an enemy unit, Bedouin Healers remain in place like Engineers instead of following the combat units into melee. Normal movement orders and healing behavior remain unchanged.

### Prevent AI Assassins from attacking captured gatehouses
This enabled-by-default host setting prevents AI Assassins from attacking stone gatehouses captured by themselves or an ally. Vanilla or Fixes selects their next target. It can be disabled independently of Assassin climbing and pathfinding; human commands are unchanged.

### Fix plague and apothecary behavior
Each active plague outbreak applies exactly one point of negative popularity, which is reliably removed after all associated clouds are gone. Apothecary treatments make every affected cloud fade correctly, while reserving the entire treatment area so other healers choose a different useful target. The intended building-exit transition is also completed when a target is found, preventing apothecaries from becoming stuck inside their buildings.

### Rotate Keep flags with their Keeps
The main flag stays in the same corner relative to the entrance when Vanilla, CastlePlanner, or Fixes rotates a human or AI Keep. This enabled-by-default host fix works in every game mode and supports Keep1, Keep2, and the larger Keep3.

### Spawn Lords on maps with corrupt Lord data
Maps that contain stale or corrupt Lord references correctly spawn Lords for affected human and AI player slots. This includes player slots 7 and 8 on `The Ford Across the River`; valid existing Lords, loaded saves, and unaffected maps remain unchanged.

### Keep buildings away from enemy buildings and moats
This enabled-by-default host fix requires a one-tile gap around every human-placed building when an enemy completed moat is nearby. Tunnels and tunnel construction sites additionally retain the same gap from enemy buildings and walls (same like woodcutters and so on already do).

### Fix tripled starting gold in Custom Crusader Trails
In vanilla every custom trail saves with `customisedExtremeTrail=true`. When loading a mission in the Trail Maker, this results in 3 times the starting money. But when loading your trail as a normal player, you still have normal gold values. This is because the game ignores this value when starting the map, but does not ignore it in the Trail Maker. This fix makes the game also ignore it in the Trai Maker. Use my mod "StartConditions" to set up any starting gold amounts you want ;).

### Restore AI castle-defense replenishment
Vanilla can assign every newly recruited defender to the outer patrol after that patrol has first reached its target, even when later losses leave the AI short of wall defenders. This enabled-by-default host fix makes future defensive recruits refill the configured wall-defense count before the outer patrol grows again. It keeps Vanilla's existing assignment helpers and does not change units that were already assigned.

### Restore ignored AIV defender positions
Vanilla DE already reads the correct positions from user-supplied `.aivjson` files, including new AIVs for Extended Lords. Its `custom = 0` import path still skips the defensive positions in the game-provided Standard, Community, and Historical AIV sets for Pikemen, European Swordsmen, and Arabian Swordsmen. This enabled-by-default host fix removes only that remaining exclusion, allowing the existing AI defense logic to use those positions like every other supported troop row without changing the already-correct custom-AIV path.

### Improve AI wall targeting
Vanilla reserves each reachable wall segment for only one attacker at a time, which can leave the rest of an AI attack force idle until additional targets become accessible. This enabled-by-default host fix allows multiple AI attackers to target the same reachable wall segment simultaneously.

### Fix AI issues from preplaced map buildings
Preplaced buildings on maps belonging to an AI can wrongly delay an AI's castle construction (always when it is destroyed, which always happens on game start for old maps with preplaced ruins), while preplaced walls can prevent its economy from using otherwise reachable land. This enabled-by-default host fix removes the false delay, lets Vanilla's economy searches use areas reached through friendly preplaced gates, and refreshes that access after a genuine wall breach. Closed enclosures without a passable friendly gate remain blocked until they are actually opened.

### Fix AI tower rebuilding
When an AI tries to rebuild a tower from its castle plan, its own tower ruin can block the placement forever. The fix safely removes only the matching ruin owned by that AI; human, enemy, unrelated, and non-tower ruins remain untouched. (vanilla was only able to remove ruins within close range to the keep)

### Allow AI stables in inaccessible areas
AI lords can build, rebuild and keep stables without a route to their keep. This also applies when starting a match with completed castles. The host can toggle this option under **Host Options → AI, castle building and economy protection → Fixes**. It is on by default.

### Better AI overbuild rules
Stockpiles, markets, granaries, and armouries can clear ordinary obstacles while an AI builds its castle, matching the special placement behavior already used by hovels and recruitment buildings. Protected buildings and their reserved yards are preserved where AI castles overlap. If one AI demolishes a building that another AI immediately rebuilds, the repeated conflict is detected and further demolition is stopped without blocking the first legitimate overbuild attempt.

### Prevent AI overbuying

AI Lords can keep an outdated purchase request after receiving goods from another source, wasting gold on excess purchases and later sales. The enabled-by-default **Prevent AI overbuying** host option under **Host → AI → Fixes** adjusts these outstanding requests.

You can save while an AI switches from buying stone for siege ammunition to buying building materials. Earlier ammunition orders no longer prevent saving.

For example, if an AI orders five weapons and receives one before its market purchase, only four remain to buy, even if it has already used the delivered weapon. The intended purchase batch is preserved; construction-material requests instead follow the current building requirement. Partly fulfilled requests retain their progress when saving and loading.

The fix applies to AI players in singleplayer and multiplayer. The map editor is unaffected. Existing requests in older saves are left alone until the AI generates a new request. Remove the former AI Market Overbuy Diagnostic test mod before using this version.

### Fix AI stone reserve mechanics
Fixed wrong stone calculations for AIs, causing it to need longer to build their castle and selling+buying stone within short time.  
Details of the bug: Vanilla gives each AI a basic stone reserve and intends to add the cost of the most expensive castle building that has not yet been built. However, it uses a value that is updated only occasionally. Early in a match this value can still be zero, causing the AI to sell stone needed for its castle and buy it back later. After construction or a failed placement, the value can instead remain outdated and make the AI hoard unnecessary stone.

### Allow an autotrade sell threshold of zero
Vanilla does not allow automatic selling when the sell slider is set to zero. The fix makes `Sell > 0` a valid setting, allowing the market to sell a good whenever any amount of it is available.

### Limit AI sales to available stock
Prevents AI Lords from gaining gold by selling goods they do not own when their sell threshold is negative. This host option is enabled by default.

### Fix map-origin sorting
The Origin column in singleplayer and multiplayer map selection sorts maps as intended.

### Restore map sizes for classic HD maps
Classic Stronghold Crusader HD maps display their correct map size in the map selection list.

### Restore host migration after an abrupt disconnect
When the host leaves a running two-player match without Vanilla's normal leave packet, for example by using Alt+F4, the sole remaining human player is promoted to host. This allows the match paused by the connection error to continue and leaves Vanilla's normal player-removal flow unchanged.

### Keep the Skirmish Load Game button visible
Restores the **Load Game** button if it disappears after visiting a multiplayer lobby. This local option is enabled by default.

### Load saves without the original map
Allows loading a save even when its original map or Trail file is missing. You can continue and save the game again, but restarting the mission is blocked while its original map is unavailable; this local recovery option is enabled by default.

### Remove disbanded units from control groups
Fix that immediately removes disbanded units from every control group. This prevents the resulting peasants, or soldiers later recruited from them, from inheriting stale group membership.

### Preserve drawbridges when gatehouses take damage

This enabled-by-default host fix keeps connected drawbridges intact when a stone gatehouse survives a direct attack. Drawbridges are still removed when the gatehouse collapses or is demolished.

### Ignore dead units during gatehouse capture

Gatehouses can be captured while dead units are still visible on top. Dead attackers and defenders do not count; living defenders still block capture. This host setting is enabled by default.

### Rescue units trapped by construction

Soldiers and siege engines can recover when newly built moats, walls or drawbridges strand them. This host option works in singleplayer, multiplayer and the map editor. Multiplayer resync preserves pending rescues. Trapped peasants and economic workers are removed through the game's normal cleanup and can lose carried goods. The temporary Fixes correction for mounted units stuck at the keep also requires **Fixes mod corrections** and the corresponding Fixes option.

### Gate distance from center
Gatehouses measure the distance to enemies from their center instead of from one of the gates, so the closing distance is the same from every side.

### Voice for nervous Custom Lord messages
In Vanilla, the two nervous messages of Custom Lords without their own voice files ("before a siege" and "when weak") show their video without any voice. With this fix they play the Servant's matching recordings that ship with the game. This is a local client fix that is active while the mod and its client features are enabled.

### Restore moat banks under rubble
The local graphics fix draws the missing bank under demolished buildings along moats, including after loading a save.

### Keep multiplayer demolitions and autosaves in sync
An overlapping single demolition and area demolition now give both players the same result. With the multiplayer autosave fix enabled, a paused game waits until play resumes before requesting an autosave.

### Corrections for Fixes 1.31.1
The host option **Corrections for the Fixes mod** keeps building entrances, worker assignments and respawning oxen consistent between players. It also corrects the direction used to find AI siege tent sites and prevents a needless error log entry when the unit that captured a gatehouse no longer exists. The corresponding options in Fixes 1.31.1 must be enabled.

## Quality-of-life features

### Place buildings by dragging

Select a building, hold the left mouse button on the map and drag to preview several buildings. Release to build the valid, affordable placements. Red previews are skipped. Most buildings are laid out in rows two buildings wide with room for walking. Farms and killing pits fill the area without gaps. Storage sections must connect to each other, and a drag places up to four quarries with room around the block for walking.

You can also drag to place siege tents and dig tunnels. Select your engineers or tunnelers and choose the construction command from the troop panel. The previews show what you can build with your available resources and selected crew. Each tunnel needs one tunneler. Siege engines need one to four engineers depending on the type.

Placeable siege tent previews show your player colour. Release a drag to hear one placement sound for the group and, for siege tents, one engineer acknowledgement. Single placements keep their usual sounds.

**Area construction** is on by default under **Client Options → Camera, building and controls → QoL**, next to **Area demolition**. The option controls your own input. In multiplayer, everyone needs the same Bugfixes and QoL version, and each player can choose whether to drag. If you installed the earlier AreaConstructionTest, remove it before loading this version.

Under **Host Options → Camera, building and controls → QoL**, set limits for **Empty stockpiles** and **Empty granaries and armouries**. The second setting applies separately to each type. Both default to `-1` for the original rules. Use the slider to choose up to 20 or type a number up to 100. These limits apply per player when building by drag or single click and use the game's usual empty-storage count. In multiplayer, everyone uses the host's settings. The original limits apply if the game cannot enable the custom limits for everyone.

Once you release a storage drag, you can close the build menu or select another tool while the game places the remaining valid sections in sequence.

### Demolish occupied walls
You can demolish your own walls while units are standing on them, using either a single click or area demolition. Nearby enemies can still block demolition. This host option is enabled by default and appears under **Host Options → Camera, building and controls → QoL**.

### Show ground requirements when building
This enabled-by-default local option shows current and required ground-tile counts in building tooltips for farms, quarries, iron mines and pitch rigs, and marks unsuitable tiles red when a ground requirement prevents placement. It can be toggled without restarting; building rules remain unchanged.

### Send the nearest water carrier to each fire
The enabled-by-default host option assigns each burning building or connected building compound to one water carrier from a well or water pot. An idle carrier that is strictly closer may take over from one that is still walking, while a carrier already extinguishing the fire keeps the assignment. Other carriers choose a different reachable fire or wait.

### Improve yellow contrast
The enabled-by-default local **Improve yellow contrast** option gives yellow lobby team rows a darker gold background and replaces the yellow player's shield with a matching dark-gold version throughout the interface. It changes only that player shield: unit and building colours, minimap colours, team shields, and other yellow interface elements remain unchanged.

### Skip AI and event notifications completely
Right-click an AI or event notification video to stop its video, audio, and message text and immediately advance to the next queued notification. If the notification has no video, right-click the minimap instead. Left-clicking notification videos and normal minimap use keep their Vanilla behavior. This is an enabled-by-default per-player option.

### Keep the last video frame during speech
When a minimap video ends before its voice line, keep its last frame visible while speech continues, with the HD limit of 20 seconds from the video request. Playing videos and speech are not cut short by this limit; left-click still hides the picture, and this personal option is disabled by default.

### Pause a single production building
Hold Ctrl while clicking a production building's pause button to pause or resume only that building. Individual pause choices survive saving and loading; clicking without Ctrl still changes every building of that type.

### Repair all buildings with Shift
Hold Shift while clicking a building's Repair button to repair the selected building first and then attempt every other damaged repairable building you own. Vanilla checks and deducts resources separately for every repair, so the sequence stops having an effect when the available resources are no longer sufficient.

### Correct gatehouse target markers
The enabled-by-default local option corrects target marker height on gatehouses, including previews from Pathfinding.

### Restock siege ammunition fairly
One reload click can restock every selected catapult and trebuchet from a shared ammunition package, distributing the ammunition evenly in a way, that every unit has the same ammunition in the end. Hold Shift for five times the normal package or Ctrl for one fifth.

### Move a quarry's stone pile
Selected quarries receive a button that can move their linked stone pile clockwise to the next valid position.

### Point AI quarry piles towards their Keep
New AI quarries automatically move their linked stone pile to the valid Vanilla position nearest to that AI's Keep.

### Protect the AI economy
Four independent settings prevent affected AI production buildings from entering sleep mode when required input resources are unavailable, panic demolitions, direct deletion of living hovels, and demolitions caused solely by an inaccurate unreachable-building classification.

### Open and safely manage Vanilla maps in the map editor
The map editor's Load Map dialog includes a **Show Vanilla maps** checkbox. When enabled, it adds the editable built-in Skirmish, Free Build, and multiplayer maps to the normal list. Campaign and tutorial maps remain hidden. Saving a loaded Vanilla map always creates or overwrites a separate copy in your user `Maps` folder; the original game files are never changed.
Its **#** column shows each map's maximum player count and can be clicked to sort the list in either direction.
The Load Map and Save Map dialogs also include a **Delete Map** button. It asks for confirmation and can delete only maps stored directly in your user `Maps` folder. Vanilla maps and Steam Workshop maps are always protected from deletion.

### See map names and delete saves in the Load Game dialog
With **Extended map, save and trail dialogs** enabled, the selected savegame's map name appears above the map preview when available.

Select a savegame and click **Delete Save** to remove it after confirmation. This works in singleplayer and multiplayer, including co-op and visible quicksaves. The next savegame is selected automatically afterward.

### Delete local Trails from the Import Trail dialog
Select a local Trail and click **Delete Trail** to delete its folder after confirmation. Subscribed Steam Workshop Trails are protected; your own uploaded Trails can still be deleted. Deleting creates no backup: **Create Backup?** applies only to importing.

### Customize the detailed market's goods order
The circular order of goods in the detailed market view can be rearranged freely in the mod settings. It defaults to the classic Stronghold Crusader HD order and includes a button that restores that order at any time.

### Trade exactly one market unit with Ctrl
Hold Ctrl while buying or selling at the market to trade exactly one unit instead of the normal five.

### Place pitch and moats in lines

The enabled-by-default local **Pitch and moat lines** option is under **Client → Camera, building and controls → Quality of life**. Hold Ctrl and drag with the left mouse button to preview a one-tile-wide line along the wall grid. Releasing the mouse button places up to 64 valid, affordable tiles. Existing and blocked tiles are skipped, and pitch costs and stock appear in the normal building display. Releasing Ctrl early, right-clicking or pressing Escape cancels the gesture. In a game, moat tiles are marked for digging; in the map editor, they are excavated immediately. The normal brush and larger Shift brush remain available.

### Adjust ally goods-transfer amounts with Ctrl and Shift
In the ally goods-transfer panel, Shift multiplies the clicked amount by five and Ctrl reduces it to one fifth, while the displayed button values update to show what will be sent. After selecting a good and a positive amount, the send button remains available even if the stock changes. Vanilla rechecks the current stock when clicked; successful and insufficient transfers both keep the panel open with the selection intact, while insufficient goods also play the normal warning.

### Automatically supply allies

The personal **Automatically send to allies** option is enabled by default. Open **Send Goods** in the allies menu, expand **Auto Send**, and select an ally and a good. Set your reserve, the ally's minimum and maximum stock, and a check interval of **1–300 game seconds** (default **30**). Click **Start** to activate that delivery rule.

Your reserve for a good is shared across all recipients. Allies below their minimum receive supplies first; remaining surplus is shared fairly up to their maximums. Deliveries require surplus goods and free storage at the recipient. The interval follows game time, so transfers stop during pause and happen more often in real time at higher game speeds.

A circular arrow marks goods with active rules. Rules are saved with the game. You can pause all your deliveries without deleting them, and each player controls their own rules. Automatic-delivery chat messages are off by default; manual gifts are independent. Change the personal feature switch before or after a match. Remove the old AutoSend test mod; its saved rules are not imported.

Multiplayer support is implemented, but automatic deliveries still await confirmation in a real host/client game.

### Accept Steam lobby invitations in game
Incoming invitations can appear as a Yes/No popup ingame. An optional checkbox permanently suppresses further ingame popups for invites from that Steam user; the complete local invite blacklist can be cleared beside this feature's mod setting.

### Move the camera while holding Ctrl or Alt
Keyboard scrolling and edge scrolling continue to move the camera while Ctrl or Alt is held.

### Jump to selected troops from the troop HUD
Middle-clicking a selected troop-type icon centers the camera on one selected unit of that type.

### Remember the selected lobby map and sorting
The shared lobby map list remembers both the last sort column and direction and the last map selected in Skirmish. This behavior is controlled by the local **List search, sorting and selection memory** setting, independently of the host's extended Lord and castle selection.

### Improve custom-lord and random-opponent selection
The custom-lord picker gains name search, sortable Name, Lord Power, and Steam Workshop origin columns, and a button that adds a random lord from the currently visible list. Random-opponent dialogs can independently use Vanilla, local, or Steam Workshop lords. The singleplayer Coop Trail also gains a scrollable AI-partner picker containing both local and Steam Workshop custom lords; all custom-lord partners intentionally share one Coop progress record. Random-AI count buttons are also available in editable multiplayer skirmish lobbies and respect the lobby, map, and human-player limits.  
In Multiplayer you can fill all 7 slots with AI.

Personal list search and sorting, extended random-opponent selection, and extended Lord and castle selection have separate switches.

### Include Lord JSON sidecars in Workshop uploads
While the mod is enabled, uploading a local Custom Lord or Extended CPU Lord also includes every direct `.json` file from that Lord's source folder. This supports metadata such as `info.json` and `lordmeta.json`; Vanilla continues to handle `.lordjson`, `.aivjson`, and the normal Workshop files itself. Useful to add custom descriptions for your lord see: https://github.com/Serpens66/Stronghold-Crusader-DE-Mods/blob/main/Guides/ExtendedData/CustomLordExtendedPackages.md

### Improve AIV and AIC selection
AI castle lists can be searched and sorted by origin or name, while AI configuration lists can additionally be sorted by Lord Power. Each lord's last AIV list, AIC configuration, and castle rotation is remembered across singleplayer and multiplayer lobbies, and named presets can save and restore further setups. Up to 50 ordered AIV candidates may be selected per lord; in multiplayer, additional AIV data is validated and synchronized before the match starts.

The local **Keep selected Lord after Workshop upload** option prevents successful Extended AIV Castle and Extended CPU Lord uploads from returning the upload list to the Rat.

### Reduce civilian building restrictions during Peace Time
The enabled-by-default host option **Limit civilian building distance during Peace Time** caps the effective enemy-civilian exclusion radius at **3 tiles** while native Peace Time is active: `min(3, effective civilian radius)`. Passing workers are therefore less likely to prevent construction in your base. It applies to human and AI building, repair and demolition queries that use the normal enemy-unit proximity check.

With ExtraFeatures, civilian radii of 0, 1 or 2 remain unchanged; larger values are capped at 3. A Vanilla setting of -1 uses the actual Vanilla radius before applying the cap. Without ExtraFeatures, the cap applies to the incoming Vanilla radius. Soldier, enemy-building, wall, Keep, terrain and direct-occupancy checks remain in effect. Normal radii return immediately when Peace Time ends, without changing saved settings or removing buildings already built.

Find the option beside the existing Peace Time options in the host QoL settings. It works independently of the option that enables Peace Time outside multiplayer, including during original multiplayer Peace Time. Change it before or after a mission. If an older ExtraFeatures version is installed without the shared proximity integration, only this Peace Time reduction stays inactive until ExtraFeatures is updated.

### Improve game-speed controls
Adds Multiplayer game-speed and pause controls. Can be restricted to the host or allowed for everyone. Pressing or holding a speed key changes the speed immediately and repeats every 0.25 seconds; holding Shift changes it by 25 instead of 5 per step. The slider retains its normal 5-point increments.

### Redraw the minimap less often for higher game speed
Vanilla redraws the whole minimap on every simulation tick, which takes about 40 % of each tick on large maps. The enabled-by-default host option **Redraw the minimap less often** redraws it at most every 0.1 seconds, and immediately when the camera or the minimap size or zoom changes. On a large 8-AI test map, the reachable simulation speed rose from about 85 to about 144 ticks per second. Units on the minimap then move in steps of up to 0.1 seconds; game logic is unchanged. The host decides for all players, because a Multiplayer match runs at the speed of its slowest computer.

### Use extended game options in local Skirmish
Adds the multiplayer **Game Options** dialog to local Skirmish, including restrictions, advanced rules, presets and **No Dogs**. A separate host option applies peace-time rules correctly outside multiplayer, including the countdown and rules for starting troops and wildlife.

### Load multiplayer saves alone
A ready host can load a normal multiplayer save without another human player. Missing human players are removed rather than replaced with AI; existing AI players are restored from the save, and this option is enabled by default.

### Load another save together during multiplayer

The enabled-by-default host option **Load a save during a multiplayer match** is under **QoL → Game setup, multiplayer and spectators**. During a match, the host can use **Load** in the ESC menu. After confirmation, the current match ends and everyone automatically joins the same private lobby, without entering a lobby code again. The normal load dialog shows ordinary and Coop Trail saves together and keeps the usual save checks. Nobody has to select **Ready** to load. The temporary lobby uses the built-in **Close Encounters** map when available. It leaves your remembered map and AI choices intact.

If a save is rejected, the host can choose **Load** again in the same lobby. Cancelling the selection lets the group set up a new match or choose **Load** again. The old match has ended and unsaved progress is lost. All participants need compatible mod support and matching copies of the chosen save. The host can change this option between matches, and loading a save or selecting a Trail does not overwrite it. Remove the old **Multiplayer Save Load Test** from every PC when installing this integrated version.

### Surrender
Active players receive a confirmed Surrender button that kills their lord through the normal game rules, preserving the natural defeat and statistics flow.

Spectator perspectives, live match statistics and spectator views for eliminated players are provided by the separate **Spectator** mod, which is part of the Serps Mods pack.

### Identify and kick a disconnected player during resync
During a stalled multiplayer resynchronization, the host is shown the human player with the oldest overdue connection heartbeat. A confirmation button lets the host authoritatively remove that player.

### Return everyone to a multiplayer lobby after the game
After a normal multiplayer match, the host prepares a replacement lobby based on the original lobby. Every participant who is still connected joins it when leaving the final statistics with Exit, allowing the group to set up the next game together.

### Keep track of control groups
Select troops and open the usual control group panel. The two buttons on its right work independently. A green icon means the option is on.

- **Pin** keeps a read-only list of occupied groups at the bottom left. Each framed troop icon has its count underneath. Wider numbers take only the extra space they need. A plus sign shows how many other troops are in the group. The sixth occupied group starts a second column. You can leave the pin on with no groups assigned.
- **#** shows a white group number with a black outline above each of your grouped units. When a health bar is visible, the number appears above it.

Both displays hide with the HUD and start off each time you launch the game. To remove the buttons, turn off **Control group buttons** in the local quality-of-life display settings.

### Show selected-unit health in the troop HUD
The troop HUD displays current and maximum health for the selected units. Health is combined separately for each visible troop type and the current value is colored green, yellow, or red according to the remaining proportion.

### Show marked foreign troops in the troop HUD
This per-player option is on by default. It groups marked troops by player and troop type, showing their numbers, player colours and, if **Show selected unit health** is enabled, their health.

**Right-click** a group to remove it from your selection. **Left-click** to keep only that group. Both work while the game is paused. With **Jump to selected troops from the troop HUD** enabled, **middle-click** to centre the camera on the group. Selecting another player's troops gives you no control over them.

### Show health bars for damaged units and buildings
Press Alt+H to show health bars for visible damaged units and buildings without selecting them. Press it again to turn the display off. The display starts off each time you launch the game, and you can change the shortcut in the local mod settings. Fully healed objects and decorative units do not gain a bar from this option.

### Show timer countdowns
The enabled-by-default per-player **Show timer countdowns** option adds remaining-time numbers to mission objectives and to the bars for Time Until Defeat, victory timers, and Peace Time. It changes only your display and can be turned off in the player QoL settings.

### Control the Lord through the troop HUD
Selecting your own Lord opens the complete troop HUD with normal commands, health display, troop-type controls, and control-group support. Disband surrenders only when the Lord is selected alone; in mixed selections it affects only normal units.

### More Zoom Levels
Adds more zoom levels (with game setting Extra Zoom enabled) which allows the same zooms on every game resolution.  

### Team Markers in Statistic
The statistics screen shows team markers next to the colour shields.  

### Map pings

Choose **Send Ping** in chat or beside the minimap, then click the world or minimap. Hold Shift to place several pings. In multiplayer, pings follow your chat recipient selection and mute settings. In singleplayer and the map editor, pings are local. The **Map pings** setting is on by default.

### Compact lobby chat
The enabled-by-default local **Compact lobby chat** QoL option shows the shield, sender and message on the same line in multiplayer Skirmish lobbies and all four Coop Trail chats. Long messages wrap automatically. Each player chooses the layout independently of the host; switching the option preserves the current history. Find it under local client options, Menus/Lobby. The in-game chat is unchanged.

### Autosave in local games
With **Enable local client features** on, use **Autosave** next to **Save Game** in the pause menu. Each click cycles through Off, 5, 10 and 20 minutes for the current game. It works in local games that support manual saving, including campaigns, skirmishes, Custom Trails and solo Coop Trails.

New games start with autosave off unless you selected an interval in the lobby. Loading a save starts with autosave off. A mission restart uses the original lobby choice, if there was one. A regular Custom Trail started without **Customize** uses your current singleplayer game speed and starts with autosave off.

Successful autosaves replace the single **Autosave - Singleplayer.sav** slot. If a write fails, the previous autosave stays available. In online games the host controls autosave in the lobby.

### Customize trails
Adds "Customize" Button to custom and coop trails. Allows to use custom AI as Ally in Coop Trails.

## Compatibility

This mod requires **Script Extender 2.14.4 or newer** and **APIShared 0.105.0 or newer**. Subscribe to APIShared separately when using the Steam modpack.

All multiplayer participants need matching modpack and APIShared versions. Gameplay timing follows the match's simulation time, keeping movement and other timed features consistent between players with different frame rates.

In the [Trail Maker](../Guides/ExtendedData/Custom%20Trail%20Mod%20Settings.md#english), choose **Author** to save the current value, **Host/Player** to use the player’s or host’s setting, or **Default** for the mod default. The top selector changes the whole mod. Select Author to edit a locked value. Your last author value is remembered until you close the mission.
