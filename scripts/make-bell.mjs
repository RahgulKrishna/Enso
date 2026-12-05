// Makes Ensō's notification sound: a soft temple-bell "ding" (src/SmallSteps.Web/wwwroot/sounds/enso-bell.wav).
// Run: node scripts/make-bell.mjs
// A bell is a few inharmonic partials; the high ones fade fast, the low hum rings on.

import { writeFileSync, mkdirSync } from 'node:fs';

const rate = 44100, seconds = 2.6, base = 587.33; // D5
const partials = [   // [ratio to base, loudness, fade time in seconds]
    [0.5, 0.30, 1.60],   // hum
    [1.0, 1.00, 1.10],   // strike note
    [1.183, 0.35, 0.70],
    [1.506, 0.28, 0.55],
    [2.0, 0.22, 0.45],
    [2.74, 0.12, 0.25],
    [3.76, 0.06, 0.15],
];

const n = Math.floor(rate * seconds);
const samples = new Float32Array(n);
for (let i = 0; i < n; i++) {
    const t = i / rate;
    let v = 0;
    for (const [ratio, gain, fade] of partials) {
        const f = base * ratio;
        v += gain * Math.exp(-t / fade) * Math.sin(2 * Math.PI * f * t + ratio);
    }
    const attack = Math.min(1, t / 0.004);                       // no click at the start
    const tail = Math.min(1, (seconds - t) / 0.3);               // gentle end
    samples[i] = v * attack * tail;
}

const peak = samples.reduce((m, v) => Math.max(m, Math.abs(v)), 0);
const data = Buffer.alloc(n * 2);
for (let i = 0; i < n; i++) data.writeInt16LE(Math.round(samples[i] / peak * 0.85 * 32767), i * 2);

const header = Buffer.alloc(44);
header.write('RIFF', 0); header.writeUInt32LE(36 + data.length, 4); header.write('WAVE', 8);
header.write('fmt ', 12); header.writeUInt32LE(16, 16); header.writeUInt16LE(1, 20); header.writeUInt16LE(1, 22);
header.writeUInt32LE(rate, 24); header.writeUInt32LE(rate * 2, 28); header.writeUInt16LE(2, 32); header.writeUInt16LE(16, 34);
header.write('data', 36); header.writeUInt32LE(data.length, 40);

const dir = new URL('../src/SmallSteps.Web/wwwroot/sounds/', import.meta.url);
mkdirSync(dir, { recursive: true });
writeFileSync(new URL('enso-bell.wav', dir), Buffer.concat([header, data]));
console.log(`enso-bell.wav: ${seconds}s, ${Math.round((44 + data.length) / 1024)} KB`);
