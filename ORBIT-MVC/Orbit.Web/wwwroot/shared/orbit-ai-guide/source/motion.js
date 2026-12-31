// The animation script. Every animation is a function of time that returns a pose: a few numbers such as "smile" or "where is
// the wrist". The actor mixes poses, so any animation can follow any other without a jump, at any moment.
import * as THREE from "three";
import { BEAD_HOME, FINGER_NAMES, JOINT, onBand } from "./robot.js";
import { TAU, clamp, mix, smooth } from "./shapes.js";

const sine = (t, perSecond, shift = 0) => Math.sin((t * perSecond) * TAU + shift);
/** 0, then 1 between two moments, then 0 again, with soft ends. */
const during = (t, from, to, soft = 0.3) => smooth(from, from + soft, t) * (1 - smooth(to - soft, to, t));
/** Arrives a little too far and settles, like a motor with weight on it. */
const settle = (t, time) => { const x = clamp(t / time); return x >= 1 ? 1 : 1 - (1 - x) ** 3 * Math.cos(x * 4.4); };
const chance = (n) => { const x = Math.sin(n * 91.7 + 3.1) * 43758.5453; return x - Math.floor(x); };

/* ---------- arms ---------- */
/** How far each finger is bent: thumb, index, middle, ring. */
const HAND = { rest: [0.35, 0.42, 0.5, 0.56], open: [0.05, 0.08, 0.06, 0.1], soft: [0.2, 0.22, 0.3, 0.38], point: [0.9, 0.03, 1.45, 1.5], thumbUp: [-0.25, 1.5, 1.52, 1.55], hold: [0.5, 0.75, 0.8, 0.85] };
/**
 * One arm. wrist: where the wrist is, seen from the shoulder (first number: away from the body). fingers, palm: where they look.
 * It is written for the arm at +x ("left" in this file); the other one is its mirror image.
 */
function arm(side, wrist, fingers, palm, hand = HAND.rest, { elbow = [0.35, -0.5, -0.8], spread = 0 } = {}) {
  const pose = { [`${side}.spread`]: spread };
  for (const [name, values] of Object.entries({ wrist, fingers, palm, hand, elbow })) values.forEach((value, i) => { pose[`${side}.${name}${i}`] = value; });
  return pose;
}
const L = "left", R = "right";                    // the arm at +x and the arm at -x in the picture
const hanging = (side, t = 0) => arm(side, [0.165, -0.575 + 0.006 * sine(t, 0.21, side === L ? 0 : 1), 0.235], [-0.1, -0.86, 0.5], [-0.93, -0.05, -0.25]);

/* ---------- eyes: a few words for what the display can show ---------- */
const EYES = {
  calm: {}, happy: { smile: 0.62, tall: 0.96 }, laughing: { smile: 1, tall: 1.02, broad: 1.18, eyeY: 0.012 }, attentive: { tall: 1.14, broad: 1.06, smile: 0.12 },
  curious: { tall: 1.08, tallLeft: 1.12, tallRight: 0.9 }, thinking: { tall: 0.8, upper: 0.16, slant: -0.12, tallRight: 0.84 }, asleep: { tall: 0.07, broad: 1.12, light: 0.4 }
};

