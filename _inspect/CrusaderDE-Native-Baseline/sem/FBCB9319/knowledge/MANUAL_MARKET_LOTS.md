# Manual marketplace lot sizes [Scope: Vanilla]

Native SHA-256 `FBCB93195FC7EFCA9BDAC5204852EFDD76F9818F59A6711750D77C9CEF2831E2`.
The installed engine, the current manifest and the semantic export match.

## Sell quantity and HUD publication

The quantity helpers at `0xCE5E0` (normal) and `0xCE630` (large lot) read
the signed current stock at player manager `+0x12F090 + player * 0x583C + good * 4`.
Decoded comparisons cover all valid nonnegative stocks.

| Stock before sale | Normal lot | Large lot |
|---|---:|---:|
| 0–4 | actual stock | actual stock |
| 5–24 | 5 | actual stock |
| 25–49 | 5 | 25 |
| 50–99 | 10 | 50 |
| 100–199 | 20 | 100 |
| 200 or more | 50 | 200 |

`0x19D960` exports the normal price and quantity at `0x19EC47` and
`0x19EC63`. The large-lot preview overrides them at `0x19ECB5` and
`0x19ECCA`. Its price calls `0xCEBB0`, which uses the same quantity
helper as its quantity preview. The normal price calls `0xCEB50`, which
uses the normal quantity helper. Both multiply the quantity by the base
sell price divided by five with signed truncation. In the [managed HUD](../managed/BC8B6A39/decompiled/FatControler.cs),
the trade panel reads `trade_sell_amounts` for the label and disables the
sell button for an amount at or below zero.

## Executed trade

The execution branch of the chore handler at `0x12EF0` reads the three
32-bit payload words and calls `0xD5A00` with that data and the chore's
player. `0xD5A00` takes buy/sell mode, good ID and the lot selector.
At execution, it queries the corresponding quantity and price functions
again. The sale credits gold and then calls `0xB7D80` for the quantity.
Keeping the HUD open across multiple sales does not keep the initial
lot size. The amount is recalculated from stock for each sale.

For purchases `0xD5A00` asks the storage path for five or twenty-five
units, depending on the lot selector. It checks affordability and debits
gold after storage accepts the goods. The five-unit base price and
other market callers are described in [MARKET_PRICE_QUERIES.md](MARKET_PRICE_QUERIES.md).

CrusaderArena observed normal sales of 50 units at the 200-stock tier
and then 20 per click when stock fell below the tier. Its harness used
an incomplete lot model for that tier. [Dated external observation](https://github.com/hesamsheikh/CrusaderArena/blob/72ee0c2eb1bab8a061af748b6286c03ddaf418c6/docs/status.md#L84-L106)
