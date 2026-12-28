// Draws the world on a canvas. SimulationRunner.cs packs the data; unpack it here in the same order.

const SPARK = '#ffdc50';
const SPARK_LINES = 7;
const GRID_SPACING = 50;
const ANT_FLOATS = 9;
const STORAGE_KEY = 'ant-world-settings';

let canvas, ctx;
let colonies = [];               // { label, color }
let walls = [];                  // { width, points: Float32Array }
const background = document.createElement('canvas'); // ground, guide lines; redrawn only when the size changes
const wallLayer = document.createElement('canvas');
const trails = document.createElement('canvas');     // one pixel per pheromone cell
let trailCell = 0;
let layersKey = '';
let wallsVersion = 0;
let floats = new Float32Array(0);
let bytes = new Uint8Array(0);

/** Copies a .NET MemoryView of floats; the view is only valid during the call. */
function readFloats(view) {
    if (bytes.length < view.byteLength) {
        floats = new Float32Array(Math.ceil(view.byteLength / 4 * 1.5));
        bytes = new Uint8Array(floats.buffer);
    }
    view.copyTo(bytes);
    return floats;
}

export function start(canvasId, onFrame) {
    canvas = document.getElementById(canvasId);
    ctx = canvas.getContext('2d', { alpha: false });
    let last = performance.now();
    const tick = now => {
        const elapsed = Math.max(0, now - last);
        last = now;
        onFrame(elapsed); // an exception stops the loop and shows Blazor's error bar
        requestAnimationFrame(tick);
    };
    requestAnimationFrame(tick);
}

export function setColonies(labels, colors) {
    colonies = labels.map((label, i) => ({ label, color: colors[i] }));
}

export function setWalls(view) {
    const count = view.byteLength / 4;
    const f = readFloats(view);
    walls = [];
    for (let i = 0; i < count;) {
        const width = f[i++], points = f[i++];
        walls.push({ width, points: f.slice(i, i + points * 2) });
        i += points * 2;
    }
    wallsVersion++;
}

export function setTrails(view, width, height, cellSize) {
    if (trails.width !== width || trails.height !== height) {
        trails.width = width;
        trails.height = height;
    }
    const pixels = new Uint8ClampedArray(view.slice().buffer);
    trails.getContext('2d').putImageData(new ImageData(pixels, width, height), 0, 0);
    trailCell = cellSize;
}

