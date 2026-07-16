// Third golden generator: turret hit math, stacking penalty, and propulsion
// boost — extracted from the real repo sources (laserTurrets.js, damage.js,
// liveFittingState.js, runtime.js) and executed with fixed inputs.
//
// Run:  node unity/tools/generateGoldens3.js
const fs = require("fs");
const path = require("path");
const os = require("os");

const read = (p) => fs.readFileSync(path.join(__dirname, p), "utf8");
const turretSource = read("../../server/src/space/combat/laserTurrets.js");
const damageSource = read("../../server/src/space/combat/damage.js");
const fittingSource = read("../../server/src/services/fitting/liveFittingState.js");
const runtimeSource = read("../../server/src/space/runtime.js");

function extractFunction(source, name) {
  const marker = `function ${name}(`;
  const start = source.indexOf(marker);
  if (start < 0) throw new Error(`function not found: ${name}`);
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
  if (bodyBraceStart < 0) throw new Error(`could not find body of ${name}`);
  let depth = 0;
  for (let i = bodyBraceStart; i < source.length; i++) {
    const ch = source[i];
    if (ch === "{") depth++;
    else if (ch === "}") {
      depth--;
      if (depth === 0) return source.slice(start, i + 1);
    }
  }
  throw new Error(`unbalanced braces extracting ${name}`);
}

// laserTurrets.js is self-contained: take everything it defines.
const turretFns = [
  "toFiniteNumber", "round6", "clamp", "subtractVectors", "dot", "magnitude",
  "getSurfaceDistance", "getAngularVelocity", "getTargetSignatureRadius",
  "scaleDamageVector", "resolveTurretShot",
].map((n) => extractFunction(turretSource, n)).join("\n\n");

const damageFns = ["normalizeDamageVector", "sumDamageVector"]
  .map((n) => extractFunction(damageSource, n)).join("\n\n");

const stackingFn = extractFunction(fittingSource, "getStackedMultiplierFactor");
const propulsionFns = [
  "applyPropulsionEffectStateToEntity",
  "calculateAlignTimeSecondsFromMassInertia",
  "deriveAgilitySeconds",
  "deriveOfficialTauSeconds",
  "roundNumber",
].map((n) => extractFunction(runtimeSource, n)).join("\n\n");

const prelude = `
const DAMAGE_TYPES = Object.freeze(["em", "thermal", "kinetic", "explosive"]);
const STACKING_DENOMINATORS = Object.freeze(
  Array.from({ length: 8 }, (_, index) => Math.exp((index / 2.67) ** 2)),
);
const DESTINY_ACCEL_LOG_DENOMINATOR = Math.log(10000);
const DESTINY_ALIGN_LOG_DENOMINATOR = Math.log(4);
const PROPULSION_EFFECT_AFTERBURNER = "moduleBonusAfterburner";
const PROPULSION_EFFECT_MICROWARPDRIVE = "moduleBonusMicrowarpdrive";
function toInt(value, fallback = 0) {
  const numeric = Number(value);
  return Number.isFinite(numeric) ? Math.trunc(numeric) : fallback;
}
`;

const harness = prelude + "\n"
  + damageFns + "\n\n"
  + turretFns + "\n\n"
  + stackingFn + "\n\n"
  + propulsionFns + "\n\n"
  + "module.exports = { resolveTurretShot, getAngularVelocity, getSurfaceDistance, getStackedMultiplierFactor, applyPropulsionEffectStateToEntity };\n";

const harnessPath = path.join(os.tmpdir(), `evejs-golden3-${process.pid}.js`);
fs.writeFileSync(harnessPath, harness);
const ref = require(harnessPath);
fs.unlinkSync(harnessPath);

const p = (v) => (typeof v === "number" ? Number(Number(v).toPrecision(17)) : v);

const out = {};