/* ---------- the calm base: small, slow and never exactly the same ---------- */
const blinkAt = (t) => {
  const beat = Math.floor(t / 3.8), x = t - beat * 3.8 - 0.5 - chance(beat) * 2.6, once = (y) => (y < 0 || y > 0.26 ? 0 : y < 0.09 ? smooth(0, 0.09, y) : 1 - smooth(0.11, 0.26, y));
  return Math.max(once(x), chance(beat + 0.5) > 0.72 ? once(x - 0.32) : 0);
};
function calm(t) {
  const turn = Math.floor(t / 7.5), glance = during(t % 7.5, 2.6 + chance(turn), 5 + chance(turn), 0.5) * (turn ? 1 : 0), way = chance(turn + 9) > 0.4 ? -1 : 1;
  return {
    present: 1, rise: 0.012 + 0.005 * sine(t, 0.2), lean: 0, sway: 0.004 * sine(t, 0.11), turn: 0.03 * sine(t, 0.06) + 0.05 * glance * way,
    headTurn: 0.1 + 0.14 * glance * way, nod: 0.012 * sine(t, 0.2, 0.9) - 0.02 * glance, tilt: 0.035 + 0.02 * sine(t, 0.083) + 0.06 * glance * way,
    eyeX: 0.012 * glance * way, eyeY: 0, tall: 1, tallLeft: 1, tallRight: 1, broad: 1, upper: 0, slant: 0, smile: 0.09, light: 1, voice: 0, power: 1, blink: blinkAt(t),
    ears: 0.18, beadSpeed: 0, beadLight: 0.8 + 0.12 * sine(t, 0.2), trail: 0, ...hanging(L, t), ...hanging(R, t)
  };
}
/** The rhythm of speech: words with short pauses. */
const speech = (t) => { const s = (t % 2.9) / 2.9; return smooth(0.02, 0.09, s) * (1 - smooth(0.8, 0.9, s)); };

