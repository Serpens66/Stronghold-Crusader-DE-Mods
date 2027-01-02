# UnitCosts

Set a shared gold price for each recruitable unit, then choose different prices for **human players** and **AI opponents**. You can also require goods, including goods from other active mods. Variants added by other mods can have their own prices.

- Leave a price blank to inherit the shared setting. Enter **0** to remove that price. Use **±** for a surcharge or discount. For example, a price of 16 with a change of -4 costs 12 before bonuses.
- **No Weapons** removes a European unit’s usual equipment requirements for everyone, including horses for knights. Goods you add separately still apply.
- The recruitment menu shows your current price, including temporary discounts and surcharges. You need all required goods to recruit.
- You can require an available stable horse for eligible units recruited by human players.

The **=** columns show the prices set in this mod before temporary bonuses. A question mark means the inherited price is unknown.

## AI purchases and limits

With **BugfixesAndQoL 1.0.278+**, **APIShared 0.118.1+** and **AI buys missing goods** enabled, the AI uses its stock first. It needs a working market and enough gold for both the order and any missing goods. Purchases go straight to the order, even with full storage. A failed order leaves no purchased goods behind.

The AI can use a mod good it already owns. To buy more, it needs an active offer from the supplying mod or another mod. The AI can stop recruiting a unit if its price is too high or a required good is unavailable. Direct purchases do not supply the usual weapons, armour or stable horses. Those requirements still apply unless removed separately.

In multiplayer, choose goods that the supplying mod supports in multiplayer. To pay with physically stored goods in multiplayer, use **APIShared 0.114.0 or newer**. If the mod that provides a required good is missing, the order cannot be completed.

## Requirements and settings

This mod requires the Script Extender and **APIShared 0.107.0 or newer**. For automatic support for goods from other mods, use **APIShared 0.110.0 or newer**. Subscribe to APIShared separately when using the Steam modpack. Mod settings indicate when gameplay changes are inactive for a direct mission or Trail launch. Use **Customize** where available to start with those changes. Edits made while inactive are saved for later games.

In the [Trail Maker](../Guides/ExtendedData/Custom%20Trail%20Mod%20Settings.md#english), choose **Author** to save the current value, **Host/Player** to use the player’s or host’s setting, or **Default** for the mod default. The top selector changes the whole mod. Select Author to edit a locked value. Your last author value is remembered until you close the mission.
