// Vector build of the approved ORBIT logo, measured from the reference (2000x666 coordinate space).
// node tools/brand/make-svg.cjs [outDir] [compareDir] : writes the light, dark, symbol-only, small and favicon SVG files
// (default: Orbit.Web/wwwroot/brand). This file is the source of the logo: never edit the SVG files by hand.
const fs = require('fs'), path = require('path');
const out = process.argv[2] || path.join(__dirname, '..', '..', 'Orbit.Web', 'wwwroot', 'brand');
fs.mkdirSync(out, { recursive: true });

const WORD = [
  // O (with its counter)
  'M825 223H906C977 223 1011.5 281 1011.5 355C1011.5 433 977 487 905 487H824C752 487 717.5 432 717.5 357C717.5 281 753 223 825 223Z' +
  'M842 279C805 279 784 312 784 354C784 398 806 430 843 430H887C923 430 944 398 944 354C944 312 925 279 888 279Z',
  // R
  'M1033.5 225H1192C1243 225 1278.5 260 1278.5 308C1278.5 353 1249 383 1215 390.5L1292.5 487H1214.5L1113 361V337.5H1180C1199 337.5 1213.5 325 1213.5 308.5C1213.5 292 1199 279.5 1180 279.5H1095V487H1033.5Z',
  // B (with both counters)
  'M1304.5 225H1472C1515 225 1545 257 1545 297C1545 321 1532 340 1511.5 350C1537 360 1554 385 1554 415C1554 456 1521 487 1476 487H1315L1304.5 472Z' +
  'M1366 279.5V327.5H1452.5C1469 327.5 1481.5 317 1481.5 303.5C1481.5 290 1469 279.5 1452.5 279.5Z' +
  'M1366 380V431H1460C1477 431 1489 420 1489 405.5C1489 391 1477 380 1460 380Z',
  // I stem
  'M1579 291.5L1645.5 245V487H1579Z',
  // T
  'M1667.5 225H1904.5V284.5H1814V487H1750V284.5H1667.5Z',
];
const I_ACCENT = 'M1579 226.5L1610 196H1653.5L1652 219L1579 272.5Z';

// The symbol. Order matters: back orbit, ring, highlights, front orbit, sphere.
const BACK = 'M585 144C607 133.5 628 134.3 650 134.6C695 136.5 721 158 721.2 190C721 233 693 267 650 303L640 267C662 244 678 218 678 196C678 158 645 142 585 144Z';
const UPPER = 'M161.5 463C141 429 130 389 130 346C130 210 252 91.5 390.5 91.5C478 91.5 552 132 598 193L576 215L495 232.5C466 206 431 192 392 192C310 192 244 261 244 345C244 382 253 408 269.5 433.5C232 450 198 460 161.5 463Z';
const UPPER_DARK = 'M262.7 270.7C298 204 380 128.5 470 128.5C512 128.5 543 141 570 163L598 193L576 215L495 232.5C466 206 431 192 392 192C336 192 288 224 262.7 270.7Z';
const UPPER_EDGE = 'M258 281C295 208 380 121.5 474 121.5C516 122 548 134 572 154L566 160C538 140 509 129.5 470 128.5C380 128.5 302 201 258 281Z';
const LOWER = 'M640 267C649 292 651 318 651 343C651 482 529 603 390.5 603C320 603 256 575 211 531C250 518 290 501 320 482C340 493 365 499.5 390 499.5C472 499.5 539 431 539 351C575 328 612 298 640 267Z';
const LOWER_DARK = 'M211 531C250 518 290 501 320 482C340 493 365 499.5 390 499.5C455 499.5 511 456 531 397C509 474 438 570 330 571C280 571 242 556 211 531Z';
const LOWER_EDGE = 'M531 397C519 478 444 578.5 342 579C300 579 262 566 232 548C262 563 295 571 330 571C438 570 509 474 531 397Z';
const FRONT = 'M523 293C455 342 375 397 300 434.5C245 461 195 477 160 477C128 476.5 108 463 108 442C108 428 112 413 119.5 398C98 425 80 457 80 485C80 513 102 529.5 135 529C185 528.5 250 505 300 480C380 438 460 372 537 300Z';
const SPHERE = { cx: 556.5, cy: 241, r: 61.3 };

const stops = (list) => list.map(([o, c, a]) => `<stop offset="${o}" stop-color="${c}"${a === undefined ? '' : ` stop-opacity="${a}"`}/>`).join('');
const linear = (id, x1, y1, x2, y2, list) => `<linearGradient id="${id}" gradientUnits="userSpaceOnUse" x1="${x1}" y1="${y1}" x2="${x2}" y2="${y2}">${stops(list)}</linearGradient>`;

