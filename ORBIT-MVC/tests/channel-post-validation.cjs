// Regression: a lesson or post may be published without a video, while selected video metadata remains required.
const assert = require('node:assert/strict');
const fs = require('node:fs');
const vm = require('node:vm');
const path = require('node:path');

const listeners = [];
const tab = { dataset: { cfFilter: 'all' }, addEventListener() {}, matches() { return true; }, setAttribute() {} };
const page = {
  dataset: { channelId: 'test', msgRequired: 'Required' },
  querySelectorAll(selector) { return selector === '[data-cf-filter]' ? [tab] : []; },
  querySelector() { return null; },
  addEventListener() {}
};
const document = {
  querySelector(selector) { return selector === '[data-cf-page]' ? page : null; },
  querySelectorAll() { return []; },
  addEventListener(type, callback, capture) { listeners.push({ type, callback, capture }); }
};
class Form {
  constructor(fields) { this.fields = fields; }
  hasAttribute(name) { return name === 'data-cf-validate'; }
  querySelectorAll() { return this.fields; }
}
const code = fs.readFileSync(path.join(__dirname, '../Orbit.Web/wwwroot/shared/channel-feed.js'), 'utf8');
vm.runInNewContext(code, {
  document, HTMLFormElement: Form, location: { href: 'https://orbit.test/channel', search: '', hash: '' },
  history: { state: null, replaceState() {} }, sessionStorage: { getItem() { return null; } },
  addEventListener() {}, URL, URLSearchParams, window: {}
});
const validate = listeners.find(listener => listener.type === 'submit' && listener.capture === true).callback;
function field(value, disabled) {
  const error = { textContent: '', hidden: true };
  return { value, disabled, error, focused: false,
    parentElement: { querySelector() { return error; } },
    setAttribute() {}, focus() { this.focused = true; } };
}
function submit(fields) {
  const event = { target: new Form(fields), prevented: false, stopped: false,
    preventDefault() { this.prevented = true; }, stopImmediatePropagation() { this.stopped = true; } };
  validate(event);
  return event;
}
const title = field('Lesson', false);
const videoSubject = field('', true);
const videoGrade = field('', true);
assert.equal(submit([title, videoSubject, videoGrade]).prevented, false);
assert.equal(videoSubject.error.hidden, true);
videoSubject.disabled = false;
assert.equal(submit([title, videoSubject, videoGrade]).prevented, true);
assert.equal(videoSubject.focused, true);
assert.equal(videoSubject.error.hidden, false);
title.value = '';
videoSubject.disabled = true;
assert.equal(submit([title, videoSubject, videoGrade]).prevented, true);
assert.equal(title.focused, true);
console.log('Channel post optional video validation passed.');
