// The cars: yours, and the see-through ghosts. A chunky cartoon take on a Formula car:
// big slicks, a wide front wing, a tall rear wing and a halo. (The code still says "kart".)
//
// Each car body is ONE merged mesh (see geometry.js), plus four wheels that need to spin
// and steer on their own. That is 5 draw calls per kart instead of the 11 we had before.
// The nose points along -Z.

import * as THREE from '../lib/three/three.module.min.js';
import { mergeParts } from './geometry.js';

const DARK = 0x1c1c1e, METAL = 0x9aa0a8, TYRE = 0x161616;

function bodyParts(color, accent, helmet) {
    const box = (w, h, d) => new THREE.BoxGeometry(w, h, d);
    const cyl = (rt, rb, h, seg = 12) => new THREE.CylinderGeometry(rt, rb, h, seg);
    const WHITE = 0xf4f4f4, CARBON = 0x202226;
    // A tapered block: a 4-sided cylinder on its side. `front` and `back` are the widths at each end.
    const taper = (front, back, h, d) => new THREE.CylinderGeometry(back / Math.SQRT2, front / Math.SQRT2, d, 4, 1)
        .rotateY(Math.PI / 4).rotateX(Math.PI / 2).scale(1, h / ((front + back) / 2), 1);
    const rod = (x0, y0, z0, x1, y1, z1) => {
        // A thin suspension arm from one point to another.
        const a = new THREE.Vector3(x0, y0, z0), b = new THREE.Vector3(x1, y1, z1);
        const len = a.distanceTo(b);
        const g = cyl(0.022, 0.022, len, 5);   // along +y
        g.applyQuaternion(new THREE.Quaternion().setFromUnitVectors(new THREE.Vector3(0, 1, 0), b.clone().sub(a).normalize()));
        g.translate((x0 + x1) / 2, (y0 + y1) / 2, (z0 + z1) / 2);
        return { geo: g, color: CARBON };
    };
    return [
        // Floor and diffuser.
        { geo: box(1.25, 0.05, 2.3), color: CARBON, pos: [0, 0.14, 0.15] },
        { geo: box(1.0, 0.2, 0.35), color: CARBON, pos: [0, 0.2, 1.3], rot: [0.35, 0, 0] },
        // Monocoque: long, narrow, tapering towards the nose.
        { geo: taper(0.34, 0.62, 0.34, 1.5), color, pos: [0, 0.38, -0.55] },
        { geo: box(0.62, 0.38, 1.0), color, pos: [0, 0.42, 0.55] },
        { geo: taper(0.12, 0.34, 0.2, 0.6), color, pos: [0, 0.3, -1.55], rot: [-0.12, 0, 0] },   // nose tip
        { geo: new THREE.SphereGeometry(0.075, 10, 8), color, pos: [0, 0.26, -1.85] },
        { geo: box(0.5, 0.02, 0.6), color: WHITE, pos: [0, 0.556, -0.6], rot: [-0.08, 0, 0] },  // white stripe on top
        { geo: cyl(0.11, 0.11, 0.02, 16), color: WHITE, pos: [0, 0.52, -1.05], rot: [-0.08, 0, 0] }, // number dot
        { geo: cyl(0.075, 0.075, 0.025, 16), color: 0x161616, pos: [0, 0.525, -1.05], rot: [-0.08, 0, 0] },
        // Front wing: a wide main plane, an accent flap and tall endplates.
        { geo: box(1.95, 0.05, 0.42), color: CARBON, pos: [0, 0.16, -1.88] },
        { geo: box(1.7, 0.04, 0.2), color: accent, pos: [0, 0.24, -1.76], rot: [-0.35, 0, 0] },
        { geo: box(0.05, 0.26, 0.5), color: accent, pos: [-0.98, 0.23, -1.86] },
        { geo: box(0.05, 0.26, 0.5), color: accent, pos: [0.98, 0.23, -1.86] },
        { geo: box(0.06, 0.18, 0.1), color: CARBON, pos: [-0.12, 0.22, -1.72] },               // wing pylons
        { geo: box(0.06, 0.18, 0.1), color: CARBON, pos: [0.12, 0.22, -1.72] },
        // Sidepods with dark air intakes and a white flash.
        { geo: taper(0.3, 0.24, 0.32, 1.0), color, pos: [-0.42, 0.36, 0.2] },
        { geo: taper(0.3, 0.24, 0.32, 1.0), color, pos: [0.42, 0.36, 0.2] },
        { geo: box(0.24, 0.2, 0.04), color: 0x0d0d10, pos: [-0.42, 0.38, -0.31] },
        { geo: box(0.24, 0.2, 0.04), color: 0x0d0d10, pos: [0.42, 0.38, -0.31] },
        { geo: box(0.02, 0.1, 0.6), color: WHITE, pos: [-0.565, 0.4, 0.2] },
        { geo: box(0.02, 0.1, 0.6), color: WHITE, pos: [0.565, 0.4, 0.2] },
        // Engine cover rising behind the driver, air box above the helmet, and a shark fin.
        { geo: taper(0.4, 0.22, 0.42, 1.1), color, pos: [0, 0.72, 0.75], rot: [0.12, 0, 0] },
        { geo: box(0.2, 0.18, 0.08), color: 0x0d0d10, pos: [0, 0.9, 0.18] },                    // air box mouth
        { geo: box(0.03, 0.34, 0.75), color: accent, pos: [0, 0.98, 0.9] },                     // shark fin
        // Rear wing: big and bold, in the accent colour, on a dark pylon.
        { geo: box(0.08, 0.5, 0.18), color: CARBON, pos: [0, 0.78, 1.3] },
        { geo: box(1.45, 0.06, 0.38), color: CARBON, pos: [0, 1.04, 1.32], rot: [-0.18, 0, 0] },
        { geo: box(1.45, 0.05, 0.2), color: accent, pos: [0, 1.14, 1.47], rot: [-0.5, 0, 0] },
        { geo: box(0.05, 0.58, 0.62), color, pos: [-0.74, 0.92, 1.36] },                        // endplates
        { geo: box(0.05, 0.58, 0.62), color, pos: [0.74, 0.92, 1.36] },
        { geo: box(0.055, 0.12, 0.63), color: WHITE, pos: [-0.74, 1.15, 1.36] },
        { geo: box(0.055, 0.12, 0.63), color: WHITE, pos: [0.74, 1.15, 1.36] },
        { geo: box(0.14, 0.08, 0.04), color: 0xff2a1a, pos: [0, 0.34, 1.5] },                    // rain light
        // Suspension arms to the wheels.
        rod(-0.17, 0.4, -1.12, -0.7, 0.33, -1.1), rod(0.17, 0.4, -1.12, 0.7, 0.33, -1.1),
        rod(-0.17, 0.28, -0.95, -0.7, 0.3, -1.1), rod(0.17, 0.28, -0.95, 0.7, 0.3, -1.1),
        rod(-0.3, 0.45, 0.95, -0.6, 0.4, 0.95), rod(0.3, 0.45, 0.95, 0.6, 0.4, 0.95),
        // Mirrors.
        { geo: box(0.16, 0.08, 0.04), color: CARBON, pos: [-0.42, 0.66, -0.3] },
        { geo: box(0.16, 0.08, 0.04), color: CARBON, pos: [0.42, 0.66, -0.3] },
        // Cockpit, driver and the halo over their head.
        { geo: box(0.4, 0.06, 0.62), color: 0x0d0d10, pos: [0, 0.6, -0.05] },
        { geo: box(0.3, 0.14, 0.2), color: accent, pos: [0, 0.66, -0.32] },                     // shoulders
        { geo: new THREE.SphereGeometry(0.22, 16, 12), color: WHITE, pos: [0, 0.8, -0.05] },       // helmet
        { geo: new THREE.SphereGeometry(0.223, 16, 12, 0, Math.PI * 2, 0, 0.8), color: helmet, pos: [0, 0.8, -0.05] },
        { geo: new THREE.SphereGeometry(0.226, 14, 10, -0.75, 1.5, 1.2, 0.55), color: 0x101418, pos: [0, 0.8, -0.05], rot: [0, Math.PI, 0] }, // visor
        { geo: new THREE.TorusGeometry(0.3, 0.035, 6, 20, Math.PI), color: CARBON, pos: [0, 0.92, -0.02], rot: [-Math.PI / 2, 0, 0] },
        { geo: box(0.05, 0.36, 0.05), color: CARBON, pos: [0, 0.76, -0.36], rot: [0.35, 0, 0] }, // halo pillar
    ];
}

