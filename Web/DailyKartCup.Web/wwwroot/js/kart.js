// The karts: yours, and the see-through ghosts.
//
// Each kart body is ONE merged mesh (see geometry.js), plus four wheels that need to spin
// and steer on their own. That is 5 draw calls per kart instead of the 11 we had before.
// The nose points along -Z.

import * as THREE from '../lib/three/three.module.min.js';
import { mergeParts } from './geometry.js';

const DARK = 0x1c1c1e, METAL = 0x9aa0a8, TYRE = 0x161616;

function bodyParts(color, suit) {
    const box = (w, h, d) => new THREE.BoxGeometry(w, h, d);
    const cyl = (rt, rb, h, seg = 10) => new THREE.CylinderGeometry(rt, rb, h, seg);
    return [
        { geo: box(1.05, 0.08, 2.0), color: DARK, pos: [0, 0.2, 0.05] },                     // floor tray
        { geo: box(0.08, 0.08, 1.9), color: METAL, pos: [-0.5, 0.22, 0.05] },                // frame rails
        { geo: box(0.08, 0.08, 1.9), color: METAL, pos: [0.5, 0.22, 0.05] },
        { geo: box(1.0, 0.32, 0.62), color, pos: [0, 0.4, -0.95], rot: [0.25, 0, 0] },      // nose fairing
        { geo: box(0.52, 0.34, 0.06), color: 0xf4f4f4, pos: [0, 0.5, -1.22], rot: [0.35, 0, 0] }, // number plate
        { geo: box(1.5, 0.1, 0.18), color: DARK, pos: [0, 0.3, -1.3] },                      // front bumper
        { geo: box(0.26, 0.3, 0.95), color, pos: [-0.66, 0.36, 0.05], rot: [0, 0, 0.12] },   // side pods
        { geo: box(0.26, 0.3, 0.95), color, pos: [0.66, 0.36, 0.05], rot: [0, 0, -0.12] },
        { geo: box(1.55, 0.14, 0.22), color: DARK, pos: [0, 0.32, 1.2] },                    // rear bumper
        { geo: box(0.62, 0.55, 0.5), color: 0x2b2b2e, pos: [0, 0.55, 0.4], rot: [-0.25, 0, 0] }, // seat
        { geo: box(0.42, 0.38, 0.5), color: 0x5b5f66, pos: [0.42, 0.48, 0.78] },             // engine
        { geo: cyl(0.07, 0.07, 0.5), color: METAL, pos: [0.5, 0.55, 1.08], rot: [Math.PI / 2, 0, 0] }, // exhaust
        { geo: cyl(0.03, 0.03, 0.55), color: METAL, pos: [0, 0.6, -0.45], rot: [-0.9, 0, 0] },  // steering column
        { geo: new THREE.TorusGeometry(0.17, 0.035, 6, 14), color: DARK, pos: [0, 0.8, -0.28], rot: [-0.6, 0, 0] }, // steering wheel
        // Driver
        { geo: box(0.5, 0.5, 0.36), color: suit, pos: [0, 0.88, 0.25], rot: [-0.3, 0, 0] },   // body
        { geo: box(0.13, 0.13, 0.5), color: suit, pos: [-0.24, 0.9, -0.05], rot: [0.5, 0.25, 0] }, // arms
        { geo: box(0.13, 0.13, 0.5), color: suit, pos: [0.24, 0.9, -0.05], rot: [0.5, -0.25, 0] },
        { geo: new THREE.SphereGeometry(0.26, 14, 10), color, pos: [0, 1.28, 0.15] },        // helmet
        { geo: new THREE.SphereGeometry(0.262, 14, 10, -0.7, 1.4, 1.1, 0.6), color: 0x101418, pos: [0, 1.28, 0.15], rot: [0, Math.PI, 0] }, // visor
        { geo: box(0.06, 0.05, 0.5), color: 0xf4f4f4, pos: [0, 1.53, 0.15] },               // helmet stripe
    ];
}

