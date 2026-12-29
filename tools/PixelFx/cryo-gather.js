// 냉각총 아래로 소용돌이치는 서리와 짧게 반짝이는 얼음 조각을 그립니다.
import { fit, TAU } from "../../core/index.js";

export const meta = {
  name: "Cryo gather",
  desc: "Ice fragments spiral into the ground beneath a charging cryogenic weapon.",
  tags: ["ice", "charge", "frost"],
  size: [80, 68], origin: [40, 36], duration: .7, fps: 24, loop: true,
  options: { palette: ["#2767ae", "#59cce6", "#aaeaff", "#f2ffff"] }
};

export function draw(p, t, options) {
  const [deep, blue, pale, white] = fit(options.palette, 4);
  const t01 = t / meta.duration;
  p.disc(0, 1, 18, deep, .24);
  p.ellipse(0, 0, 16, 8, blue, .24);
  for (let i = 0; i < 16; i++) {
    const phase = (t01 + i / 16) % 1;
    const a = i * TAU * .618 + phase * TAU;
    const distance = 30 * (1 - phase) + 3;
    const x = Math.cos(a) * distance;
    const y = Math.sin(a) * distance * .55 - 13 * phase;
    const fade = Math.sin(phase * Math.PI);
    p.line(x, y, x + Math.sin(a) * 5, y - Math.cos(a) * 3 + 2, i % 3 ? pale : blue, fade);
    p.ellipse(x, y, i % 3 ? 1 : 2, 1, i % 4 ? blue : white, fade);
  }
  p.ellipse(0, -1, 4 + 3 * Math.sin(t01 * TAU) ** 2, 3, white, .85);
}
