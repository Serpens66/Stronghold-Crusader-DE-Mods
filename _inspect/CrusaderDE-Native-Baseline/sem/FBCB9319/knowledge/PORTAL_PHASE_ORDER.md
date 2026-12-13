# Chore placement and portal refresh phase order [Scope: Vanilla]

Static audit, 2026-12-13. Canonical installed `CrusaderDE.dll` SHA-256
`FBCB93195FC7EFCA9BDAC5204852EFDD76F9818F59A6711750D77C9CEF2831E2`
matches CURRENT and the selected semantic dataset. Addresses are RVAs, preferred
image base `0x180000000`. Confidence: **confirmed static** for the listed call
order and branches. No game, native-function or runtime-hook execution.

## Evidence and bounds

Complete paginated Binary Ninja captures: [portal/lifetime/phase evidence](../binja/portal-lifetime-phase-evidence.json),
functions `0x86680`, `0xCDE60`, `0x1F7E0`, `0x21EE0`, `0x12090`, `0x23620`
and `0x23F10`. [Canonical crosscheck](../binja/portal-phase-order-crosscheck.json)
pins selected spans, exported body identities, individually decoded call/gate
instructions and the opcode-28 handler pointer. Where a selected-size contiguous
span differs from the exported raw-body hash, both are retained separately;
no byte-identical body claim is made for those functions.

This closes the ordinary queued-placement-versus-refresh question in
[PORTAL_TABLE.md](PORTAL_TABLE.md#open-points). It also records the distinct
nonpositive-date incoming path, so the result is not generalized to every way
of calling a constructor. Managed rendering cadence, network arrival timing,
arbitrary hooks, direct SDK placement and replay scheduling are outside scope.

## Order in DLL_RunTick [Vanilla facts]

When `DLL_RunTick` reaches its unpaused simulation block, the relevant order is:

| Callsite | Callee | Role in this audit |
|---|---|---|
| `0x869E3` | `0x1F7E0` | Apply eligible queued Chores, if the local/remote readiness and frame-skip gates allow this call. |
| `0x869EF` | `0xCDE60` | Simulation orchestration; receives the effective frame-skip flag. |
| `0x86A03` | `0x23620` | Drain received transport records for native modes other than 0 and 99. |

The first call is conditional independently of merely entering the unpaused
block. A remote readiness rejection can set frame-skip and skip Chore execution;
an existing frame-skip does likewise. `0xCDE60` can still be entered with that
flag and has further guards. No statement here equates one `DLL_RunTick` call
with one advanced simulation tick or one portal refresh.

## Queued placement precedes that invocation's normal refresh [Vanilla facts]

`0x1F7E0(choreManager)` calls `0x21EE0` to collect eligible queued records.
That selector scans the native queued-record range, requires the record's
state byte to be nonzero and below 10, and requires its signed scheduled tick
to be <= the current simulation tick. Its ordering/readiness checks remain
authoritative; an emitted or received record is not automatically executed now.

For each selected record, `0x1F7E0` sets operation mode at manager `+0x84CCC`
to zero, establishes the source-player context, and calls the opcode table
at image `0x2C7A30`. After application it sets the record state to 10.
The canonical pointer at `0x2C7A30 + 28*8` is `0x12090`.

In operation mode zero, `0x12090` decodes its placement arguments, applies the
native cost/admission condition, and invokes construction `0x6D580` when
admitted. The existing gate-construction audit establishes its synchronous
small/large gate constructors `0x74080/0x74240` and allocation `0xD8510`.
The opcode's local size/serialization branches are not separately redefined
as new public payload contracts here.

Thus a gate allocated by a selected ordinary queued placement exists **before**
the subsequent `0xCDE60` call. If that call reaches its normal portal refresh,
the new record can be visited in the same `DLL_RunTick` invocation. The earlier
unqualified wording that fields always wait for another invocation is too broad.
The allocated record's own initialization, identity and enabled state still
matter; merely entering construction proves neither successful placement nor
successful routing.

## Order inside the eligible simulation path [Vanilla facts]

The relevant `0xCDE60` sequence is:

1. Conditional building/gate processing and region rebuild `0xE49D0` at `0xCE0BD`.
2. In its more tightly gated advancing-update block, portal refresh `0xF4540`
   at `0xCE1A8`.
3. Building cleanup/update `0xC60F0` at `0xCE1B4`.
4. Later AI, unit and group updates.

The rebuild and refresh have different surrounding conditions; a call to the
former need not mean a rebuild occurred, and entering this function need not
reach the latter. The refresh samples the component grid then present. This
order alone does not prove that every component number is freshly rebuilt.

Cleanup can therefore finalize a building after that path has already refreshed
its old portal identity. Other late updates can also mutate topology after the
normal pass. The exact mark/clear/reuse contract is in
[PORTAL_BUILDING_LIFETIME.md](PORTAL_BUILDING_LIFETIME.md); no universal one-tick
retirement or freshness guarantee follows from this call order.

## Incoming nonpositive-date execution is a different phase [Vanilla facts]

`0x23620`, called after `0xCDE60`, drains received records in native modes
other than 0/99. Its ordinary decoded-action path calls `0x23F10`.
That function first uses operation mode 2 to determine/capture the payload
layout. This handler call is **not** placement execution: `0x12090` applies
construction only in operation mode zero.

Then the stored scheduled tick decides the path:

- Signed tick > 0: copy the payload into queued-record storage. Application
  is left to a later eligible `0x1F7E0` pass.
- Signed tick <= 0: copy the payload into the active parser buffer, establish
  its player context, set operation mode zero and invoke the opcode handler
  immediately, then finish the record.

Consequently a permitted opcode-28 record entering this nonpositive-date branch
can execute its construction **after** the earlier normal portal pass of this
invocation. It has missed that pass; a later refresh or another explicit update
must be considered separately. This establishes native branch capability, not
that ordinary player UI placement emits such timestamps, that an arbitrary
network payload is accepted, or that every packet path shares this phase.

## Practical boundary of the static result [Vanilla facts]

For pathfinding consumers, record allocation time, counted-header visibility,
component refresh, final building removal and frame presentation are distinct
events. Queued actions can precede refresh; immediate incoming actions and late
cleanup can follow it. A blanket rule that every player placement is before
refresh, or always becomes visible exactly one tick later, is unsupported.
No additional hook, cache change or mod correction is prescribed by this audit.
