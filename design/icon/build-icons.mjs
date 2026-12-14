// Regenerates every icon file from design/icon/app-icon.svg, so the exe, the window, the installer
// and the website all show the same mark as the app's top bar.
//
//   node design/icon/build-icons.mjs
//
// Needs Node 18+ and Playwright with Chromium (npm i -g playwright && npx playwright install chromium).
// Chromium only rasterizes the SVG; the .ico and .bmp containers are written here by hand, so there's
// nothing else to install. Commit the outputs: the .NET build and CI don't run this script.
import { readFileSync, writeFileSync } from "node:fs";
import { dirname, join } from "node:path";
import { createRequire } from "node:module";
import { fileURLToPath } from "node:url";

// require() rather than import, so a globally installed Playwright is found too.
const { chromium } = createRequire(import.meta.url)("playwright");

const root = join(dirname(fileURLToPath(import.meta.url)), "..", "..");
const svg = readFileSync(join(root, "design/icon/app-icon.svg"), "utf8");
const out = (p) => join(root, p);

// The glyph alone (no rounded square), for the installer's tall welcome/finish image.
const glyph = svg.slice(svg.indexOf("<g "), svg.indexOf("</g>") + 4);
const gradient = svg.slice(svg.indexOf("<defs>"), svg.indexOf("</defs>") + 7);

// Windows asks the .ico for these sizes at 100–250 % scaling (taskbar, Alt+Tab, Explorer views).
const icoSizes = [16, 20, 24, 32, 40, 48, 64, 128, 256];
// Inno Setup's modern wizard: small image 55×55 at 100 %, and the scaled variants it can choose from.
const wizardSmallSizes = [55, 69, 83, 110, 138];
// Large welcome/finish image 164×314 at 100 % and 200 %.
const wizardLargeScales = [1, 2];

const browser = await chromium.launch();
const page = await browser.newPage();

/** Draws an SVG string onto a w×h canvas and returns its RGBA pixels and a PNG. */
async function render(svgText, w, h, background) {
  return page.evaluate(
    async ({ svgText, w, h, background }) => {
      const img = new Image();
      img.src = "data:image/svg+xml;base64," + btoa(svgText);
      await img.decode();
      const c = document.createElement("canvas");
      c.width = w;
      c.height = h;
      const ctx = c.getContext("2d");
      if (background) {
        ctx.fillStyle = background;
        ctx.fillRect(0, 0, w, h);
      }
      ctx.drawImage(img, 0, 0, w, h);
      const rgba = Array.from(ctx.getImageData(0, 0, w, h).data);
      const png = c.toDataURL("image/png").split(",")[1];
      return { rgba, png };
    },
    { svgText, w, h, background },
  );
}

/** A 32-bit BGRA DIB (bottom-up) as stored inside an .ico entry: header, pixels, AND mask. */
function icoDib(size, rgba) {
  const header = Buffer.alloc(40);
  header.writeUInt32LE(40, 0);
  header.writeInt32LE(size, 4);
  header.writeInt32LE(size * 2, 8); // .ico DIBs count the AND mask in the height
  header.writeUInt16LE(1, 12);
  header.writeUInt16LE(32, 14);
  const pixels = Buffer.alloc(size * size * 4);
  for (let y = 0; y < size; y++) {
    for (let x = 0; x < size; x++) {
      const s = ((size - 1 - y) * size + x) * 4;
      const d = (y * size + x) * 4;
      pixels[d] = rgba[s + 2];
      pixels[d + 1] = rgba[s + 1];
      pixels[d + 2] = rgba[s];
      pixels[d + 3] = rgba[s + 3];
    }
  }
  const maskRow = Math.ceil(size / 32) * 4;
  const mask = Buffer.alloc(maskRow * size); // all zero: the alpha channel decides transparency
  return Buffer.concat([header, pixels, mask]);
}