function wheelGeometry(width, radius) {
    const tyre = new THREE.CylinderGeometry(radius, radius, width, 16);
    const rim = new THREE.CylinderGeometry(radius * 0.55, radius * 0.55, width + 0.02, 10);
    const hub = new THREE.CylinderGeometry(radius * 0.18, radius * 0.18, width + 0.05, 6);
    // A light stripe on the tyre side makes the spinning visible.
    const mark = new THREE.BoxGeometry(width + 0.01, radius * 0.25, 0.06);
    return mergeParts([
        { geo: tyre, color: TYRE, rot: [0, 0, Math.PI / 2] },
        { geo: rim, color: METAL, rot: [0, 0, Math.PI / 2] },
        { geo: hub, color: 0x444444, rot: [0, 0, Math.PI / 2] },
        { geo: mark, color: 0x555555, pos: [0, radius * 0.78, 0] },
    ]);
}

const frontWheel = () => wheelGeometry(0.24, 0.27);
const rearWheel = () => wheelGeometry(0.32, 0.3);

/**
 * Build a kart. Ghosts are see-through and don't cast shadows.
 * Returns the group; wheels are in group.userData.wheels.
 */
export function makeKart(scene, color, ghost, blobTexture) {
    const kart = new THREE.Group();
    const material = ghost
        ? new THREE.MeshBasicMaterial({ vertexColors: true, transparent: true, opacity: 0.38, depthWrite: false })
        // Phong adds a shiny highlight; only a few thousand pixels use it, so it is cheap.
        : new THREE.MeshPhongMaterial({ vertexColors: true, shininess: 70, specular: 0x333333 });

    const body = new THREE.Mesh(mergeParts(bodyParts(color, ghost ? color : 0x1f4fbf)), material);
    body.castShadow = !ghost;
    kart.add(body);

    const wheels = [];
    const fGeo = frontWheel(), rGeo = rearWheel();
    for (const [x, z] of [[-0.72, -0.78], [0.72, -0.78], [-0.74, 0.78], [0.74, 0.78]]) {
        const front = z < 0;
        const pivot = new THREE.Group();
        pivot.position.set(x, front ? 0.27 : 0.3, z);
        const wheel = new THREE.Mesh(front ? fGeo : rGeo, material);
        wheel.castShadow = !ghost;
        pivot.add(wheel);
        kart.add(pivot);
        wheels.push({ pivot, wheel, front });
    }

    // Soft dark spot on the ground: makes the kart look "on" the road, even with shadows off.
    const blob = new THREE.Mesh(
        new THREE.PlaneGeometry(2.0, 2.9),
        new THREE.MeshBasicMaterial({ color: 0x000000, alphaMap: blobTexture, transparent: true, opacity: ghost ? 0.15 : 0.45, depthWrite: false }));
    blob.rotation.x = -Math.PI / 2;
    blob.position.y = 0.04;
    blob.renderOrder = 1;
    kart.add(blob);

    // Exhaust flame for the drift boost (hidden until then).
    if (!ghost) {
        const flame = new THREE.Mesh(
            new THREE.ConeGeometry(0.11, 0.7, 8),
            new THREE.MeshBasicMaterial({ color: 0xff9a2e, transparent: true, opacity: 0.9, blending: THREE.AdditiveBlending, depthWrite: false }));
        flame.rotation.x = -Math.PI / 2;    // point backwards (+z)
        flame.position.set(0.5, 0.55, 1.62);
        flame.visible = false;
        kart.add(flame);
        kart.userData.flame = flame;
    }

    kart.userData.wheels = wheels;
    scene.add(kart);
    return kart;
}

/** Rear wheel contact points in kart space, for skid marks and smoke. */
export const REAR_WHEELS = [[-0.74, 0.78], [0.74, 0.78]];
