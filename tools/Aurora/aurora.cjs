// Aurora — Destiny Dynasty | Offline 60 fps renderer, coordinates in the 900 unit SVG viewBox.
const path = require("node:path"),
  fs = require("node:fs"),
  { createCanvas, ImageData, loadImage } = require("@napi-rs/canvas"),
  { Resvg } = require("@resvg/resvg-js");
const { min, max, cos, sin, sqrt, atan2, PI, exp, pow, hypot, abs, round, floor } = Math,
  TAU = 2 * PI;
const clamp = (x) => min(1, max(0, x)),
  mix = (a, b, t) => a + (b - a) * t;
function smooth(a, b, t) {
  const f = clamp((t - a) / (b - a));
  return f * f * (3 - 2 * f);
}
const ease = (a, b, t) => 1 - (1 - clamp((t - a) / (b - a))) ** 3;
const pulse = (t, center, width) => exp(-(((t - center) / width) ** 2));
let seed = 1702;
function rand() {
  seed = (Math.imul(seed, 1664525) + 1013904223) >>> 0;
  return seed / 4294967296;
}
function canvas(w = 900, h = w) {
  return createCanvas(w, h).getContext("2d");
}
function bitmap(data, w = 900, h = w) {
  const c = canvas(w, h);
  c.putImageData(new ImageData(new Uint8ClampedArray(data), w, h), 0, 0);
  return c.canvas;
}
const src = fs.readFileSync(
  path.resolve(__dirname, "../../DestinyLauncher/Assets/Brand/destiny-emblem.svg"),
  "utf8",
);
const cuts = ["obsidiana", "arbol", "marco"].map((id) => src.indexOf('<g id="' + id + '"'));
if (cuts.some((pos, i) => pos < 0 || (i > 0 && cuts[i - 1] >= pos)))
  throw Error("Expected the Engaste SVG groups in order: obsidiana, arbol, marco");
function layer(start, end) {
  const svg =
    src.slice(0, cuts[0]) + src.slice(cuts[start], cuts[end] || src.lastIndexOf("</svg>")) + "</svg>";
  return new Resvg(svg).render().pixels;
}
const stone = bitmap(layer(0, 1)),
  wood = layer(1, 2),
  rim = bitmap(layer(2, 3)),
  tree = bitmap(wood);
const leaves = [];
function leaf(x, y, X, Y, w, t) {
  const l = hypot(X - x, Y - y),
    u = (X - x) / l,
    v = (Y - y) / l;
  const cx = round((X + x) * 0.5),
    cy = round((Y + y) * 0.5),
    sz = round(l * 0.5 + w + 8);
  const size = sz * 2;
  const data = new Uint8ClampedArray(size * size * 4);
  const half = [new Uint8ClampedArray(size * size * 4), new Uint8ClampedArray(size * size * 4)];
  for (let j = -sz; j < sz; j++)
    for (let i = -sz; i < sz; i++) {
      let a = cx + i - x + 0.5,
        b = cy + j - y + 0.5;
      let p = (u * a + v * b) / l,
        q = v * a - u * b;
      if (p < -0.029 || p > 1.05 || abs(q) > w * (0.34 + 0.99 * sin(PI * clamp(p)) ** 0.76)) continue;
      let k = ((cy + j) * 900 + cx + i) * 4;
      if (!wood[k + 3]) continue;
      let m = ((sz + j) * size + sz + i) * 4;
      for (let n = 0; n < 4; n++) data[m + n] = half[+(q > 0)][m + n] = wood[k + n];
      wood[k + 3] = 0;
    }
  leaves.push({
    x,
    y,
    X,
    Y,
    l,
    w,
    t,
    angle: atan2(v, u),
    s: x > 450 ? 1 : -1,
    dx: cx - sz - x,
    dy: cy - sz - y,
    left: bitmap(half[0], size),
    right: bitmap(half[1], size),
    full: bitmap(data, size),
  });
}
// Leaf pivots, apex, width and delay. The central vein acts as a hinge.
for (const [x, y, X, Y, w, t] of [
  [356, 488, 294, 536, 20, 22],
  [291, 481, 218, 531, 24, 23.4],
  [252, 458, 165, 461, 24, 25],
  [301, 429, 248, 385, 15, 26],
  [244, 416, 156, 375, 28, 27],
  [328, 400, 275, 334, 17, 28],
  [267, 372, 197, 304, 25, 29],
  [392, 427, 341, 360, 20, 28.2],
  [315, 334, 242, 241, 29, 31],
  [384, 357, 322, 284, 23, 32],
  [421, 382, 397, 332, 12, 30],
  [370, 287, 301, 181, 30, 34],
  [423, 318, 378, 231, 23, 35.4],
  [416, 231, 365, 136, 27, 37.3],
]) {
  leaf(x, y, X, Y, w, t);
  leaf(899 - x, y, 899 - X, Y, w, t + 0.6);
}
leaf(449, 217, 449, 77, 32, 40);

