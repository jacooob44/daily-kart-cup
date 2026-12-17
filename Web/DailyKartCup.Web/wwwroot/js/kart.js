// The cars: yours, and the see-through ghosts. A chunky cartoon take on a Formula car:
// round body, big slicks, rounded sidepods, slim wings and a halo, in warm satin colours.
// (The code still says "kart".)
//
// Each car body is ONE merged mesh (see geometry.js), plus four wheels that need to spin
// and steer on their own. That is 5 draw calls per kart instead of the 11 we had before.
// The nose points along -Z.

import * as THREE from '../lib/three/three.module.min.js';
import { mergeParts } from './geometry.js';

const DARK = 0x1c1c1e, METAL = 0x9aa0a8, TYRE = 0x2a2420;

function bodyParts(color, accent, helmet) {
    const box = (w, h, d) => new THREE.BoxGeometry(w, h, d);
    const cyl = (rt, rb, h, seg = 12) => new THREE.CylinderGeometry(rt, rb, h, seg);
    const CARBON = 0x2e2926;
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
    // A round tube along the car (z), tapering from `back` radius to `front` radius, squashed to `squash` height.
    const tube = (front, back, len, squash = 1, seg = 14) =>
        new THREE.CylinderGeometry(back, front, len, seg, 1).rotateX(Math.PI / 2).scale(1, squash, 1);
    const capsule = (r, len, sx = 1, sy = 1) =>
        new THREE.CapsuleGeometry(r, len, 4, 12).rotateX(Math.PI / 2).scale(sx, sy, 1);
    return [
        // Floor and diffuser.
        { geo: box(1.2, 0.05, 2.3), color: CARBON, pos: [0, 0.14, 0.15] },
        { geo: box(0.95, 0.18, 0.32), color: CARBON, pos: [0, 0.2, 1.3], rot: [0.35, 0, 0] },
        // Body: one smooth, round tube from the cockpit to a bullet nose.
        { geo: tube(0.2, 0.32, 1.5, 0.85), color, pos: [0, 0.42, -0.55] },
        { geo: tube(0.07, 0.2, 0.7, 0.85), color, pos: [0, 0.38, -1.62], rot: [-0.06, 0, 0] },
        { geo: new THREE.SphereGeometry(0.07, 12, 8), color, pos: [0, 0.36, -1.97] },
        { geo: capsule(0.33, 0.9, 1, 0.9), color, pos: [0, 0.45, 0.55] },
        // A cream band along the top and a round number disc on the nose.
        { geo: tube(0.07, 0.11, 1.5, 0.4, 10), color: accent, pos: [0, 0.65, -0.55] },
        { geo: cyl(0.12, 0.12, 0.02, 18), color: accent, pos: [0, 0.6, -1.05], rot: [-0.12, 0, 0] },
        { geo: cyl(0.075, 0.075, 0.025, 18), color: 0x2a2320, pos: [0, 0.605, -1.05], rot: [-0.12, 0, 0] },
        // Front wing: a slim plane and rounded endplates in the cream accent.
        { geo: box(1.9, 0.045, 0.36), color, pos: [0, 0.17, -1.9] },
        { geo: box(1.6, 0.035, 0.16), color: accent, pos: [0, 0.23, -1.8], rot: [-0.3, 0, 0] },
        { geo: capsule(0.06, 0.3, 0.6, 1.8), color: accent, pos: [-0.96, 0.22, -1.88] },
        { geo: capsule(0.06, 0.3, 0.6, 1.8), color: accent, pos: [0.96, 0.22, -1.88] },
        { geo: box(0.05, 0.16, 0.1), color: CARBON, pos: [-0.1, 0.25, -1.72] },
        { geo: box(0.05, 0.16, 0.1), color: CARBON, pos: [0.1, 0.25, -1.72] },
        // Sidepods: soft, rounded pods with a dark intake mouth.
        { geo: capsule(0.17, 0.7, 1.05, 0.95), color, pos: [-0.44, 0.36, 0.25] },
        { geo: capsule(0.17, 0.7, 1.05, 0.95), color, pos: [0.44, 0.36, 0.25] },
        { geo: cyl(0.12, 0.12, 0.04, 12), color: 0x1a1512, pos: [-0.44, 0.37, -0.29], rot: [Math.PI / 2, 0, 0] },
        { geo: cyl(0.12, 0.12, 0.04, 12), color: 0x1a1512, pos: [0.44, 0.37, -0.29], rot: [Math.PI / 2, 0, 0] },
        // Engine cover sweeping down to the back, with a round air intake above the driver.
        { geo: tube(0.1, 0.24, 1.0, 1.25), color, pos: [0, 0.66, 0.78], rot: [0.16, 0, 0] },
        { geo: cyl(0.09, 0.09, 0.08, 12), color: 0x1a1512, pos: [0, 0.86, 0.22], rot: [Math.PI / 2, 0, 0] },
        { geo: box(0.025, 0.18, 0.6), color: accent, pos: [0, 0.86, 0.9] },                     // fin
        // Rear wing: low and wide, on a slim pylon.
        { geo: box(0.07, 0.3, 0.16), color: CARBON, pos: [0, 0.64, 1.32] },
        { geo: box(1.35, 0.06, 0.36), color, pos: [0, 0.82, 1.34], rot: [-0.15, 0, 0] },
        { geo: box(1.35, 0.04, 0.16), color: accent, pos: [0, 0.9, 1.48], rot: [-0.45, 0, 0] },
        { geo: capsule(0.05, 0.4, 0.6, 2.6), color: CARBON, pos: [-0.69, 0.79, 1.38] },
        { geo: capsule(0.05, 0.4, 0.6, 2.6), color: CARBON, pos: [0.69, 0.79, 1.38] },
        { geo: box(0.12, 0.07, 0.04), color: 0xff4a2a, pos: [0, 0.34, 1.48] },                   // rain light
        // Suspension arms to the wheels.
        rod(-0.17, 0.42, -1.1, -0.7, 0.33, -1.1), rod(0.17, 0.42, -1.1, 0.7, 0.33, -1.1),
        rod(-0.17, 0.3, -0.95, -0.7, 0.3, -1.1), rod(0.17, 0.3, -0.95, 0.7, 0.3, -1.1),
        rod(-0.3, 0.45, 0.95, -0.6, 0.4, 0.95), rod(0.3, 0.45, 0.95, 0.6, 0.4, 0.95),
        // Mirrors.
        { geo: capsule(0.04, 0.08, 1.6, 0.9), color, pos: [-0.38, 0.66, -0.32], rot: [0, Math.PI / 2, 0] },
        { geo: capsule(0.04, 0.08, 1.6, 0.9), color, pos: [0.38, 0.66, -0.32], rot: [0, Math.PI / 2, 0] },
        // Cockpit, driver and the halo.
        { geo: capsule(0.2, 0.35, 1, 0.3), color: 0x1a1512, pos: [0, 0.66, -0.05] },
        { geo: new THREE.SphereGeometry(0.22, 18, 14), color: helmet, pos: [0, 0.82, -0.05] },      // helmet
        { geo: box(0.07, 0.03, 0.46), color, pos: [0, 1.03, -0.05] },                            // helmet stripe
        { geo: new THREE.SphereGeometry(0.226, 16, 10, -0.75, 1.5, 1.2, 0.55), color: 0x1d2228, pos: [0, 0.82, -0.05], rot: [0, Math.PI, 0] }, // visor
        { geo: new THREE.TorusGeometry(0.3, 0.035, 6, 20, Math.PI), color: CARBON, pos: [0, 0.94, -0.02], rot: [-Math.PI / 2, 0, 0] },
        { geo: box(0.05, 0.34, 0.05), color: CARBON, pos: [0, 0.78, -0.36], rot: [0.35, 0, 0] },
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
        { geo: rim, color: 0x3a332e, rot: [0, 0, Math.PI / 2] },
        { geo: hub, color: 0xd8c9a8, rot: [0, 0, Math.PI / 2] },
        { geo: ring, color: stripe, pos: [width / 2 + 0.022, 0, 0], rot: [0, Math.PI / 2, 0] },
        { geo: ring, color: stripe, pos: [-width / 2 - 0.022, 0, 0], rot: [0, Math.PI / 2, 0] },
        { geo: mark, color: 0x555555, pos: [0, radius * 0.82, 0] },
    ]);
}

// Big, chunky slicks: cartoon proportions, the rears fatter than the fronts.
const FRONT_R = 0.33, REAR_R = 0.38;
const frontWheel = () => wheelGeometry(0.34, FRONT_R, 0xd8c9a8);
const rearWheel = () => wheelGeometry(0.46, REAR_R, 0xd8c9a8);
const WHEEL_SPOTS = [[-0.8, -1.1], [0.8, -1.1], [-0.8, 0.95], [0.8, 0.95]];

/**
 * Build a kart. Ghosts are see-through and don't cast shadows.
 * Returns the group; wheels are in group.userData.wheels.
 */
export function makeKart(scene, color, ghost, blobTexture) {
    const kart = new THREE.Group();
    const material = ghost
        ? new THREE.MeshBasicMaterial({ vertexColors: true, transparent: true, opacity: 0.38, depthWrite: false })
        // A soft, satin finish: a gentle highlight, not a glossy toy look.
        : new THREE.MeshPhongMaterial({ vertexColors: true, shininess: 18, specular: 0x262626 });

    const body = new THREE.Mesh(mergeParts(bodyParts(color, ghost ? color : 0xf1e4c8, ghost ? color : 0xf1e4c8)), material);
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
