// Renders the client guide (guide.html) for one language, then cuts one short clip per page from the same frames.
//   node render-guide.mjs en                     -> out/guide/CoduoPOS-App-Guide-EN.mp4 and out/guide/en/01-sign-in.mp4 ...
//   node render-guide.mjs ar stills=1.2,9.5      -> out/guide/still-ar-<t>.png only (stills=steps: one per explanation)
// Music: node music.mjs out/music-guide.wav --bars 100 --break 999 --drop 999 --calm
import { createRequire } from 'node:module'
import { spawn, spawnSync } from 'node:child_process'
import { mkdirSync, readFileSync } from 'node:fs'
import { fileURLToPath } from 'node:url'
const require = createRequire(import.meta.url)
const { chromium } = require('../demo-video/node_modules/playwright')
const ffmpeg = require('../demo-video/node_modules/ffmpeg-static')
const here = (p) => fileURLToPath(new URL(p, import.meta.url))

const lang = process.argv[2] === 'ar' ? 'ar' : 'en'
const stills = (process.argv.find((a) => a.startsWith('stills=')) ?? '').slice(7)
const FPS = 30
mkdirSync(here(`./out/guide/${lang}`), { recursive: true })

const browser = await chromium.launch()
const page = await browser.newPage({ viewport: { width: 1080, height: 1920 } })
page.on('pageerror', (e) => console.log('page error:', e.message))
await page.addInitScript(`window.SHOTS = ${readFileSync(here(`./shots/guide/guide-${lang}.json`), 'utf8')}`)
await page.goto(new URL(`./guide.html?lang=${lang}`, import.meta.url).href)
await page.evaluate(() => window.ready)
await page.waitForTimeout(400)
const { total, clips, times } = await page.evaluate(() => ({ total: window.TOTAL, clips: window.CLIPS, times: GUIDE.flatMap((p) => p.steps.map((_, i) => p.at + TITLE + i * STEP + 1.5)) }))

if (stills) {
  const list = stills === 'steps' ? times : stills.split(',').map(Number)
  for (const [i, t] of list.entries()) {
    await page.evaluate((t) => window.renderAt(t), t)
    await page.screenshot({ path: here(`./out/guide/still-${lang}-${String(i + 1).padStart(2, '0')}.png`) })
  }
  console.log(lang, total, 's;', list.length, 'stills')
  await browser.close()
  process.exit(0)
}

const music = here('./out/music-guide.wav'), full = here(`./out/guide/CoduoPOS-App-Guide-${lang.toUpperCase()}.mp4`)
const sound = (len) => `[1:a]atrim=0:${len},afade=t=in:d=0.3,afade=t=out:st=${len - 1.2}:d=1.2,loudnorm=I=-19:TP=-2:LRA=9[a]`
const enc = ['-c:v', 'libx264', '-preset', 'slow', '-crf', '20', '-pix_fmt', 'yuv420p', '-profile:v', 'high', '-movflags', '+faststart', '-c:a', 'aac', '-ar', '48000', '-b:a', '160k']
const t0 = Date.now()
const clipsOnly = process.argv.includes('clips') // cut the clips again from a finished full video
if (!clipsOnly) {
const ff = spawn(ffmpeg, ['-y', '-hide_banner', '-loglevel', 'error', '-f', 'image2pipe', '-framerate', String(FPS), '-c:v', 'mjpeg', '-i', '-', '-i', music,
  '-filter_complex', sound(total), '-map', '0:v', '-map', '[a]', ...enc, full], { stdio: ['pipe', 'inherit', 'inherit'] })
const frames = Math.round(total * FPS)
let key, jpg, drawn = 0
for (let f = 0; f < frames; f++) {
  const k = await page.evaluate((t) => window.renderAt(t), f / FPS)
  if (k !== key) { jpg = await page.screenshot({ type: 'jpeg', quality: 95 }); key = k; drawn++ }
  if (!ff.stdin.write(jpg)) await new Promise((r) => ff.stdin.once('drain', r))
  if (f % 600 === 0) console.log(`${lang} frame ${f}/${frames}, drawn ${drawn} (${((Date.now() - t0) / 1000).toFixed(0)} s)`)
}
ff.stdin.end()
await new Promise((r) => ff.on('close', r))
}
await browser.close()
// Each clip starts half a second in, past the fade from the page before: its first picture is what WhatsApp shows.
for (const [i, { id, at, d }] of clips.entries()) {
  const c = { id, at: at + 0.5, d: d - 0.5 }
  const out = here(`./out/guide/${lang}/${String(i + 1).padStart(2, '0')}-${c.id}.mp4`)
  const r = spawnSync(ffmpeg, ['-y', '-hide_banner', '-loglevel', 'error', '-ss', String(c.at), '-t', String(c.d), '-i', full, '-ss', '4', '-t', String(c.d), '-i', music,
    '-filter_complex', sound(c.d), '-map', '0:v', '-map', '[a]', ...enc, out], { stdio: 'inherit' })
  if (r.status) throw new Error('clip failed: ' + c.id)
}
console.log(`wrote ${full} (${total} s) and ${clips.length} clips in ${((Date.now() - t0) / 1000).toFixed(0)} s`)
