// PixelFX에서 뽑은 프레임을 Unity 리소스 시트와 확인용 합성 이미지로 내보냅니다.
import { copyFileSync, writeFileSync } from "node:fs";
import { dirname, join, resolve } from "node:path";
import { fileURLToPath, pathToFileURL } from "node:url";
import { writeSkillSpriteSheet } from "./skill-sprite-sheet.mjs";

const here = dirname(fileURLToPath(import.meta.url));
const checkout = resolve(process.argv[2] ?? join(here, "../../Library/PixelFxAuthoring"));
copyFileSync(join(here, "focused-barrage.js"), join(checkout, "src/fx/projectiles/focused-barrage.js"));
copyFileSync(join(here, "focused-barrage-tracer.js"), join(checkout, "src/fx/projectiles/focused-barrage-tracer.js"));
const { loadEffect, renderFrames, spriteSheet, contactSheet } = await import(pathToFileURL(join(checkout, "tools/lib/fxlib.mjs")));
const effect = await loadEffect("projectiles/focused-barrage");
const tracer = await loadEffect("projectiles/focused-barrage-tracer");
for (const [name, source, guid, options] of [
  ["FocusedBarrageMuzzle", effect, "2d5ce2e457b64ba0bdf322170dc2b7ac", {}],
  ["FocusedBarrageFinal", effect, "b7c8444d29fd44a5ae176bccf42be301", { finisher: true }],
  ["FocusedBarrageTracer", tracer, "39bd6362cc914dcdb9e03b06cb1bdf7a", {}]
]) {
  const frames = renderFrames(source, { actor: false, options });
  const sheet = spriteSheet(source, frames, name);
  writeSkillSpriteSheet(join(here, `../../Assets/Resources/${name}.png`), sheet, guid);
  writeFileSync(join(checkout, `${name}-preview.png`), contactSheet(source, frames, { zoom: 2 }));
  console.log(JSON.stringify(sheet.json.meta));
}