const sprout = canvas(),
  frameData = sprout.createImageData(900, 900),
  pixels = frameData.data;
const branches = [];
for (let i = 0; i < 810000; i++) {
  const k = i * 4;
  if (!wood[k + 3]) continue;
  const x = i % 900,
    y = floor(i / 900),
    d = abs(x - 449.5);
  const arrival =
    y > 559
      ? 9 + hypot((y - 559) * 0.89, d * 0.91) / 20.7
      : 9 + (559 - y) * 0.064 + d * 0.053 + (y > 460 ? d * 0.011 : 0);
  branches.push({ k, arrival: arrival + sin(y * 0.06 + x * 0.047) * 0.35, shade: wood[k] / 255 });
}
const out = canvas(1024),
  surface = canvas(1080),
  light = canvas(),
  dust = [];
for (let i = 0; i < 440; i++)
  dust.push({ r: rand(), s: rand(), a: rand() * TAU, q: rand(), b: rand(), v: rand() });
function glow(c, x, y, rad, intensity, flat = 1, color = "255,149,22") {
  if (intensity < 0.003 || rad < 0.01) return;
  c.save();
  c.translate(x, y);
  c.scale(1, flat);
  c.globalCompositeOperation = "lighter";
  c.globalAlpha = clamp(intensity);
  const g = c.createRadialGradient(0, 0, 0, 0, 0, rad);
  for (let [p, o] of [
    [0, 1],
    [0.08, 0.86],
    [0.23, 0.43],
    [0.5, 0.15],
    [0.8, 0.03],
    [1, 0],
  ])
    g.addColorStop(p, "rgba(" + color + "," + o + ")");
  c.fillStyle = g;
  c.fillRect(-rad, -rad, 2 * rad, 2 * rad);
  c.restore();
}
function star(c, x, y, r, a) {
  if (a < 0.008) return;
  glow(c, x, y, r * 1.4, a * 0.52);
  glow(c, x, y, r * 0.4, a, 0.86, "255,194,68");
  glow(c, x, y, r * 1.6, a * 0.84, 0.029, "255,200,90");
  c.save();
  c.translate(x, y);
  c.globalAlpha = clamp(a);
  c.globalCompositeOperation = "lighter";
  c.fillStyle = "#fffad7";
  c.beginPath();
  for (let i = 0; i < 16; i++) {
    const l = i % 2 ? 0.049 : i % 4 ? 0.19 : i % 8 ? 0.69 : 0.96;
    c.lineTo(r * l * cos((i * PI) / 8), r * l * sin((i * PI) / 8));
  }
  c.closePath();
  c.fill();
  c.restore();
}
function streak(c, pts, t, start, end, width, power) {
  let p = clamp((t - start) / (end - start));
  if (p <= 0 || p >= 1) return;
  const [x, y, a, b, d, e, X, Y] = pts;
  const at = (p) => {
    const q = 1 - p;
    return [
      x * q ** 3 + 3 * a * q * q * p + 3 * d * q * p * p + X * p ** 3,
      y * q ** 3 + 3 * b * q * q * p + 3 * e * q * p * p + Y * p ** 3,
    ];
  };
  const fade = smooth(0, 0.13, p) * smooth(1, 0.76, p) * power;
  c.save();
  c.globalCompositeOperation = "lighter";
  c.lineCap = "round";
  for (let i = 0; i < 14; i++) {
    c.beginPath();
    c.moveTo(...at(max(0, p - (i + 1) * 0.03)));
    c.lineTo(...at(max(0, p - i * 0.03)));
    c.strokeStyle = "#ffb238";
    c.globalAlpha = clamp(fade * (1 - i / 14) ** 1.5);
    c.lineWidth = width * (1 - i / 14);
    c.stroke();
  }
  const [tx, ty] = at(p);
  glow(c, tx, ty, 22 * width, fade * 0.68);
  glow(c, tx, ty, 4 * width, fade, 1, "255,225,138");
  c.restore();
}
function lightPass(c, target, t, level) {
  const x = mix(-260, 1200, smooth(44, 68, t));
  const g = c.createLinearGradient(x - 170, 357, x + 170, 543);
  for (let [p, o] of [
    [0, 0],
    [0.23, 0.12],
    [0.45, 0.55],
    [0.5, 0.92],
    [0.56, 0.53],
    [0.8, 0.08],
    [1, 0],
  ])
    g.addColorStop(p, "rgba(255,238,161," + o + ")");
  light.clearRect(0, 0, 900, 900);
  light.drawImage(target, 0, 0);
  light.globalCompositeOperation = "source-in";
  light.fillStyle = g;
  light.fillRect(0, 0, 900, 900);
  light.globalCompositeOperation = "source-over";
  c.save();
  c.globalCompositeOperation = "lighter";
  c.globalAlpha = level;
  c.drawImage(light.canvas, 0, 0);
  c.restore();
}
function grow(c, t) {
  if (t < 9) return;
  if (t >= 50) c.drawImage(tree, 0, 0);
  else {
    for (const { k, arrival, shade } of branches) {
      const d = t - arrival;
      if (d < 0) continue;
      const a = smooth(0, 1.5, d),
        b = clamp((4.2 - d) / 3.6);
      pixels[k] = wood[k] + b * 190;
      pixels[k + 1] = wood[k + 1] + b * (94 + shade * 60);
      pixels[k + 2] = wood[k + 2] + b * 85;
      pixels[k + 3] = wood[k + 3] * a;
    }
    sprout.putImageData(frameData, 0, 0);
    c.drawImage(sprout.canvas, 0, 0);
    // Stagger the unfolding of each half of the blade about its vein.
    for (let f of leaves) {
      if (t < f.t) continue;
      const age = t - f.t,
        p = ease(0, 10, age),
        a = smooth(0, 9, age);
      c.save();
      c.translate(f.x, f.y);
      if (age >= 9.99) c.drawImage(f.full, f.dx, f.dy);
      else {
        c.rotate(f.angle - f.s * 0.3 * (1 - p));
        c.scale(0.035 + 0.965 * p, 1);
        for (let [i, im] of [f.left, f.right].entries()) {
          c.save();
          c.scale(1, 0.035 + 0.965 * Math.cos((1 - smooth(i * 0.42, 9, age)) * 1.51));
          c.rotate(-f.angle);
          c.drawImage(im, f.dx, f.dy);
          if (a < 1) {
            c.globalCompositeOperation = "lighter";
            c.globalAlpha = (1 - a) * 0.66;
            c.drawImage(im, f.dx, f.dy);
          }
          c.restore();
        }
      }
      c.restore();
      glow(c, mix(f.x, f.X, p), mix(f.y, f.Y, p), f.w * 2, 0.57 * pulse(age, 4, 2.5));
    }
  }
  if (t < 44) {
    glow(c, 450, 559 - 338 * clamp((t - 9) / 21.6), 112, 0.72 * pulse(t, 20, 9));
    for (let rev of [false, true]) {
      c.save();
      if (rev) {
        c.translate(899, 0);
        c.scale(-1, 1);
      }
      streak(c, [448, 559, 438, 737, 260, 643, 200, 730], t, 9, 24, 3.8, 1);
      streak(c, [447, 578, 440, 786, 340, 671, 288, 795], t, 10, 24, 2.6, 0.87);
      streak(c, [450, 566, 459, 773, 369, 750, 403, 817], t, 10, 23, 2.3, 0.82);
      streak(c, [450, 558, 401, 400, 289, 514, 251, 415], t, 9, 24, 3.2, 0.94);
      streak(c, [449, 542, 459, 452, 354, 456, 267, 369], t, 10, 29, 2.9, 0.83);
      streak(c, [447, 542, 439, 303, 482, 312, 366, 135], t, 10, 40, 2.6, 0.78);
      c.restore();
    }
  }
  if (t >= 45) lightPass(c, tree, t, 0.64);
}

