// Measurements of the classroom photo (wwwroot/channels/assets/english-cover.png, 1672 x 941).
// The laptop is drawn by a virtual camera that stands where the real one stood, so both share one perspective.
import * as THREE from "three";

export const PHOTO_WIDTH = 1672;
export const PHOTO_HEIGHT = 941;
/** The scene is calculated larger than the photo, which keeps the laptop and its screen sharp. */
export const SCALE = 1.4;
export const WIDTH = Math.round(PHOTO_WIDTH * SCALE);
export const HEIGHT = Math.round(PHOTO_HEIGHT * SCALE);

/** The notebook lies in front of the laptop. This is its outline in photo pixels. */
export const NOTEBOOK_OUTLINE = "M430 775 L470 738 L640 690 L790 640 C850 622 960 622 1040 613 C1100 610 1150 622 1186 659 C1215 642 1240 639 1290 640 L1470 662 L1655 688 L1672 720 L1672 941 L430 941 Z";

// Read from the photo: the horizon is near y = 20, the focal length is about 2900 px, and the camera is 31.5 cm above the desk.
const FOCAL_LENGTH = 2900;
const CAMERA_HEIGHT = 31.5;
const viewAngle = 2 * Math.atan(PHOTO_HEIGHT / 2 / FOCAL_LENGTH) * 180 / Math.PI;

export const camera = new THREE.PerspectiveCamera(viewAngle, PHOTO_WIDTH / PHOTO_HEIGHT, 10, 1000);
camera.position.set(0, CAMERA_HEIGHT, 0);
camera.rotation.set(-Math.atan(450 / FOCAL_LENGTH), 0, 0);
camera.updateMatrixWorld();

/** The point of the desk, in centimetres, that is seen at a pixel of the photo. */
export function pointOnDesk(x, y) {
  const direction = new THREE.Vector3(x / PHOTO_WIDTH * 2 - 1, 1 - y / PHOTO_HEIGHT * 2, 0.5).unproject(camera).sub(camera.position).normalize();
  return camera.position.clone().addScaledVector(direction, -CAMERA_HEIGHT / direction.y);
}

/** Random numbers that are the same in every run, so the same files always give the same picture. */
export function randomNumbers(seed) {
  let state = seed;
  return () => { state = (state * 16807) % 2147483647; return state / 2147483647; };
}
