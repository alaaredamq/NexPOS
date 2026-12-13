// Original backing track for the Coduo POS promo, synthesised from scratch (no samples, no third-party audio).
// 120 BPM, A harmonic minor (Hijaz flavour on the E chord), 26 bars = 52 s. Bars line up with the video scenes:
//   bar 0-1 intro (no drums) · 2-18 groove · 19 break + riser · 20-22 drop (phone scene) · 23-25 outro.
// Usage: node music.mjs out/music.wav [--bars 26] [--break 19] [--drop 20] [--prog 0123]
//   (the phone-app video uses: --bars 23 --break 17 --drop 18 --prog 1203)
//   --calm: soft kick and shaker only, no claps, risers or hits: sits under something people read (the client guide).
import { writeFileSync, mkdirSync } from 'node:fs'
import { dirname } from 'node:path'

const SR = 44100
const BPM = 120
const BEAT = 60 / BPM
const BAR = BEAT * 4
const arg = (name, def) => { const i = process.argv.indexOf('--' + name); return i > 0 ? process.argv[i + 1] : def }
const BARS = Number(arg('bars', 26))
const BREAK = Number(arg('break', 19))
const DROP = Number(arg('drop', 20))
const CALM = process.argv.includes('--calm')
const ORDER = arg('prog', '0123').split('').map(Number)
const LEN = Math.ceil((BARS * BAR + 1.5) * SR)
const out = process.argv[2] && !process.argv[2].startsWith('--') ? process.argv[2] : 'out/music.wav'

const L = new Float32Array(LEN)
const R = new Float32Array(LEN)
const verbIn = new Float32Array(LEN) // mono send to the reverb
const dlyInL = new Float32Array(LEN) // send to the ping-pong delay
const duck = new Float32Array(LEN).fill(1) // sidechain from the kick

let seed = 12345
const rnd = () => ((seed = (seed * 1103515245 + 12345) & 0x7fffffff) / 0x7fffffff) * 2 - 1
const midi = (n) => 440 * Math.pow(2, (n - 69) / 12)

function biquad(type, f, q) {
  const w = (2 * Math.PI * f) / SR, c = Math.cos(w), s = Math.sin(w), a = s / (2 * q)
  let b0, b1, b2
  if (type === 'lp') { b0 = (1 - c) / 2; b1 = 1 - c; b2 = (1 - c) / 2 }
  else if (type === 'hp') { b0 = (1 + c) / 2; b1 = -(1 + c); b2 = (1 + c) / 2 }
  else { b0 = a; b1 = 0; b2 = -a } // band-pass
  const a0 = 1 + a, a1 = -2 * c, a2 = 1 - a
  let x1 = 0, x2 = 0, y1 = 0, y2 = 0
  return (x) => {
    const y = (b0 * x + b1 * x1 + b2 * x2 - a1 * y1 - a2 * y2) / a0
    x2 = x1; x1 = x; y2 = y1; y1 = y
    return y
  }
}

function add(i, l, r, verb = 0, dly = 0) {
  if (i < 0 || i >= LEN) return
  L[i] += l; R[i] += r
  verbIn[i] += (l + r) * 0.5 * verb
  dlyInL[i] += (l + r) * 0.5 * dly
}

// ---------- instruments ----------
function kick(t, gain = 1) {
  const s0 = Math.round(t * SR), n = Math.round(0.45 * SR)
  let ph = 0
  for (let k = 0; k < n; k++) {
    const tt = k / SR
    const f = 45 + 120 * Math.exp(-tt / 0.035)
    ph += (2 * Math.PI * f) / SR
    const env = Math.exp(-tt / 0.16) * Math.min(1, k / 30)
    const click = k < 200 ? rnd() * 0.25 * (1 - k / 200) : 0
    const v = (Math.sin(ph) * env + click) * 0.95 * gain
    add(s0 + k, v, v)
  }
  for (let k = 0; k < Math.round(0.32 * SR); k++) {
    const i = s0 + k
    if (i < LEN) duck[i] = Math.min(duck[i], 1 - 0.62 * Math.exp(-(k / SR) / 0.09))
  }
}

function clap(t, gain = 1) {
  const s0 = Math.round(t * SR), bp = biquad('bp', 1500, 0.9), n = Math.round(0.3 * SR)
  for (let k = 0; k < n; k++) {
    const tt = k / SR
    let env = 0
    for (const o of [0, 0.011, 0.022]) if (tt >= o) env = Math.max(env, Math.exp(-(tt - o) / (o === 0.022 ? 0.09 : 0.008)))
    const v = bp(rnd()) * env * 0.85 * gain
    add(s0 + k, v * 0.9, v, 0.35)
  }
}