function compose(t) {
  const c = surface;
  c.setTransform(1, 0, 0, 1, 90, 90);
  c.clearRect(-90, -90, 1080, 1080);
  c.drawImage(stone, 0, 0);
  // Obsidian veins catch the backlight from the seed.
  const flash = pulse(t, 11, 4.5) + pulse(t, 45, 3.3) * 0.63;
  c.save();
  c.globalCompositeOperation = "lighter";
  c.globalAlpha = clamp(flash * 0.68);
  c.drawImage(stone, 0, 0);
  c.restore();
  glow(c, 450, 566, 290, 0.39 * flash);
  if (t < 23) star(c, 449, 560, 89, pulse(t, 10, 3.2));
  grow(c, t);
  const theta = PI * (0.05 + 0.95 * smooth(7, 45, t));
  c.save();
  c.translate(449.5, 447);
  c.scale(1, 1.03);
  for (let s of [-1, 1]) {
    c.save();
    c.scale(s, 1);
    if (t < 50) {
      const strength = smooth(3, 12, t) * smooth(50, 43, t);
      c.save();
      c.globalCompositeOperation = "lighter";
      for (let i = 0; i < 23; i++) {
        const a = PI / 2 - theta + 0.018 * i;
        c.globalAlpha = (1 - i / 23) * strength * 0.89;
        c.lineWidth = 4.6 - (3.5 * i) / 23;
        c.strokeStyle = "#f49716";
        c.beginPath();
        c.arc(0, 0, 383, a, a + 0.019);
        c.stroke();
      }
      c.restore();
    }
    c.restore();
  }
  c.restore();
  c.drawImage(rim, 0, 0);
  if (t >= 44) lightPass(c, rim, t, 0.62);
  c.save();
  c.translate(449.5, 447);
  c.scale(1, 1.03);
  if (t < 49) {
    for (let s of [-1, 1]) {
      const x = s * 394 * sin(theta),
        y = 394 * cos(theta),
        strength = smooth(4, 11, t) * smooth(48, 44, t);
      glow(c, x, y, 82, 0.73 * strength);
      star(c, x, y, 32, strength * 0.79);
    }
  }
  for (const [x, y, at, r] of [
    [0, 395, 8, 58],
    [-395, 0, 25.5, 56],
    [395, 0, 26.4, 60],
    [0, -395, 45, 98],
  ]) {
    star(c, x, y, r, pulse(t, at, 2.2));
  }
  c.restore();
  star(c, 449, 104, 119, pulse(t, 44.4, 2.4));
  if (t > 49)
    for (let f of leaves) {
      const a = (f.X + 0.547 * (f.Y - 450) + 260) / 1460;
      const rel = smooth(44, 68, t);
      if (f.l > 90)
        star(c, f.X * 0.64 + f.x * 0.36, f.Y * 0.64 + f.y * 0.36, 26, 0.66 * pulse(rel, a, 0.033));
    }
}
function render(t) {
  compose(t);
  const c = out;
  c.clearRect(0, 0, 1024, 1024);
  c.save();
  c.translate(512, 512);
  c.scale(1024 / 900, 1024 / 900);
  const scale = 0.18 + 0.7 * ease(-0.2, 18, t) + 0.09 * smooth(9, 48, t) + 0.03 * smooth(46, 71, t);
  const yaw = 1.32 * (1 - smooth(-4, 15, t)) - 0.125 * pulse(t, 18, 6) + 0.055 * pulse(t, 34, 9);
  const roll = -0.66 * (1 - ease(0, 19, t)) + 0.015 * pulse(t, 19, 7);
  const tilt = cos(yaw),
    depth = sin(yaw) * 51,
    front = depth * 0.5;
  const loc = (x, y) => [
    scale * ((front + x * tilt) * cos(roll) - sin(roll) * y),
    scale * ((front + x * tilt) * sin(roll) + cos(roll) * y),
  ];
  const birth = pulse(t, 7, 5.5),
    ignition = pulse(t, 44, 3.1);
  // Sparks peel away from the rim along decaying orbits.
  for (let f of dust) {
    const age = t - f.r * 13,
      p = smooth(0, 25, age);
    if (age <= 0 || age > 25) continue;
    let radius = 90 + f.q * 114 + 197 * p,
      angle = f.a - 1.7 * (1 - p),
      x = radius * cos(angle),
      y = radius * sin(angle);
    const strength = smooth(0, 4, age) * smooth(25, 7, age);
    glow(c, x, y, 5 + f.b * 7, strength * 0.66);
  }
  c.save();
  c.scale(scale, scale);
  c.rotate(roll);
  // Extruded fluted edge with two polished lips.
  if (abs(depth) > 0.18) {
    c.save();
    c.scale(1, 1.03);
    const g = c.createLinearGradient(0, -420, 0, 420);
    const colors = [
      "#653007",
      "#f9c854",
      "#673100",
      "#562404",
      "#da8b18",
      "#fff4a5",
      "#ae5d05",
      "#381901",
      "#744313",
      "#2b1301",
      "#b47922",
    ];
    colors.forEach((s, i) => g.addColorStop(i / (colors.length - 1), s));
    c.fillStyle = g;
    for (let i = 0; i <= abs(depth); i += 0.8) {
      c.beginPath();
      c.ellipse(-front + i * Math.sign(depth), 0, tilt * 420, 420, 0, 0, TAU);
      c.fill();
    }
    for (let i = -1.55; i < 1.56; i += 0.034) {
      const x = -Math.sign(depth) * cos(i) * 420 * tilt,
        y = 420 * sin(i);
      c.fillStyle = "rgba(36,12,0,.45)";
      c.fillRect(x - front * 0.72, y, depth * 0.72, 2.35);
    }
    c.restore();
  }
  c.translate(front, 0);
  c.scale(tilt, 1);
  c.translate(-449.5, -447);
  c.imageSmoothingEnabled = true;
  c.imageSmoothingQuality = "high";
  c.drawImage(surface.canvas, -90, -90);
  if (t < 17) {
    // Grazing light during the turn.
    const cx = blendPosition(t);
    const g = c.createLinearGradient(cx - 156, 375, cx + 156, 525);
    for (let [p, v] of [
      [0, 0],
      [0.23, 0.08],
      [0.46, 0.51],
      [0.55, 0.39],
      [0.72, 0.11],
      [1, 0],
    ])
      g.addColorStop(p, "rgba(255,199,100," + v + ")");
    c.beginPath();
    c.ellipse(449.5, 447, 420, 432.6, 0, 0, TAU);
    c.clip();
    c.globalCompositeOperation = "lighter";
    c.fillStyle = g;
    c.fillRect(0, 0, 900, 900);
  }
  c.restore();
  if (t < 19) star(c, ...loc(-350, -238), 77, birth);
  // Warm dust rising from the live growth front and scattering at the crown.
  c.save();
  c.globalCompositeOperation = "lighter";
  for (let f of dust) {
    let burst = f.b < 0.31;
    let age = t - (burst ? 41 + f.s * 4 : 8 + f.s * 31);
    let life = 8 + f.v * 18;
    if (age < 0 || age > life) continue;
    let k = age / life,
      x,
      y;
    if (!burst) {
      x = (2 * f.r - 1) * (135 + 150 * f.s) + sin(age * 0.14 + f.a) * 33;
      y = 142 - 320 * f.s - age * (3 + f.v * 5) + 65 * cos(f.a);
    } else {
      const r = (1 - exp(-k * 3)) * (65 + f.v * 282);
      x = cos(f.a) * r;
      y = -349 + abs(sin(f.a)) * r - 55 * k + 75 * k * k;
    }
    const [X, Y] = loc(x, y),
      v = sin(k * PI) ** 0.7 * (0.72 + 0.27 * sin(f.a + age * 0.49)),
      w = 0.9 + f.q ** 3 * 3.25;
    c.save();
    c.translate(X, Y);
    c.rotate(f.a + k * 2);
    c.globalAlpha = v;
    c.fillStyle = f.q > 0.78 ? "#fff6b2" : "#ffbb42";
    c.fillRect(-w * 0.48, -w * 0.92, w, w * 1.84);
    c.restore();
    if (f.q > 0.7) glow(c, X, Y, w * 5, 0.41 * v);
  }
  c.restore();
  if (t > 37) star(c, ...loc(0, -407), 116, 0.78 * ignition);
  c.restore();
  c.save();
  c.globalCompositeOperation = "destination-in";
  c.translate(512, 512);
  for (let j = 0; j < 4; j++) {
    c.rotate(PI / 2);
    const fade = c.createLinearGradient(0, -512, 0, -497);
    fade.addColorStop(0, "rgba(0,0,0,0)");
    fade.addColorStop(1, "black");
    c.fillStyle = fade;
    c.fillRect(-512, -512, 1024, 1024);
  }
  c.restore();
  return c.canvas.toBuffer("image/png");
}
function blendPosition(t) {
  return mix(-150, 1130, smooth(-3, 15, t));
}
async function main() {
  const { zipSync } = require("fflate");
  const png = canvas(512),
    entries = {};
  // The launcher reads the numbered frames from the ZIP. Leave the checked-in asset intact for comparison.
  const output = path.resolve(__dirname, "../../artifacts/aurora");
  fs.mkdirSync(output, { recursive: true });
  for (let i = 0; i < 183; i++) {
    const file = String(i).padStart(4, "0") + ".png";
    // Keep the choreography in its original 24 fps timebase and sample it at 60 fps.
    const master = render((i * 24) / 60);
    png.clearRect(0, 0, 512, 512);
    const im = await loadImage(master);
    png.imageSmoothingQuality = "high";
    png.drawImage(im, 0, 0, 512, 512);
    entries[file] = png.canvas.toBuffer("image/png");
  }
  const zip = path.join(output, "emblem.zip");
  fs.writeFileSync(zip, zipSync(entries, { level: 0, mtime: new Date(2026, 11, 15) }));
  console.log(zip);
}
main().catch((e) => {
  console.error(e);
  process.exitCode = 1;
});
