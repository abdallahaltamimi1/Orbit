// Renders the approved A4 commercial into the two web versions used by the homepage.
// The approved prototype (C:\Projects\ORBIT-Hero-Concepts, "node serve.js" on port 5630) is only read, never changed.
// Usage: HERO_NODE_MODULES=<folder with playwright> node export-web.cjs      (ffmpeg must be on PATH)
const path = require('path'), fs = require('fs');
const { spawn } = require('child_process');
const { chromium } = require(path.join(process.env.HERO_NODE_MODULES || '', 'playwright'));
const out = process.env.HERO_OUT || path.join(__dirname, '../../Orbit.Web/wwwroot/public-site/film');

const variants = [
  // Large screens: the film as approved, without the corner logo (the navbar shows it) and without the captions, which the
  // page writes as real text in one place. The closing brand frames stay.
  { name: 'wide', scale: 4 / 3, crf: '24', css: '.mark,#line{display:none}' },
  // Phones: burned-in text would be unreadably small, so the captions are left out (the page writes them as real text)
  // and the closing brand text is drawn larger.
  { name: 'small', scale: 2 / 3, crf: '26', css: '.mark,#line{display:none}.brand img{width:720px}.brand h2{font-size:58px}.brand p{font-size:40px}.brand{gap:44px}' },
];

// The prototype blends one screen capture into the next, and one scene into the next, which shows two laptop interfaces on top
// of each other. For the website a screen changes at once, and a scene fades out fully before the next one fades in. Both
// are changed only in the rendered copy; the timing and the footage stay as approved.
const scenes = '.scene{transition:opacity .25s ease,visibility 0s .25s!important}.scene.on{transition:opacity .25s ease .25s,visibility 0s .25s!important}';
const instantScreens = async (route) => {
  const response = await route.fetch();
  const source = await response.text();
  const blend = 'alpha: i ? ease((t - at) / .35) : 1';
  if (!source.includes(blend)) throw new Error('The prototype changed: update the screen blend in export-web.cjs.');
  await route.fulfill({ response, body: source.replace(blend, 'alpha: i ? Number(t >= at) : 1') });
};

(async () => {
  fs.mkdirSync(out, { recursive: true });
  const browser = await chromium.launch({ channel: 'msedge', args: ['--use-angle=d3d11', '--ignore-gpu-blocklist'] });
  for (const lang of ['ar', 'en']) for (const v of variants) {
    if (process.env.HERO_ONLY && !`orbit-${lang}-${v.name}`.includes(process.env.HERO_ONLY)) continue;
    const page = await browser.newPage({ viewport: { width: 1440, height: 810 }, deviceScaleFactor: v.scale });
    const errors = [];
    page.on('pageerror', (e) => errors.push(e.message));
    await page.route('**/a4/app.js*', instantScreens);
    await page.goto(`http://localhost:5630/a4/?lang=${lang}&export=1`);
    await page.addStyleTag({ content: scenes + v.css });
    await page.waitForFunction(() => window.a4?.ready, null, { timeout: 60000 });
    const fps = 24, frames = Math.round((await page.evaluate(() => window.a4.total)) * fps);
    const file = path.join(out, `orbit-${lang}-${v.name}.mp4`);
    const ffmpeg = spawn('ffmpeg', ['-v', 'error', '-y', '-f', 'image2pipe', '-framerate', String(fps), '-c:v', 'mjpeg', '-i', '-',
      '-vf', 'scale=out_color_matrix=bt709:out_range=tv,format=yuv420p', '-c:v', 'libx264', '-preset', 'veryslow', '-crf', v.crf,
      '-profile:v', 'high', '-g', '48', '-colorspace', 'bt709', '-color_primaries', 'bt709', '-color_trc', 'bt709',
      '-movflags', '+faststart', '-an', file], { stdio: ['pipe', 'inherit', 'inherit'] });
    let last;
    for (let f = 0; f < frames; f++) {
      await page.evaluate((t) => window.a4.frame(t), f / fps);
      last = await page.screenshot({ type: 'jpeg', quality: 97 });
      if (!ffmpeg.stdin.write(last)) await new Promise((r) => ffmpeg.stdin.once('drain', r));
    }
    ffmpeg.stdin.end();
    await new Promise((done, fail) => ffmpeg.on('close', (code) => (code ? fail(new Error('ffmpeg ' + code)) : done())));
    // Posters are cut from the finished film: the opening scene while it loads, and the closing brand frame for visitors
    // who asked for less motion or less data.
    for (const [at, name] of [[0.6, 'start'], [frames / fps - 0.1, 'end']]) {
      const cut = spawn('ffmpeg', ['-v', 'error', '-y', '-ss', String(at), '-i', file, '-frames:v', '1', '-c:v', 'libwebp', '-quality', '78',
        path.join(out, name + '-' + lang + '-' + v.name + '.webp')], { stdio: 'inherit' });
      await new Promise((done) => cut.on('close', done));
    }
    console.log(path.basename(file), frames, 'frames,', (fs.statSync(file).size / 1e6).toFixed(2), 'MB, errors:', errors.length ? errors.slice(0, 3) : 'none');
    await page.close();
  }
  await browser.close();
})();
