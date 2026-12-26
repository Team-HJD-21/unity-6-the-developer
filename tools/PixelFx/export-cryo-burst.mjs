// PixelFX에서 냉기 폭발의 투명 시트와 확인용 합성 이미지를 내보냅니다.
import { copyFileSync, writeFileSync } from "node:fs";
import { dirname, join, resolve } from "node:path";
import { fileURLToPath, pathToFileURL } from "node:url";
import { writeSkillSpriteSheet } from "./skill-sprite-sheet.mjs";

const here = dirname(fileURLToPath(import.meta.url));
const checkout = resolve(process.argv[2] ?? join(here, "../../Library/PixelFxAuthoring"));
copyFileSync(join(here, "cryo-burst.js"), join(checkout, "src/fx/ice/cryo-burst.js"));
copyFileSync(join(here, "cryo-gather.js"), join(checkout, "src/fx/ice/cryo-gather.js"));
copyFileSync(join(here, "cryo-ground-spread.js"), join(checkout, "src/fx/ice/cryo-ground-spread.js"));
const { loadEffect, renderFrames, spriteSheet, contactSheet } = await import(pathToFileURL(join(checkout, "tools/lib/fxlib.mjs")));
for (const [name, id, guid] of [
  ["CryoBurst", "ice/cryo-burst", "41bafaa8d7014514b75b6df5ba483518"],
  ["CryoGather", "ice/cryo-gather", "0c29b48649404c58b937a8492bd47f09"],
  ["CryoGroundSpread", "ice/cryo-ground-spread", "2c5fa2f8dff3483db7a50c182921f16a"]
]) {
  const effect = await loadEffect(id);
  const frames = renderFrames(effect, { actor: false });
  // 마지막 투명 프레임은 떼고, 완전히 얼어붙은 프레임을 충전의 최대 상태로 유지합니다.
  if (name === "CryoGroundSpread") {
    frames.frames.pop();
    frames.n = frames.frames.length;
  }
  const sheet = spriteSheet(effect, frames, name);
  writeSkillSpriteSheet(join(here, `../../Assets/Resources/${name}.png`), sheet, guid);
  writeFileSync(join(checkout, `${name}-preview.png`), contactSheet(effect, frames, { zoom: 2 }));
  console.log(JSON.stringify(sheet.json.meta));
}
