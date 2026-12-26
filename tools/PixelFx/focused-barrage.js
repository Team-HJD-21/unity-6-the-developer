// 총구를 기준으로 같은 방향에 번지는 섬광과 불티를 그립니다.
import { clamp, fit, rng } from "../../core/index.js";

export const meta = {
  name: "Focused barrage muzzle flash",
  desc: "A gold muzzle plume and hot sparks flow in the launch direction of every shot.",
  tags: ["ballistic", "muzzle", "projectile"],
  size: [96, 72], origin: [20, 36], duration: .23, fps: 30, loop: false,
  options: { palette: ["#3b2128", "#b13e27", "#ff6330", "#ffc05c", "#fff0ad", "#fffdee"], finisher: false }
};

export function draw(p, t, { palette, finisher }) {
  const [smoke, red, orange, amber, gold, white] = fit(palette, 6);
  const u = clamp(t / meta.duration);
  if (u >= 1) return;
  const expand = 1 - (1 - u) ** 3;
  const fade = (1 - u) ** 1.55;
  const strength = finisher ? 1.45 : 1;
  const root = 4 * expand;
  const tip = (24 + 19 * expand) * strength;
  const width = (7 * (1 - u) + 1) * strength;
  p.disc(6 + 24 * expand, 0, (4 + 6 * expand) * strength, smoke, fade * .52);
  p.poly([[root - 3, 0], [root + 7, -width], [tip, 0], [root + 8, width]], red, fade);
  p.poly([[root, 0], [root + 8, -width * .66], [tip - 4, 0], [root + 8, width * .64]], orange, fade);
  p.poly([[root, 0], [root + 7, -width * .35], [tip - 10, 0], [root + 7, width * .35]], u < .2 ? white : gold, fade);
  for (let side = -1; side <= 1; side += 2) {
    p.line(root - 4, 0, root + 10 * strength, side * (3 + 9 * expand) * strength, amber, fade);
    if (finisher) p.line(root + 6, side * 3, root + 22, side * (6 + 15 * expand), gold, fade * .9);
  }
  for (let i = 0; i < (finisher ? 23 : 12); i++) {
    const random = rng(481, i);
    const x = (random.range(7, 26) + random.range(12, 28) * expand) * strength;
    const y = random.range(-12, 12) * (.35 + expand) * strength;
    const length = random.range(2, 6) * (1 - u);
    p.line(x - length, y * .86, x, y, i % 3 === 0 ? orange : amber, fade);
    if (i % 4 === 1) p.dot(x, y, white, fade);
  }
}
