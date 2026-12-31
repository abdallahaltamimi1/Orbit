/** Small helpers for the page. Text is always set as text, never as HTML, so nothing a student or the tutor writes can become markup. */
export function el(tag, props = {}, ...children) {
  const node = document.createElement(tag);
  for (const [name, value] of Object.entries(props)) {
    if (value === undefined || value === null || value === false) continue;
    if (name.startsWith("on")) node.addEventListener(name.slice(2), value);
    else if (name === "text") node.textContent = value;
    else if (name in node && typeof value !== "string") node[name] = value;
    else node.setAttribute(name, value === true ? "" : value);
  }
  node.append(...children.flat().filter((child) => child !== null && child !== undefined && child !== false));
  return node;
}

/** The texts of the page, with {0} filled in. */
export const speaker = (texts) => (key, ...values) => values.reduce((text, value, i) => text.replaceAll(`{${i}}`, value), texts[key] ?? key);

/** One of ORBIT's own icons, which the server put into the page. */
export function icon(icons, name) { const holder = document.createElement("template"); holder.innerHTML = icons[name] ?? ""; return holder.content; }

/** A number as an instrument shows it: a point, Latin digits, and the unit kept beside it in right-to-left text. */
export const figure = (value, { scale = 1, decimals = 0, unit = "" } = {}) => el("bdi", { dir: "ltr", text: value === null || value === undefined ? "–" : `${(value * scale).toFixed(decimals)}${unit ? (unit === "°" ? unit : ` ${unit}`) : ""}` });

export const readPage = () => JSON.parse(document.querySelector("[data-lab-page]").textContent);
export const token = () => document.querySelector('input[name="__RequestVerificationToken"]')?.value ?? "";

/** Sends a request of this page. An answer that is not a success is thrown with the message that the server wrote for the reader. */
export async function send(method, url, body) {
  let response;
  try { response = await fetch(url, { method, credentials: "same-origin", headers: { "Content-Type": "application/json", RequestVerificationToken: token() }, body: body === undefined ? undefined : JSON.stringify(body) }); }
  catch { throw Object.assign(new Error(""), { status: "Offline" }); }
  const data = await response.json().catch(() => ({}));
  if (!response.ok) throw Object.assign(new Error(data.message ?? ""), { status: data.status ?? String(response.status), view: data.view });
  return data;
}
