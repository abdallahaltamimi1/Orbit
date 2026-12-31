// node export.cjs [brandFolder] : PNG sizes, the Apple touch icon and favicon.ico from the SVG files. No new dependency
// beyond Playwright (set PLAYWRIGHT to its folder when it is not installed beside this script).
const { chromium } = require(process.env.PLAYWRIGHT || 'playwright');
const fs = require('fs'), path = require('path');
const brand = process.argv[2] || path.join(__dirname, '..', '..', 'Orbit.Web', 'wwwroot', 'brand');
const png = path.join(brand, 'png');
fs.mkdirSync(png, { recursive: true });
const uri = (name) => 'data:image/svg+xml;base64,' + fs.readFileSync(path.join(brand, name)).toString('base64');
(async () => {
  const browser = await chromium.launch({ channel: 'msedge', headless: true }); const page = await browser.newPage();
  const draw = async (name, width, height, pad = 0, paper = null) => Buffer.from((await page.evaluate(async ({ src, width, height, pad, paper }) => {
    const img = new Image(); img.src = src; await img.decode();
    const c = document.createElement('canvas'); c.width = width; c.height = height; const g = c.getContext('2d');
    if (paper) { g.fillStyle = paper; g.fillRect(0, 0, width, height); }
    const k = Math.min((width - pad * 2) / img.width, (height - pad * 2) / img.height), w = img.width * k, h = img.height * k;
    g.imageSmoothingQuality = 'high'; g.drawImage(img, (width - w) / 2, (height - h) / 2, w, h);
    return c.toDataURL('image/png').split(',')[1];
  }, { src: uri(name), width, height, pad, paper })), 'base64');
  const save = (file, data) => fs.writeFileSync(path.join(png, file), data);
  for (const width of [1832, 916, 458, 229]) {
    save(`orbit-logo-${width}.png`, await draw('orbit-logo.svg', width, Math.round(width * 519 / 1832)));
    save(`orbit-logo-dark-${width}.png`, await draw('orbit-logo-dark.svg', width, Math.round(width * 519 / 1832)));
  }
  for (const size of [512, 192, 96, 64]) save(`orbit-symbol-${size}.png`, await draw('orbit-symbol.svg', size, size));
  for (const size of [48, 32, 16]) save(`orbit-symbol-${size}.png`, await draw('orbit-symbol-small.svg', size, size));
  save('apple-touch-icon.png', await draw('orbit-symbol.svg', 180, 180, 18, '#FFFFFF'));
  // favicon.ico holding the 16, 32 and 48 pixel PNGs.
  const images = [16, 32, 48].map((size) => ({ size, data: fs.readFileSync(path.join(png, `orbit-symbol-${size}.png`)) }));
  const header = Buffer.alloc(6 + 16 * images.length); header.writeUInt16LE(1, 2); header.writeUInt16LE(images.length, 4);
  let offset = header.length;
  images.forEach(({ size, data }, i) => { const at = 6 + 16 * i; header[at] = size; header[at + 1] = size; header.writeUInt16LE(1, at + 4); header.writeUInt16LE(32, at + 6); header.writeUInt32LE(data.length, at + 8); header.writeUInt32LE(offset, at + 12); offset += data.length; });
  const ico = Buffer.concat([header, ...images.map((i) => i.data)]);
  fs.writeFileSync(path.join(brand, 'favicon.ico'), ico);
  fs.writeFileSync(path.join(brand, '..', 'favicon.ico'), ico);   // browsers ask for /favicon.ico
  await browser.close(); console.log('PNG files and favicon.ico written to', brand);
})();
