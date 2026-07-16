// Second golden generator: extracts the REAL function bodies from
// server/src/space/runtime.js and server/src/space/combat/damage.js by name
// (brace matching on the actual source text) and executes them, so every golden
// below is produced by genuine repo code — not a re-implementation.
//
// Run:  node unity/tools/generateGoldens2.js
const fs = require("fs");
const path = require("path");
const os = require("os");

const runtimeSource = fs.readFileSync(
  path.join(__dirname, "../../server/src/space/runtime.js"),
  "utf8",
);
const damageSource = fs.readFileSync(
  path.join(__dirname, "../../server/src/space/combat/damage.js"),
  "utf8",
);

function extractFunction(source, name) {
  const marker = `function ${name}(`;
  const start = source.indexOf(marker);
  if (start < 0) {
    throw new Error(`function not found: ${name}`);
  }

  // Skip the parameter list first (it may contain braces in default values,
  // e.g. `options = {}`), then brace-match the body.
  const parenStart = start + marker.length - 1;
  let parenDepth = 0;
  let bodyBraceStart = -1;
  for (let i = parenStart; i < source.length; i++) {
    const ch = source[i];
    if (ch === "(") parenDepth++;
    else if (ch === ")") {
      parenDepth--;
      if (parenDepth === 0) {
        bodyBraceStart = source.indexOf("{", i);
        break;
      }
    }
  }
  if (bodyBraceStart < 0) {
    throw new Error(`could not find body of ${name}`);
  }

  let depth = 0;
  for (let i = bodyBraceStart; i < source.length; i++) {
    const ch = source[i];
    if (ch === "{") depth++;
    else if (ch === "}") {
      depth--;
      if (depth === 0) {
        return source.slice(start, i + 1);
      }
    }
  }
  throw new Error(`unbalanced braces extracting ${name}`);
}

const RUNTIME_FUNCTIONS = [
  "roundNumber",
  "buildPerpendicular",
  "getTurnMetrics",
  "slerpDirection",
  "deriveTurnDegreesPerTick",
  "deriveOfficialTauSeconds",
  "deriveAgilitySeconds",
  "getCurrentAlignmentDirection",
  "integrateVelocityTowardTarget",
  "rotateDirectionToward",
  "applyDesiredVelocity",
  "getCommandDirection",
  "advanceGotoMovement",
  "getTargetMotionPosition",
  "getFollowMotionProfile",
  "advanceFollowMovement",
  "advanceOrbitMovement",
  "getMissileImpactDistance",
  "resolveMissileTargetStepStartPosition",
  "resolveMissileSweptImpact",
  "advanceMissileMovement",
  "advancePassiveRechargeRatio",
  "settlePassiveRechargeRatio",
  "buildUndockMovement",
  "calculateAlignTimeSecondsFromMassInertia",
];

const DAMAGE_FUNCTIONS = [
  "getEntityMaxHealthLayers",
  "getEntityCurrentHealthLayers",
  "hasDamageableHealth",
  "normalizeDamageVector",
  "sumDamageVector",
  "getLayerResonances",
  "applyDamageToEntity",
];

