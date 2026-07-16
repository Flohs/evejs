# EveJS → Unity Space Simulation Port

A Unity port of the EveJS server's space simulation — the Destiny-style flight
model (approach / align / orbit / keep-at-range / stop), the full three-phase
warp state machine, missiles with swept-sphere collision, docking/undocking,
stargate jumps with multi-system support, the EVE damage + passive shield
recharge model, turret hit math (tracking/falloff/wrecking rolls), the module
modifier pipeline (MWD/AB, stacking-penalized webs, warp scramblers) and an
NPC combat pilot — migrated from JavaScript to C# and verified against the
original implementation with golden-value parity tests.

```
unity/
├── EveJsUnity/          Unity project (open this folder in Unity Hub)
├── tools/
│   ├── generateGoldens.js    Runs the ORIGINAL JS warp/movement module in Node
│   ├── generateGoldens2.js   Extracts the real function bodies from runtime.js
│   │                         and damage.js by name and executes them for the
│   │                         second golden set (steering, missiles, damage)
│   └── generateGoldens3.js   Same extraction approach for laserTurrets.js,
│                             liveFittingState.js (stacking penalty) and the
│                             propulsion boost from runtime.js
└── README.md
```

## Unity version

The project is pinned to **Unity 6.3 LTS (6000.3.x)** — the latest Unity
release line (there is no Unity 6.5). Opening it with any newer 6000.x editor
just triggers Unity's normal upgrade prompt and is fine.

## Getting started

1. Open `unity/EveJsUnity` in Unity Hub (Unity 6000.3+). Let it import.
2. **Tools → EVE → Create Sample Content** — generates a `ShipDatabase` asset
   with 15 EVE-flavored hulls (Rifter, Caracal, Raven, drones, …) under
   `Assets/EveJs/Content/`.
3. **Tools → EVE → Create Demo Scene** — builds and saves a ready-to-play scene
   (simulation host, camera with floating origin, demo fleet).
4. Press Play. Keys: **1** orbit the focus ship · **2** approach · **3** warp
   5 AU · **4** stop · **5** fleet missile volley at focus · **6** spawn a
   hostile NPC squad 30 km out · **7** toggle MWD on the focus ship.
5. **Tools → EVE → Ship Database** — the ship configuration editor: browse,
   search, create, clone and delete hulls; each ship shows live derived stats
   (tau, align time, warp-time previews) computed with the exact flight model.

Run the test suite via **Window → General → Test Runner → EditMode**.

## Architecture

Three assemblies, strictly layered:

### `EveJs.Movement` (Assets/EveJs/Runtime/Core) — pure simulation, no UnityEngine

The actual port. Engine-agnostic C# over `Unity.Mathematics.double3`
(double precision — solar-system coordinates do not fit in floats):

| C# | Ported from |
|---|---|
| `MovementIntegrator` | `runtime.js` `integrateVelocityTowardTarget`, `applyDesiredVelocity`, `rotateDirectionToward`, align/tau formulas |
| `MovementSteering` | `runtime.js` `advanceGotoMovement` / `advanceFollowMovement` / `advanceOrbitMovement` |
| `WarpMath`, `WarpState` | `movement/warp/movementWarpState.js` (profile build, align gate, progress, stop distances) |
| `MissileMath` | `runtime.js` `advanceMissileMovement`, `resolveMissileSweptImpact` (relative swept-sphere collision, launch/expiry timing) |
| `DamageModel` | `combat/damage.js` `applyDamageToEntity` (shield→armor→structure with per-type resonances) + `runtime.js` passive recharge curve (`advancePassiveRechargeRatio`) |
| `StationAndGates`, docking/jump APIs | `runtime.js` `acceptDocking` (4 s accept delay), `buildUndockMovement`, `CmdStargateJump` essentials |
| `TurretMath` | `combat/laserTurrets.js` `resolveTurretShot` — chance = 0.5^(tracking² + range²), wrecking shots (<1% roll, 3×), quality damage scaling |
| `ModifierPipeline`, `ShipEffect` | `liveFittingState.js` `getStackedMultiplierFactor` (EVE stacking penalty, e^((i/2.67)²)) + `runtime.js` `applyPropulsionEffectStateToEntity` (MWD/AB boost, mass, sig bloom); webs and warp scramblers (scram blocks warp entry + MWDs). Effective stats always recompute from `BaseStats`, so effects are reversible |
| `NpcPilot` | `npc/npcBehaviorLoop.js` combat doctrine: nearest-target aggro, FOLLOW to close range with the exact reacquire/settle thresholds and latch, hand-off to ORBIT, turret/missile cycling |
| `SpaceSimulation` | space-domain portion of the `runtime.js` scene tick + command handlers (`CmdGotoDirection`, `CmdOrbit`, `CmdFollowBall`, `CmdWarpToStuff`, `CmdDock`, …) |
| `EveMath`, `MovementConstants` | vector helpers and tuning constants |

