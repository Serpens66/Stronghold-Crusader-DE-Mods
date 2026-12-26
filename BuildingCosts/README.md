# BuildingCosts

Set shared construction prices in wood, stone, iron, pitch and gold. You can also set separate prices for **human players** and **AI opponents**, including other goods from the game and active mods. Variants added by other mods can have their own prices.

- Leave a price blank to inherit the shared setting. Enter **0** to remove that price. Use **±** for a surcharge or discount. For example, a price of 16 with a change of -4 costs 12 before bonuses.
- The building tooltip shows your current price, including temporary discounts and surcharges. You need all required goods to build.
- Demolition refunds for paid buildings use the price you paid and the applicable refund percentage. Repairs only use the game’s repair materials.
- A gold reward is paid after successful construction. Set a displayed reward to 0 to remove it.
- The AI needs access to the goods you require, including for tower weapons. Unobtainable goods can stall its castle construction.

The **=** columns show the prices set in this mod before temporary bonuses. A question mark means the inherited price is unknown.

With **BugfixesAndQoL 1.0.278+**, **APIShared 0.118.1+** and **AI buys missing goods** enabled, the AI uses its stock first. With a market and enough gold it can buy missing goods directly for the order, even if storage is full. A failed order leaves no purchased goods behind. Mod goods need a buy offer.

In multiplayer, choose goods that the supplying mod supports in multiplayer. To pay with physically stored goods in multiplayer, use **APIShared 0.114.0 or newer**. A missing required good blocks the purchase.

## Requirements and settings

This mod requires the Script Extender and **APIShared 0.107.0 or newer**. For automatic support for goods from other mods, use **APIShared 0.110.0 or newer**. Subscribe to APIShared separately when using the Steam modpack. Mod settings indicate when gameplay changes are inactive for a direct mission or Trail launch. Use **Customize** where available to start with those changes. Edits made while inactive are saved for later games.

In the [Trail Maker](../Guides/ExtendedData/Custom%20Trail%20Mod%20Settings.md#english), choose **Author** to save the current value, **Host/Player** to use the player’s or host’s setting, or **Default** for the mod default. The top selector changes the whole mod. Select Author to edit a locked value. Your last author value is remembered until you close the mission.