// Prelude: the small verbatim helpers/constants the extracted functions close
// over (copied 1:1 from runtime.js / damage.js), plus stubs for logging.
const prelude = `
const DEFAULT_UP = Object.freeze({ x: 0, y: 1, z: 0 });
const DEFAULT_RIGHT = Object.freeze({ x: 1, y: 0, z: 0 });
const MAX_SUBWARP_SPEED_FRACTION = 1.0;
const TURN_ALIGNMENT_RADIANS = 4 * (Math.PI / 180);
const DESTINY_ACCEL_LOG_DENOMINATOR = Math.log(10000);
const DESTINY_ALIGN_LOG_DENOMINATOR = Math.log(4);
const PASSIVE_RECHARGE_FULL_SNAP_UNITS = 1;

function toFiniteNumber(value, fallback = 0) {
  const numeric = Number(value);
  return Number.isFinite(numeric) ? numeric : fallback;
}
function toInt(value, fallback = 0) {
  return Math.trunc(toFiniteNumber(value, fallback));
}
function clamp(value, min, max) {
  return Math.min(Math.max(value, min), max);
}
function cloneVector(source, fallback = { x: 0, y: 0, z: 0 }) {
  return {
    x: toFiniteNumber(source && source.x, fallback.x),
    y: toFiniteNumber(source && source.y, fallback.y),
    z: toFiniteNumber(source && source.z, fallback.z),
  };
}
function addVectors(a, b) { return { x: a.x + b.x, y: a.y + b.y, z: a.z + b.z }; }
function subtractVectors(a, b) { return { x: a.x - b.x, y: a.y - b.y, z: a.z - b.z }; }
function scaleVector(v, s) { return { x: v.x * s, y: v.y * s, z: v.z * s }; }
function magnitude(v) { return Math.sqrt((v.x ** 2) + (v.y ** 2) + (v.z ** 2)); }
function distance(a, b) { return magnitude(subtractVectors(a, b)); }
function dotProduct(a, b) { return (a.x * b.x) + (a.y * b.y) + (a.z * b.z); }
function crossProduct(a, b) {
  return {
    x: (a.y * b.z) - (a.z * b.y),
    y: (a.z * b.x) - (a.x * b.z),
    z: (a.x * b.y) - (a.y * b.x),
  };
}
function normalizeVector(source, fallback = { x: 1, y: 0, z: 0 }) {
  const vector = cloneVector(source, fallback);
  const length = magnitude(vector);
  if (!Number.isFinite(length) || length <= 0) {
    return cloneVector(fallback);
  }
  return scaleVector(vector, 1 / length);
}
function summarizeVector(vector) {
  return {
    x: roundNumber(vector && vector.x),
    y: roundNumber(vector && vector.y),
    z: roundNumber(vector && vector.z),
  };
}
// stubs for debug-only paths inside extracted functions
function logMissileDebug() {}
function summarizeMissileEntity() { return null; }
function summarizeRuntimeEntityForMissileDebug() { return null; }
function normalizeTraceValue(v) { return v; }
function clearTrackingState() {}
function getStationApproachPosition(target) { return cloneVector(target && target.position); }

// damage.js constants (fallback attribute IDs) + attribute stub
const DAMAGE_TYPES = Object.freeze(["em", "thermal", "kinetic", "explosive"]);
const ATTRIBUTE_STRUCTURE_HP = 9;
const ATTRIBUTE_ARMOR_HP = 265;
const ATTRIBUTE_SHIELD_CAPACITY = 263;
const ATTRIBUTE_ARMOR_EM_RESONANCE = 267;
const ATTRIBUTE_ARMOR_EXPLOSIVE_RESONANCE = 268;
const ATTRIBUTE_ARMOR_KINETIC_RESONANCE = 269;
const ATTRIBUTE_ARMOR_THERMAL_RESONANCE = 270;
const ATTRIBUTE_SHIELD_EM_RESONANCE = 271;
const ATTRIBUTE_SHIELD_EXPLOSIVE_RESONANCE = 272;
const ATTRIBUTE_SHIELD_KINETIC_RESONANCE = 273;
const ATTRIBUTE_SHIELD_THERMAL_RESONANCE = 274;
const ATTRIBUTE_STRUCTURE_EM_RESONANCE = 113;
const ATTRIBUTE_STRUCTURE_THERMAL_RESONANCE = 110;
const ATTRIBUTE_STRUCTURE_KINETIC_RESONANCE = 109;
const ATTRIBUTE_STRUCTURE_EXPLOSIVE_RESONANCE = 111;
function getEntityAttributeValue(entity, attributeID, fallback = NaN) {
  const value = entity && entity._attrs ? entity._attrs[attributeID] : undefined;
  return value === undefined ? fallback : value;
}
function round6(value) {
  return Math.round(toFiniteNumber(value, 0) * 1e6) / 1e6;
}
`;

const extracted = [
  ...RUNTIME_FUNCTIONS.map((name) => extractFunction(runtimeSource, name)),
  ...DAMAGE_FUNCTIONS.map((name) => extractFunction(damageSource, name)),
].join("\n\n");

const exportsBlock = `
module.exports = { ${[...RUNTIME_FUNCTIONS, ...DAMAGE_FUNCTIONS].join(", ")} };
`;

const harnessPath = path.join(os.tmpdir(), `evejs-golden-harness-${process.pid}.js`);
fs.writeFileSync(harnessPath, prelude + "\n" + extracted + "\n" + exportsBlock);
const ref = require(harnessPath);
fs.unlinkSync(harnessPath);

const p = (v) => Number(Number(v).toPrecision(17));
const pv = (v) => ({ x: p(v.x), y: p(v.y), z: p(v.z) });

// ---------------------------------------------------------------------------
// Scenario helpers
// ---------------------------------------------------------------------------
function makeFrigate() {
  return {
    kind: "ship",
    position: { x: 0, y: 0, z: 0 },
    velocity: { x: 0, y: 0, z: 0 },
    direction: { x: 1, y: 0, z: 0 },
    targetPoint: { x: 0, y: 0, z: 0 },
    mode: "STOP",
    speedFraction: 0,
    mass: 1067000,
    inertia: 3.19,
    maxVelocity: 365,
    radius: 44,
    agilitySeconds: 0,
    alignTime: 0,
    maxAccelerationTime: 0,
    orbitSign: 1,
  };
}