function hat(t, open = false, gain = 1, pan = 0.2) {
  const s0 = Math.round(t * SR), hp = biquad('hp', 7500, 0.7), hp2 = biquad('hp', 9000, 0.7)
  const dec = open ? 0.16 : 0.03, n = Math.round(dec * 6 * SR)
  for (let k = 0; k < n; k++) {
    const v = hp2(hp(rnd())) * Math.exp(-(k / SR) / dec) * (open ? 0.22 : 0.16) * gain
    add(s0 + k, v * (1 - pan), v * (1 + pan), open ? 0.1 : 0)
  }
}

function shaker(t, gain = 1) {
  const s0 = Math.round(t * SR), bp = biquad('bp', 5200, 1.5), n = Math.round(0.08 * SR)
  for (let k = 0; k < n; k++) {
    const tt = k / SR
    const v = bp(rnd()) * Math.min(1, tt / 0.012) * Math.exp(-tt / 0.03) * 0.18 * gain
    add(s0 + k, v * 1.2, v * 0.8)
  }
}

function bass(t, note, dur, gain = 1) {
  const s0 = Math.round(t * SR), n = Math.round(dur * SR), f = midi(note)
  const lp = biquad('lp', 380, 1.1)
  let ph = 0
  for (let k = 0; k < n; k++) {
    const tt = k / SR
    ph += f / SR
    const saw = 2 * (ph % 1) - 1
    const sub = Math.sin(2 * Math.PI * ph)
    const env = Math.min(1, tt / 0.004) * Math.min(1, (dur - tt) / 0.02) * (0.65 + 0.35 * Math.exp(-tt / 0.08))
    const v = (lp(saw) * 0.55 + sub * 0.6) * env * 0.5 * gain
    add(s0 + k, v, v)
  }
}

function pad(t, notes, dur, gain = 1, cutoff = 1400) {
  const s0 = Math.round(t * SR), n = Math.round(dur * SR)
  const voices = []
  for (const note of notes) for (const d of [-0.11, 0, 0.12]) voices.push({ f: midi(note) * Math.pow(2, d / 12), ph: Math.random(), pan: d * 4 })
  const lpL = biquad('lp', cutoff, 0.7), lpR = biquad('lp', cutoff, 0.7)
  for (let k = 0; k < n; k++) {
    const tt = k / SR
    let l = 0, r = 0
    for (const v of voices) {
      v.ph += v.f / SR
      const s = 2 * (v.ph % 1) - 1
      l += s * (1 - v.pan); r += s * (1 + v.pan)
    }
    const env = Math.min(1, tt / 0.25) * Math.min(1, (dur - tt) / 0.3)
    const g = (0.05 / voices.length) * 3 * env * gain
    add(s0 + k, lpL(l) * g, lpR(r) * g, 0.4)
  }
}

function pluck(t, note, gain = 1, pan = 0) {
  const s0 = Math.round(t * SR), n = Math.round(0.5 * SR), f = midi(note)
  const lp = biquad('lp', 3200, 0.9)
  let ph = 0
  for (let k = 0; k < n; k++) {
    const tt = k / SR
    ph += f / SR
    const tri = 1 - 4 * Math.abs((ph % 1) - 0.5)
    const sq = (ph % 1) < 0.5 ? 1 : -1
    const env = Math.min(1, tt / 0.002) * Math.exp(-tt / 0.13)
    const v = lp(tri * 0.7 + sq * 0.18) * env * 0.17 * gain
    add(s0 + k, v * (1 - pan), v * (1 + pan), 0.25, 0.55)
  }
}

// a qanun-ish trill: bright pluck with a fast decay, used for the Hijaz ornaments
function ping(t, note, gain = 1) {
  const s0 = Math.round(t * SR), n = Math.round(0.35 * SR), f = midi(note)
  let ph = 0
  for (let k = 0; k < n; k++) {
    const tt = k / SR
    ph += f / SR
    const v = (Math.sin(2 * Math.PI * ph) + 0.3 * Math.sin(4 * Math.PI * ph) + 0.12 * Math.sin(6 * Math.PI * ph)) * Math.exp(-tt / 0.09) * 0.1 * gain
    add(s0 + k, v * 0.7, v * 1.3, 0.3, 0.4)
  }
}

