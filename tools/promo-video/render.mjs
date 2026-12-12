// Renders promo.html frame by frame into an MP4 with the music track.
//   node render.mjs features            -> out/CoduoPOS-Features.mp4  (music: out/music-features.wav)
//   node render.mjs app                 -> out/CoduoPOS-PhoneApp.mp4  (music: out/music-app.wav)
//   node render.mjs features stills=1,5,9.5   -> out/still-<v>-<t>.png only
import { createRequire } from 'node:module'
import { spawn } from 'node:child_process'
import { fileURLToPath } from 'node:url'
const require = createRequire(import.meta.url)
const { chromium } = require('../demo-video/node_modules/playwright')
const ffmpeg = require('../demo-video/node_modules/ffmpeg-static')

const v = process.argv[2] ?? 'features'
const stills = (process.argv.find((a) => a.startsWith('stills=')) ?? '').slice(7).split(',').filter(Boolean).map(Number)
const FPS = Number(process.env.FPS ?? 30)
const here = (p) => fileURLToPath(new URL(p, import.meta.url))
const name = v === 'app' ? 'CoduoPOS-PhoneApp' : 'CoduoPOS-Features'

const browser = await chromium.launch()
const page = await browser.newPage({ viewport: { width: 1080, height: 1920 }, deviceScaleFactor: 1 })
await page.goto(new URL(`./promo.html?v=${v}`, import.meta.url).href)
await page.evaluate(() => window.ready)
await page.waitForTimeout(500)
const total = await page.evaluate(() => window.TOTAL)

if (stills.length) {
  for (const t of stills) {
    await page.evaluate((t) => window.renderAt(t), t)
    await page.screenshot({ path: here(`./out/still-${v}-${t}.png`) })
  }
  console.log('stills', stills.join(', '))
  await browser.close()
  process.exit(0)
}

const frames = Math.round(total * FPS)
const ff = spawn(ffmpeg, ['-y', '-hide_banner', '-loglevel', 'error',
  '-f', 'image2pipe', '-framerate', String(FPS), '-c:v', 'mjpeg', '-i', '-',
  '-i', here(`./out/music-${v}.wav`),
  '-filter_complex', `[1:a]atrim=0:${total},afade=t=out:st=${total - 1.2}:d=1.2,loudnorm=I=-14:TP=-1.5:LRA=9[a]`,
  '-map', '0:v', '-map', '[a]',
  '-c:v', 'libx264', '-preset', 'slow', '-crf', '18', '-pix_fmt', 'yuv420p', '-profile:v', 'high', '-movflags', '+faststart',
  '-c:a', 'aac', '-ar', '48000', '-b:a', '192k', '-shortest', here(`./out/${name}.mp4`)], { stdio: ['pipe', 'inherit', 'inherit'] })

const t0 = Date.now()
for (let f = 0; f < frames; f++) {
  await page.evaluate((t) => window.renderAt(t), f / FPS)
  const jpg = await page.screenshot({ type: 'jpeg', quality: 92 })
  if (!ff.stdin.write(jpg)) await new Promise((r) => ff.stdin.once('drain', r))
  if (f % 150 === 0) console.log(`frame ${f}/${frames} (${((Date.now() - t0) / 1000).toFixed(0)} s)`)
}
ff.stdin.end()
await new Promise((r) => ff.on('close', r))
await browser.close()
console.log(`wrote out/${name}.mp4 (${total} s, ${frames} frames) in ${((Date.now() - t0) / 1000).toFixed(0)} s`)