function wheelGeometry(width, radius, stripe) {
    const tyre = new THREE.CylinderGeometry(radius, radius, width, 22);
    // A slightly wider, slightly smaller disc rounds off the tyre's shoulders.
    const shoulder = new THREE.CylinderGeometry(radius * 0.92, radius * 0.92, width + 0.04, 22);
    const rim = new THREE.CylinderGeometry(radius * 0.6, radius * 0.6, width + 0.05, 14);
    const hub = new THREE.CylinderGeometry(radius * 0.16, radius * 0.16, width + 0.09, 6);
    // A bright ring on the sidewall (like slick-tyre markings), and a mark that shows the spin.
    const ring = new THREE.TorusGeometry(radius * 0.76, 0.02, 4, 28);
    const mark = new THREE.BoxGeometry(width + 0.05, radius * 0.2, 0.07);
    return mergeParts([
        { geo: tyre, color: TYRE, rot: [0, 0, Math.PI / 2] },
        { geo: shoulder, color: 0x222222, rot: [0, 0, Math.PI / 2] },
        { geo: rim, color: 0x2a2c31, rot: [0, 0, Math.PI / 2] },
        { geo: hub, color: 0xd0d4da, rot: [0, 0, Math.PI / 2] },
        { geo: ring, color: stripe, pos: [width / 2 + 0.022, 0, 0], rot: [0, Math.PI / 2, 0] },
        { geo: ring, color: stripe, pos: [-width / 2 - 0.022, 0, 0], rot: [0, Math.PI / 2, 0] },
        { geo: mark, color: 0x555555, pos: [0, radius * 0.82, 0] },
    ]);
}

