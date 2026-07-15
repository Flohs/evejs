# EveJS → Unity Movement Port

A Unity port of the EveJS server's ship movement simulation — the Destiny-style
flight model (approach / align / orbit / keep-at-range / stop) and the full
three-phase warp state machine, migrated from JavaScript to C# and verified
against the original implementation with golden-value parity tests.

```
unity/
├── EveJsUnity/          Unity project (open this folder in Unity Hub)
├── tools/
│   └── generateGoldens.js   Runs the ORIGINAL JS movement code in Node to
│                            produce the golden values used by the C# tests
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
   5 AU · **4** stop.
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
| `WarpMath`, `WarpState` | `movement/warp/movementWarpState.js` (profile build, align gate, progress, stop distances) |
| `SpaceSimulation` | movement portion of `runtime.js` scene tick + command handlers (`CmdGotoDirection`, `CmdOrbit`, `CmdFollowBall`, `CmdWarpToStuff`, …) |
| `EveMath`, `MovementConstants` | vector helpers and tuning constants |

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

- **`MovementParityTests`** — assert against golden values produced by running
  the *original JS implementation* (`tools/generateGoldens.js`, executed with
  Node against `server/src/space/movement/warp/movementWarpState.js`). The port
  matches to 1e-12: warp profiles (long + short), warp progress samples, the
  velocity integrator, the align-to-warp gate, align-time formula, and
  per-kind warp stop distances.
- **`SpaceSimulationTests`** — behavioral: acceleration to max velocity,
  exponential stop decay, orbit/keep-at-range convergence, full
  align→activate→arrive warp flow, command rejection during warp, and
  tick-rate independence of warp arrival.

The suite (plus a benchmark) also runs on plain .NET with stubs — during
development it was executed with .NET 8: **16/16 tests pass**, and simulating
**1,401 entities (400 ships + 1,000 drones + hub, all actively orbiting) costs
~0.32 ms per 100 ms tick** — ~0.3% of one core, unoptimized and without Burst.

## What was intentionally NOT ported

- **Client-sync machinery** (`movementDeliveryPolicy.js`, `destinyAuthority.js`,
  dispatch/stamp/"jolt" logic, `destiny.js` wire serialization): exists only to
  keep the retail EVE client's local simulation in sync. Unity owns the client,
  so this layer is unnecessary. Related emulator-only tunings are marked
  `[retail-client]` in `MovementConstants` (e.g. the 5 s warp decel grace is 0
  here — configurable via `SpaceSimulation.WarpDecelGraceMs`).
- **Missiles** (swept-sphere collision), **docking/undocking/stargate-jump
  transitions**, **NPC AI**: separate concerns; the movement core they sit on
  is all here.
- **Fitting/dogma modifiers** (MWD/AB, webs, warp scramblers): the sim reads
  final stats from `ShipDefinition`; a modifier pipeline can layer on top by
  swapping the `ShipMovementStats` on the entity at runtime.

## License note

The parent EveJS project is AGPL-3.0 and emulates EVE Online, which is CCP's
IP; the same considerations apply to this port. Ship stats in the sample
content approximate public EVE values for testing.
