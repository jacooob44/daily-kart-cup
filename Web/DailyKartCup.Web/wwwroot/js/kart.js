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
    const WHITE = 0xf4f4f4, SEAT = 0x26272b;
    // A wedge: a 4-sided cylinder turned on its side, for sloped fairings.
    const wedge = (w, h, d) => new THREE.CylinderGeometry(0.0001, 1, 1, 4, 1).rotateY(Math.PI / 4).scale(w / Math.SQRT2, h, d / Math.SQRT2);
    return [
        // Chassis
        { geo: box(1.05, 0.08, 2.0), color: DARK, pos: [0, 0.2, 0.05] },                       // floor tray
        { geo: box(0.07, 0.07, 1.9), color: METAL, pos: [-0.5, 0.22, 0.05] },                   // frame rails
        { geo: box(0.07, 0.07, 1.9), color: METAL, pos: [0.5, 0.22, 0.05] },
        { geo: cyl(0.045, 0.045, 1.5, 8), color: METAL, pos: [0, 0.3, 0.78], rot: [0, 0, Math.PI / 2] }, // rear axle
        { geo: cyl(0.16, 0.16, 0.03, 14), color: 0xb8bcc4, pos: [-0.28, 0.3, 0.78], rot: [0, 0, Math.PI / 2] }, // brake disc
        { geo: cyl(0.035, 0.035, 1.2, 6), color: METAL, pos: [0, 0.27, -0.78], rot: [0, 0, Math.PI / 2] }, // front axle beam
        // Nose: a sloped fairing with a lower lip and a white number panel.
        { geo: box(1.05, 0.26, 0.55), color, pos: [0, 0.36, -1.02], rot: [0.32, 0, 0] },
        { geo: box(1.3, 0.12, 0.3), color, pos: [0, 0.24, -1.32] },
        { geo: box(0.56, 0.36, 0.05), color: WHITE, pos: [0, 0.48, -1.22], rot: [0.42, 0, 0] },
        { geo: cyl(0.12, 0.12, 0.02, 14), color: 0x161616, pos: [0, 0.49, -1.235], rot: [0.42 + Math.PI / 2, 0, 0] }, // number dot
        { geo: box(0.14, 0.12, 0.44), color: WHITE, pos: [-0.38, 0.47, -0.98], rot: [0.32, 0, 0] }, // racing stripes
        { geo: box(0.14, 0.12, 0.44), color: WHITE, pos: [0.38, 0.47, -0.98], rot: [0.32, 0, 0] },
        // Side pods: body colour with a white panel on the outside.
        { geo: box(0.28, 0.3, 1.0), color, pos: [-0.66, 0.36, 0.05], rot: [0, 0, 0.12] },
        { geo: box(0.28, 0.3, 1.0), color, pos: [0.66, 0.36, 0.05], rot: [0, 0, -0.12] },
        { geo: box(0.03, 0.18, 0.55), color: WHITE, pos: [-0.815, 0.38, 0.05], rot: [0, 0, 0.12] },
        { geo: box(0.03, 0.18, 0.55), color: WHITE, pos: [0.815, 0.38, 0.05], rot: [0, 0, -0.12] },
        // Rear bumper: what you look at all race, so it gets colour, a white stripe and a black tray.
        { geo: box(1.62, 0.2, 0.26), color, pos: [0, 0.34, 1.22] },
        { geo: box(1.64, 0.05, 0.27), color: WHITE, pos: [0, 0.4, 1.22] },
        { geo: box(1.5, 0.08, 0.3), color: DARK, pos: [0, 0.22, 1.2] },
        { geo: box(0.36, 0.22, 0.04), color: WHITE, pos: [0, 0.47, 1.36] },                     // rear number plate
        { geo: cyl(0.075, 0.075, 0.02, 12), color: 0x161616, pos: [0, 0.47, 1.381], rot: [Math.PI / 2, 0, 0] },
        // Seat (a tub) and the engine on the right, with an air box and exhaust.
        { geo: box(0.6, 0.36, 0.1), color: SEAT, pos: [0, 0.52, 0.62], rot: [-0.25, 0, 0] },
        { geo: box(0.6, 0.12, 0.45), color: SEAT, pos: [0, 0.36, 0.4] },
        { geo: box(0.36, 0.34, 0.46), color: 0x9da3ab, pos: [0.46, 0.45, 0.8] },                // engine block
        { geo: box(0.38, 0.06, 0.48), color: 0x6c727a, pos: [0.46, 0.64, 0.8] },                // cylinder head fins
        { geo: cyl(0.12, 0.12, 0.3, 12), color: 0xff8a1f, pos: [0.47, 0.78, 0.62], rot: [Math.PI / 2, 0, 0] }, // air box
        { geo: cyl(0.065, 0.065, 0.55), color: 0xc9ccd1, pos: [0.62, 0.48, 1.05], rot: [Math.PI / 2, 0, 0] }, // exhaust
        { geo: cyl(0.04, 0.065, 0.1), color: 0x222222, pos: [0.62, 0.48, 1.34], rot: [Math.PI / 2, 0, 0] },
        { geo: box(0.08, 0.2, 0.5), color: 0x1a1a1a, pos: [0.3, 0.32, 0.92] },                  // chain guard
        // Radiator on the left, standing up next to the seat.
        { geo: box(0.08, 0.3, 0.34), color: 0x8fa3b8, pos: [-0.5, 0.52, 0.62] },
        { geo: box(0.09, 0.32, 0.04), color: 0x2a2d33, pos: [-0.5, 0.52, 0.45] },
        { geo: box(0.09, 0.32, 0.04), color: 0x2a2d33, pos: [-0.5, 0.52, 0.79] },
        // Steering
        { geo: cyl(0.03, 0.03, 0.55), color: METAL, pos: [0, 0.6, -0.45], rot: [-0.9, 0, 0] },
        { geo: new THREE.TorusGeometry(0.17, 0.035, 6, 14), color: DARK, pos: [0, 0.8, -0.28], rot: [-0.6, 0, 0] },
        // Driver: suit with a white stripe down the back, gloves, neck brace, helmet.
        { geo: box(0.5, 0.52, 0.36), color: suit, pos: [0, 0.88, 0.27], rot: [-0.3, 0, 0] },
        { geo: box(0.1, 0.5, 0.02), color: WHITE, pos: [0, 0.88, 0.46], rot: [-0.3, 0, 0] },
        { geo: box(0.34, 0.12, 0.34), color: suit, pos: [-0.14, 0.52, -0.1] },                   // legs
        { geo: box(0.13, 0.13, 0.5), color: suit, pos: [-0.24, 0.9, -0.05], rot: [0.5, 0.25, 0] }, // arms
        { geo: box(0.13, 0.13, 0.5), color: suit, pos: [0.24, 0.9, -0.05], rot: [0.5, -0.25, 0] },
        { geo: box(0.12, 0.1, 0.12), color: WHITE, pos: [-0.15, 0.81, -0.26] },                  // gloves
        { geo: box(0.12, 0.1, 0.12), color: WHITE, pos: [0.15, 0.81, -0.26] },
        { geo: cyl(0.2, 0.22, 0.12, 12), color: 0x222222, pos: [0, 1.12, 0.18] },               // neck brace
        { geo: new THREE.SphereGeometry(0.26, 16, 12), color: WHITE, pos: [0, 1.3, 0.15] },        // helmet
        { geo: new THREE.SphereGeometry(0.263, 16, 12, 0, Math.PI * 2, 0, 0.75), color, pos: [0, 1.3, 0.15] }, // helmet top in kart colour
        { geo: new THREE.SphereGeometry(0.265, 14, 10, -0.7, 1.4, 1.1, 0.6), color: 0x101418, pos: [0, 1.3, 0.15], rot: [0, Math.PI, 0] }, // visor
        { geo: box(0.07, 0.04, 0.52), color: WHITE, pos: [0, 1.56, 0.15] },                     // helmet stripe
        { geo: wedge(0.3, 0.06, 0.12), color, pos: [0, 1.38, 0.43], rot: [Math.PI / 2 - 0.3, 0, 0] }, // little spoiler on the helmet
    ];
}

