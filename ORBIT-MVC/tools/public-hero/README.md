# The pictures of the homepage hero

These scripts draw the pictures in `Orbit.Web/wwwroot/public-site/assets`: a laptop, a tablet, a phone and two printed
lesson slides, and the flat screen and slide pictures lower on the page, in Arabic and English. The screens on them are real ORBIT pages with invented demonstration data.

ORBIT itself does not need them. Run them only when the pictures should change.

## Run

They need Node, Microsoft Edge, and a `node_modules` folder that contains `playwright` and `three` 0.180. In PowerShell, from `ORBIT-MVC`:

    $env:SCENE_NODE_MODULES = "C:\path\to\node_modules"
    node tools/public-hero/render.mjs "C:\path\to\screens"

The screens folder holds these pictures, each once with `ar` and once with `en` in the name:

| File | What it shows | Size to capture at |
|---|---|---|
| `teacher-lesson-ar.png` | A lesson in the teacher's lesson page | 1366 x 854, twice the density |
| `school-tablet-ar.png` | Academic monitoring of a school | 1180 x 860, twice the density |
| `student-channel-ar.png` | A lesson in a student's class channel | 390 x 844, twice the density |
| `cut-teacher-ar.png` | The lesson page at a narrow width, without the sidebar | 760 x 820, twice the density |
| `cut-school-ar.png` | Academic monitoring at a narrow width | 760 x 1300, twice the density |
| `slide-ar-1.png`, `slide-ar-2.png`, `slide-ar-4.png` | Title, objectives and concepts slides of the lesson's PowerPoint | 1280 x 720 |

Capture them from a test database with invented people only. Never use real accounts or real school data.

## What to change where

| To change | File |
|---|---|
| Shape, screen and turn of the tablet, phone and slides | `scene/devices.js` |
| The laptop | `tools/login-scene/scene/laptop.js` (the login page uses it too) |
| Light, shadow and camera angle | `scene/studio.js` |
| Where each picture stands on the page | `Orbit.Web/wwwroot/public-site/public.css` |

The renderer uses Vulkan. With Direct3D some pictures came out empty; the script stops with a message when that happens.
