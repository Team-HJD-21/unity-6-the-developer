// 바닥에 고정된 얼음판 무늬를 중심에서 바깥으로 드러냅니다.
import { clamp, fit, rng } from "../../core/index.js";

export const meta = {
  name: "Cryo ground spread",
  desc: "Interlocking ice plates and branching veins spread across the floor from a fixed cold source.",
  tags: ["ice", "ground", "charge"],
  size: [192, 192], origin: [96, 96], duration: 2.05, fps: 20, loop: false,
  options: { palette: ["#155496", "#267cb8", "#51a8d6", "#75cfeb", "#b9f1ff", "#f1ffff"] }
};

const plates = Array.from({ length: 42 }, (_, i) => {
  const random = rng(760, i);
  return [random.range(-100, 100), random.range(-100, 100), Math.floor(random.range(0, 4))];
});

export function draw(p, t, options) {
  if (t >= meta.duration) return;
  const colors = fit(options.palette, 6);
  const front = 88 * clamp(t / 2);
  if (front <= 0) return;
  // 얼음 표면의 좌표는 고정합니다. 새 프레임마다 가장자리의 흙만 추가로 얼어붙습니다.
  p.each(-front, -front, front, front, (x, y, sx, sy) => {
    const a = Math.atan2(y, x);
    const reach = front * (.87 + .062 * Math.sin(a * 9 + .7) + .04 * Math.cos(a * 17) + .025 * Math.sin(a * 28));
    const depth = reach - Math.hypot(x, y);
    if (depth < 0) return;

    let nearest = Infinity, second = Infinity, tone = 0;
    for (const [px, py, shade] of plates) {
      const dx = x - px, dy = y - py;
      const distance = dx * dx + dy * dy;
      if (distance < nearest) {
        second = nearest;
        nearest = distance;
        tone = shade;
      } else if (distance < second) second = distance;
    }
    const seam = second - nearest;
    const pixel = (Math.floor(x) * 19 + Math.floor(y) * 23) & 31;
    const highlight = Math.sin(x * .31 + y * .61) > .79 && pixel < 13;
    if (depth < 1.4) p.blendPx(sx, sy, colors[5], .86);
    else if (depth < 3.8) p.blendPx(sx, sy, colors[4], .74);
    else if (seam < 28) p.blendPx(sx, sy, colors[4], .84);
    else if (seam < 79) p.blendPx(sx, sy, colors[3], .73);
    else p.blendPx(sx, sy, colors[highlight ? Math.min(4, tone + 1) : tone], .50 + tone * .065);
  });
}
