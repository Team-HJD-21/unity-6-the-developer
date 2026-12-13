// Unity 스프라이트의 참조를 보존하며 PixelFX 시트에 맞춰 슬라이스를 갱신합니다.
import { createHash } from "node:crypto";
import { existsSync, readFileSync, writeFileSync } from "node:fs";

export function writeSkillSpriteSheet(path, sheet, guid) {
  const metaPath = `${path}.meta`;
  const previous = existsSync(metaPath) ? readFileSync(metaPath, "utf8").replaceAll("\r\n", "\n") : "";
  if (!/^[0-9a-f]{32}$/.test(guid) || (previous && !/^guid: [0-9a-f]{32}$/m.test(previous)))
    throw new Error(`Invalid Unity GUID for ${metaPath}`);
  const header = previous.split("    sprites:\n")[0] || `fileFormatVersion: 2
guid: ${guid}
TextureImporter:
  internalIDToNameTable: []
  externalObjects: {}
  serializedVersion: 13
  mipmaps:
    enableMipMap: 0
    sRGBTexture: 1
  isReadable: 0
  maxTextureSize: 2048
  textureSettings:
    serializedVersion: 2
    filterMode: 0
    aniso: 1
    mipBias: 0
    wrapU: 1
    wrapV: 1
    wrapW: 1
  nPOTScale: 0
  spriteMode: 2
  spriteExtrude: 1
  spriteMeshType: 0
  spritePixelsToUnits: 24
  spriteGenerateFallbackPhysicsShape: 0
  alphaUsage: 1
  alphaIsTransparency: 1
  textureType: 8
  textureShape: 1
  platformSettings:
  - serializedVersion: 4
    buildTarget: DefaultTexturePlatform
    maxTextureSize: 2048
    textureFormat: -1
    textureCompression: 0
    overridden: 0
  spriteSheet:
    serializedVersion: 2
`;
  const oldIds = new Map([...previous.matchAll(/      name: (\S+)\n[\s\S]*?      spriteID: (\w+)\n      internalID: (\d+)/g)]
    .map(([, name, spriteId, fileId]) => [name, { spriteId, fileId }]));
  const { image, size, pixelfx } = sheet.json.meta;
  const [originX, originY] = pixelfx.pivot;
  const ids = [];
  const slices = sheet.json.frames.map(({ frame: { x, y, w, h } }, index) => {
    const name = `${image.slice(0, -4)}_${String(index).padStart(2, "0")}`;
    const { spriteId, fileId } = oldIds.get(name) ?? {
      spriteId: createHash("sha256").update(`${guid}/${name}`).digest("hex").slice(0, 32),
      fileId: 21300000 + index * 2
    };
    ids.push(`      ${name}: ${fileId}`);
    return `    - serializedVersion: 2
      name: ${name}
      rect:
        serializedVersion: 2
        x: ${x}
        y: ${size.h - y - h}
        width: ${w}
        height: ${h}
      alignment: 9
      pivot: {x: ${originX / w}, y: ${(h - originY) / h}}
      border: {x: 0, y: 0, z: 0, w: 0}
      outline: []
      physicsShape: []
      tessellationDetail: 0
      bones: []
      spriteID: ${spriteId}
      internalID: ${fileId}
      vertices: []
      indices:
      edges: []
      weights: []
`;
  }).join("");
  writeFileSync(path, sheet.png);
  writeFileSync(metaPath, `${header}    sprites:\n${slices}    outline: []\n    physicsShape: []\n    bones: []\n    nameFileIdTable:\n${ids.join("\n")}\n`);
}
