// Small helpers for building meshes from code.
//
// The big idea here is MERGING: the GPU is fast at drawing many triangles in one go, but
// every separate mesh is a separate "draw call" with its own overhead on the CPU. So instead
// of a kart made of 20 little boxes (20 draw calls) we glue the boxes into one geometry and
// give each vertex its own colour (1 draw call).

import * as THREE from '../lib/three/three.module.min.js';

const tmpMatrix = new THREE.Matrix4();
const tmpQuat = new THREE.Quaternion();
const tmpEuler = new THREE.Euler();
const tmpScale = new THREE.Vector3();
const tmpPos = new THREE.Vector3();
const tmpColor = new THREE.Color();

/**
 * Glue several geometries into one, each with its own colour.
 * parts: [{ geo, color, pos: [x,y,z], rot: [x,y,z], scale: [x,y,z] | number, flat: bool }]
 * `flat` gives a faceted low-poly look (each triangle lit on its own).
 */
export function mergeParts(parts) {
    const pos = [], nor = [], col = [];
    for (const part of parts) {
        let g = part.geo.index ? part.geo.toNonIndexed() : part.geo.clone();
        tmpEuler.set(...(part.rot || [0, 0, 0]));
        tmpQuat.setFromEuler(tmpEuler);
        const s = part.scale ?? 1;
        if (typeof s === 'number') tmpScale.set(s, s, s); else tmpScale.set(...s);
        tmpPos.set(...(part.pos || [0, 0, 0]));
        g.applyMatrix4(tmpMatrix.compose(tmpPos, tmpQuat, tmpScale));
        if (part.flat) { g.deleteAttribute('normal'); g.computeVertexNormals(); }
        const p = g.getAttribute('position'), n = g.getAttribute('normal');
        tmpColor.set(part.color);
        // Optional: darker towards the bottom, a cheap fake of the shading under objects.
        const shadeBottom = part.shadeBottom || 0;
        let minY = Infinity, maxY = -Infinity;
        if (shadeBottom) for (let i = 0; i < p.count; i++) { minY = Math.min(minY, p.getY(i)); maxY = Math.max(maxY, p.getY(i)); }
        for (let i = 0; i < p.count; i++) {
            pos.push(p.getX(i), p.getY(i), p.getZ(i));
            nor.push(n.getX(i), n.getY(i), n.getZ(i));
            const k = shadeBottom ? 1 - shadeBottom * (1 - (p.getY(i) - minY) / Math.max(1e-6, maxY - minY)) : 1;
            col.push(tmpColor.r * k, tmpColor.g * k, tmpColor.b * k);
        }
        g.dispose();
    }
    const out = new THREE.BufferGeometry();
    out.setAttribute('position', new THREE.Float32BufferAttribute(pos, 3));
    out.setAttribute('normal', new THREE.Float32BufferAttribute(nor, 3));
    out.setAttribute('color', new THREE.Float32BufferAttribute(col, 3));
    out.computeBoundingSphere();
    return out;
}

/**
 * Collects coloured triangles, then turns them into one geometry.
 * Used for the track surface, barriers, grandstand and start line.
 */
export class MeshBuilder {
    constructor() { this.pos = []; this.nor = []; this.col = []; this.uv = []; }

    get empty() { return this.pos.length === 0; }

    /** One vertex. `c` is a THREE.Color (linear), `k` a brightness factor. */
    vertex(v, n, c, k, uvScale) {
        this.pos.push(v.x, v.y, v.z);
        this.nor.push(n.x, n.y, n.z);
        this.col.push(c.r * k, c.g * k, c.b * k);
        // Texture coordinates from the world position: the detail texture lines up across pieces.
        this.uv.push(v.x / uvScale, (v.z + v.y) / uvScale);
    }

    /**
     * A four-sided face a-b-c-d (counter-clockwise seen from the front).
     * ka..kd: brightness per corner (for smooth shading tricks). uvScale: metres per texture repeat.
     */
    quad(a, b, c, d, color, ka = 1, kb = ka, kc = kb, kd = kc, uvScale = 4) {
        const n = new THREE.Vector3().subVectors(b, a).cross(new THREE.Vector3().subVectors(d, a)).normalize();
        if (n.lengthSq() === 0) n.set(0, 1, 0);
        for (const [v, k] of [[a, ka], [b, kb], [c, kc], [a, ka], [c, kc], [d, kd]]) this.vertex(v, n, color, k, uvScale);
    }

    build() {
        const g = new THREE.BufferGeometry();
        g.setAttribute('position', new THREE.Float32BufferAttribute(this.pos, 3));
        g.setAttribute('normal', new THREE.Float32BufferAttribute(this.nor, 3));
        g.setAttribute('color', new THREE.Float32BufferAttribute(this.col, 3));
        g.setAttribute('uv', new THREE.Float32BufferAttribute(this.uv, 2));
        g.computeBoundingSphere();
        return g;
    }
}

/** A texture drawn with the 2D canvas API. */
export function canvasTexture(size, draw, { repeat = 1, srgb = true, anisotropy = 1 } = {}) {
    const c = document.createElement('canvas');
    c.width = c.height = size;
    draw(c.getContext('2d'), size);
    const t = new THREE.CanvasTexture(c);
    if (srgb) t.colorSpace = THREE.SRGBColorSpace;
    t.wrapS = t.wrapT = THREE.RepeatWrapping;
    t.repeat.set(repeat, repeat);
    t.anisotropy = anisotropy;
    return t;
}

/** Soft round dot (white in the middle, see-through at the edge): smoke, shadows, glows. */
export function softDot(size = 64, inner = 0) {
    return canvasTexture(size, (ctx, s) => {
        const g = ctx.createRadialGradient(s / 2, s / 2, s * inner / 2, s / 2, s / 2, s / 2);
        g.addColorStop(0, 'rgba(255,255,255,1)');
        g.addColorStop(1, 'rgba(255,255,255,0)');
        ctx.fillStyle = g;
        ctx.fillRect(0, 0, s, s);
    }, { srgb: false });
}
