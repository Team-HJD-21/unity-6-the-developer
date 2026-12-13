// 탄환 몸체에 붙는 짧은 금빛 탄도 잔광입니다. 오른쪽 끝이 실제 탄환의 위치입니다.
import { fit } from "../../core/index.js";

export const meta = {
  name: "Focused barrage tracer",
  desc: "Short amber tracer with a white projectile head.",
  tags: ["ballistic", "projectile", "tracer"],
  size: [56, 20], origin: [42, 10], duration: .05, fps: 20, loop: true,
  options: { palette: ["#a83626", "#ff7436", "#ffd06c", "#fffbe7"] }
};

export function draw(p, t, options) {
  const [red, orange, gold, white] = fit(options.palette, 4);
  p.poly([[-34, 0], [-9, -4], [3, -3], [6, 0], [3, 3], [-9, 4]], red, .94);
  p.poly([[-25, 0], [-7, -3], [3, -2], [5, 0], [3, 2], [-7, 3]], orange);
  p.poly([[-16, 0], [-4, -2], [3, -1], [4, 0], [3, 1], [-4, 2]], gold);
  p.line(-8, 0, 4, 0, white);
  p.dot(-30, -2, gold, .8);
  p.dot(-37, 1, orange, .65);
  p.dot(-20, 4, gold, .65);
}