function wheelGeometry(width, radius) {
    const tyre = new THREE.CylinderGeometry(radius, radius, width, 20);
    // A slightly wider, slightly smaller disc rounds off the tyre's shoulders.
    const shoulder = new THREE.CylinderGeometry(radius * 0.93, radius * 0.93, width + 0.04, 20);
    const rim = new THREE.CylinderGeometry(radius * 0.58, radius * 0.58, width + 0.05, 12);
    const hub = new THREE.CylinderGeometry(radius * 0.18, radius * 0.18, width + 0.08, 6);
    // A coloured ring on the sidewall, and a light stripe that makes the spinning visible.
    const ring = new THREE.TorusGeometry(radius * 0.76, 0.012, 4, 24);
    const mark = new THREE.BoxGeometry(width + 0.05, radius * 0.22, 0.06);
    return mergeParts([
        { geo: tyre, color: TYRE, rot: [0, 0, Math.PI / 2] },
        { geo: shoulder, color: 0x202020, rot: [0, 0, Math.PI / 2] },
        { geo: rim, color: 0xd0d4da, rot: [0, 0, Math.PI / 2] },
        { geo: hub, color: 0x444444, rot: [0, 0, Math.PI / 2] },
        { geo: ring, color: 0xffd23f, pos: [width / 2 + 0.021, 0, 0], rot: [0, Math.PI / 2, 0] },
        { geo: ring, color: 0xffd23f, pos: [-width / 2 - 0.021, 0, 0], rot: [0, Math.PI / 2, 0] },
        { geo: mark, color: 0x555555, pos: [0, radius * 0.8, 0] },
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
        : new THREE.MeshPhongMaterial({ vertexColors: true, shininess: 90, specular: 0x555555 });

    const body = new THREE.Mesh(mergeParts(bodyParts(color, ghost ? color : 0x2456c8)), material);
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

    kart.userData.wheels = wheels;
    scene.add(kart);
    return kart;
}

/** Rear wheel contact points in kart space, for skid marks and smoke. */
export const REAR_WHEELS = [[-0.74, 0.78], [0.74, 0.78]];