Entities carry a `SolarSystemId`; all interactions (orbit, follow, warp-to,
dock, missile guidance) are enforced same-system, and `JumpStargate` transfers
a ship between systems through linked gate pairs. Missiles are FOLLOW balls
with a flight-time budget that impact via a relative swept-sphere test (no
tunneling at 100 ms ticks); `MissileImpacted` / `MissileExpired` /
`DockCompleted` / `StargateJumped` / `EntityDestroyed` events surface the
outcomes.

Key properties preserved from the server:
- Velocity is an exponential lag toward the commanded velocity with
  `tau = mass · inertia / 1e6`; position uses the exact closed-form integral,
  so results are tick-rate independent.
- Align time = `ln(4) · tau`. Warp entry requires 6° alignment at ≥ 74.9% max
  speed (forced after align time + 300 ms).
- Warp: accel `v = k·e^(k·t)` with `k = warpSpeed AU/s`, cruise at
  `warpSpeed · 1 AU/s`, decel with `k/3` (capped at 2) down to
  `min(maxVelocity/2, 100) m/s`, short-warp peak-speed reduction, per-kind
  landing distances (gates 2500 m, planets +1000 km, …).
- The simulation clock is explicit (`Tick(deltaMs)`) — deterministic and
  testable without Unity.

### `EveJs.Movement.Unity` (Assets/EveJs/Runtime/Unity) — Unity integration

- **`SpaceWorld`** — scene host; ticks the sim at 100 ms (the server cadence)
  via an accumulator and stores per-entity snapshots for render interpolation.
- **`ShipEntity`** — *the ship component for prefabs.* Assign a
  `ShipDefinition`, put it on a prefab with your model (or let it auto-spawn
  `definition.modelPrefab`). The transform is a pure view: every frame it takes
  the interpolated sim position through the floating origin. Fly the ship with
  its command API: `Approach`, `KeepAtRange`, `Orbit`, `AlignTo`, `WarpTo`,
  `WarpToPoint`, `SetSpeedFraction`, `Stop`, `GotoDirection`, `GotoPoint`.
- **`FloatingOrigin`** — camera component. The sim runs in double meters; the
  origin follows the focus ship and re-bases when it drifts > 20 km, so
  everything rendered stays well inside float precision. Sim-driven views need
  no rebasing (they re-derive positions each frame); an `OriginShifted` event
  exists for particles/trails.
- **`ShipDefinition` / `ShipDatabase`** (ScriptableObjects) — the Unity
  stand-in for the dogma type table: mass, inertia modifier, max velocity,
  warp speed (AU/s), radius, signature radius, optional model prefab.
- **`DemoFleetController`, `SimpleShipCamera`** — demo/load-test helpers.

### `EveJs.Movement.Editor` (Assets/EveJs/Editor)

- **Ship Database window** (Tools/EVE/Ship Database) — searchable list,
  create/clone/delete, duplicate-typeId validation, inline inspector.