const out = {};

// --- 1. Turn model ---
{
  const bigTurn = ref.rotateDirectionToward(
    { x: 1, y: 0, z: 0 },
    { x: 0, y: 0, z: 1 },
    0.1,
    3.40373,   // frigate tau
    0.8,
  );
  const smallSnap = ref.rotateDirectionToward(
    { x: 1, y: 0, z: 0 },
    normalizeLocal({ x: 1, y: 0.03, z: 0 }),
    0.1,
    3.40373,
    0.8,
  );
  const restSnap = ref.rotateDirectionToward(
    { x: 1, y: 0, z: 0 },
    { x: 0, y: 0, z: 1 },
    0.1,
    3.40373,
    0.05,
  );
  out.turnModel = {
    bigTurn: { direction: pv(bigTurn.direction), degrees: p(bigTurn.degrees), snapped: bigTurn.snapped },
    smallSnap: { direction: pv(smallSnap.direction), snapped: smallSnap.snapped },
    restSnap: { direction: pv(restSnap.direction), snapped: restSnap.snapped },
  };
  function normalizeLocal(v) {
    const m = Math.hypot(v.x, v.y, v.z);
    return { x: v.x / m, y: v.y / m, z: v.z / m };
  }
}

// --- 2. GOTO trajectory (50 ticks of 0.1 s toward a diagonal point) ---
{
  const entity = makeFrigate();
  entity.mode = "GOTO";
  entity.speedFraction = 1;
  entity.targetPoint = { x: 100000, y: 20000, z: -50000 };
  const samples = {};
  for (let tick = 1; tick <= 50; tick++) {
    ref.advanceGotoMovement(entity, 0.1);
    if (tick === 1 || tick === 10 || tick === 50) {
      samples[`tick${tick}`] = {
        position: pv(entity.position),
        velocity: pv(entity.velocity),
        direction: pv(entity.direction),
      };
    }
  }
  out.gotoTrajectory = samples;
}

// --- 3. Orbit trajectory (100 ticks around a static target) ---
{
  const entity = makeFrigate();
  entity.position = { x: 20000, y: 3000, z: 0 };
  entity.velocity = { x: 0, y: 0, z: 120 };
  entity.direction = { x: 0, y: 0, z: 1 };
  entity.mode = "ORBIT";
  entity.orbitDistance = 5000;
  entity.orbitNormal = { x: 0, y: 1, z: 0 };
  const target = {
    kind: "ship",
    position: { x: 0, y: 0, z: 0 },
    velocity: { x: 0, y: 0, z: 0 },
    radius: 100,
  };
  const samples = {};
  for (let tick = 1; tick <= 100; tick++) {
    ref.advanceOrbitMovement(entity, target, 0.1);
    if (tick === 1 || tick === 25 || tick === 100) {
      samples[`tick${tick}`] = {
        position: pv(entity.position),
        velocity: pv(entity.velocity),
        orbitNormal: pv(entity.orbitNormal),
      };
    }
  }
  out.orbitTrajectory = samples;
}

// --- 4. Follow trajectory (moving target, keep-at-range 7500) ---
{
  const entity = makeFrigate();
  entity.position = { x: 60000, y: 0, z: 0 };
  entity.mode = "FOLLOW";
  entity.followRange = 7500;
  const target = {
    kind: "ship",
    position: { x: 0, y: 0, z: 0 },
    velocity: { x: 0, y: 0, z: 80 },
    radius: 100,
  };
  const samples = {};
  for (let tick = 1; tick <= 100; tick++) {
    // target moves in a straight line at 80 m/s
    target.position = { x: 0, y: 0, z: 80 * 0.1 * tick };
    ref.advanceFollowMovement(entity, target, 0.1);
    if (tick === 1 || tick === 50 || tick === 100) {
      samples[`tick${tick}`] = {
        position: pv(entity.position),
        velocity: pv(entity.velocity),
      };
    }
  }
  out.followTrajectory = samples;
}

// --- 5. Missile swept impact (pure) ---
{
  const hit = ref.resolveMissileSweptImpact(
    { x: 0, y: 0, z: 0 },        // missile start
    { x: 6000, y: 0, z: 0 },     // missile velocity
    { x: 500, y: 40, z: 0 },     // target start
    { x: 520, y: 40, z: 0 },     // target end (slow drift)
    60,                            // target radius
    0.1,
  );
  const miss = ref.resolveMissileSweptImpact(
    { x: 0, y: 0, z: 0 },
    { x: 6000, y: 0, z: 0 },
    { x: 500, y: 400, z: 0 },
    { x: 500, y: 400, z: 0 },
    60,
    0.1,
  );
  const inside = ref.resolveMissileSweptImpact(
    { x: 0, y: 0, z: 0 },
    { x: 6000, y: 0, z: 0 },
    { x: 10, y: 0, z: 0 },
    { x: 10, y: 0, z: 0 },
    60,
    0.1,
  );
  out.missileSweep = { hit, miss, inside };
}

