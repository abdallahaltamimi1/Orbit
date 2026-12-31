// Run with ORBIT_PW pointing to Playwright, optionally ORBIT_BROWSER=chrome.
// No host, account, database, speech provider or inference service is used.
const { chromium } = require(process.env.ORBIT_PW || 'playwright');
const assert = require('node:assert/strict');
const path = require('node:path');
const fs = require('node:fs');
const web = path.resolve(__dirname, '../Orbit.Web');
const shared = path.join(web, 'wwwroot/shared');

function mockSpeech() {
  window.streams = [];
  window.urls = new Set();
  window.spoken = [];
  const createUrl = URL.createObjectURL.bind(URL);
  const revokeUrl = URL.revokeObjectURL.bind(URL);
  URL.createObjectURL = blob => { const url = createUrl(blob); urls.add(url); return url; };
  URL.revokeObjectURL = url => { urls.delete(url); revokeUrl(url); };
  Object.defineProperty(navigator, 'mediaDevices', { value: {
    async getUserMedia() {
      const track = { stop() { this.stopped = true; } };
      streams.push(track);
      if (window.deny) throw new DOMException('', 'NotAllowedError');
      if (window.delay) await new Promise(resolve => { window.release = resolve; });
      return { getTracks: () => [track] };
    }
  } });
  window.MediaRecorder = class {
    start() { this.state = 'recording'; }
    stop() {
      this.state = 'inactive';
      this.ondataavailable?.({ data: new Blob(['sample'], { type: 'audio/webm' }) });
      queueMicrotask(() => this.onstop?.());
    }
  };
  window.SpeechRecognition = class {
    start() { window.recognition = this; this.onstart(); }
    stop() { queueMicrotask(() => this.onend?.()); }
    abort() { this.aborted = true; }
  };
  window.SpeechSynthesisUtterance = class { constructor(text) { this.text = text; } };
  Object.defineProperty(window, 'speechSynthesis', { configurable: true, value: {
    getVoices: () => [{lang:'ar-JO'}, {lang:'en-US'}],
    speak(utterance) { spoken.push(utterance); utterance.onstart?.(); },
    cancel() { window.cancelled = true; },
    pause() { this.paused = true; },
    resume() { this.paused = false; }
  } });
}

