// Optional design tool. The checked-in ICO is all the Windows build needs.
const fs = require('node:fs/promises');
const path = require('node:path');
const sharp = require('sharp');

async function build() {
  const at = file => path.join(__dirname, '..', file);
  const source = await fs.readFile(at('src/app.svg'));
  const sizes = [16, 20, 24, 32, 40, 48, 64, 128, 256];
  const images = await Promise.all(sizes.map(size => sharp(source)
    .resize(size).png({ compressionLevel: 9, palette: true, quality: size === 256 ? 95 : 85,
      effort: 10, dither: 0 }).toBuffer()));

  // ICONDIR, ICONDIRENTRY and one transparent PNG per Windows scale.
  const header = Buffer.alloc(6 + 16 * sizes.length);
  header.writeUInt16LE(1, 2);
  header.writeUInt16LE(sizes.length, 4);
  let offset = header.length;
  sizes.forEach((size, i) => {
    const entry = 6 + i * 16;
    header[entry] = header[entry + 1] = size === 256 ? 0 : size;
    header.writeUInt16LE(1, entry + 4);
    header.writeUInt16LE(32, entry + 6);
    header.writeUInt32LE(images[i].length, entry + 8);
    header.writeUInt32LE(offset, entry + 12);
    offset += images[i].length;
  });
  await fs.writeFile(at('src/app.ico'), Buffer.concat([header, ...images]));
  await sharp(source).png({ compressionLevel: 9, adaptiveFiltering: true }).toFile(at('docs/icon.png'));
  // macOS app icons have a transparent margin. The status item is a template
  // mask, so AppKit can choose a contrasting color on any menu bar.
  const mac = Buffer.from(source.toString().replace('viewBox="0 0 256 256"', 'viewBox="-24 -24 304 304"'));
  const menu = Buffer.from(source.toString().replace(/  <path fill="url\(#ink\)"[^\n]+\n/, '')
    .replace('viewBox="0 0 256 256"', 'viewBox="34 34 188 188"'));
  await sharp(mac, { density: 288 }).png({ compressionLevel: 9, palette: true, dither: 0 }).toFile(at('macos/AppIcon.png'));
  await sharp(menu).resize(36).png().toFile(at('macos/Menu.png'));
}

build().catch(error => { console.error(error); process.exitCode = 1; });
