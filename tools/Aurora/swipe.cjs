// Leaf pivots, apex, width and delay. The central vein acts as a hinge.
const half = [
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
];
const points = [];
for (const [x, y, X, Y, w, t] of half) {
  points.push([x, y, X, Y, w, t]);
  points.push([899 - x, y, 899 - X, Y, w, t + 0.6]);
}
points.push([449, 217, 449, 77, 32, 40]);

// Projection along the diagonal gradient, expressed as progress across the logo.
const lightAt = (x, y) => (x + .547 * (y - 450) + 260) / 1460;
function progress(frame) {
  const u = Math.min(1, Math.max(0, (frame - 44) / 24));
  return u * u * (3 - 2 * u);
}
module.exports = { points, lightAt, progress };
