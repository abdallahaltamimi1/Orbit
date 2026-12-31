/** The tutor beside the bench. The server reads the experiment itself; the page only sends what the student asks. The conversation is not stored. */
import { el, icon, send } from "./dom.js";

export class Tutor {
  constructor({ experiment, saved, texts: t, icons, store, prepare }) {
    Object.assign(this, { experiment, saved, t, icons, store, prepare }); this.turns = []; this.steps = { Hint: 0, Question: 0 };
    this.log = el("div", { class: "pl-talk", role: "log", "aria-live": "polite" });
    const ask = (mode) => el("button", { type: "button", class: "o-chip", "data-ask": mode, text: t(`Ask.${mode}`), onclick: () => this.ask(mode) });
    // Without a saved experiment there is no tutor, only the guidance that was written for the experiment.
    this.quick = el("div", { class: "pl-quick" }, (saved ? ["Explain", "Hint", "Question", "Check"] : ["Explain", "Hint", "Question"]).map(ask));
    this.input = el("textarea", { class: "o-textarea", rows: "2", maxlength: "600", placeholder: t("Ask.Placeholder"), "aria-label": t("Ask.Placeholder"), onkeydown: (e) => { if (e.key === "Enter" && !e.shiftKey && !e.isComposing) { e.preventDefault(); this.question(); } } });
    this.button = el("button", { type: "button", class: "o-btn icon", "aria-label": t("Send"), title: t("Send"), onclick: () => this.question() }, icon(icons, "send"));
    this.root = el("div", { class: "pl-tutor" }, this.log, this.quick, saved && el("div", { class: "pl-ask" }, this.input, this.button), saved && el("p", { class: "pl-small", text: t("CanBeWrong") }));
  }

  question() { const text = this.input.value.trim(); if (text) this.ask("Ask", text); }

  add(role, text, note) {
    const turn = el("div", { class: `pl-turn ${role}` }, note && el("small", { text: note }), text.split("\n").filter(Boolean).map((line) => el("p", { dir: "auto", text: line })));
    this.log.append(turn); turn.scrollIntoView({ block: "nearest" }); return turn;
  }

  /** The guidance of the experiment itself, for a visitor. */
  guide(mode) {
    const { aim, howTo, hints, questions } = this.experiment, step = this.steps[mode] ?? 0;
    if (mode in this.steps) this.steps[mode]++;
    return mode === "Explain" ? `${aim}\n${howTo}` : mode === "Hint" ? hints[Math.min(step, hints.length - 1)] : questions[step % questions.length];
  }

  async ask(mode, text = "", agreed = false) {
    if (this.busy) return;
    const asked = mode === "Ask" ? text : this.t(`Ask.${mode}`);
    if (!agreed) this.add("user", asked);
    if (!this.saved) { this.add("tutor", this.guide(mode)); return; }
    this.wait(true);
    const waiting = this.add("tutor waiting", this.t("Thinking"));
    try {
      await this.prepare();   // the settings on the bench have to be saved before the tutor looks at them
      const reply = await send("POST", `/student/ai-learning/lab/${this.store.view.id}/tutor`, { mode, text, earlier: this.turns.slice(-6), step: this.steps[mode] ?? 0, agreed });
      if (mode in this.steps) this.steps[mode]++;
      waiting.remove(); this.add("tutor", reply.text, reply.prepared ? this.t("Prepared") : null);
      this.turns.push({ role: "user", text: asked }, { role: "assistant", text: reply.text.slice(0, 1500) });
      if (mode === "Ask") this.input.value = "";
    } catch (error) {
      waiting.remove();
      if (error.status === "ConsentNeeded") this.consent(mode, text); else this.add("tutor problem", error.message || this.t("Failed"));
    } finally { this.wait(false); }
  }

  consent(mode, text) {
    const agree = el("button", { type: "button", class: "o-btn sm", text: this.t("Agree"), onclick: () => { card.remove(); this.ask(mode, text, true); } });
    const card = el("div", { class: "pl-turn tutor consent" }, el("p", { text: this.t("Consent") }), el("div", { class: "pl-row" }, agree, el("button", { type: "button", class: "o-btn ghost sm", text: this.t("Cancel"), onclick: () => card.remove() })));
    this.log.append(card); card.scrollIntoView({ block: "nearest" }); agree.focus({ preventScroll: true });
  }

  wait(busy) { this.busy = busy; for (const control of this.root.querySelectorAll("button, textarea")) control.disabled = busy; if (!busy) this.log.lastElementChild?.scrollIntoView({ block: "nearest" }); }
}