- **ShipDefinition inspector** — live derived handling (tau, align time,
  dropout speed) and warp-time previews for 0.1/1/5/20/50 AU computed with the
  ported model.
- **Sample content + demo scene generators.**

## Parity testing

`Assets/EveJs/Tests/Editor` contains:

- **`MovementParityTests`** — golden values produced by running the *original
  JS module* (`tools/generateGoldens.js` executes
  `movement/warp/movementWarpState.js` in Node). The port matches to 1e-12:
  warp profiles (long + short), warp progress samples, the velocity
  integrator, the align-to-warp gate, align-time formula, and per-kind warp
  stop distances.
- **`ReferenceParityTests2`** — golden values produced by *extracting the real
  function bodies* out of `runtime.js` / `combat/damage.js` by name and
  executing them (`tools/generateGoldens2.js`): the turn model, multi-tick
  GOTO/ORBIT/FOLLOW trajectories, missile swept impacts and full missile
  flights (including the server's 0.1 m impact-position rounding quirk,
  reproduced deliberately), the passive recharge curve, layered damage
  application with resonances, and undock movement.
- **`CombatAndModifierTests`** — goldens from `generateGoldens3.js`: turret
  shots (transversal hit, wrecking, deep-falloff miss, point blank), the
  stacking penalty table, and MWD/AB boosts — plus behavioral web slows and
  the scram-aborts-align / blocks-MWD flow.
- **`SpaceSimulationTests` / `SpaceSystemsTests` / `NpcPilotTests`** —
  behavioral: acceleration, stop decay, orbit/keep-at-range convergence, full
  align→activate→arrive warp flow, tick-rate independence, dock
  accept/complete/reject, undock placement, gate jumps and cross-system
  command rejection, missile hit/expiry through the sim, shield-recharge tick
  composition, destruction events, and the NPC pilot (follow→orbit latch,
  turret cycling, missile kills, NPC-vs-NPC exclusion, pilot pruning on death).

The suite (plus a benchmark) also runs on plain .NET with stubs — during
development it was executed with .NET 8: **48/48 tests pass**, and simulating
**1,401 entities (400 ships + 1,000 drones + hub, all actively orbiting) costs
~0.31 ms per 100 ms tick** — ~0.3% of one core, unoptimized and without Burst.

## What was intentionally NOT ported

- **Client-sync machinery** (`movementDeliveryPolicy.js`, `destinyAuthority.js`,
  dispatch/stamp/"jolt" logic, `destiny.js` wire serialization): exists only to
  keep the retail EVE client's local simulation in sync. Unity owns the client,
  so this layer is unnecessary. Related emulator-only tunings are marked
  `[retail-client]` in `MovementConstants` (e.g. the 5 s warp decel grace is 0
  here — configurable via `SpaceSimulation.WarpDecelGraceMs`).
- **Retail-protocol services** (macho-net packet marshaling, chat, market,
  agents, skills, inventory, gateway/express servers): protocol emulation for
  CCP's client and out-of-scope game services, not space simulation.
- **Full dogma engine**: the generic attribute/effect graph (thousands of
  modifiers, skills, charges). The port covers the movement/combat-relevant
  modifiers concretely (prop mods, webs, scramblers, with the real stacking
  penalty); extending `ShipEffect`/`ModifierPipeline` per attribute is the
  intended pattern.
- **Scenario layers** (dungeons, missions, CONCORD/drifter special behaviors,
  loot/wrecks): sit on top of the NPC pilot + combat primitives that ARE here.
- **Remaining ewar** (jams, damps, target painters, neuts): same shape as webs
  — new `ShipEffectKind`s plus their stat hooks.

## License note

The parent EveJS project is AGPL-3.0 and emulates EVE Online, which is CCP's
IP; the same considerations apply to this port. Ship stats in the sample
content approximate public EVE values for testing.