export function draw(view) {
    const f = readFloats(view);
    let i = 0;
    const gridW = f[i++], gridH = f[i++], cube = f[i++];

    // Match the canvas to its size on the page, in real pixels.
    const ratio = window.devicePixelRatio || 1;
    const pixelW = Math.max(1, Math.round(canvas.clientWidth * ratio));
    const pixelH = Math.max(1, Math.round(canvas.clientHeight * ratio));
    if (canvas.width !== pixelW || canvas.height !== pixelH) {
        canvas.width = pixelW;
        canvas.height = pixelH;
    }

    // Fit the world in, keeping its shape. +Y is up in the world and down on the canvas.
    const scale = Math.min(pixelW / gridW, pixelH / gridH);
    const originX = (pixelW - gridW * scale) / 2, originY = (pixelH - gridH * scale) / 2;
    const sx = x => originX + x * scale;
    const sy = y => originY + (gridH - y) * scale;
    // Ants, bars and sparks grow with the world but stay visible on a small screen.
    const unit = Math.max(scale, 0.55 * ratio);

    const key = [pixelW, pixelH, gridW, gridH, wallsVersion].join();
    if (key !== layersKey) {
        layersKey = key;
        drawLayers(pixelW, pixelH, gridW, gridH, scale, ratio, sx, sy);
    }

    ctx.globalAlpha = 1;
    ctx.drawImage(background, 0, 0);
    if (trailCell > 0) {
        const cell = trailCell * scale;
        ctx.save();
        ctx.beginPath();
        ctx.rect(originX, originY, gridW * scale, gridH * scale);
        ctx.clip();
        ctx.drawImage(trails, originX, sy(trails.height * trailCell), trails.width * cell, trails.height * cell);
        ctx.restore();
    }
    ctx.drawImage(wallLayer, 0, 0);

    // Nests.
    const nestCount = f[i++];
    const nestsAt = i;
    for (let c = 0; c < nestCount; c++, i += 3) {
        ctx.beginPath();
        ctx.arc(sx(f[i]), sy(f[i + 1]), f[i + 2] * scale, 0, Math.PI * 2);
        ctx.fillStyle = ctx.strokeStyle = colonies[c].color;
        ctx.globalAlpha = 0.27;
        ctx.fill();
        ctx.globalAlpha = 1;
        ctx.lineWidth = 2 * ratio;
        ctx.stroke();
    }

    // Sugar on the ground and in nests, fading from white to black as it decays.
    const side = cube * unit;
    const sugarCount = f[i++];
    for (let n = 0; n < sugarCount; n++, i += 3) {
        ctx.fillStyle = grey(f[i + 2]);
        ctx.fillRect(sx(f[i]) - side / 2, sy(f[i + 1]) - side / 2, side, side);
    }

    const antCount = f[i++];
    const antsAt = i, antsEnd = i + antCount * ANT_FLOATS;
    drawAnts(f, antsAt, antsEnd, sx, sy, unit, side);
    i = antsEnd;

    // Fight sparks, growing and fading.
    ctx.strokeStyle = SPARK;
    ctx.lineWidth = 1.5 * unit;
    const sparkCount = f[i++];
    for (let n = 0; n < sparkCount; n++, i += 4) {
        const x = sx(f[i]), y = sy(f[i + 1]), age = f[i + 2], spin = f[i + 3];
        const inner = (2 + 6 * age) * unit, outer = inner + (5 * (1 - age) + 1) * unit;
        ctx.globalAlpha = Math.min(1, Math.max(0, 1 - age));
        ctx.beginPath();
        for (let k = 0; k < SPARK_LINES; k++) {
            const angle = spin + k * Math.PI * 2 / SPARK_LINES + (k % 2) * 0.3;
            const cos = Math.cos(angle), sin = Math.sin(angle);
            ctx.moveTo(x + cos * inner, y + sin * inner);
            ctx.lineTo(x + cos * outer, y + sin * outer);
        }
        ctx.stroke();
    }
    ctx.globalAlpha = 1;

    drawLabels(f, nestsAt, nestCount, sx, sy, scale, ratio, gridW * scale, originX, originY);
}

function drawLayers(pixelW, pixelH, gridW, gridH, scale, ratio, sx, sy) {
    for (const layer of [background, wallLayer]) {
        layer.width = pixelW; // also clears it
        layer.height = pixelH;
    }

    const g = background.getContext('2d');
    g.fillStyle = '#121216';
    g.fillRect(0, 0, pixelW, pixelH);
    g.fillStyle = '#1a1a1e';
    g.fillRect(sx(0), sy(gridH), gridW * scale, gridH * scale);
    g.lineWidth = 1;
    g.strokeStyle = '#24242a';
    g.beginPath();
    for (let x = GRID_SPACING; x < gridW; x += GRID_SPACING) { g.moveTo(sx(x), sy(0)); g.lineTo(sx(x), sy(gridH)); }
    for (let y = GRID_SPACING; y < gridH; y += GRID_SPACING) { g.moveTo(sx(0), sy(y)); g.lineTo(sx(gridW), sy(y)); }
    g.stroke();
    g.strokeStyle = '#5a5a64';
    g.lineWidth = ratio;
    g.strokeRect(sx(0) + ratio / 2, sy(gridH) + ratio / 2, gridW * scale - ratio, gridH * scale - ratio);

    const w = wallLayer.getContext('2d');
    w.strokeStyle = '#968c7d';
    w.lineCap = w.lineJoin = 'round';
    for (const wall of walls) {
        w.lineWidth = Math.max(1, wall.width * scale);
        w.beginPath();
        for (let p = 0; p < wall.points.length; p += 2) w.lineTo(sx(wall.points[p]), sy(wall.points[p + 1]));
        w.stroke();
    }
}

