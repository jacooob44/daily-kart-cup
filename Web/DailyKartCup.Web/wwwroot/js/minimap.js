// The little track map in the corner (a plain 2D canvas, not three.js).

let minimap = null;

export function setUpMinimap(points) {
    const canvas = document.getElementById('minimap');
    if (!canvas) { minimap = null; return; }
    let minX = Infinity, maxX = -Infinity, minZ = Infinity, maxZ = -Infinity;
    for (const p of points) {
        minX = Math.min(minX, p.x); maxX = Math.max(maxX, p.x);
        minZ = Math.min(minZ, p.z); maxZ = Math.max(maxZ, p.z);
    }
    const pad = 14, size = canvas.width;
    const scale = (size - pad * 2) / Math.max(maxX - minX, maxZ - minZ);
    const ox = pad + ((size - pad * 2) - (maxX - minX) * scale) / 2;
    const oy = pad + ((size - pad * 2) - (maxZ - minZ) * scale) / 2;
    // Seen from above: +x to the right, +z up the screen.
    const mapX = x => ox + (x - minX) * scale;
    const mapY = z => oy + (maxZ - z) * scale;
    // The track never changes, so draw it once and copy it each frame.
    const background = document.createElement('canvas');
    background.width = background.height = size;
    const bg = background.getContext('2d');
    bg.lineJoin = 'round';
    bg.beginPath();
    points.forEach((p, i) => i ? bg.lineTo(mapX(p.x), mapY(p.z)) : bg.moveTo(mapX(p.x), mapY(p.z)));
    bg.closePath();
    bg.strokeStyle = 'rgba(0,0,0,0.55)'; bg.lineWidth = 9; bg.stroke();
    bg.strokeStyle = '#d8d8d8'; bg.lineWidth = 5; bg.stroke();
    bg.fillStyle = '#111'; bg.fillRect(mapX(points[0].x) - 4, mapY(points[0].z) - 4, 8, 8);
    minimap = { ctx: canvas.getContext('2d'), size, mapX, mapY, background, frame: 0 };
}

function dot(ctx, x, y, color, r) {
    ctx.beginPath(); ctx.arc(x, y, r, 0, Math.PI * 2);
    ctx.fillStyle = color; ctx.fill();
    ctx.lineWidth = 1.5; ctx.strokeStyle = '#000'; ctx.stroke();
}

export function drawMinimap(out) {
    if (!minimap) return;
    // Every other frame is plenty for a map this small, and halves its cost.
    if ((minimap.frame++ & 1) === 1) return;
    const { ctx, size, mapX, mapY, background } = minimap;
    ctx.clearRect(0, 0, size, size);
    ctx.drawImage(background, 0, 0);
    if (out[7]) dot(ctx, mapX(out[8]), mapY(out[9]), '#9be7ff', 4);
    if (out[11]) dot(ctx, mapX(out[12]), mapY(out[13]), '#ffd23f', 4);
    dot(ctx, mapX(out[0]), mapY(out[1]), '#e8412c', 5.5);
}