// Big, chunky slicks: cartoon proportions, the rears fatter than the fronts.
const FRONT_R = 0.33, REAR_R = 0.38;
const frontWheel = () => wheelGeometry(0.34, FRONT_R, 0xffd23f);
const rearWheel = () => wheelGeometry(0.46, REAR_R, 0xffd23f);
const WHEEL_SPOTS = [[-0.8, -1.1], [0.8, -1.1], [-0.8, 0.95], [0.8, 0.95]];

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

    const body = new THREE.Mesh(mergeParts(bodyParts(color, ghost ? color : 0xf4f4f4, ghost ? color : 0xffd23f)), material);
    body.castShadow = !ghost;
    kart.add(body);

    const wheels = [];
    const fGeo = frontWheel(), rGeo = rearWheel();
    for (const [x, z] of WHEEL_SPOTS) {
        const front = z < 0;
        const pivot = new THREE.Group();
        pivot.position.set(x, front ? FRONT_R : REAR_R, z);
        const wheel = new THREE.Mesh(front ? fGeo : rGeo, material);
        wheel.castShadow = !ghost;
        pivot.add(wheel);
        kart.add(pivot);
        wheels.push({ pivot, wheel, front });
    }

    // Soft dark spot on the ground: makes the kart look "on" the road, even with shadows off.
    const blob = new THREE.Mesh(
        new THREE.PlaneGeometry(2.4, 4.0),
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
export const REAR_WHEELS = [[-0.8, 0.95], [0.8, 0.95]];
