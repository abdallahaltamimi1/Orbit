# The pictures of the login page

These scripts make the eight pictures in `Orbit.Web/wwwroot/login/assets`: the classroom desk with ORBIT's chatbot on the laptop,
in Arabic and English, for the light and the dark theme, for wide screens (`desk-*`) and phones (`band-*`).

ORBIT itself does not need them. Run them only when the pictures should change.

## Run

They need Node, Microsoft Edge, and a `node_modules` folder that contains `playwright` and `three` 0.180. In PowerShell, from `ORBIT-MVC`:

    $env:SCENE_NODE_MODULES = "C:\path\to\node_modules"
    node tools/login-scene/capture-chat.mjs
    node tools/login-scene/render-scene.mjs

1. `capture-chat.mjs` photographs the chatbot. The pictures go to `tools/login-scene/out`, which Git ignores.
2. `render-scene.mjs` puts them on the laptop and **replaces** the eight pictures of the login page.

A quick trial that leaves the login page alone: `node tools/login-scene/render-scene.mjs out/trial 30 en-light`.

## What to change where

| To change | File |
|---|---|
| The conversation on the screen | `conversation.json` (the script warns when it is too long) |
| The size of the words on the screen | `screen` and `textSize` in `capture-chat.mjs` |
| The look of the chatbot | Nothing here. Run both scripts again after the chatbot has changed |
| The laptop: shape, keys, metal, screen brightness | `scene/laptop.js` |
| Where the laptop stands, daylight and evening light on it | `scene/render.js` |
| The evening mood of the photo, the board above the photo | `scene/compose.js` |
| The photo itself | `scene/photo.js` holds its measurements; a new photo needs new ones |

## Good to know

- The chatbot is the real one: its view, texts, styles and script are read from `Orbit.Web`. Only the answers are prepared,
  so no account, database or AI request is involved. The conversation is an example, not the record of a real student.
- `capture-chat.mjs` understands only the Razor code that the chatbot view uses today. It stops with a clear message when it meets something new.
- The orbit line, the brand message and the form are not in the pictures. They belong to `Login.cshtml` and `login.css`.
- The same input always gives the same scene, because the random numbers start from a fixed value.
