// Original stereo cue for Aurora. No samples, plug-ins or runtime synthesis.
const fs = require("node:fs");
const path = require("node:path");
const rate = 48000, seconds = 3.05, n = Math.round(rate * seconds);
const left = new Float64Array(n), right = new Float64Array(n);
const { PI, sin, cos, exp, tanh } = Math;
const tau = 2 * PI;
const time = frame => frame * 155 / 182 / 24; // aurora.cjs choreography
let seed = 45971;
function noise() {
  seed = (Math.imul(seed, 1664525) + 1013904223) >>> 0;
  return seed / 2147483648 - 1;
}
function voice(start, duration, pan, sample) {
  const offset = Math.round(start * rate);
  const l = cos((1 + pan) * PI / 4), r = sin((1 + pan) * PI / 4);
  for (let j = 0; j < Math.min(n - offset, duration * rate); ++j) {
    const x = sample(j / rate);
    left[offset + j] += x * l;
    right[offset + j] += x * r;
  }
}
const swell = (t, peak, width) => exp(-(((t - peak) / width) ** 2));
function wind(start, peak, width, hz, gain, pan) {
  let low = 0, high = 0, damp = 0;
  voice(start, peak + 3 * width, pan, t => {
    const k = tau * hz * (.58 + .65 * swell(t, peak, width)) / rate;
    low += k * high;
    high += k * (noise() - low - .88 * high);
    damp += k * (low - damp);
    return gain * (low - damp) * swell(t, peak, width) * (1 - exp(-50 * t));
  });
}
// Air shifts with the turn. A felt bass strike anchors the lower stone.
wind(0, .19, .127, 640, .39, -.39);
wind(.035, .225, .146, 1140, .19, .29);
wind(.07, .235, .12, 3900, .032, .5);
const root = 73.4162;
voice(time(8) - .05, 2.7, 0, t =>
  .46 * (1 - exp(-105 * t)) * exp(-4.3 * t) *
  (sin(tau * (root * t + 1.48 * (1 - exp(-16 * t)))) + .35 * sin(tau * 2 * root * t)));
// Keep just the low resonance of the opening strike.
for (const [start, ratio, gain, pan] of [[.14, 2, .137, 0], [.28, 3, .103, -.24],
    [.55, 4, .085, .32]]) {
  for (const dir of [-1, 1]) {
    voice(start, 3, pan + dir * .24, t => {
      const phase = tau * (root * ratio * (1 + dir * .0012) * t + .018 * sin(8 * t));
      return gain * (1 - exp(-4 * t)) * exp(-.72 * t) *
        (sin(phase) + .23 * sin(2 * phase) + .094 * sin(3 * phase));
    });
  }
}
// Inharmonic brass and glass partials, individually damped.
function chime(at, hz, gain, pan, decay) {
  for (const [ratio, strength, life] of [[1, 1, 1], [2.003, .32, .68],
    [2.708, .115, .28], [4.092, .095, .18], [5.45, .044, .12]]) {
    const phase = noise() * PI;
    voice(at, 6 * life * decay, pan, t =>
      gain * strength * (1 - exp(-180 * t)) * exp(-t / (decay * life)) *
      sin(tau * hz * ratio * t + phase));
  }
}
chime(time(10), root * 4, .174, -.07, .48);
// A soft rustle as the branches unfold. No more pitched strikes.
wind(.72, .71, .32, 1240, .115, -.08);
wind(1.02, .73, .31, 2630, .042, .17);

const swipe = require("./swipe.cjs");
const clamp = x => Math.max(-1, Math.min(1, x));
const panAt = x => .78 * clamp((x - 450) / 380);
// Inverse smoothstep gives the exact instant the highlight reaches each point.
const at = x => time(44 + 24 * (.5 - Math.sin(Math.asin(1 - 2*x) / 3)));

// Short, scattered glass reflections. Partial frequencies and lifetimes vary
// independently so the ear follows a moving texture rather than a melody.
function glitter(start, pan, strength, life, center) {
  for (let k = 0; k < 5; k++) {
    const hz = center * (1 + .22 * noise()) * [1, 1.012, 1.39, 1.71, 2.08][k];
    const phase = PI * noise(), decay = life * (1 + .28 * noise());
    const gain = strength / (1 + k * .55);
    const slope = hz * (.35 + .24 * noise());
    voice(start, 7 * decay, clamp(pan + noise() * .1), t =>
      gain * (1 - exp(-740*t)) * exp(-t/decay) *
      sin(tau * (hz*t + slope*t*t) + phase));
  }
}
// Each large leaf flashes once. Use the same pivots as the SVG renderer.
for (const [x, y, X, Y] of swipe.points) {
  if (Math.hypot(X-x, Y-y) <= 90) continue;
  const t = at(swipe.lightAt(X,Y));
  if (t < time(49)) continue;
  glitter(t - .004, panAt(X), .047, .061, 2380 + 690 * noise());
}
// A veil of tiny, overlapping glints moves with the leading edge of the light.
for (let i = 0; i < 172; i++) {
  const frame = 46 + (i + .48 * noise()) * 21/172;
  const x = swipe.progress(frame) * 1460 - 260;
  const weight = swell(x, 450, 427);
  glitter(time(frame), panAt(x), (.006 + .005 * noise()) * weight,
    .018 + .010 * noise(), 3480 + 1160 * noise());
}
// Air follows the same sweep, then dies away over the transition to Home.
for (const x of [90, 270, 450, 630, 810]) {
  wind(at(swipe.lightAt(x,450)) - .34, .34, .128, 3640 + x, .052, panAt(x));
}
wind(2.06, .38, .215, 650, .085, .44);
// Diffuse, damped stereo reflections with a short tail in the window reveal.
for (const [channel, opposite, delays] of [[left, right, [1867, 2671, 3407, 4327]],
    [right, left, [2053, 2789, 3631, 4211]]]) {
  for (const delay of delays) {
    const ring = new Float64Array(delay);
    let low = 0;
    for (let i = 0; i < n; i++) {
      const pos = i % delay;
      low += .29 * (ring[pos] - low);
      ring[pos] = .62 * low + .12 * channel[i] + .043 * opposite[i];
      channel[i] += low;
    }
  }
}
const wav = Buffer.alloc(44 + n * 4);
wav.write("RIFF", 0); wav.writeUInt32LE(wav.length - 8, 4); wav.write("WAVEfmt ", 8);
wav.writeUInt32LE(16, 16); wav.writeUInt16LE(1, 20); wav.writeUInt16LE(2, 22);
wav.writeUInt32LE(rate, 24); wav.writeUInt32LE(rate * 4, 28);
wav.writeUInt16LE(4, 32); wav.writeUInt16LE(16, 34); wav.write("data", 36);
wav.writeUInt32LE(n * 4, 40);
for (let i = 0; i < n; i++) {
  const tail = Math.min(1, (n - i - 1) / (rate * .74));
  const gain = 24000 * .8 * tail * tail * (3 - 2 * tail);
  wav.writeInt16LE(Math.round(gain * tanh(left[i])), 44 + i * 4);
  wav.writeInt16LE(Math.round(gain * tanh(right[i])), 46 + i * 4);
}
const output = path.resolve(__dirname, "../../DestinyLauncher/Assets/Intro/Destello.wav");
fs.mkdirSync(path.dirname(output), { recursive: true });
fs.writeFileSync(output, wav);
console.log(output);