// One path per colony and colour, because a separate draw call per ant would be slow with thousands of them.
function drawAnts(f, from, to, sx, sy, unit, side) {
    const radius = 3 * unit, heading = 7 * unit, ring = 4 * unit, arm = 3.5 * unit;
    const bodies = colonies.map(() => new Path2D()), lines = colonies.map(() => new Path2D());
    const rings = new Path2D();

    ctx.strokeStyle = SPARK;
    ctx.lineWidth = 1.5 * unit;
    for (let i = from; i < to; i += ANT_FLOATS) {
        const x = sx(f[i]), y = sy(f[i + 1]);
        if (f[i + 5] < 0) {
            // A dead ant: a yellow X, fading out.
            ctx.globalAlpha = Math.min(1, Math.max(0, f[i + 6]));
            ctx.beginPath();
            ctx.moveTo(x - arm, y - arm); ctx.lineTo(x + arm, y + arm);
            ctx.moveTo(x - arm, y + arm); ctx.lineTo(x + arm, y - arm);
            ctx.stroke();
            continue;
        }
        const c = f[i + 4];
        bodies[c].moveTo(x + radius, y);
        bodies[c].arc(x, y, radius, 0, Math.PI * 2);
        lines[c].moveTo(x, y);
        lines[c].lineTo(x + f[i + 2] * heading, y - f[i + 3] * heading);
        if (f[i + 7]) {
            rings.moveTo(x + ring, y);
            rings.arc(x, y, ring, 0, Math.PI * 2);
        }
    }
    ctx.globalAlpha = 1;

    colonies.forEach((colony, c) => {
        ctx.strokeStyle = ctx.fillStyle = colony.color;
        ctx.stroke(lines[c]);
        ctx.fill(bodies[c]);
    });
    ctx.strokeStyle = '#fff';
    ctx.lineWidth = unit;
    ctx.stroke(rings);

    // Health bars for hurt ants, and carried sugar.
    const barW = 8 * unit, barH = 2 * unit;
    for (let i = from; i < to; i += ANT_FLOATS) {
        const health = f[i + 5], carried = f[i + 8];
        if (health < 0) continue;
        const x = sx(f[i]), y = sy(f[i + 1]);
        if (health < 1) {
            ctx.fillStyle = 'rgba(60, 20, 20, 0.63)';
            ctx.fillRect(x - barW / 2, y - 8 * unit, barW, barH);
            ctx.fillStyle = '#78dc5a';
            ctx.fillRect(x - barW / 2, y - 8 * unit, barW * health, barH);
        }
        if (carried >= 0) {
            ctx.fillStyle = grey(carried);
            ctx.fillRect(x + f[i + 2] * 5 * unit - side / 2, y - f[i + 3] * 5 * unit - side / 2, side, side);
        }
    }
}

function drawLabels(f, at, count, sx, sy, scale, ratio, worldW, originX, originY) {
    const size = 12 * ratio;
    const small = worldW < 600 * ratio; // only room for the names, not the traits
    ctx.font = `600 ${size}px system-ui, sans-serif`;
    ctx.textBaseline = 'top';
    ctx.lineJoin = 'round';
    ctx.lineWidth = 3 * ratio;
    ctx.strokeStyle = 'rgba(18, 18, 22, 0.8)'; // dark outline keeps the text readable over ants and trails
    for (let c = 0; c < count; c++, at += 3) {
        const { color } = colonies[c];
        const label = small ? colonies[c].label.split(' - ')[0] : colonies[c].label;
        const width = ctx.measureText(label).width;
        const gap = f[at + 2] * scale + 10 * ratio;
        const x = Math.max(originX + 2, Math.min(sx(f[at]) - width / 2, originX + worldW - width - 2));
        let y = sy(f[at + 1]) - gap - size;
        if (y < originY + 2) y = sy(f[at + 1]) + gap; // no room above, so go below
        ctx.strokeText(label, x, y);
        ctx.fillStyle = color;
        ctx.fillText(label, x, y);
    }
}

const GREYS = Array.from({ length: 32 }, (_, i) => { const v = Math.round(255 * i / 31); return `rgb(${v},${v},${v})`; });
const grey = freshness => GREYS[Math.round(Math.min(1, Math.max(0, freshness)) * 31)];

// ---- Saving settings ----

export function save(text) {
    try { localStorage.setItem(STORAGE_KEY, text); return true; }
    catch { return false; } // storage blocked or full
}

export function load() {
    try { return localStorage.getItem(STORAGE_KEY); }
    catch { return null; }
}

export function download(fileName, text) {
    const url = URL.createObjectURL(new Blob([text], { type: 'application/json' }));
    const link = document.createElement('a');
    link.href = url;
    link.download = fileName;
    link.click();
    setTimeout(() => URL.revokeObjectURL(url), 1000);
}
