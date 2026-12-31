// The live 3D view. orbit-ai-guide.js loads the built version of this file (assets/orbit-ai-guide-3d.js) and calls createView.
// It draws the robot on a transparent canvas and tries hard to cost little: fewer pictures while the robot only waits, none while
// nobody can see it, and fewer pixels on a slow computer.
import * as THREE from "three";
import { buildRobot } from "./robot.js";
import { dress, makeCamera, makeScene } from "./look.js";
import { makeActor } from "./motion.js";
import { OBJECT_NAMES, makeTable } from "./objects.js";

const CALM = new Set(["idle", "listening"]);          // slow movements: 30 pictures in a second look the same as 60
const SLOW_FRAME = 1 / 38;

/** Gives the page a moment for clicks and scrolling between two pieces of work. */
const breathe = () => new Promise((resolve) => { const { port1, port2 } = new MessageChannel(); port1.onmessage = () => { port1.close(); resolve(); }; port2.postMessage(0); });

/**
 * figure: the element for the picture. onLost: called when the browser takes the graphics memory away.
 * stage: "wide" leaves room for an instrument on one side. side: 1 for the right side of the picture, -1 for the left one.
 * Returns { play, lookAt, present, setSide, setPaused, setSize, destroy }, as README.md describes it.
 */
export async function createView(figure, { onLost = () => {}, stage: frameKind = "portrait", side: firstSide = 1 } = {}) {
  // Without a real graphics card the browser would draw with the processor and make the page slow. Then the still pictures are better.
  const renderer = new THREE.WebGLRenderer({ antialias: true, alpha: true, failIfMajorPerformanceCaveat: true });
  const canvas = renderer.domElement;
  const wide = frameKind === "wide";
  let robot = null, studio = null, materials = null, table = null, destroyed = false;
  const destroy = () => {
    if (destroyed) return;
    destroyed = true; cancelAnimationFrame(frame); canvas.removeEventListener("webglcontextlost", lost);
    robot?.traverse((node) => node.geometry?.dispose()); Object.values(materials ?? {}).forEach((m) => m.dispose());
    table?.dispose(); studio?.room.dispose(); studio?.glass.dispose(); renderer.dispose(); renderer.forceContextLoss(); canvas.remove();
  };
  const lost = (event) => { event.preventDefault(); if (!destroyed) onLost(); };
  let frame = 0;

  try {
    const stage = await makeScene(renderer, breathe); studio = stage.studio;
    robot = await buildRobot(breathe);
    materials = dress(robot, studio); stage.scene.add(robot);
    const camera = makeCamera(), actor = makeActor(robot, materials);
    let ratio = Math.min(devicePixelRatio || 1, 2), size = { width: 0, height: 0 }, state = "idle", paused = false, last = 0, slow = 0, side = firstSide;
    table = makeTable(stage.scene, materials, side, (group) => renderer.compileAsync(group, camera, stage.scene));

    /** The robot always has the same size and light. A wide frame only shows more of the room on one side. */
    const frameRoom = () => {
      if (!wide) return;
      const { width, height } = size, own = height * 0.8;
      camera.setViewOffset(own, height, side > 0 ? 0 : own - width, 0, width, height);
      Object.assign(stage.key.shadow.camera, side > 0 ? { left: -1.4, right: 2.3 } : { left: -2.3, right: 1.4 }); stage.key.shadow.camera.updateProjectionMatrix();
    };

    const setSize = (width, height) => {
      if (!width || !height || (width === size.width && height === size.height)) return;
      size = { width, height };
      // A small robot gets more pixels than its size: thin lines such as the teal band stay calm while it moves
      renderer.setPixelRatio(height < 260 ? Math.max(ratio, 1.5) : ratio); renderer.setSize(width, height, false); frameRoom();
      if (last) draw(0);
    };
    const draw = (seconds) => {
      table.update(Math.min(seconds, 0.05)); actor.hold.side = side; actor.hold.amount = table.holding;
      const pose = actor.update(seconds), shown = pose.present;
      canvas.style.opacity = shown > 0.999 ? "" : shown.toFixed(3);
      canvas.style.transform = shown > 0.999 ? "" : `translateY(${((1 - shown) * 3).toFixed(2)}%)`;
      renderer.render(stage.scene, camera);
    };
    /** When pictures come too late for a while, it draws fewer pixels. */
    const watchSpeed = (seconds) => {
      slow = seconds > SLOW_FRAME && seconds < 0.4 ? slow + 1 : Math.max(0, slow - 0.5);
      if (slow < 24 || ratio <= 0.8) return;
      slow = 0; ratio = Math.max(0.8, ratio * 0.75); const { width, height } = size; size = {}; setSize(width, height);
    };
    let settled = 0;
    const tick = (now) => {
      frame = requestAnimationFrame(tick);
      const seconds = last ? (now - last) / 1000 : 0, resting = CALM.has(state) && now > settled && !table.busy;
      if (resting && seconds < 1 / 33) return;
      last = now;
      if (!resting) watchSpeed(seconds);
      draw(seconds);
    };

    canvas.addEventListener("webglcontextlost", lost);
    setSize(figure.clientWidth || 192, figure.clientHeight || 240);
    await renderer.compileAsync(stage.scene, camera);     // the graphics card prepares its programs without stopping the page
    // The very first drawing of every material is slow. One at a time, with a pause between them, nobody notices it.
    const meshes = robot.children.filter((node) => node.isMesh); meshes.forEach((mesh) => { mesh.visible = false; });
    for (const mesh of meshes) { mesh.visible = true; renderer.render(stage.scene, camera); mesh.visible = false; await breathe(); }
    meshes.forEach((mesh) => { mesh.visible = true; });
    if (destroyed) throw new Error("closed while it was loading");
    figure.append(canvas);

    return {
      play(next, { target = null, elapsed = 0 } = {}) {
        state = next; settled = performance.now() + 1200;    // the change itself always gets the full speed
        actor.play(next, { target }, elapsed / 1000);
        if (!last) draw(0);
        if (!frame && !paused) frame = requestAnimationFrame(tick);
      },
      lookAt: (direction) => { settled = performance.now() + 800; actor.lookAt(direction); },
      /** Shows an instrument beside the robot, or takes it away with null. */
      present(name) { if (name && !OBJECT_NAMES.includes(name)) return; settled = performance.now() + 1200; table.show(name).catch(() => {}); },
      setSide(value) { if (value === side) return; side = value; table.setSide(side); frameRoom(); if (last) draw(0); },
      setPaused(value) {
        if (value === paused) return;
        paused = value; cancelAnimationFrame(frame); frame = 0; last = value ? last : 0;
        if (!value) frame = requestAnimationFrame(tick);
      },
      setSize, destroy
    };
  } catch (error) { destroy(); throw error; }
}