/* ---------- the animations ---------- */
export const ANIMATIONS = {
  idle: () => ({}),

  /** It is switched on: the display starts as a line, the head comes up, the body rises. */
  enter(t) {
    const wake = smooth(0.3, 0.62, t), up = settle(t - 0.28, 0.95) * (t > 0.28 ? 1 : 0), hello = during(t, 0.95, 1.55, 0.22);
    return { present: smooth(0, 0.3, t), rise: mix(-0.012, 0.03, up) , nod: mix(0.3, -0.03, up) + 0.09 * hello, headTurn: mix(-0.06, 0.1, up), tilt: mix(0, 0.05, up), turn: mix(-0.14, 0, up),
      power: smooth(0.16, 0.3, t), tall: mix(0.07, 1.08, wake), broad: mix(1.5, 1, wake), smile: mix(0, 0.6, smooth(0.75, 1.1, t)), blink: 0, ears: mix(0, 0.7, wake), beadSpeed: 0, beadLight: mix(0.1, 1.1, wake),
      ...arm(L, [0.165, mix(-0.6, -0.565, up), mix(0.17, 0.25, up)], [-0.1, -0.88, 0.46], [-0.93, -0.05, -0.25]), ...arm(R, [0.165, mix(-0.6, -0.565, up), mix(0.17, 0.25, up)], [-0.1, -0.88, 0.46], [-0.93, -0.05, -0.25]) };
  },

  /** Open arms, one a little before the other, and a small bow. */
  welcome(t) {
    const first = smooth(0.05, 0.75, t), second = smooth(0.17, 0.9, t), bow = during(t, 0.55, 1.35, 0.35), talk = during(t, 0.45, 2.7, 0.3) * speech(t), move = 0.018 * sine(t, 0.5);
    const open = (k, m) => [[mix(0.1, 0.25, k), mix(-0.42, -0.17, k) + m, mix(0.42, 0.45, k)], [mix(-0.2, 0.34, k), 0.42, 0.75], [-0.30, 0.86, -0.42], HAND.open, { elbow: [0.5, -0.9, -0.3], spread: 0.7 }];
    return { rise: 0.035, lean: 0.055 * bow, nod: 0.12 * bow - 0.03, tilt: 0.07, headTurn: 0.1, turn: 0.02 * sine(t, 0.33), ...EYES.happy, eyeX: 0, voice: 0.8 * talk, ears: 0.5, beadLight: 1.1, ...arm(R, ...open(first, move)), ...arm(L, ...open(second, -move)) };
  },

  /** The wave comes from the elbow, and the hand follows a moment later. */
  wave(t) {
    const on = smooth(0.18, 0.5, t) * (1 - smooth(1.85, 2.2, t)), swing = sine(t - 0.2, 1.55) * on, after = sine(t - 0.28, 1.55) * on;
    return { rise: 0.028, sway: -0.018, headTurn: 0.06, tilt: 0.1 + 0.018 * swing, nod: -0.03, turn: 0.04, ...EYES.happy, smile: 0.78, blink: 0, eyeX: 0, ears: 0.6, beadLight: 1.1,
      ...arm(R, [0.315 + 0.065 * swing, 0.115, 0.27], [0.1 + 0.42 * after, 1, 0.02], [-0.14, 0.02, 1], HAND.open, { elbow: [0.5, -0.86, 0.05], spread: 1 }) };
  },

  speaking(t) {
    const talk = speech(t), beat = sine(t, 0.52), other = sine(t, 0.37, 1.2), stress = Math.max(0, sine(t, 0.69, 0.4)) ** 3, hand = Math.floor(t / 5.8) % 2 ? 1 : 0, change = smooth(5.1, 5.8, t % 5.8);
    const lead = hand ? 1 - change : change;                       // now and then the other hand leads
    const shown = (k, m) => [[mix(0.14, 0.23, k), mix(-0.5, -0.27, k) + 0.035 * m, mix(0.32, 0.40, k)], [mix(-0.2, 0.1, k), mix(-0.25, 0.3, k), 0.85], [mix(-0.8, -0.4, k), mix(0.35, 0.86, k), -0.1], HAND.soft, { elbow: [0.35, -0.85, -0.45], spread: 0.45 * k }];
    return { rise: 0.02 + 0.006 * stress, nod: 0.03 * sine(t, 0.69) + 0.035 * stress, headTurn: 0.09 + 0.07 * sine(t, 0.17), tilt: 0.04 + 0.035 * sine(t, 0.23, 1), turn: 0.03 * other, tall: 1 + 0.07 * stress, smile: 0.34, voice: talk, ears: 0.3, beadLight: 0.85 + 0.35 * talk,
      ...arm(R, ...shown(1 - lead * 0.8, beat)), ...arm(L, ...shown(0.2 + lead * 0.8, other)) };
  },

  /** It leans towards the person, looks with big eyes, and its ears glow with the attention. */
  listening(t) {
    const yes = during(t % 4.4, 1.6, 2.9, 0.35) * sine(t, 0.85) * 0.055, folded = (y, z) => [[-0.20, y, z], [-0.95, 0.02, 0.05], [0.05, 0.35, -0.94], HAND.rest, { elbow: [0.75, -0.6, -0.35] }];
    return { lean: 0.05, rise: 0.02, turn: 0.05, headTurn: 0.12, nod: 0.03 + yes, tilt: 0.15, ...EYES.attentive, eyeX: 0, ears: 0.62 + 0.38 * sine(t, 0.55), beadLight: 0.85, ...arm(R, ...folded(-0.46, 0.44)), ...arm(L, ...folded(-0.43, 0.475)) };
  },

  /** A loosely closed hand at the chin, eyes up. The bead runs along the band and pulls a trail of light. */
  thinking(t) {
    const look = sine(t, 0.1), tap = Math.max(0, sine(t, 0.95)) * during(t % 4.6, 1.8, 3.8, 0.4), change = smooth(0.35, 0.65, (t % 6.4) / 6.4) - smooth(0.94, 1, (t % 6.4) / 6.4);
    return { turn: -0.07, rise: 0.016, nod: -0.075 + 0.015 * sine(t, 0.17), headTurn: mix(0.26, 0.02, change), tilt: mix(-0.1, 0.03, change), ...EYES.thinking, eyeX: mix(0.03, -0.028, change), eyeY: 0.034, smile: 0.05, ears: 0.12, beadSpeed: 2.5 + 0.9 * sine(t, 0.31), beadLight: 1.5, trail: 1,
      ...arm(L, [-0.245, 0.17, 0.475], [-0.62, 0.74, 0.1], [-0.42, -0.25, -0.87], [0.35, 0.8 - 0.35 * tap, 1.05, 1.2], { elbow: [0.45, -0.88, 0.1] }), ...arm(R, [-0.2, -0.36, 0.45], [-0.97, 0.12, 0.1], [0, 0.35, -0.93], HAND.rest, { elbow: [0.6, -0.75, -0.3] }) };
  },

  /** target: the direction from the robot to the thing, x and y from -1 to 1. The arm on that side points. */
  pointing(t, { target } = {}) {
    const aim = target ?? { x: -1, y: 0 }, across = clamp(Math.abs(aim.x), 0.2, 1), up = clamp(-aim.y, -0.8, 1), sign = aim.x < 0 ? -1 : 1, side = sign < 0 ? R : L;
    const there = during(t % 5.2, 0.05, 2.6, 0.45), push = 0.03 * during(t % 5.2, 0.75, 1.5, 0.3), talk = during(t, 0.5, 60, 0.3) * speech(t) * 0.7;
    return { rise: 0.022, turn: 0.13 * aim.x, lean: 0.015, headTurn: 0.1 * (1 - there) + 0.42 * aim.x * there, nod: -0.16 * up * there, tilt: -0.05 * sign, eyeX: 0.03 * aim.x * there, eyeY: 0.024 * up * there, ...EYES.curious, smile: 0.4, voice: talk, ears: 0.35, beadLight: 1,
      ...arm(side, [mix(0.08, 0.20, across) + push, 0.0 + 0.30 * up, mix(0.56, 0.46, across)], [across, up * 0.95 + 0.06, mix(0.9, 0.42, across)], [-0.15, -0.55, 0.82], HAND.point, { elbow: [0.1, -1, -0.15] }),
      ...arm(side === L ? R : L, [0.05, -0.47, 0.42], [-0.75, -0.12, 0.6], [-0.35, 0.55, -0.75], HAND.rest, { elbow: [0.6, -0.65, -0.45] }) };
  },

  /** Thumb up, a short nod, happy eyes, and the bead goes round once. */
  success(t) {
    const push = settle(t - 0.05, 0.6) * (t > 0.05 ? 1 : 0), nod = during(t, 0.4, 1.15, 0.25);
    return { rise: 0.05 * during(t, 0.05, 1.5, 0.35) + 0.015, nod: 0.13 * nod - 0.02, tilt: 0.09, headTurn: 0.1, lean: 0.02, ...EYES.happy, smile: 0.86, blink: 0, ears: 0.18 + 0.8 * during(t, 0.2, 1.4), beadSpeed: 6.2 * during(t, 0.05, 1.3, 0.35), beadLight: 1.4, trail: during(t, 0.1, 1.5, 0.35),
      ...arm(R, [0.21, mix(-0.36, -0.10, push), mix(0.40, 0.47, push)], [-0.80, -0.22, 0.52], [-0.52, 0, -0.85], HAND.thumbUp, { elbow: [0.7, -0.7, -0.2], spread: 2.6 }) };
  },

  /** Both arms up, turning left and right on its foot. No hop: it is a machine with weight. */
  celebrate(t) {
    const on = during(t, 0.05, 3.35, 0.45), beat = sine(t, 1.1), slow = sine(t, 0.55), up = 0.5 + 0.5 * sine(t, 1.1, -1.2);
    const cheer = (k, s) => [[0.27 + 0.035 * s * beat, 0.42 + 0.07 * k, 0.24], [0.16 + 0.22 * s * beat, 1, 0.05], [-0.1, 0, 1], HAND.open, { elbow: [0.95, -0.15, 0.1], spread: 1 }];
    return { rise: 0.02 + 0.055 * up * on, turn: 0.2 * slow * on, sway: 0.028 * slow * on, headTurn: 0.08 - 0.08 * slow * on, nod: -0.09 * on + 0.03 * beat, tilt: 0.1 * slow * on + 0.03, ...EYES.laughing, blink: 0, ears: 0.5 + 0.5 * beat * on, beadSpeed: 7.5 * on, beadLight: 1.6, trail: on, ...arm(L, ...cheer(up, 1)), ...arm(R, ...cheer(1 - up, -1)) };
  },

  /** A nod, then the display closes to a line and goes dark. */
  exit(t) {
    const off = smooth(0.38, 0.62, t), down = smooth(0.35, 0.85, t);
    return { rise: mix(0.02, -0.012, down), nod: 0.12 * during(t, 0, 0.42, 0.18) + 0.26 * down, headTurn: 0.06, tilt: 0.03, smile: mix(0.7, 0, off), tall: mix(1, 0.06, off), broad: mix(1, 1.4, off), blink: 0, power: 1 - smooth(0.6, 0.74, t), ears: 0.4 * (1 - off), beadLight: mix(1, 0.05, down), present: 1 - smooth(0.62, 0.9, t) };
  }
};

