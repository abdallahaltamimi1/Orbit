/** The report: draws the graphs from the saved readings, prints, and asks the tutor for the personal feedback once. */
import { graphOf } from "./chart.js";
import { el, readPage, send, speaker } from "./dom.js";
import { slope } from "./panel.js";

const { experiment, view, texts } = readPage(), t = speaker(texts), root = document.querySelector("[data-lab-report]");
const graphs = root.querySelector("[data-graphs]"), list = experiment.graphs.map((g) => ({ ...g, drawn: graphOf(experiment, view, g, { width: 460, height: 290 }) })).filter((g) => g.drawn);
if (list.length) graphs.append(el("div", { class: "pl-figures" }, list.map((g) => el("figure", {}, el("figcaption", { text: g.name }), g.drawn.svg, g.drawn.fit && el("p", { class: "pl-fit" }, slope(g, g.drawn.fit, t), el("span", { text: g.drawn.fit.meaning })))))); else graphs.remove();
root.querySelector("[data-print]").addEventListener("click", () => print());

const ask = root.querySelector("[data-feedback-get]"), section = root.querySelector("[data-feedback]");
ask?.addEventListener("click", async () => {
  ask.setAttribute("aria-busy", "true"); ask.disabled = true;
  try {
    // The consent stands right above the button, so pressing it is the agreement.
    const reply = await send("POST", `/student/ai-learning/lab/${section.dataset.session}/tutor`, { mode: "Report", agreed: true });
    root.querySelector("[data-feedback-text]").textContent = reply.text; section.classList.remove("pl-no-print"); root.querySelector("[data-feedback-consent]").remove(); ask.remove();
  } catch (error) { window.OrbitUI?.toast(error.message || t("Failed"), { tone: "danger" }); ask.removeAttribute("aria-busy"); ask.disabled = false; }
});
