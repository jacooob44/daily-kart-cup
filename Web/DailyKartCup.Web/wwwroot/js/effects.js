// Tyre smoke, dust, drift sparks and skid marks.
//
// Both effects use a fixed-size "pool" that is created once and reused: a new puff of smoke
// takes over the slot of the oldest one, and a new skid mark overwrites the oldest mark.
// Nothing is created or thrown away while racing, so the garbage collector never has to
// pause the game (those pauses are a classic cause of stutter in browser games).

import * as THREE from '../lib/three/three.module.min.js';

/**
 * Many small camera-facing sprites drawn in ONE draw call (THREE.Points).
 * Each particle has a position, velocity, size, colour and lifetime.
 */
export class Particles {
    constructor(scene, max, texture, additive = false) {
        this.max = max;
        this.next = 0;
        this.position = new Float32Array(max * 3);
        this.size = new Float32Array(max);
        this.tint = new Float32Array(max * 4);
        this.velocity = new Float32Array(max * 3);
        this.life = new Float32Array(max);      // seconds left (0 = free slot)
        this.maxLife = new Float32Array(max);
        this.grow = new Float32Array(max);      // metres of size gained per second
        this.alpha = new Float32Array(max);     // starting opacity
        this.drag = new Float32Array(max);

        const g = new THREE.BufferGeometry();
        this.posAttr = new THREE.BufferAttribute(this.position, 3).setUsage(THREE.DynamicDrawUsage);
        this.sizeAttr = new THREE.BufferAttribute(this.size, 1).setUsage(THREE.DynamicDrawUsage);
        this.tintAttr = new THREE.BufferAttribute(this.tint, 4).setUsage(THREE.DynamicDrawUsage);
        g.setAttribute('position', this.posAttr);
        g.setAttribute('size', this.sizeAttr);
        g.setAttribute('tint', this.tintAttr);

        this.material = new THREE.ShaderMaterial({
            transparent: true,
            depthWrite: false,
            blending: additive ? THREE.AdditiveBlending : THREE.NormalBlending,
            uniforms: { map: { value: texture }, scale: { value: 500 }, maxSize: { value: 160 } },
            vertexShader: `
                attribute float size;
                attribute vec4 tint;
                uniform float scale;
                uniform float maxSize;
                varying vec4 vTint;
                void main() {
                    vTint = tint;
                    vec4 mv = modelViewMatrix * vec4(position, 1.0);
                    // Further away = smaller. Capped, so a puff right in front of the camera
                    // doesn't cover the whole screen (big see-through sprites are slow to draw).
                    gl_PointSize = min(size * scale / -mv.z, maxSize);
                    gl_Position = projectionMatrix * mv;
                }`,
            fragmentShader: `
                uniform sampler2D map;
                varying vec4 vTint;
                void main() {
                    float a = texture2D(map, gl_PointCoord).a * vTint.a;
                    if (a < 0.01) discard;
                    gl_FragColor = vec4(vTint.rgb, a);
                }`,
        });
        this.points = new THREE.Points(g, this.material);
        this.points.frustumCulled = false; // particles are always near the kart
        this.points.renderOrder = 2;
        this.active = 0;
        scene.add(this.points);
    }

    spawn(x, y, z, vx, vy, vz, size, grow, life, r, g, b, a, drag = 1.5) {
        const i = this.next;
        this.next = (this.next + 1) % this.max;
        this.position.set([x, y, z], i * 3);
        this.velocity.set([vx, vy, vz], i * 3);
        this.size[i] = size;
        this.grow[i] = grow;
        this.life[i] = this.maxLife[i] = life;
        this.alpha[i] = a;
        this.drag[i] = drag;
        this.tint.set([r, g, b, a], i * 4);
    }

    update(dt, pixelScale, maxSize) {
        this.material.uniforms.scale.value = pixelScale;
        this.material.uniforms.maxSize.value = maxSize;
        let active = 0;
        for (let i = 0; i < this.max; i++) {
            if (this.life[i] <= 0) continue;
            this.life[i] -= dt;
            if (this.life[i] <= 0) { this.size[i] = 0; this.tint[i * 4 + 3] = 0; continue; }
            active++;
            const k = Math.exp(-this.drag[i] * dt);
            const p = i * 3;
            this.velocity[p] *= k; this.velocity[p + 1] *= k; this.velocity[p + 2] *= k;
            this.position[p] += this.velocity[p] * dt;
            this.position[p + 1] += this.velocity[p + 1] * dt;
            this.position[p + 2] += this.velocity[p + 2] * dt;
            this.size[i] += this.grow[i] * dt;
            // Fade out over the particle's life.
            this.tint[i * 4 + 3] = this.alpha[i] * (this.life[i] / this.maxLife[i]);
        }
        // Only upload to the GPU when something is (or just was) alive.
        if (active > 0 || this.active > 0) {
            this.posAttr.needsUpdate = this.sizeAttr.needsUpdate = this.tintAttr.needsUpdate = true;
        }
        this.active = active;
    }
}

/**
 * Black rubber marks on the road. A ring buffer of thin quads: each new piece goes in the
 * next slot, and only that slot is sent to the GPU (addUpdateRange), not the whole buffer.
 */
export class SkidMarks {
    constructor(scene, max = 700) {
        this.max = max;
        this.next = 0;
        this.positions = new Float32Array(max * 6 * 3);
        const g = new THREE.BufferGeometry();
        this.attr = new THREE.BufferAttribute(this.positions, 3).setUsage(THREE.DynamicDrawUsage);
        g.setAttribute('position', this.attr);
        this.mesh = new THREE.Mesh(g, new THREE.MeshBasicMaterial({
            color: 0x0d0d0d, transparent: true, opacity: 0.4, depthWrite: false, side: THREE.DoubleSide,
            polygonOffset: true, polygonOffsetFactor: -2, polygonOffsetUnits: -2,
        }));
        this.mesh.frustumCulled = false;
        this.mesh.renderOrder = 1;
        this.last = [null, null];   // last point of each wheel's mark
        scene.add(this.mesh);
    }

    /** Break the marks (next add() starts a new streak). */
    lift() { this.last[0] = this.last[1] = null; }

    /** Continue wheel `w`'s mark to (x, z) in three.js coordinates. */
    add(w, x, z) {
        const last = this.last[w];
        if (!last) { this.last[w] = { x, z }; return; }
        const dx = x - last.x, dz = z - last.z, len = Math.hypot(dx, dz);
        if (len < 0.35) return;               // wait until we've moved a bit
        if (len > 3) { this.last[w] = { x, z }; return; } // teleported (restart): don't draw a line
        const half = 0.13, nx = -dz / len * half, nz = dx / len * half, y = 0.075; // just above the kerbs
        const quad = [
            last.x + nx, y, last.z + nz, last.x - nx, y, last.z - nz, x - nx, y, z - nz,
            last.x + nx, y, last.z + nz, x - nx, y, z - nz, x + nx, y, z + nz,
        ];
        const offset = this.next * 18;
        this.positions.set(quad, offset);
        this.attr.addUpdateRange(offset, 18);
        this.attr.needsUpdate = true;
        this.next = (this.next + 1) % this.max;
        this.last[w] = { x, z };
    }
}
