// Generates golden parity values for the C# port by running the REAL
// movementWarpState.js from the repo, with math deps replicated 1:1 from
// server/src/space/runtime.js.
const path = require("path");
const {
  createMovementWarpStateHelpers,
} = require("/home/user/evejs/server/src/space/movement/warp/movementWarpState.js");

// ---- math deps copied verbatim (semantics) from runtime.js ----
const DEFAULT_RIGHT = Object.freeze({ x: 1, y: 0, z: 0 });
const DEFAULT_UP = Object.freeze({ x: 0, y: 1, z: 0 });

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
function addVectors(a, b) {
  return { x: a.x + b.x, y: a.y + b.y, z: a.z + b.z };
}
function subtractVectors(a, b) {
  return { x: a.x - b.x, y: a.y - b.y, z: a.z - b.z };
}
function scaleVector(v, s) {
  return { x: v.x * s, y: v.y * s, z: v.z * s };
}
function magnitude(v) {
  return Math.sqrt((v.x ** 2) + (v.y ** 2) + (v.z ** 2));
}
function distance(a, b) {
  return magnitude(subtractVectors(a, b));
}
function dotProduct(a, b) {
  return (a.x * b.x) + (a.y * b.y) + (a.z * b.z);
}
function normalizeVector(source, fallback = { x: 1, y: 0, z: 0 }) {
  const vector = cloneVector(source, fallback);
  const length = magnitude(vector);
  if (!Number.isFinite(length) || length <= 0) {
    return cloneVector(fallback);
  }
  return scaleVector(vector, 1 / length);
}
function getTurnMetrics(currentDirection, targetDirection) {
  const current = normalizeVector(currentDirection, targetDirection);
  const target = normalizeVector(targetDirection, current);
  const alignment = clamp(dotProduct(current, target), -1, 1);
  const radians = Math.acos(alignment);
  const turnFraction = Math.sqrt(Math.max(0, (alignment + 1) * 0.5));
  return {
    alignment,
    radians: Number.isFinite(radians) ? radians : 0,
    turnFraction: Number.isFinite(turnFraction) ? turnFraction : 1,
  };
}
function getActualSpeedFraction(entity) {
  if (!entity) return 0;
  const maxVelocity = Math.max(toFiniteNumber(entity.maxVelocity, 0), 0.001);
  return clamp(magnitude(entity.velocity) / maxVelocity, 0, 1);
}
function getCurrentAlignmentDirection(entity, fallbackDirection = DEFAULT_RIGHT) {
  const resolvedFallback = normalizeVector(
    fallbackDirection,
    normalizeVector(entity && entity.direction, DEFAULT_RIGHT),
  );
  const currentVelocity = cloneVector(entity && entity.velocity);
  const currentSpeed = magnitude(currentVelocity);
  const maxVelocity = Math.max(toFiniteNumber(entity && entity.maxVelocity, 0), 0);
  const minimumAlignmentSpeed = Math.max(0.5, maxVelocity * 0.01);
  if (currentSpeed > minimumAlignmentSpeed) {
    return normalizeVector(currentVelocity, resolvedFallback);
  }
  return normalizeVector(entity && entity.direction, resolvedFallback);
}
function clonePilotWarpMaxSpeedRamp(rawRamp, fallback = []) {
  return Array.isArray(rawRamp) ? rawRamp.map((e) => ({ ...e })) : fallback;
}
function serializeWarpState(x) { return x; }

const helpers = createMovementWarpStateHelpers({
  addVectors,
  clamp,
  clonePilotWarpMaxSpeedRamp,
  cloneVector,
  distance,
  getActualSpeedFraction,
  getCurrentAlignmentDirection,
  getTurnMetrics,
  magnitude,
  normalizeVector,
  scaleVector,
  serializeWarpState,
  subtractVectors,
  toFiniteNumber,
  toInt,
  DESTINY_STAMP_INTERVAL_MS: 1000,
  MIN_WARP_DISTANCE_METERS: 150000,
  ONE_AU_IN_METERS: 149597870700,
  SESSIONLESS_WARP_INGRESS_DURATION_MS: 1500,
  WARP_ALIGNMENT_RADIANS: 6 * (Math.PI / 180),
  WARP_COMPLETION_DISTANCE_MAX_METERS: 1,
  WARP_COMPLETION_DISTANCE_MIN_METERS: 1,
  WARP_COMPLETION_DISTANCE_RATIO: 0,
  WARP_DECEL_RATE_MAX: 2,
  WARP_DROPOUT_SPEED_MAX_MS: 100,
  WARP_ENTRY_SPEED_FRACTION: 0.749,
  // Unity default: no retail-client decel grace
  WARP_NATIVE_DECEL_GRACE_MS: 0,
});

// runtime.js integrateVelocityTowardTarget (verbatim)
function integrateVelocityTowardTarget(currentVelocity, desiredVelocity, responseSeconds, deltaSeconds) {
  const tau = Math.max(toFiniteNumber(responseSeconds, 0.05), 0.05);
  const delta = Math.max(toFiniteNumber(deltaSeconds, 0), 0);
  const decay = Math.exp(-(delta / tau));
  const velocityOffset = subtractVectors(currentVelocity, desiredVelocity);
  const nextVelocity = addVectors(desiredVelocity, scaleVector(velocityOffset, decay));
  const positionDelta = addVectors(
    scaleVector(desiredVelocity, delta),
    scaleVector(velocityOffset, tau * (1 - decay)),
  );
  return { nextVelocity, positionDelta, decay, tau };
}

const AU = 149597870700;
const p = (v) => Number(v.toPrecision(17));
const pv = (v) => ({ x: p(v.x), y: p(v.y), z: p(v.z) });