function riser(t0, dur, gain = 1) {
  const s0 = Math.round(t0 * SR), n = Math.round(dur * SR)
  for (let k = 0; k < n; k++) {
    const p = k / n
    const f = 400 + 7000 * p * p
    // cheap moving band-pass: rebuild every 256 samples
    if (k % 256 === 0) riser.bp = biquad('bp', f, 2.5)
    const v = riser.bp(rnd()) * p * p * 0.5 * gain
    add(s0 + k, v, v, 0.5)
  }
}

function impact(t, gain = 1) {
  const s0 = Math.round(t * SR), n = Math.round(1.8 * SR), lp = biquad('lp', 2500, 0.7)
  let ph = 0
  for (let k = 0; k < n; k++) {
    const tt = k / SR
    ph += (40 + 60 * Math.exp(-tt / 0.1)) / SR
    const v = (Math.sin(2 * Math.PI * ph) * Math.exp(-tt / 0.5) * 0.6 + lp(rnd()) * Math.exp(-tt / 0.25) * 0.25) * gain
    add(s0 + k, v, v, 0.6)
  }
}

// ---------- arrangement ----------
const prog = [
  { root: 45, chord: [57, 60, 64], arp: [69, 72, 76, 72, 81, 76, 72, 76] }, // Am
  { root: 41, chord: [57, 60, 65], arp: [69, 72, 77, 72, 81, 77, 72, 77] }, // F
  { root: 43, chord: [55, 59, 62], arp: [67, 71, 74, 71, 79, 74, 71, 74] }, // G
  { root: 40, chord: [56, 59, 64], arp: [68, 71, 76, 71, 77, 76, 71, 68] }, // E (G#, F = Hijaz colour)
]

const swing = (step) => (step % 2 === 1 ? 0.018 : 0)

for (let bar = 0; bar < BARS; bar++) {
  const t0 = bar * BAR
  const c = prog[ORDER[bar % 4]]
  const intro = bar < 2
  const brk = bar === BREAK
  const outro = bar >= BARS - 3
  const drums = !intro && !brk && bar < BARS - 2
  const lastBar = bar === BARS - 1

  // pad: filtered open in the intro, full in the groove, gentle in the outro
  if (!lastBar) pad(t0, c.chord, BAR + 0.1, intro ? 0.9 : outro ? 0.8 : 1, intro ? 600 + bar * 500 : brk ? 900 : 1500)

  if (drums && CALM) {
    for (const b of [0, 2]) kick(t0 + b * BEAT, 0.45)
    if (bar % 8 >= 4) for (let s = 2; s < 16; s += 4) shaker(t0 + (s * BEAT) / 4, 0.7)
  } else if (drums) {
    for (let b = 0; b < 4; b++) kick(t0 + b * BEAT, bar === DROP && b === 0 ? 1.1 : 1)
    clap(t0 + BEAT, 0.9); clap(t0 + 3 * BEAT, 0.9)
    for (let s = 0; s < 16; s++) {
      const tt = t0 + (s * BEAT) / 4 + swing(s)
      if (s % 4 === 2) hat(tt, true, 1, 0.3)
      else hat(tt, false, s % 2 ? 0.6 : 1, -0.25)
      if (bar >= 6 && s % 2 === 1) shaker(tt, 0.8)
    }
    if (bar % 4 === 3) for (let s = 12; s < 16; s++) clap(t0 + (s * BEAT) / 4, 0.25 + (s - 12) * 0.1) // fill into the next phrase
  }

  // bass: house off-beats, a pickup on the last 16th
  if (!intro && !lastBar) {
    for (let b = 0; b < 4; b++) bass(t0 + b * BEAT + BEAT / 2, c.root, BEAT * 0.42, brk ? 0.5 : outro ? 0.7 : 1)
    if (!brk && !outro) bass(t0 + 3.75 * BEAT, c.root + 12, BEAT * 0.2, 0.7)
  }

  // arp pluck on 8ths (16ths in the drop)
  if (!lastBar) {
    const sixteenth = !CALM && bar >= DROP && bar <= DROP + 2 && !outro
    const steps = sixteenth ? 16 : 8
    for (let s = 0; s < steps; s++) {
      const note = c.arp[sixteenth ? s % 8 : s]
      const tt = t0 + (s * BAR) / steps + swing(s)
      pluck(tt, note + (sixteenth && s >= 8 ? 12 : 0), intro ? 0.7 : sixteenth ? 0.75 : 1, s % 2 ? 0.35 : -0.35)
    }
  }

  // Hijaz ornament (G#-A-B-C trill) at the end of every E bar from bar 7
  if (ORDER[bar % 4] === 3 && bar >= 7 && !brk && !outro) {
    const orn = [80, 81, 83, 84, 83, 81, 80, 81]
    orn.forEach((n, k) => ping(t0 + 3 * BEAT + (k * BEAT) / 8, n, 0.9))
  }

  if (CALM && !lastBar) continue
  if (bar === 1) riser(t0 + BEAT * 1, BEAT * 3, 0.8)
  if (bar === BREAK) riser(t0, BAR, 1)
  if (bar === 2 || bar === DROP) impact(t0, bar === DROP ? 0.9 : 0.7)
  if (lastBar) {
    pad(t0, [57, 60, 64, 69], BAR + 1.4, 1, 1200)
    ping(t0, 81, 1.2); ping(t0 + 0.12, 84, 1); ping(t0 + 0.24, 88, 0.9)
    impact(t0, 0.5)
  }
}