/** Seconds until an animation has taken over from the one before. */
const FADE = { idle: 0.65, enter: 0, exit: 0.2, success: 0.38, celebrate: 0.5, wave: 0.46, welcome: 0.5, pointing: 0.5, thinking: 0.62, listening: 0.55, speaking: 0.55 };
/** Living things look first and move then: eyes are the quickest, then the head, then the arms, and the heavy body is the last. */
const QUICK = (key) => (key.includes(".") ? 0.92 : /^(turn|lean|sway|rise)$/.test(key) ? 1.15 : /^(headTurn|nod|tilt)$/.test(key) ? 0.72 : 0.42);

/** An open hand below something it shows. side: 1 is the arm on the right side of the picture. t moves the hand a little. */
const holding = (side, t) => arm(side > 0 ? L : R, [0.31, -0.285 + 0.008 * sine(t, 0.21), 0.44], [0.72, 0.16, 0.6], [-0.25, 0.95, 0.12], HAND.open, { elbow: [0.35, -0.95, -0.2], spread: 0.9 });
/** While these play, the hand can go on showing. The others are gestures and need both arms. */
const CAN_HOLD = new Set(["idle", "speaking", "listening", "enter"]);

/* ---------- the actor: turns poses into joints, eyes and light ---------- */
export function makeActor(robot, materials) {
  const bones = robot.userData.bones, face = materials.glass.userData.values, band = materials.band.userData.values;
  const start = { torso: bones.torso.position.clone() };
  let layers = [], clock = 0, look = null, last = null;
  const hold = { side: 1, amount: 0 };                             // how much one hand shows an instrument
  const seen = { x: 0, y: 0, eyes: 1, on: 0 }, bead = { angle: BEAD_HOME, speed: 0 }, body = { turn: 0, speed: 0 }, voice = [0, 0, 0, 0, 0];

  function poseNow() {
    const base = calm(clock); let pose = null;
    for (const layer of layers) {
      const t = clock - layer.start, next = { ...base, ...ANIMATIONS[layer.state](t, layer.options) };
      if (hold.amount > 0.001 && CAN_HOLD.has(layer.state)) { const shown = holding(hold.side, clock); for (const key in shown) next[key] = mix(next[key], shown[key], hold.amount); }
      if (!pose || !layer.fade || t > layer.fade * 1.2) { pose = next; continue; }
      for (const key in next) {
        const w = smooth(0, layer.fade * QUICK(key), t);
        pose[key] = mix(pose[key], next[key], w);
        if (key.endsWith("wrist2")) pose[key] += 0.05 * Math.sin(Math.PI * w);     // a hand travels in a bow, never through the body
      }
    }
    return pose ?? base;
  }

  const V = () => new THREE.Vector3(), wrist = V(), pole = V(), fingers = V(), palm = V(), down = V(), axis = V(), front = V(), elbow = V(), a = V(), b = V();
  const matrix = new THREE.Matrix4(), upperTurn = new THREE.Quaternion(), foreTurn = new THREE.Quaternion(), handTurn = new THREE.Quaternion();
  /** Two bones and one hinge: finds the elbow for a wrist, then turns both halves so that the hinge really is their axis. */
  function setArm(side, sign, pose) {
    const read = (name, out) => out.set(pose[`${side}.${name}0`] * sign, pose[`${side}.${name}1`], pose[`${side}.${name}2`]);
    read("wrist", wrist); read("elbow", pole); read("fingers", fingers).normalize(); read("palm", palm);
    const U = JOINT.upper, F = JOINT.fore, distance = clamp(wrist.length(), 0.2, (U + F) * 0.997); wrist.setLength(distance);
    const straight = a.copy(wrist).normalize(), out = b.copy(pole).addScaledVector(straight, -pole.dot(straight)).normalize(), along = (U * U - F * F + distance * distance) / (2 * distance);
    elbow.copy(straight).multiplyScalar(along).addScaledVector(out, Math.sqrt(Math.max(0, U * U - along * along)));
    axis.crossVectors(elbow, front.copy(wrist).sub(elbow)).normalize();              // the hinge
    const turn = (to, target) => { down.copy(to).normalize().negate(); front.crossVectors(axis, down); return target.setFromRotationMatrix(matrix.makeBasis(axis, down, front)); };
    turn(elbow, upperTurn); turn(wrist.sub(elbow), foreTurn);
    palm.addScaledVector(fingers, -palm.dot(fingers)).normalize();
    handTurn.setFromRotationMatrix(matrix.makeBasis(a.crossVectors(fingers, palm), fingers, palm));
    bones[`upper-${side}`].quaternion.copy(upperTurn);
    bones[`fore-${side}`].quaternion.copy(upperTurn.invert().multiply(foreTurn));
    bones[`hand-${side}`].quaternion.copy(foreTurn.invert().multiply(handTurn));
    FINGER_NAMES.forEach((name, f) => {
      const bend = pose[`${side}.hand${f}`] * (f ? 1 : 0.6), apart = (f ? Math.min(1, pose[`${side}.spread`]) * clamp(1 - bend) * [0, 0.13, 0, -0.13][f] : pose[`${side}.spread`] * 0.28) * sign;   // bent fingers lie next to each other
      bones[`${name}-${side}-0`].rotation.set(bend * 0.62, 0, apart); bones[`${name}-${side}-1`].rotation.x = bend * 0.98; bones[`${name}-${side}-2`].rotation.x = bend * 0.78;
    });
  }

  function apply(pose, seconds) {
    // The body is heavy: it follows its goal with a spring
    body.speed += ((pose.turn - body.turn) * 90 - body.speed * 15) * seconds; body.turn += body.speed * seconds;
    bones.torso.position.y = start.torso.y + pose.rise;
    bones.torso.rotation.set(pose.lean, body.turn, pose.sway);
    const on = seen.on, headTurn = mix(pose.headTurn, pose.headTurn * 0.3 + seen.x * 0.42, on) - body.turn * 0.35, nod = mix(pose.nod, pose.nod * 0.5 + seen.y * 0.2, on);
    bones.neck.rotation.set(0, headTurn * 0.55, 0); bones.head.rotation.set(nod, headTurn * 0.45, pose.tilt);
    setArm(L, 1, pose); setArm(R, -1, pose);

    // Eyes
    const x = mix(pose.eyeX, seen.x * 0.034 * seen.eyes, on), y = mix(pose.eyeY, -seen.y * 0.024 * seen.eyes, on), closed = 1 - 0.93 * pose.blink;
    for (let i = 0; i < 2; i++) {
      const away = i ? 1 : -1, near = 1 - x * away * -1.6;                               // the eye on the side it looks to becomes a little smaller, as on a ball
      face.uEye.value[i].set(away * 0.128 + x, 0.008 + y, 0.037 * pose.broad * near * (1 + 0.14 * pose.blink), Math.max(0.0042, 0.06 * pose.tall * (i ? pose.tallRight : pose.tallLeft) * closed));
      face.uLid.value[i].set(pose.upper, pose.slant, pose.smile * closed, pose.light);
    }
    for (let i = 0; i < 5; i++) { const goal = pose.voice * (0.18 + 0.82 * Math.abs(sine(clock, 2.1 + i * 0.37, i * 1.9) * sine(clock, 0.83 + i * 0.21, i))) * [0.6, 0.9, 1, 0.85, 0.55][i]; voice[i] = mix(voice[i], goal, 1 - Math.exp(-seconds * 22)); face.uVoice.value[i] = voice[i]; }
    face.uPower.value = pose.power;

    // The bead: it runs while the pose wants it to, and afterwards rolls on to its place at the front and stops there softly
    if (pose.beadSpeed > 0.4) { bead.speed = mix(bead.speed, pose.beadSpeed, 1 - Math.exp(-seconds * 5)); bead.angle += bead.speed * seconds; }
    else if (seconds > 0) {
      const home = BEAD_HOME + TAU * Math.ceil((bead.angle - BEAD_HOME - 0.12) / TAU), way = home - bead.angle;
      bead.speed = mix(bead.speed, way > 0.02 ? clamp(way * 3.2, 0, Math.max(3.4, bead.speed)) : way * 4, 1 - Math.exp(-seconds * 9)); bead.angle += bead.speed * seconds;
    }
    onBand(bead.angle, bones.bead.position, a); bones.bead.position.y -= JOINT.torso; bones.bead.quaternion.setFromUnitVectors(b.set(0, 0, 1), a);
    band.uBead.value = bead.angle; band.uTrail.value = Math.max(pose.trail, clamp(bead.speed / 3.5)) * clamp(bead.speed / 1.2);
    materials.bead.emissiveIntensity = pose.beadLight; materials["ear-light"].emissiveIntensity = 1.5 * pose.ears; materials["band-light"].emissiveIntensity = 0.2 + 0.5 * pose.ears * pose.power;
    last = pose;
  }

  const actor = {
    /** already: seconds of this animation that are over, when the 3D view arrives in the middle of it. */
    play(state, options = {}, already = 0) {
      layers = layers.slice(-3); layers.push({ state, options, fade: layers.length ? FADE[state] : 0, start: clock - already });
    },
    hold,
    /** direction: { x, y, eyes } from -1 to 1, or null to look freely again. eyes: 0 when the head alone looks there, as in eye contact. */
    lookAt(direction) { look = direction; },
    update(seconds) {
      const step = Math.min(seconds, 0.05); clock += step;
      seen.on = mix(seen.on, look ? 1 : 0, 1 - Math.exp(-step * 6));
      if (look) { const k = 1 - Math.exp(-step * 8); seen.x = mix(seen.x, look.x, k); seen.y = mix(seen.y, look.y, k); seen.eyes = mix(seen.eyes, look.eyes ?? 1, k); }
      while (layers.length > 1 && clock - layers[1].start > layers[1].fade * 1.2) layers.shift();
      apply(poseNow(), step);
      return last;
    },
    /** One exact moment, always the same: for still pictures and clips. */
    freeze(state, time, options = {}, before = null) {
      layers = []; clock = 20; look = null; seen.on = 0; bead.angle = BEAD_HOME; bead.speed = 0; voice.fill(0);
      if (before) { layers.push({ state: before, options: {}, fade: 0, start: clock - 1 }); }
      layers.push({ state, options, fade: before ? FADE[state] : 0, start: clock }); body.turn = poseNow().turn; body.speed = 0;
      for (let t = 0; t < time - 1e-6; t += 1 / 60) actor.update(Math.min(1 / 60, time - t));
      if (time <= 0) apply(poseNow(), 0);
      return last;
    }
  };
  return actor;
}
