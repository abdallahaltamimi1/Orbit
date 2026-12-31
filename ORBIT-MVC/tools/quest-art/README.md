# ORBIT Quest artwork

The planets, ships, medals and icons in ORBIT Quest are small 3D models built in code (`scene.js`) and rendered once
to transparent WebP pictures. The game loads only the pictures, so students download no 3D engine.

```powershell
$env:QUEST_NODE_MODULES = "<a node_modules folder with three 0.180, esbuild and playwright>"
node tools/quest-art/render.cjs            # all pictures
node tools/quest-art/render.cjs ship-      # only names that start with "ship-"
```

The mascot is not rendered here: it is the approved ORBIT robot from `wwwroot/shared/orbit-ai-guide`.