// --- Turret shots ---
const attacker = {
  position: { x: 0, y: 0, z: 0 },
  velocity: { x: 0, y: 0, z: 0 },
  radius: 44,
};
const orbitingTarget = {
  position: { x: 8000, y: 0, z: 0 },
  velocity: { x: 0, y: 0, z: 320 },   // pure transversal
  radius: 120,
  signatureRadius: 135,
};
const weapon = {
  rawShotDamage: { em: 0, thermal: 24, kinetic: 32, explosive: 0 },
  trackingSpeed: 0.0715,               // rad/s-ish autocannon scale
  optimalSigRadius: 125,               // medium turret signature resolution
  optimalRange: 1200,
  falloff: 6000,
};

out.turret = {
  transversalHit: ref.resolveTurretShot({
    attackerEntity: attacker,
    targetEntity: orbitingTarget,
    weaponSnapshot: weapon,
    randomValue: 0.30,
  }),
  wrecking: ref.resolveTurretShot({
    attackerEntity: attacker,
    targetEntity: orbitingTarget,
    weaponSnapshot: weapon,
    randomValue: 0.005,
  }),
  deepFalloffMiss: ref.resolveTurretShot({
    attackerEntity: attacker,
    targetEntity: {
      ...orbitingTarget,
      position: { x: 20000, y: 0, z: 0 },
      velocity: { x: 0, y: 0, z: 0 },
    },
    weaponSnapshot: weapon,
    randomValue: 0.65,
  }),
  stationaryPointBlank: ref.resolveTurretShot({
    attackerEntity: attacker,
    targetEntity: {
      ...orbitingTarget,
      position: { x: 1500, y: 0, z: 0 },
      velocity: { x: 0, y: 0, z: 0 },
    },
    weaponSnapshot: weapon,
    randomValue: 0.99,
  }),
};

// --- Stacking penalty ---
out.stacking = {
  singleWeb: p(ref.getStackedMultiplierFactor([0.4])),
  tripleWeb: p(ref.getStackedMultiplierFactor([0.4, 0.4, 0.4])),
  mixedWebs: p(ref.getStackedMultiplierFactor([0.4, 0.5, 0.75])),
  buffs: p(ref.getStackedMultiplierFactor([1.5, 1.2, 1.1])),
  mixedBuffDebuff: p(ref.getStackedMultiplierFactor([0.6, 1.3])),
  empty: p(ref.getStackedMultiplierFactor([])),
};

// --- Propulsion boost (Rifter + 10MN MWD-style numbers) ---
function makeRifterEntity() {
  return {
    mass: 1067000,
    inertia: 3.19,
    maxVelocity: 365,
    signatureRadius: 35,
    alignTime: 0,
    maxAccelerationTime: 0,
    // The live runtime always carries the passive (pre-effect) baseline here.
    passiveDerivedState: { mass: 1067000, maxVelocity: 365, signatureRadius: 35 },
  };
}
const mwdEntity = makeRifterEntity();
ref.applyPropulsionEffectStateToEntity(mwdEntity, {
  effectName: "moduleBonusMicrowarpdrive",
  speedFactor: 505,           // MWD speed factor %
  speedBoostFactor: 1500000,  // thrust
  massAddition: 500000,
  signatureRadiusBonus: 450,
});
const abEntity = makeRifterEntity();
ref.applyPropulsionEffectStateToEntity(abEntity, {
  effectName: "moduleBonusAfterburner",
  speedFactor: 135,
  speedBoostFactor: 1500000,
  massAddition: 0,
  signatureRadiusBonus: 0,
});
out.propulsion = {
  mwd: {
    mass: p(mwdEntity.mass),
    maxVelocity: p(mwdEntity.maxVelocity),
    signatureRadius: p(mwdEntity.signatureRadius),
    alignTime: p(mwdEntity.alignTime),
    agilitySeconds: p(mwdEntity.agilitySeconds),
  },
  ab: {
    mass: p(abEntity.mass),
    maxVelocity: p(abEntity.maxVelocity),
    signatureRadius: p(abEntity.signatureRadius),
    alignTime: p(abEntity.alignTime),
  },
};

console.log(JSON.stringify(out, null, 2));
