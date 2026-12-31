# ORBIT AI guide: integration contract

One character for the public pages, for registration and for future videos.

**Contract version 1.1.0, 2026-12-26.** Everything of 1.0.0 works as before. New: the wide stage with instruments, `present`, `setSide`,
and `lookAt` for the visitor or a point. The names, signatures and events below are fixed. New ones may be added, none will be
renamed or removed. The character is the ORBIT robot that the owner approved on 2026-12-26: white ceramic, dark glass face,
jointed arms, and the teal band with its bead from ORBIT's mark. Keep its identity, proportions and materials.

| File | What it is |
|---|---|
| `orbit-ai-guide.js` | The controller. Small, a classic script, no dependencies |
| `orbit-ai-guide.css` | The styles. Every rule starts with `.oag` |
| `assets/orbit-ai-guide-3d.js` | The live 3D robot with three.js inside (570 KB). The controller loads it only when a guide is on the screen |
| `assets/stills/` | One transparent picture for every state, and `face.webp` for small round buttons. Also the reserve without 3D |
| `assets/objects/` | One small picture of every instrument, for buttons and for the reserve without 3D |
| `assets/clips/` | A transparent WebM (VP9, 720 x 900, 30 pictures a second) of every state, for videos. The website does not load them |
| `assets/orbit-ai-guide.glb` | The robot with skeleton and all 11 animations, for Blender, Unity or a video. The moving eyes are display code, so here they are a picture |
| `source/studio/photo.mjs` | Renders a studio photograph for posters. Postponed on 2026-12-26: the graphics card stopped during long renders, so the script now works in short parts and still needs one full run |
| `source/` | The source of all of these, see section 7 |

## 1. Setup

```html
<link rel="stylesheet" href="/shared/orbit-ai-guide/orbit-ai-guide.css" />
<script src="/shared/orbit-ai-guide/orbit-ai-guide.js" defer></script>

<div id="registration-guide"></div>
```

```js
// In a defer script placed after orbit-ai-guide.js, or after DOMContentLoaded
const guide = OrbitAiGuide.mount("#registration-guide", { size: 260, enter: true });
```

Requirements:

- The container must exist and must not be `display: none` when the character should appear. The character starts loading when the container comes near the screen.
- `mount` returns at once. Every method works immediately; you never have to wait for `ready`.
- `mount` throws a `TypeError` only when the container is not found. No other method throws.
- Call `destroy()` before you remove the container from the page.
- If the script itself could be missing, write `window.OrbitAiGuide?.mount(...)`. Registration must work without the guide.

## 2. API

```ts
OrbitAiGuide.mount(container: Element | string, options?: Options): Guide   // the same container returns the same guide
OrbitAiGuide.states: string[]                     // the 11 animation states
OrbitAiGuide.durations: Record<string, number>    // milliseconds of the states that play once
OrbitAiGuide.objects: string[]                    // the 11 instruments, see section 5b
OrbitAiGuide.version: string

type Options = {
  size?: number;                            // height in CSS pixels, default 240. The width is 0.8 of it
  state?: LastingState;                     // first state, default "idle"
  enter?: boolean;                          // begin hidden and play "enter", default false
  language?: "ar" | "en";                   // for { ar, en } messages, default <html lang>
  messagePlace?: "top" | "side" | "none";   // default "top". "none": you draw the message yourself
  motion?: "auto" | "still";                // default "auto": respects reduced motion
  stage?: "portrait" | "wide";              // default "portrait". "wide": the width is 1.25 of the height, with room for an instrument
  side?: "right" | "left";                  // only for "wide": on which side of the robot the free room is, default "right"
};

guide.play(state: State, options?: { target?: Element | "left" | "right" | "up" | "down" }): Promise<Result>
guide.setMessage(message: string | { ar: string, en: string } | null, options?: { speak?: boolean, duration?: number }): Guide
guide.setSize(size: number): Guide                // 48 to 900
guide.show(): Promise<Result>                     // plays "enter"
guide.hide(): Promise<Result>                     // plays "exit". The place stays reserved, so the page does not jump
guide.destroy(): void
guide.lookAt(target: Element | "left" | "right" | "up" | "down" | "visitor" | { x: number, y: number } | null): Guide
    // "visitor": eye contact. { x, y }: a point of the window, such as the mouse. null: looks around freely again
guide.present(name: string | null): Guide         // only on a wide stage: the instrument appears beside the hand, null puts it away
guide.setSide(side: "right" | "left"): Guide      // moves the free room to the other side
guide.state: State                                // read only
guide.object: string | null                       // read only, the instrument that is shown
guide.hidden: boolean                             // read only

type Result = { state: State, completed: boolean }   // completed is false when another animation interrupted it
```

`setMessage`: plain text only, never HTML. `null` or `""` closes the message. `duration` in milliseconds closes it by itself
(default `0`: it stays). The character speaks by itself while it is `idle`; `speak: false` prevents that.

## 3. Animation states

