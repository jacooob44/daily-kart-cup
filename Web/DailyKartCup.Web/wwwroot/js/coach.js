// Braking markers for the corner coach (CornerCoach.cs).
//
// Every corner you have to brake for gets:
//   - a red and white band painted across the road where a kart at full speed starts braking
//   - a board beside it, on the outside of the corner, with the speed the corner takes and
//     an arrow for the direction
// So you can see the braking point coming and know what speed to aim for.

import * as THREE from '../lib/three/three.module.min.js';
import { canvasTexture } from './geometry.js';

const BAND_DEPTH = 1.4;   // metres along the track
const BOARD_W = 1.9, BOARD_H = 1.5, BOARD_Y = 1.25;

// world (x, z) -> three (x, y, -z). See game.js for why z is flipped.
const V = (x, z, y = 0) => new THREE.Vector3(x, y, -z);

function stripesTexture() {
    return canvasTexture(64, (g, s) => {
        g.fillStyle = '#f4f4f4';
        g.fillRect(0, 0, s, s);
        g.fillStyle = '#d4202a';
        g.fillRect(0, 0, s / 2, s);
    }, { srgb: true });
}

function boardTexture(corner) {
    return canvasTexture(128, (g, s) => {
        g.fillStyle = '#d4202a';
        g.fillRect(0, 0, s, s);
        g.fillStyle = '#fff6e8';
        g.fillRect(6, 6, s - 12, s - 12);
        g.fillStyle = '#1d1d22';
        g.textAlign = 'center';
        g.textBaseline = 'middle';
        g.font = 'bold 58px system-ui, sans-serif';
        g.fillText(String(Math.round(corner.kmh)), s / 2, s * 0.43);
        g.font = 'bold 26px system-ui, sans-serif';
        g.fillStyle = '#d4202a';
        g.fillText(`T${corner.number} ${corner.right ? '↱' : '↰'}`, s / 2, s * 0.8);
    }, { srgb: true });
}

/**
 * @param frames  trackFrames() output (position, forward and right vector per point)
 * @param corners [{ brake, turnIn, apex, kmh, right, number }]
 */
export function buildCornerMarkers(scene, frames, halfWidth, corners) {
    const n = frames.length;
    const stripes = stripesTexture();
    const bandMat = new THREE.MeshLambertMaterial({ map: stripes, polygonOffset: true, polygonOffsetFactor: -2 });
    const postMat = new THREE.MeshLambertMaterial({ color: 0x2b2b30 });
    const postGeo = new THREE.BoxGeometry(0.12, BOARD_Y, 0.12);
    const group = new THREE.Group();

    for (const c of corners) {
        const f = frames[((c.brake % n) + n) % n];
        // The band: a flat quad across the road, BAND_DEPTH long, with 8 stripes across.
        const w = halfWidth - 0.35;
        const a = V(f.x - f.rx * w, f.z - f.rz * w, 0.035);
        const b = V(f.x + f.rx * w, f.z + f.rz * w, 0.035);
        const fwd = V(f.fx * BAND_DEPTH, f.fz * BAND_DEPTH);
        const c2 = b.clone().add(fwd), d = a.clone().add(fwd);
        const geo = new THREE.BufferGeometry();
        geo.setAttribute('position', new THREE.Float32BufferAttribute([...a.toArray(), ...b.toArray(), ...c2.toArray(), ...d.toArray()], 3));
        geo.setAttribute('normal', new THREE.Float32BufferAttribute([0, 1, 0, 0, 1, 0, 0, 1, 0, 0, 1, 0], 3));
        geo.setAttribute('uv', new THREE.Float32BufferAttribute([0, 0, 8, 0, 8, 1, 0, 1], 2));
        // Counter-clockwise seen from above either way round, so draw both sides.
        geo.setIndex([0, 1, 2, 0, 2, 3, 0, 2, 1, 0, 3, 2]);
        const band = new THREE.Mesh(geo, bandMat);
        band.receiveShadow = true;
        group.add(band);

        // The board stands on the outside of the corner: left of the road for a right-hander.
        const side = c.right ? -1 : 1;
        const off = halfWidth + 2.2;
        const pos = V(f.x + f.rx * off * side, f.z + f.rz * off * side);
        const board = new THREE.Mesh(
            new THREE.PlaneGeometry(BOARD_W, BOARD_H),
            new THREE.MeshBasicMaterial({ map: boardTexture(c), toneMapped: false }));
        board.position.set(pos.x, BOARD_Y + BOARD_H / 2, pos.z);
        // Face the karts coming towards it.
        board.lookAt(pos.x - f.fx * 10, BOARD_Y + BOARD_H / 2, pos.z + f.fz * 10);
        group.add(board);
        for (const dx of [-0.7, 0.7]) {
            const post = new THREE.Mesh(postGeo, postMat);
            post.position.set(pos.x + f.rx * dx, BOARD_Y / 2, pos.z - f.rz * dx);
            post.castShadow = true;
            group.add(post);
        }
    }
    scene.add(group);
    return group;
}
