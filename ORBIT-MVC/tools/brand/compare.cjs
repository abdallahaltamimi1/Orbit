// node tools/brand/compare.cjs : draws the vector over approved-reference.webp and prints how much differs.
// The pictures (diff.png, side.png, vec.png) are written to the temporary folder.
const { chromium } = require(process.env.PLAYWRIGHT || 'playwright');
const fs = require('fs'), path = require('path'), os = require('os'), { execFileSync } = require('child_process');
const work = fs.mkdtempSync(path.join(os.tmpdir(), 'orbit-brand-'));
execFileSync(process.execPath, [path.join(__dirname, 'make-svg.cjs'), work, work]);
(async () => {
  const ref = 'data:image/webp;base64,' + fs.readFileSync(path.join(__dirname, 'approved-reference.webp')).toString('base64');
  const vec = 'data:image/svg+xml;base64,' + fs.readFileSync(path.join(work, 'compare.svg')).toString('base64');
  const b = await chromium.launch({ channel: 'msedge', headless: true }); const p = await b.newPage();
  const r = await p.evaluate(async ({ ref, vec }) => {
    const load = async (s) => { const i = new Image(); i.src = s; await i.decode(); return i; };
    const [a, v] = [await load(ref), await load(vec)];
    const pix = (img) => { const c = document.createElement('canvas'); c.width = 2000; c.height = 666; const g = c.getContext('2d', { willReadFrequently: true }); g.fillStyle = '#fff'; g.fillRect(0, 0, 2000, 666); g.drawImage(img, 0, 0, 2000, 666); return [c, g.getImageData(0, 0, 2000, 666)]; };
    const [ac, ad] = pix(a), [vc, vd] = pix(v);
    const dc = document.createElement('canvas'); dc.width = 2000; dc.height = 666; const dg = dc.getContext('2d'); const d = dg.createImageData(2000, 666);
    let ink = 0, shape = 0, colour = 0;
    for (let i = 0; i < ad.data.length; i += 4) {
      const A = [ad.data[i], ad.data[i + 1], ad.data[i + 2]], V = [vd.data[i], vd.data[i + 1], vd.data[i + 2]];
      const inA = A[0] + A[1] + A[2] < 690, inV = V[0] + V[1] + V[2] < 690;
      const diff = Math.max(...A.map((x, k) => Math.abs(x - V[k])));
      if (inA || inV) ink++; if (inA !== inV) shape++; if (inA && inV && diff > 40) colour++;
      const red = inA && !inV, blue = inV && !inA;
      const out = red ? [230, 0, 0] : blue ? [0, 60, 255] : inA && diff > 40 ? [255, 150, 0] : [255 - (255 - A[0]) * .25, 255 - (255 - A[1]) * .25, 255 - (255 - A[2]) * .25];
      d.data.set([...out, 255], i);
    }
    dg.putImageData(d, 0, 0);
    const side = document.createElement('canvas'); side.width = 2000; side.height = 1332; const sg = side.getContext('2d'); sg.drawImage(ac, 0, 0); sg.drawImage(vc, 0, 666);
    return { diff: dc.toDataURL(), side: side.toDataURL(), vec: vc.toDataURL(), shape: (shape / ink * 100).toFixed(2), colour: (colour / ink * 100).toFixed(2) };
  }, { ref, vec });
  for (const k of ['diff', 'side', 'vec']) fs.writeFileSync(path.join(work, k + '.png'), Buffer.from(r[k].split(',')[1], 'base64'));
  console.log('outline differs on', r.shape + '% of the logo area; colour differs noticeably on', r.colour + '%', '| pictures:', work); await b.close();
})();
