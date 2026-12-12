// Screenshots of the Flutter phone app (web build) for the phone-app promo.
// The web build is served from the Cloud's own origin (http://localhost:5191/m/) by intercepting requests, so the
// app talks to the local Cloud without CORS. Build it first (in a scratch copy with the web platform added):
//   flutter build web --release --dart-define=CLOUD_URL=http://localhost:5191 --base-href /m/
// Usage: node capture-app.mjs <path to build/web> [step=...]
import { createRequire } from 'node:module'
import { mkdirSync, readFileSync, existsSync } from 'node:fs'
import { join, extname } from 'node:path'
const require = createRequire(import.meta.url)
const { chromium } = require('../demo-video/node_modules/playwright')

const WEB = process.argv[2]
const OUT = new URL('./shots/app/', import.meta.url).pathname.replace(/^\/([A-Z]:)/, '$1')
mkdirSync(OUT, { recursive: true })
const types = { '.js': 'text/javascript', '.html': 'text/html', '.json': 'application/json', '.wasm': 'application/wasm', '.png': 'image/png', '.otf': 'font/otf', '.ttf': 'font/ttf', '.css': 'text/css', '.mjs': 'text/javascript' }

const browser = await chromium.launch()
const ctx = await browser.newContext({ viewport: { width: 390, height: 844 }, deviceScaleFactor: 3, isMobile: true, hasTouch: true, locale: process.env.LOCALE ?? 'en-US' })
await ctx.route('http://localhost:5191/m/**', (route) => {
  let p = new URL(route.request().url()).pathname.slice(3) || 'index.html'
  const f = join(WEB, decodeURIComponent(p))
  if (!existsSync(f) || p.endsWith('/')) return route.fulfill({ status: 200, contentType: 'text/html', body: readFileSync(join(WEB, 'index.html')) })
  route.fulfill({ status: 200, contentType: types[extname(f)] ?? 'application/octet-stream', body: readFileSync(f) })
})
const page = await ctx.newPage()
page.on('console', (m) => { if (m.type() === 'error') console.log('console:', m.text().slice(0, 200)) })
let n = 0
export async function snap(name, wait = 1200) { await page.waitForTimeout(wait); await page.screenshot({ path: `${OUT}${name ?? String(++n).padStart(2, '0')}.png` }); console.log('shot', name) }
const tap = async (x, y, wait = 700) => { await page.mouse.click(x, y); await page.waitForTimeout(wait) }
const type = async (s) => { await page.keyboard.type(s, { delay: 25 }) }

await page.goto('http://localhost:5191/m/')
await page.waitForTimeout(6000)
await snap('a-start')

// the steps run from a JSON list of [action, ...args] so the flow can be tuned without editing this file
const steps = JSON.parse(process.env.STEPS ?? '[]')
for (const [act, ...a] of steps) {
  if (act === 'tap') await tap(a[0], a[1], a[2])
  else if (act === 'type') await type(a[0])
  else if (act === 'key') { await page.keyboard.press(a[0]); await page.waitForTimeout(500) }
  else if (act === 'wait') await page.waitForTimeout(a[0])
  else if (act === 'scroll') { await page.mouse.move(195, 500); await page.mouse.wheel(0, a[0]); await page.waitForTimeout(800) }
  else if (act === 'snap') await snap(a[0], a[1])
}
await browser.close()