async function check(browser, arabic, unsupported) {
  const page = await browser.newPage({ viewport: { width: arabic ? 320 : 1024, height: 740 },
    reducedMotion: arabic ? 'reduce' : 'no-preference' });
  page.setDefaultTimeout(3000);
  const errors = [], sends = [];
  page.on('pageerror', error => errors.push(error.message));
  const answer = arabic ? 'افتح صفحة الحصص' : 'Open the lessons page';
  const config = { greeting: 'ORBIT', suggestions: [], actions: [], maxChars: 100, ui: { Sources:'Sources' } };
  // Use the real Razor frame with static labels and the real chat submit handler.
  const razor = fs.readFileSync(path.join(web, 'Views/Shared/Components/AiChatbot/Default.cshtml'), 'utf8');
  const frame = razor.slice(razor.indexOf('<div id="orbit-chat"'), razor.indexOf('<script src='))
    .replace(/@\*[^]*?\*@/g, '').replace(/^\s*(?:@if.*|\{|\})\s*$/gm, '')
    .replace(/@Ui\("(\w+)"\)/g, '$1').replace('@Model.MaxMessageChars','100')
    .replace('@Html.Raw(config)',JSON.stringify(config)).replace('@Html.AntiForgeryToken()', '');
  await page.route('**/*', route => {
    const request = route.request();
    const url = new URL(request.url());
    if (url.pathname === '/shared/orbit-brand.css') return route.fulfill({path:path.join(shared,'orbit-brand.css')});
    if (url.pathname === '/') return route.fulfill({ contentType:'text/html', body:
      `<!doctype html><html lang="${arabic?'ar':'en'}" dir="${arabic?'rtl':'ltr'}" data-theme="${arabic?'dark':'light'}"><body>${frame}</body></html>` });
    if (url.pathname === '/ai/chat/messages') {
      sends.push(request.postDataJSON());
      return route.fulfill({ json: { conversationId:'demo', status:'Answered', text:answer+' [S1]', citations:[{marker:'S1', title:'Source', pages:[]}] } });
    }
    if (url.pathname.startsWith('/ai/chat/conversations/')) return route.fulfill({ status:404 });
    if (request.resourceType() !== 'image' && request.resourceType() !== 'font' && url.protocol !== 'blob:') errors.push(url.pathname);
    return route.abort();
  });
  await page.goto('http://localhost/');
  await page.evaluate(mockSpeech);
  if (unsupported) await page.evaluate(() => {
    window.SpeechRecognition = window.webkitSpeechRecognition = undefined;
    Object.defineProperty(window,'speechSynthesis',{ value:undefined });
  });
  for (const file of ['orbit-tokens.css','ai-chatbot.css','ai-chatbot-voice.css'])
    await page.addStyleTag({ path:path.join(shared,file) });
  for (const file of ['assistant-navigation.js','ai-chatbot-card.js','ai-chatbot-records.js','ai-chatbot.js','ai-chatbot-speech.js','ai-chatbot-voice.js'])
    await page.addScriptTag({ path:path.join(shared,file) });
  const click = id => page.locator('[data-voice="'+id+'"]').last().click();
  const input = page.locator('#oc-input');
  await page.click('#oc-launcher');
  await page.waitForFunction(() => !document.querySelector('#oc-input').readOnly);
  await input.fill('Draft');
  await click('mic');
  assert.equal(await page.evaluate(() => streams.length), 0);
  if (!unsupported) {
    await click('record');
    await page.waitForSelector('[data-voice="finish"]');
    assert.equal(await page.evaluate(() => recognition.lang), arabic?'ar-JO':'en-US');
    await page.evaluate(() => recognition.onresult({results:[[{transcript:'first draft'}]]}));
    await click('finish');
    await page.waitForSelector('.oc-voice audio');
    assert.equal(await page.evaluate(() => streams[0].stopped && urls.size === 1),true);
    assert.equal(await input.inputValue(),'Draft');
    const review = page.locator('.oc-voice textarea');
    assert.equal(await review.inputValue(),'first draft');
    await review.fill('X'.repeat(100));
    await click('insert');
    assert.equal(await input.inputValue(),'Draft');
    assert(await page.locator('.oc-v-note').textContent());
    await review.fill('edited');
    await click('insert');
    assert.equal(await input.inputValue(),'Draft edited');
    assert.equal(await page.evaluate(() => urls.size),0);
  } else {
    assert.equal(await page.locator('[data-voice="record"]').count(),0);
    await click('cancel');
  }
  assert.equal(sends.length,0);
  await page.click('#oc-send');
  await page.waitForSelector('.oc-msg.user');
  await page.waitForFunction(() => document.querySelector('#oc-stop').hidden);
  assert.equal(sends.length,1);
  assert.equal(sends[0].message,unsupported?'Draft':'Draft edited');
  assert.equal(await page.evaluate(() => spoken.length),0);
  await click('listen');
  if (!unsupported) {
    assert.deepEqual(await page.evaluate(() => [spoken.at(-1).text, spoken.at(-1).lang]), [answer,arabic?'ar-JO':'en-US']);
    await click('pause'); await click('resume'); await click('replay'); await click('stop');
    assert(await page.evaluate(() => cancelled && spoken.length >= 2));
    await click('mic'); await click('record'); await click('cancel');
    assert(await page.evaluate(() => recognition.aborted && streams.at(-1).stopped));
    await click('mic'); await click('record');
    await page.click('[data-oc="minimize"]');
    assert(await page.evaluate(() => recognition.aborted && streams.at(-1).stopped));
    await page.click('[data-oc="minimize"]');
    await page.evaluate(() => { window.delay = true; });
    await click('mic'); await click('record'); await click('cancel');
    await page.evaluate(() => { release(); window.delay = false; window.deny = true; });
    await page.waitForFunction(() => streams.at(-1).stopped);
    await click('mic'); await click('record');
    await page.waitForSelector('.oc-voice [role="alert"]');
    await click('cancel');
  }
  assert.equal(await page.evaluate(() => document.querySelector('.oc-row').scrollWidth <= document.querySelector('.oc-row').clientWidth + 1),true);
  assert.equal(sends.length,1);
  if (!unsupported) {
    // Same user, same text, fresh conversation. The complete body must match, including
    // any page context supplied by the existing composer. There is no voice-only field.
    await page.click('[data-oc="new"]');
    await input.fill('Draft edited');
    await page.click('#oc-send');
    await page.waitForFunction(() => document.querySelector('#oc-stop').hidden);
    assert.equal(sends.length,2);
    assert.deepEqual(sends[1], sends[0]);
  }
  assert.deepEqual(errors,[]);
  await page.close();
}
(async () => {
  const browser = await chromium.launch({ channel:process.env.ORBIT_BROWSER });
  try {
    await check(browser,false,false);
    await check(browser,true,false);
    await check(browser,false,true);
    console.log('PASS voice draft, preview, consent, send, assistant playback, cancellation, denial, fallback, RTL/LTR');
  } finally { await browser.close(); }
})().catch(error => { console.error(error); process.exitCode=1; });
