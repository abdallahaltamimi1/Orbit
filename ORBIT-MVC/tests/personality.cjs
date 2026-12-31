// node tests/personality.cjs — no browser, microphone, host, account or network.
const assert = require("node:assert/strict");
const fs = require("node:fs");
const vm = require("node:vm");
const path = require("node:path");
const shared = path.join(__dirname, "../Orbit.Web/wwwroot/shared");
const create = require(path.join(shared, "orbit-personality.js"));
const read = name => fs.readFileSync(path.join(shared, name + ".js"), "utf8");
// A returning browser may still have the old, culture-only script cached.
const view = name => fs.readFileSync(path.join(shared, "../../Views", name + ".cshtml"), "utf8");
for (const name of ["Shared/_OrbitLayout","Account/_AccountLayout","Shared/_PublicLayout","StudentQuest/Index","QuestPreview/Index"]) {
  const html = view(name);
  assert.ok(html.includes("_PersonalityAssets.cshtml"), name + " needs versioned personality assets");
  if (html.includes("culture-sync.js")) {
    assert.match(html, /culture-sync\.js" asp-append-version="true"/);
    assert.ok(html.indexOf("_PersonalityAssets") < html.indexOf("culture-sync.js"));
  }
}
const assets = view("Shared/_PersonalityAssets");
for (const file of ["orbit-personality.css","orbit-personality.js","orbit-personality-ui.js"])
  assert.ok(assets.includes(file + '" asp-append-version="true"'));
assert.ok(assets.indexOf("orbit-personality.js") < assets.indexOf("orbit-personality-ui.js"));
assert.equal(create("ar").style, "jo");
assert.equal(create("ar-JO",{getItem:()=> "ar"}).style, "ar");
const values = new Map();
const store = { getItem:key=>values.get(key), setItem:(key,value)=>values.set(key,value) };
const events = "greeting welcome ack processing success correct achievement complete incorrect silent unclear retry empty farewell".split(" ");
for (const style of ["jo","ar","en"]) {
  const service = create("ar");
  service.setStyle(style);
  for (const event of events) {
    const first = service.phrase(event);
    assert.ok(first);
    assert.equal(/[ء-ي]/.test(first), style !== "en");
    assert.notEqual(first,service.phrase(event));
    assert.equal(first,service.phrase(event));
  }
  assert.equal(service.phrase("security"),"");
}
assert.equal(create("en-US").style,"en");
const service = create("ar-JO",store,store);
assert.equal(service.style,"jo");
assert.equal(service.phrase("correct"),"والله كفو!");
assert.notEqual(create("ar",store,store).phrase("correct"),"والله كفو!");
assert.doesNotMatch(service.phrase("silent"),/زلمة/);
service.setMasculine(true);
assert.equal(create("ar",store).phrase("silent"),"يا زلمة مش سامعك، عيدها");
service.setStyle("ar");
assert.equal(create("en",store).style,"ar");
service.setStyle("invalid");
assert.equal(service.style,"ar");
assert.equal(create("ar",{getItem(){throw Error();}}).style,"jo");

// Feed explicit UI states to the same observer that handles dynamically rendered content.
function fixture(route) {
  const personality = create("ar");
  let observe;
  const document = { body:{}, querySelector:()=>null,querySelectorAll:()=>[],
    createElement:()=>({dataset:{}}) };
  vm.runInNewContext(read("orbit-personality-ui"),{
    window:{OrbitPersonality:personality},document,location:{pathname:route},
    MutationObserver:class {constructor(fn){observe=fn;} observe(){}}
  });
  return (selector, verdict) => {
    let event;
    const node = { nodeType:1, dataset:{}, classList:{contains:()=>false,add(){}},
      matches:list=>list.split(",").includes(selector),querySelector:()=>null,
      closest:()=>({classList:{contains:name=>name===verdict}}),
      prepend:line=>{event=line.dataset.event;} };
    observe([{addedNodes:[node]}]);
    return event || node.dataset.event;
  };
}
const check = fixture("/student/lesson");
for(const [selector,event] of [[".sl-feedback.is-right","correct"],[".sl-feedback.is-wrong","incorrect"],
  [".sl-end","complete"],[".learn-streak","achievement"],[".o-toast.success .o-toast-text","success"],
  [".sl-feedback.is-partly",undefined],[".o-toast.danger .o-toast-text",undefined]]) assert.equal(check(selector),event);
assert.equal(check(".q-verdict > b","is-right"),"correct");
assert.equal(check(".q-verdict > b","is-wrong"),"incorrect");
assert.equal(check(".q-verdict > b","pending"),undefined);
assert.equal(fixture("/reports")(".o-toast.success .o-toast-text"),undefined);
let spoken;
const window = {speechSynthesis:{getVoices:()=>[{lang:"ar-JO"}],speak:u=>{spoken=u;}}};
vm.runInNewContext(read("ai-chatbot-speech"),{window, SpeechSynthesisUtterance:class { constructor(text){this.text=text;} },setTimeout:()=>0});
const text = create("ar").phrase("welcome");
window.OrbitChatSpeech.speak(text,"ar-JO",()=>{});
assert.equal(spoken.text,text);
assert.equal(spoken.lang,"ar-JO");
for(const asset of ["orbit-personality","orbit-personality-ui"]) assert.doesNotMatch(read(asset),/fetch\(|XMLHttpRequest|Math.random|\.submit\(/);
console.log("PASS 14 events x 3 styles, preference reload, rotation, scoped outcomes, games, tutor and mocked speech");