// dark: the same artwork; only the two darkest ring tones are lifted so the ring stays visible on a night background.
function symbol(dark, small) {
  const deep = dark ? '#0B5568' : '#012C3B', deep2 = dark ? '#094A5C' : '#012C3B', shade = dark ? '#06404F' : '#002D3B';
  const defs = [
    linear('ob-upper', 190, 420, 560, 110, [[0, deep], [0.3, deep], [0.55, dark ? '#0A6078' : '#035371'], [0.72, '#036A81'], [1, '#079AA2']]),
    linear('ob-lower', 560, 310, 390, 603, [[0, dark ? '#0A4C5F' : '#012C3B'], [0.32, dark ? '#066078' : '#01465F'], [0.62, '#017286'], [1, '#02C2C0']]),
    linear('ob-back', 600, 140, 690, 290, [[0, '#2596A3'], [0.35, '#037483'], [1, '#027A8C']]),
    linear('ob-front', 110, 500, 530, 295, [[0, '#01DDD5'], [0.42, '#01E4DA'], [0.7, '#02BFC1'], [1, '#04929F']]),
    linear('ob-edge', 260, 290, 570, 150, [[0, '#04657A', 0.2], [0.45, '#046B80'], [1, '#05A0A6']]),
    linear('ob-edge2', 250, 560, 530, 400, [[0, '#05A9AE', 0.5], [0.45, '#06E0D8'], [1, '#04A8AD', 0.7]]),
    `<radialGradient id="ob-glow" gradientUnits="userSpaceOnUse" cx="556" cy="232" r="118">${stops([[0, '#07D8D2'], [0.55, '#05AEAA', 0.85], [1, '#05AEAA', 0]])}</radialGradient>`,
    `<radialGradient id="ob-ball" gradientUnits="userSpaceOnUse" cx="556.5" cy="241" r="61.3" fx="536" fy="214">${stops([[0, '#E8FDFE'], [0.2, '#A4F9F6'], [0.45, '#12F0EA'], [0.68, '#02DAD3'], [1, '#02B1B5']])}</radialGradient>`,
    `<clipPath id="ob-clip"><path d="${UPPER}"/></clipPath>`,
  ].join('');
  const art = [
    `<path fill="url(#ob-back)" d="${BACK}"/>`,
    `<path fill="url(#ob-upper)" d="${UPPER}"/>`,
    `<path fill="${shade}" d="${UPPER_DARK}"/>`,
    `<path fill="url(#ob-edge)" d="${UPPER_EDGE}"/>`,
    `<circle cx="556" cy="232" r="118" fill="url(#ob-glow)" clip-path="url(#ob-clip)"/>`,
    `<path fill="url(#ob-lower)" d="${LOWER}"/>`,
    `<path fill="${deep2}" d="${LOWER_DARK}"/>`,
    `<path fill="url(#ob-edge2)" d="${LOWER_EDGE}"/>`,
    `<path fill="url(#ob-front)" d="${FRONT}"/>`,
    `<circle cx="${SPHERE.cx}" cy="${SPHERE.cy}" r="${SPHERE.r}" fill="url(#ob-ball)"/>`,
  ].join('');
  return { defs, art: small ? art.replace(/<path fill="url\(#ob-edge2?\)"[^>]*\/>/g, '').replace(/<circle[^>]*ob-glow[^>]*\/>/, '') : art };
}

function svg(viewBox, label, { defs, art }, extra = '') {
  const [, , w, h] = viewBox.split(' ').map(Number);
  return `<svg xmlns="http://www.w3.org/2000/svg" viewBox="${viewBox}" width="${w}" height="${h}" role="img" aria-label="${label}"><defs>${defs}</defs>${art}${extra}</svg>\n`;
}
const word = (ink) => WORD.map((d) => `<path fill="${ink}" fill-rule="evenodd" d="${d}"/>`).join('') + `<path fill="#03D9D1" d="${I_ACCENT}"/>`;

const FULL = '76 88 1832 519';          // symbol and wordmark, 3px of air
const MARK = '77 89 647 517';           // symbol only
fs.writeFileSync(path.join(out, 'orbit-logo.svg'), svg(FULL, 'ORBIT', symbol(false), word('#012A38')));
fs.writeFileSync(path.join(out, 'orbit-logo-dark.svg'), svg(FULL, 'ORBIT', symbol(true), word('#F4FCFD')));
fs.writeFileSync(path.join(out, 'orbit-symbol.svg'), svg(MARK, 'ORBIT', symbol(false)));
fs.writeFileSync(path.join(out, 'orbit-symbol-dark.svg'), svg(MARK, 'ORBIT', symbol(true)));
const light = symbol(false, true), night = symbol(true, true);
const swap = (part, prefix) => part.replaceAll('ob-', prefix);
fs.writeFileSync(path.join(out, 'favicon.svg'), `<svg xmlns="http://www.w3.org/2000/svg" viewBox="${MARK}"><style>.n{display:none}@media (prefers-color-scheme:dark){.d{display:none}.n{display:inline}}</style><defs>${light.defs}${swap(night.defs, 'on-')}</defs><g class="d">${light.art}</g><g class="n">${swap(night.art, 'on-')}</g></svg>\n`);
fs.writeFileSync(path.join(out, 'orbit-symbol-small.svg'), svg(MARK, 'ORBIT', light));
// Compare file: same frame as the reference picture.
if (process.argv[3]) fs.writeFileSync(path.join(process.argv[3], 'compare.svg'), svg('0 0 2000 666', 'ORBIT', symbol(false), word('#012A38')));
console.log('written to', out);
