// Step 1: photographs the real ORBIT chatbot with the conversation of conversation.json.
//
// Nothing here draws a chatbot. The page is made of ORBIT's own files: the view (AiChatbot/Default.cshtml), its texts
// (ChatResource), ai-chatbot.css and ai-chatbot.js. A change in the chatbot therefore appears in the next pictures by itself.
// Only the answers are prepared: this script stands in for the server, so no account, database or AI request is needed.
import fs from "node:fs";
import path from "node:path";
import { openBrowser, outFolder, serve, toolFolder, versions, webProject, webRoot } from "./shared.mjs";

// The laptop is small on the login page, so its screen shows few, large words: a small window (the shape of the laptop screen, 16:10)
// and a browser text size of 20 instead of 16.
const screen = { width: 784, height: 490 };
const textSize = 20;
const sharpness = 3;   // picture dots for each point of the window

const conversation = JSON.parse(fs.readFileSync(path.join(toolFolder, "conversation.json"), "utf8"));

/** The texts of the chatbot in one language, from the same resource file that ORBIT uses. */
function readTexts(language) {
  const file = path.join(webProject, "Resources", language === "ar" ? "ChatResource.resx" : `ChatResource.${language}.resx`);
  const plain = (value) => value.replaceAll("&lt;", "<").replaceAll("&gt;", ">").replaceAll("&quot;", '"').replaceAll("&amp;", "&");
  const entries = fs.readFileSync(file, "utf8").matchAll(/<data name="([^"]+)"[^>]*>\s*<value>([\s\S]*?)<\/value>/g);
  return Object.fromEntries([...entries].map(([, name, value]) => [name, plain(value)]));
}

/** The chatbot's Razor view as plain HTML for a student. It knows only the few Razor words that this view uses. */
function chatbotHtml(texts) {
  const ui = Object.fromEntries(Object.entries(texts).filter(([name]) => name.startsWith("Ui.")).map(([name, value]) => [name.slice(3), value]));
  const maxChars = 1000;
  const config = { greeting: texts["Chat.Greeting"], suggestions: [], actions: [], maxFileBytes: 0, maxChars, ui, page: null };
  const quote = (value) => value.replaceAll("&", "&amp;").replaceAll('"', "&quot;").replaceAll("<", "&lt;");

  const view = fs.readFileSync(path.join(webProject, "Views/Shared/Components/AiChatbot/Default.cshtml"), "utf8").replaceAll("\r\n", "\n");
  const html = view.slice(view.indexOf("<link"))                                          // before it: comments, the model and C# only
    .replace(/@\*[\s\S]*?\*@/g, "")                                                          // Razor comments say nothing on screen
    .replace(/^( *)@if \(Model\.Actions\.Any\(a => a\.File\)\)\n\1\{\n[\s\S]*?\n\1\}\n/gm, "")   // students attach no Excel files
    .replace(/^( *)@if \(Model\.Actions\.Count > 0\)\n\1\{\n([\s\S]*?)\n\1\}\n/gm, "$2\n")       // students have actions: the "+" button
    .replace("@Html.AntiForgeryToken()", "")
    .replace("@Html.Raw(config)", () => JSON.stringify(config).replaceAll("<", "\\u003c"))
    .replaceAll("@Model.Role", "Student")
    .replaceAll("@Model.MaxMessageChars", String(maxChars))
    .replace(/@Ui\("(\w+)"\)/g, (_, name) => quote(ui[name] ?? ""));

  const unknown = html.replace(/<script id="oc-config"[\s\S]*?<\/script>/, "").match(/@\w[^\s<]*/);
  if (unknown) throw new Error(`The chatbot view has new Razor code that this script does not know: ${unknown[0]}`);
  return html;
}

/** A page with the styles of the student workspace and nothing but the chatbot, which fills the laptop screen. */
function chatPage(language, theme) {
  const styles = ["tokens", "portal-shell", "workspace-shell", "orbit-components", "orbit-tokens", "meridian"];
  return `<!doctype html><html lang="${language}" dir="${language === "ar" ? "rtl" : "ltr"}" data-theme="${theme}"><head><meta charset="utf-8">
    ${styles.map((name) => `<link rel="stylesheet" href="/shared/${name}.css">`).join("")}</head>
    <body class="ds-canvas" data-theme="${theme}">${chatbotHtml(readTexts(language))}
    <style>
      /* All differences from ORBIT are here. The text is larger, and the chat window is as large as the laptop screen. */
      html { font-size: ${textSize}px !important; scrollbar-gutter: auto; }
      .oc[data-state="open"] { inset: 0; }
      .oc[data-state="open"] .oc-panel { inline-size: 100%; max-inline-size: none; block-size: 100%; border: 0; border-radius: 0; }
      .oc-messages { scrollbar-width: none; gap: 10px; padding-block: 12px 4px; }   /* the whole conversation must fit */
      /* Dark letters on white look thinner when a picture is made smaller. This gives back what they lose. */
      ${theme === "light" ? ".oc { -webkit-text-stroke: .45px; }" : ""}
    </style></body></html>`;
}

/** The prepared answer in the form of a real server reply. */
const serverReply = ({ assistant }) => ({ conversationId: "login-scene", status: "Answered", text: assistant, citations: [], links: [], kind: null, records: null });

async function photograph(browser, address, version) {
  const [language, theme] = version.split("-");
  const turns = conversation[language];
  const context = await browser.newContext({ viewport: screen, deviceScaleFactor: sharpness, colorScheme: theme, reducedMotion: "reduce" });
  const page = await context.newPage();
  page.on("pageerror", (error) => { throw error; });
  let answered = 0;
  await page.route("**/ai/chat/messages", (route) => route.fulfill({ json: serverReply(turns[answered++]) }));

  await page.goto(`${address}/chat-${version}`);
  await page.click("#oc-launcher");
  for (const { student } of turns) {
    const before = await page.locator(".oc-msg").count();
    await page.fill("#oc-input", student);
    await page.click("#oc-send");
    await page.waitForFunction((count) => document.querySelectorAll(".oc-msg:not([data-typing])").length === count, before + 2);
  }
  // The greeting is not part of the story, and a blinking cursor or a focus ring would look like a mistake in a picture.
  await page.evaluate(async () => { document.querySelector(".oc-msg.ai").remove(); document.activeElement.blur(); await document.fonts.ready; });

  const hidden = await page.locator("#oc-messages").evaluate((list) => list.scrollHeight - list.clientHeight);
  if (hidden > 0) console.warn(`${version}: the conversation is ${hidden}px too long for the screen; its beginning is cut off.`);
  await page.screenshot({ path: path.join(outFolder, `screen-${version}.png`) });
  await context.close();
}

fs.mkdirSync(outFolder, { recursive: true });
const pages = Object.fromEntries(versions.map((version) => [`/chat-${version}`, () => chatPage(...version.split("-"))]));
const server = await serve({ "/": webRoot }, pages);
const browser = await openBrowser();
await Promise.all(versions.map((version) => photograph(browser, server.address, version)));
await browser.close();
server.close();
console.log(`Chat pictures: ${outFolder}`);