// --- Case 1: battleship long warp, 20 AU, warp 3 AU/s, maxVel 113 m/s ---
const battleship = {
  position: { x: 1000, y: -2000, z: 3000 },
  direction: { x: 1, y: 0, z: 0 },
  velocity: { x: 0, y: 0, z: 0 },
  maxVelocity: 113,
  warpSpeedAU: 3,
  alignTime: 0,
};
const bsDest = { x: 1000 + 20 * AU, y: -2000, z: 3000 };
const bsProfile = helpers.buildWarpProfile(battleship, bsDest, {
  stopDistance: 0,
  warpSpeedAU: 3,
  nowMs: 0,
});

// --- Case 2: frigate short warp, 250 km, warp 5 AU/s, maxVel 365 m/s ---
const frigate = {
  position: { x: 0, y: 0, z: 0 },
  direction: { x: 0, y: 0, z: 1 },
  velocity: { x: 0, y: 0, z: 0 },
  maxVelocity: 365,
  warpSpeedAU: 5,
  alignTime: 0,
};
const frigProfile = helpers.buildWarpProfile(frigate, { x: 0, y: 0, z: 250000 }, {
  stopDistance: 0,
  warpSpeedAU: 5,
  nowMs: 0,
});

// --- Warp progress samples on case 1 ---
const sampleTimesMs = [500, 2000, 5000, 60000, 500000, 990000];
const progressSamples = sampleTimesMs.map((t) => {
  const s = helpers.getWarpProgress(bsProfile, t);
  return { tMs: t, complete: s.complete, traveled: p(s.traveled), speed: p(s.speed) };
});

// --- Integrator golden ---
const integ = integrateVelocityTowardTarget(
  { x: 100, y: 20, z: -40 },
  { x: 0, y: 0, z: 250 },
  10.573,      // tau seconds (e.g. mass*inertia/1e6)
  0.1,         // one tick
);

// --- evaluatePendingWarp goldens ---
const alignedShip = {
  position: { x: 0, y: 0, z: 0 },
  direction: { x: 1, y: 0, z: 0 },
  velocity: { x: 300, y: 6, z: 0 },   // ~2.3 deg off, fast
  maxVelocity: 365,
  warpSpeedAU: 5,
  alignTime: 3.4,
};
const pendingAligned = { targetPoint: { x: 5 * AU, y: 0, z: 0 }, requestedAtMs: 0 };
const readyAligned = helpers.evaluatePendingWarp(alignedShip, pendingAligned, 1000);

const misalignedShip = {
  ...alignedShip,
  velocity: { x: 0, y: 0, z: 300 },   // 90 deg off
};
const readyMisaligned = helpers.evaluatePendingWarp(misalignedShip, pendingAligned, 1000);
const readyForced = helpers.evaluatePendingWarp(misalignedShip, pendingAligned, 3701);

// --- align time / stop distance formulas ---
const alignTimeRifter = Math.log(4) * 1067000 * 3.19 / 1e6;
const shipForStop = { radius: 44, position: {x:0,y:0,z:0} };
const stopDistances = {
  planet: helpers.getWarpStopDistanceForTarget(shipForStop, { kind: "planet", radius: 6000000 }, 0),
  sun: helpers.getWarpStopDistanceForTarget(shipForStop, { kind: "sun", radius: 300000000 }, 0),
  station: helpers.getWarpStopDistanceForTarget(shipForStop, { kind: "station", radius: 25000 }, 0),
  stargate: helpers.getWarpStopDistanceForTarget(shipForStop, { kind: "stargate", radius: 5000 }, 0),
  asteroidBelt: helpers.getWarpStopDistanceForTarget(shipForStop, { kind: "asteroidBelt", radius: 100 }, 0),
  ship: helpers.getWarpStopDistanceForTarget(shipForStop, { kind: "ship", radius: 300 }, 20000),
};

const out = {
  battleshipProfile: {
    profileType: bsProfile.profileType,
    totalDistance: p(bsProfile.totalDistance),
    maxWarpSpeedMs: p(bsProfile.maxWarpSpeedMs),
    accelTimeMs: p(bsProfile.accelTimeMs),
    cruiseTimeMs: p(bsProfile.cruiseTimeMs),
    decelTimeMs: p(bsProfile.decelTimeMs),
    durationMs: p(bsProfile.durationMs),
    accelDistance: p(bsProfile.accelDistance),
    cruiseDistance: p(bsProfile.cruiseDistance),
    decelDistance: p(bsProfile.decelDistance),
    dropout: p(bsProfile.warpDropoutSpeedMs),
  },
  frigateShortProfile: {
    profileType: frigProfile.profileType,
    totalDistance: p(frigProfile.totalDistance),
    maxWarpSpeedMs: p(frigProfile.maxWarpSpeedMs),
    accelTimeMs: p(frigProfile.accelTimeMs),
    decelTimeMs: p(frigProfile.decelTimeMs),
    durationMs: p(frigProfile.durationMs),
    dropout: p(frigProfile.warpDropoutSpeedMs),
  },
  progressSamples,
  integrator: {
    nextVelocity: pv(integ.nextVelocity),
    positionDelta: pv(integ.positionDelta),
    decay: p(integ.decay),
  },
  pendingWarp: {
    aligned: { ready: readyAligned.ready, degrees: p(readyAligned.degrees), speedFraction: p(readyAligned.actualSpeedFraction) },
    misaligned: { ready: readyMisaligned.ready, degrees: p(readyMisaligned.degrees) },
    forced: { ready: readyForced.ready, forced: readyForced.forced },
  },
  alignTimeRifter: p(alignTimeRifter),
  stopDistances: Object.fromEntries(Object.entries(stopDistances).map(([k, v]) => [k, p(v)])),
};

console.log(JSON.stringify(out, null, 2));
