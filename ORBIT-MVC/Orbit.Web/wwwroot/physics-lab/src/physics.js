/* The physics of the laboratory. Only formulas: no drawing and no AI. SI units everywhere, angles in degrees at the edges.
   The server has the same formulas (Lab/Physics) and calculates every saved measurement itself; tests compare the two. */

export const G = 9.81;                       // m/s²
const AIR_DENSITY = 1.204, SPHERE_DRAG = 0.47;   // kg/m³ at 20 °C; drag coefficient of a sphere
const RAD = Math.PI / 180;

/** What an instrument with this resolution shows. The tiny term keeps 0.0005 from becoming 0.000 through binary rounding. */
export const reading = (value, resolution) => {
  const steps = Math.floor(Math.abs(value) / resolution + 0.5 + 1e-9);
  return Number((Math.sign(value) * steps * resolution).toFixed(6));
};

/* ---- Newton's second law: a cart on a track, pulled by a hanging mass ------------------------------------------------ */
export const FRICTION = { none: 0, light: 0.02, strong: 0.06 };

export function newton({ cart, hanging, friction, distance }) {
  const weight = hanging * G, drag = FRICTION[friction] * cart * G;
  // Friction can only hold the cart back, never push it.
  const acceleration = Math.max(0, (weight - drag) / (cart + hanging));
  const moves = acceleration > 1e-6;
  return { weight, drag, moves, acceleration, tension: moves ? hanging * (G - acceleration) : weight, time: moves ? Math.sqrt(2 * distance / acceleration) : null };
}

/* ---- Free fall of a ball, with the real drag of the air --------------------------------------------------------------- */
export const BALLS = {
  steel: { mass: 0.0640, radius: 0.0125 },
  wood: { mass: 0.0235, radius: 0.0200 },
  pingpong: { mass: 0.0027, radius: 0.0200 }
};

export function terminalSpeed(ball) {
  const { mass, radius } = BALLS[ball];
  return Math.sqrt(2 * mass * G / (AIR_DENSITY * SPHERE_DRAG * Math.PI * radius * radius));
}
/** Distance fallen and speed after t seconds: the exact solution for drag that grows with v². */
export function fallAt(ball, t) {
  const vt = terminalSpeed(ball), x = G * t / vt;
  return { fallen: vt * vt / G * Math.log(Math.cosh(x)), speed: vt * Math.tanh(x) };
}
export function freefall({ height, ball }) {
  const vt = terminalSpeed(ball);
  const time = vt / G * Math.acosh(Math.exp(height * G / (vt * vt)));
  return { time, speed: fallAt(ball, time).speed, terminal: vt, idealTime: Math.sqrt(2 * height / G) };
}

/* ---- Ohm's law ---------------------------------------------------------------------------------------------------------- */
export const RESISTORS = { r47: 47, r100: 100, r220: 220 };
const AMMETER = 0.1, VOLTMETER = 1e7;        // ohms: real meters are not perfect
// A 12 V, 1.2 W tungsten lamp: the resistance of tungsten grows as T^1.2, and the hot filament gives its power away as light and heat (T⁴).
const LAMP = { hot: 120, hotKelvin: 2700, room: 293, power: 1.2 };

const lampResistance = (kelvin) => LAMP.hot * Math.pow(kelvin / LAMP.hotKelvin, 1.2);
/** The temperature at which the filament gives away exactly the power that it takes. */
export function lampState(voltage) {
  const loss = LAMP.power / (LAMP.hotKelvin ** 4 - LAMP.room ** 4);
  let low = LAMP.room, high = 4000;
  for (let i = 0; i < 60; i++) {
    const middle = (low + high) / 2, resistance = lampResistance(middle);
    const taken = voltage * voltage * resistance / ((resistance + AMMETER) * (resistance + AMMETER));
    if (taken > loss * (middle ** 4 - LAMP.room ** 4)) low = middle; else high = middle;
  }
  return { kelvin: (low + high) / 2, resistance: lampResistance((low + high) / 2) };
}
export function ohm({ voltage, component, meters, circuit }) {
  const lamp = component === "lamp";
  if (circuit === "open") return { volts: 0, amps: 0, through: 0, resistance: lamp ? lampResistance(LAMP.room) : RESISTORS[component], kelvin: LAMP.room };
  if (meters === "swapped") {
    // The voltmeter stands in the line and its huge resistance stops the current; the ammeter bridges the component.
    const load = lamp ? lampResistance(LAMP.room) : RESISTORS[component], pair = load * AMMETER / (load + AMMETER);
    const current = voltage / (VOLTMETER + pair);
    return { volts: current * VOLTMETER, amps: current * pair / AMMETER, through: current * pair / load, resistance: load, kelvin: LAMP.room };
  }
  const state = lamp ? lampState(voltage) : { kelvin: LAMP.room, resistance: RESISTORS[component] };
  const load = state.resistance * VOLTMETER / (state.resistance + VOLTMETER);
  const amps = voltage / (load + AMMETER);
  return { volts: amps * load, amps, through: amps, resistance: state.resistance, kelvin: state.kelvin };
}

/* ---- Simple pendulum ------------------------------------------------------------------------------------------------------ */
/** The exact period for any angle (arithmetic-geometric mean), not only for small ones. */
export function pendulumPeriod(length, degrees) {
  let a = 1, b = Math.cos(degrees * RAD / 2);
  for (let i = 0; i < 8; i++) [a, b] = [(a + b) / 2, Math.sqrt(a * b)];
  return 2 * Math.PI * Math.sqrt(length / G) / a;
}
export function pendulum({ length, angle, swings }) {
  const period = pendulumPeriod(length, angle);
  return { period, time: period * swings, smallAnglePeriod: 2 * Math.PI * Math.sqrt(length / G) };
}
/** One step of θ'' = -(g/L) sin θ with the Runge-Kutta method. The state is { theta, omega } in radians. */
export function pendulumStep({ theta, omega }, length, dt) {
  const pull = (x) => -G / length * Math.sin(x);
  const k1t = omega, k1w = pull(theta);
  const k2t = omega + dt / 2 * k1w, k2w = pull(theta + dt / 2 * k1t);
  const k3t = omega + dt / 2 * k2w, k3w = pull(theta + dt / 2 * k2t);
  const k4t = omega + dt * k3w, k4w = pull(theta + dt * k3t);
  return { theta: theta + dt / 6 * (k1t + 2 * k2t + 2 * k3t + k4t), omega: omega + dt / 6 * (k1w + 2 * k2w + 2 * k3w + k4w) };
}

/* ---- Reflection and refraction ------------------------------------------------------------------------------------------- */
export const INDEX = { water: 1.333, acrylic: 1.491, glass: 1.517, flint: 1.62 };

export function light({ setup, angle, material }) {
  if (setup === "mirror") return { reflected: angle, refracted: null, share: 1, total: false, critical: null };
  const n = INDEX[material], [from, to] = setup === "into" ? [1, n] : [n, 1];
  const critical = from > to ? Math.asin(to / from) / RAD : null;
  const sine = from / to * Math.sin(angle * RAD);
  if (sine > 1) return { reflected: angle, refracted: null, share: 1, total: true, critical };
  const refracted = Math.asin(sine) / RAD;
  // Fresnel's equations: how much of unpolarised light is reflected.
  const ci = Math.cos(angle * RAD), ct = Math.cos(refracted * RAD);
  const s = ((from * ci - to * ct) / (from * ci + to * ct)) ** 2, p = ((from * ct - to * ci) / (from * ct + to * ci)) ** 2;
  return { reflected: angle, refracted, share: (s + p) / 2, total: false, critical };
}