// --- 6. Missile movement step goldens ---
{
  const missile = {
    kind: "missile",
    position: { x: 0, y: 0, z: 0 },
    velocity: { x: 0, y: 0, z: 0 },
    direction: { x: 1, y: 0, z: 0 },
    targetPoint: { x: 0, y: 0, z: 0 },
    maxVelocity: 6000,
    radius: 5,
    launchedAtMs: 100,
    expiresAtMs: 10000,
    speedFraction: 0,
  };
  const target = {
    kind: "ship",
    position: { x: 2000, y: 0, z: 0 },
    velocity: { x: 0, y: 0, z: 150 },
    radius: 60,
  };
  const steps = [];
  for (let tick = 1; tick <= 5; tick++) {
    const nowMs = tick * 100;
    target.position = { x: 2000, y: 0, z: 150 * 0.1 * (tick - 1) };
    ref.advanceMissileMovement(missile, target, 0.1, nowMs);
    steps.push({
      tick,
      position: pv(missile.position),
      velocity: pv(missile.velocity),
      pendingGeometryImpact: missile.pendingGeometryImpact === true,
      pendingGeometryImpactAtMs: missile.pendingGeometryImpactAtMs ?? null,
    });
    if (missile.pendingGeometryImpact) break;
  }
  out.missileFlight = steps;
}

// --- 7. Passive recharge (shield/cap curve) ---
{
  out.passiveRecharge = {
    quarterAfter10s: p(ref.advancePassiveRechargeRatio(0.25, 10, 1000)),
    lowAfter100s: p(ref.advancePassiveRechargeRatio(0.01, 100, 625)),
    nearFullSnap: p(ref.settlePassiveRechargeRatio(0.99992, 6750)),
    noSnap: p(ref.settlePassiveRechargeRatio(0.99, 6750)),
    zeroStays: p(ref.advancePassiveRechargeRatio(0, 10, 1000)),
  };
}

// --- 8. Damage application ---
{
  function makeTargetShip() {
    return {
      kind: "ship",
      shieldCapacity: 500,
      armorHP: 400,
      structureHP: 350,
      conditionState: { shieldCharge: 1, armorDamage: 0, damage: 0 },
      _attrs: {
        [271]: 1.0,   // shield EM resonance
        [274]: 0.8,   // shield thermal
        [273]: 0.6,   // shield kinetic
        [272]: 0.5,   // shield explosive
        [267]: 0.5,   // armor EM
        [270]: 0.65,  // armor thermal
        [269]: 0.75,  // armor kinetic
        [268]: 0.9,   // armor explosive
        [113]: 1, [110]: 1, [109]: 1, [111]: 1,
      },
    };
  }

  const shieldOnly = makeTargetShip();
  const r1 = ref.applyDamageToEntity(shieldOnly, { em: 100, thermal: 50, kinetic: 50, explosive: 0 });
  const breakthrough = makeTargetShip();
  const r2 = ref.applyDamageToEntity(breakthrough, { em: 400, thermal: 300, kinetic: 200, explosive: 100 });
  const overkill = makeTargetShip();
  const r3 = ref.applyDamageToEntity(overkill, { em: 2000, thermal: 2000, kinetic: 2000, explosive: 2000 });

  const pickLayers = (r) => ({
    after: r.data.afterLayers,
    condition: {
      shieldCharge: p(r.data.afterConditionState.shieldCharge),
      armorDamage: p(r.data.afterConditionState.armorDamage),
      damage: p(r.data.afterConditionState.damage),
    },
    destroyed: r.data.destroyed,
  });
  out.damage = {
    shieldOnly: pickLayers(r1),
    breakthrough: pickLayers(r2),
    overkill: pickLayers(r3),
  };
}

// --- 9. Undock movement ---
{
  const entity = makeFrigate();
  entity.position = { x: 5000, y: 100, z: -300 };
  ref.buildUndockMovement(entity, { x: 0, y: 0, z: -1 }, 1);
  out.undock = {
    mode: entity.mode,
    speedFraction: p(entity.speedFraction),
    direction: pv(entity.direction),
    targetPoint: pv(entity.targetPoint),
    velocity: pv(entity.velocity),
  };
}

console.log(JSON.stringify(out, null, 2));