| State | Kind | Time | Use it for |
|---|---|---|---|
| `idle` | lasting | | Waiting |
| `speaking` | lasting | | Explaining |
| `listening` | lasting | | The person types or chooses |
| `thinking` | lasting | | Something is checked or saved |
| `pointing` | lasting | | Showing something, with `{ target }` |
| `enter` | once | 1.5 s | First appearance |
| `welcome` | once | 3.0 s | Greeting with open arms |
| `wave` | once | 2.2 s | Hello or goodbye |
| `success` | once | 1.7 s | A step is done |
| `celebrate` | once | 3.4 s | Everything is done |
| `exit` | once | 0.9 s | Going away; the guide is hidden afterwards |

A **lasting** state stays until the next `play`. After a **once** state the last lasting state comes back by itself.
A new `play` always starts at once and interrupts the old one. An unknown state writes a console warning and changes nothing.

## 4. Knowing when an animation is finished

With the promise:

```js
const { completed } = await guide.play("celebrate");
if (completed) goToNextPage();
```

Or with events. They are sent by **the container** and bubble. Every `event.detail` also has `guide`.

| Event | `event.detail` | When |
|---|---|---|
| `orbit-ai-guide:start` | `{ state }` | An animation begins |
| `orbit-ai-guide:complete` | `{ state, completed }` | A once state ended (`completed: true`) or was interrupted (`false`) |
| `orbit-ai-guide:visibility` | `{ hidden }` | After `exit`, and when `enter` begins |
| `orbit-ai-guide:message` | `{ text }` | The message changed. `""`: closed |
| `orbit-ai-guide:object` | `{ object }` | An instrument was shown or put away (`null`) |
| `orbit-ai-guide:ready` | `{ view: "still" or "3d" }` | The character is visible. Sent again when 3D replaces the picture |

- Lasting states never send `complete`, and their promise resolves at once.
- The times do not depend on the graphics. The promise and `complete` come also with reduced motion, without 3D and in a background tab.
- Never let an important step depend only on an animation. Save first, celebrate afterwards.

## 5. Example: registration

```js
const place = document.getElementById("registration-guide");
const guide = OrbitAiGuide.mount(place, { size: 280, enter: true, messagePlace: "side" });

guide.setMessage({ ar: "لنبدأ معًا، خطوة بخطوة.", en: "Let's start together, step by step." });

form.addEventListener("focusin", (event) => { guide.play("listening"); guide.lookAt(event.target); });

async function stepFinished(nextField) {
  guide.lookAt(null);
  await guide.play("success");
  guide.play("pointing", { target: nextField });
}

const saving = () => guide.play("thinking");

async function accountCreated() {
  guide.play("idle");
  guide.setMessage(texts.accountCreated);
  await guide.play("celebrate");
}
```

## 5b. The instruments

`book`, `board`, `school`, `cradle` (Newton's cradle), `molecule` (ethanol), `helix` (DNA), `solid` (two shapes that belong together),
`armillary` (armillary sphere), `gears`, `counter` (abacus) and `prism`.

```js
const guide = OrbitAiGuide.mount(place, { size: 500, stage: "wide", side: document.dir === "rtl" ? "left" : "right" });
guide.present("helix"); guide.lookAt("visitor"); guide.play("speaking");
```

The hand holds up the instrument in `idle`, `speaking`, `listening` and `enter`. In the other states the hand is needed for the gesture,
and the instrument stays beside the robot.

## 6. Rules

- One look everywhere: do not recolour, stretch, mirror or crop the character. Change only its size.
- Only the first guide on a page is drawn in 3D. Another one shows still pictures.
- Messages come from the page (resource files), in Arabic and English. They are announced to screen readers by the guide itself;
  the figure is decoration. Everything the guide says must also be readable or possible without it.
- The guide never contacts a server and stores nothing.
- Do not style `.oag` elements from a page. If something is missing, ask for an option.
- Two places use the guide now: `shared/orbit-public-guide` (public pages) and `registration/conversation.js` (registration).

## 7. How the robot is made

Everything is code: no downloaded model, texture or animation. The only package is three.js (MIT licence).

| File in `source/` | What it does |
|---|---|
| `shapes.js` | Tools that turn a profile or a formula into a mesh |
| `robot.js` | The parts and the joints, one mesh for every material |
| `look.js` | Materials, lamps, camera, and the display with the eyes |
| `objects.js` | The 11 instruments and how they move |
| `motion.js` | The animation script: every state is a function of time that returns a pose, and the actor mixes poses |
| `view.js` | `createView`, which the controller calls: drawing, pausing, saving power |
| `build.mjs` | Builds `assets/orbit-ai-guide-3d.js` |
| `export.mjs` | Makes the stills, the clips and the model |
| `studio/` | The stage for `export.mjs`, and a path tracer for photographs (`photo.mjs`) |

After a change in `source/`:

```sh
export GUIDE_NODE_MODULES="<a node_modules folder with three 0.180, esbuild and playwright>"
node build.mjs              # the website
node export.mjs stills      # pictures
node export.mjs objects     # pictures of the instruments
node export.mjs clips       # needs ffmpeg
node export.mjs model
```

The view draws 60 pictures a second during a gesture and 30 while the robot waits, none while nobody can see it, and fewer pixels
on a slow computer. Without a real graphics card, with reduced motion or with data saving, the stills are shown.