/** An .ico with DIB entries up to 128 px and a PNG-compressed 256 px entry (the usual layout). */
function ico(entries) {
  const dir = Buffer.alloc(6 + entries.length * 16);
  dir.writeUInt16LE(1, 2);
  dir.writeUInt16LE(entries.length, 4);
  let offset = dir.length;
  const blobs = entries.map(({ size, data }, i) => {
    const e = 6 + i * 16;
    dir.writeUInt8(size >= 256 ? 0 : size, e);
    dir.writeUInt8(size >= 256 ? 0 : size, e + 1);
    dir.writeUInt16LE(1, e + 4);
    dir.writeUInt16LE(32, e + 6);
    dir.writeUInt32LE(data.length, e + 8);
    dir.writeUInt32LE(offset, e + 12);
    offset += data.length;
    return data;
  });
  return Buffer.concat([dir, ...blobs]);
}

async function writeIco(path, sizes) {
  const entries = [];
  for (const size of sizes) {
    const { rgba, png } = await render(svg, size, size);
    entries.push({ size, data: size >= 256 ? Buffer.from(png, "base64") : icoDib(size, rgba) });
  }
  writeFileSync(out(path), ico(entries));
}

/** A 24-bit BMP (Inno Setup's wizard images don't need transparency; the wizard is white). */
function bmp24(w, h, rgba) {
  const row = Math.ceil((w * 3) / 4) * 4;
  const buf = Buffer.alloc(54 + row * h);
  buf.write("BM", 0, "ascii");
  buf.writeUInt32LE(buf.length, 2);
  buf.writeUInt32LE(54, 10);
  buf.writeUInt32LE(40, 14);
  buf.writeInt32LE(w, 18);
  buf.writeInt32LE(h, 22);
  buf.writeUInt16LE(1, 26);
  buf.writeUInt16LE(24, 28);
  buf.writeUInt32LE(row * h, 34);
  for (let y = 0; y < h; y++) {
    for (let x = 0; x < w; x++) {
      const s = ((h - 1 - y) * w + x) * 4;
      const d = 54 + y * row + x * 3;
      buf[d] = rgba[s + 2];
      buf[d + 1] = rgba[s + 1];
      buf[d + 2] = rgba[s];
    }
  }
  return buf;
}

// App: exe resource (ApplicationIcon), window and taskbar (MainWindow Icon=).
await writeIco("src/SimsModManager.App/Assets/ccorganizer.ico", icoSizes);

// Website: SVG for modern browsers, .ico for the rest, and the iOS home-screen icon.
writeFileSync(out("site/favicon.svg"), svg.replace(/\s*<!--[\s\S]*?-->/, ""));
await writeIco("site/favicon.ico", [16, 32, 48]);
// iOS rounds the corners itself and turns transparency black, so the touch icon is a full square.
const square = svg.replace(/rx="10"/, 'rx="0"');
writeFileSync(out("site/apple-touch-icon.png"), Buffer.from((await render(square, 180, 180)).png, "base64"));

// Installer: small image in the wizard's top-right corner.
for (const size of wizardSmallSizes) {
  const { rgba } = await render(svg, size, size, "#FFFFFF");
  writeFileSync(out(`installer/images/wizard-small-${size}.bmp`), bmp24(size, size, rgba));
}

// Installer: tall image on the welcome and finish pages: the brand gradient with the glyph in the middle.
for (const scale of wizardLargeScales) {
  const w = 164 * scale;
  const h = 314 * scale;
  const tall =
    `<svg xmlns="http://www.w3.org/2000/svg" viewBox="0 0 164 314" width="164" height="314">${gradient}` +
    `<rect width="164" height="314" fill="url(#brand)"/>` +
    `<g transform="translate(28.67 103.67) scale(3.333)">${glyph}</g></svg>`;
  const { rgba } = await render(tall, w, h);
  writeFileSync(out(`installer/images/wizard-large-${w}.bmp`), bmp24(w, h, rgba));
}

await browser.close();
console.log("Icons written.");
