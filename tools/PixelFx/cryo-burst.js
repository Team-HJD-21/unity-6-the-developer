// 서리 균열을 따라 솟는 얼음 창과 흩어지는 얇은 파편을 그립니다.
import { clamp, crystal, fit, rng, TAU } from "../../core/index.js";

export const meta = {
  name: "Ground cryo burst",
  desc: "A shallow line of frost splits into a wave of narrow blue ice spires.",
  tags: ["ice", "impact", "frost"],
  size: [160, 128], origin: [80, 83], duration: .78, fps: 30, loop: false,
  options: { palette: ["#142c53", "#21589c", "#468fce", "#77cdff", "#c0f1ff", "#f8fcff"] }
};

// 발밑에서 오른쪽으로 높이가 올라갔다가 낮아지는 비대칭 실루엣입니다.
const spires = [
  [-55,  3, 13, 3,  7], [-45, -2, 22, 5,  9], [-36,  2, 12, 4,  8],
  [-26,  1, 32, 7, 13], [-14,  5, 45, 9, 18], [ -3, -4, 30, 7, 16],
  [  7,  2, 62, 12, 24], [ 21,  5, 50, 10, 19], [ 36,  0, 35, 8, 17],
  [ 49,  4, 24, 5, 15], [ 58,  0, 13, 4, 10]
];

export function draw(p, t, options) {
  const ramp = fit(options.palette, 6);
  const [deep, blue, cyan, ice, pale, white] = ramp;
  const u = clamp(t / meta.duration);
  if (u >= 1) return;

  // 얇은 지면 섬광이 지나간 자리로 서리 균열이 흩어집니다.
  const spread = 1 - (1 - clamp(u * 4)) ** 3;
  const groundFade = (1 - u) ** 1.4;
  p.glow(3, 1, 22, blue, groundFade * .18);
  for (let i = 0; i < 22; i++) {
    const random = rng(107, i);
    const angle = random.range(0, TAU);
    const dx = Math.cos(angle);
    const dy = Math.sin(angle) * .23;
    const end = random.range(18, 69) * spread;
    const x = random.range(-7, 7);
    const y = random.range(-4, 5);
    p.line(x + dx * .15 * end, y, x + dx * .62 * end, y + dy * .52 * end, blue, groundFade * .75);
    p.line(x + dx * .62 * end, y + dy * .52 * end, x + dx * end, y + dy * end, ice, groundFade * .72);
    if (i % 4 === 0) p.dot(x + dx * end, y + dy * end, pale, groundFade);
  }

  for (let i = 0; i < spires.length; i++) {
    const [x, y, height, width, lean] = spires[i];
    const launch = .014 + i * .008;
    const rise = 1 - (1 - clamp((u - launch) * 12)) ** 3;
    const dissolve = clamp((u - .43 - i * .004) / .46);
    const opacity = 1 - dissolve * dissolve;
    const tip = y - height * rise;
    if (rise <= 0 || opacity <= 0) continue;
    crystal(p, x, y, height * rise, width * rise, lean * rise, ramp,
      { a: opacity, glint: clamp((u - launch) * 4) });
    p.line(x - width * .12, y - height * rise * .22, x + lean * rise, tip, pale, opacity * .87);
    if (rise > .82 && u < .34) {
      p.glow(x + lean * rise, tip, 4.5, cyan, clamp((.34 - u) * 1.5));
      if (i % 3 === 0) p.dot(x + lean * rise, tip - 1, white, opacity);
    }
  }

  // 큰 안개 덩어리 대신 작은 결빙 입자가 바닥으로 가라앉습니다.
  for (let i = 0; i < 23; i++) {
    const random = rng(332, i);
    const delay = random.range(.055, .19);
    const flight = clamp((u - delay) / random.range(.33, .62));
    if (u < delay || flight >= 1) continue;
    const start = random.range(-44, 47);
    const drift = random.range(-22, 26);
    const x = start + drift * flight;
    const y = random.range(-5, 8) - 4 * random.range(6, 28) * flight * (1 - flight);
    const fade = (1 - flight) ** 1.4;
    const length = random.range(2, 6) * (1 - flight);
    p.poly([[x, y], [x + 2, y - length * .3], [x + 3, y - length], [x, y - 1]],
      i % 4 === 0 ? pale : i % 3 === 0 ? deep : ice, fade);
  }
}