// ---------- effects ----------
// ping-pong delay, 3/16 note
const d = Math.round(((BEAT * 3) / 4) * SR)
const dl = new Float32Array(LEN), dr = new Float32Array(LEN)
for (let i = 0; i < LEN; i++) {
  const inp = dlyInL[i]
  dl[i] = inp + (i >= d ? dr[i - d] * 0.45 : 0)
  dr[i] = i >= d ? dl[i - d] * 0.8 : 0
}
// Schroeder reverb
function reverb(input) {
  const combs = [1557, 1617, 1491, 1422].map((len) => ({ buf: new Float32Array(len), i: 0, fb: 0.78, lp: 0 }))
  const aps = [225, 556].map((len) => ({ buf: new Float32Array(len), i: 0 }))
  const o = new Float32Array(LEN)
  for (let n = 0; n < LEN; n++) {
    let s = 0
    for (const c of combs) {
      const y = c.buf[c.i]
      c.lp = y * 0.7 + c.lp * 0.3
      c.buf[c.i] = input[n] + c.lp * c.fb
      c.i = (c.i + 1) % c.buf.length
      s += y
    }
    for (const a of aps) {
      const b = a.buf[a.i]
      const y = -s + b
      a.buf[a.i] = s + b * 0.5
      a.i = (a.i + 1) % a.buf.length
      s = y
    }
    o[n] = s * 0.25
  }
  return o
}
const verb = reverb(verbIn)

// mix: sidechain the musical parts, then soft-clip and normalise
const total = BARS * BAR + 1.5
let peak = 0
const mixL = new Float32Array(LEN), mixR = new Float32Array(LEN)
for (let i = 0; i < LEN; i++) {
  const t = i / SR
  const fadeIn = Math.min(1, t / 0.6)
  const fadeOut = Math.min(1, (total - t) / 1.2)
  const g = fadeIn * fadeOut
  const dk = duck[i]
  let l = L[i] * (0.55 + 0.45 * dk) + (dl[i] * 0.5 + verb[i]) * dk
  let r = R[i] * (0.55 + 0.45 * dk) + (dr[i] * 0.5 + verb[i] * 0.95) * dk
  l = Math.tanh(l * 1.15) * g
  r = Math.tanh(r * 1.15) * g
  mixL[i] = l; mixR[i] = r
  peak = Math.max(peak, Math.abs(l), Math.abs(r))
}
const norm = 0.89 / peak

const buf = Buffer.alloc(44 + LEN * 4)
buf.write('RIFF', 0); buf.writeUInt32LE(36 + LEN * 4, 4); buf.write('WAVE', 8)
buf.write('fmt ', 12); buf.writeUInt32LE(16, 16); buf.writeUInt16LE(1, 20); buf.writeUInt16LE(2, 22)
buf.writeUInt32LE(SR, 24); buf.writeUInt32LE(SR * 4, 28); buf.writeUInt16LE(4, 32); buf.writeUInt16LE(16, 34)
buf.write('data', 36); buf.writeUInt32LE(LEN * 4, 40)
for (let i = 0; i < LEN; i++) {
  buf.writeInt16LE(Math.round(Math.max(-1, Math.min(1, mixL[i] * norm)) * 32767), 44 + i * 4)
  buf.writeInt16LE(Math.round(Math.max(-1, Math.min(1, mixR[i] * norm)) * 32767), 46 + i * 4)
}
mkdirSync(dirname(out), { recursive: true })
writeFileSync(out, buf)
console.log(`wrote ${out}: ${(LEN / SR).toFixed(1)} s, peak before normalise ${peak.toFixed(2)}`)
