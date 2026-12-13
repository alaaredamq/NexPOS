// Screenshots of every page of the phone app, in English and Arabic, for the client guide (guide.html).
// Each page is taken at its full height (so the guide can scroll it) together with guide-<lang>.json: where every
// label and button sits, read from Flutter's accessibility tree, so the guide outlines the real thing.
//
// Needs the local Cloud at :5191 with a phone login, and the web build of the app (see capture-app.mjs).
//   LOGIN=... PASSWORD=... NOW=2026-12-12T16:20:00+02:00 node capture-guide.mjs <build/web> en|ar [setup|offline]
//   setup: sends a few changes first, so the Changes page has something to show. offline: sends one more (shop PC stopped).
import { createRequire } from 'node:module'
import { readFileSync, existsSync, mkdirSync, writeFileSync } from 'node:fs'
import { join, extname } from 'node:path'
const require = createRequire(import.meta.url)
const { chromium } = require('../demo-video/node_modules/playwright')

const [, , WEB, lang = 'en', mode = 'shots'] = process.argv
const T = (en, ar) => (lang === 'ar' ? ar : en)
const OUT = new URL(`./shots/guide/${lang}/`, import.meta.url).pathname.replace(/^\/([A-Z]:)/, '$1')
mkdirSync(OUT, { recursive: true })
const W = 390, VIEW = 756, NAV = 80
const types = { '.js': 'text/javascript', '.html': 'text/html', '.json': 'application/json', '.wasm': 'application/wasm', '.png': 'image/png', '.otf': 'font/otf', '.ttf': 'font/ttf', '.mjs': 'text/javascript' }

const browser = await chromium.launch()
const ctx = await browser.newContext({ viewport: { width: W, height: VIEW }, deviceScaleFactor: 2, locale: 'en-US' })
await ctx.route('http://localhost:5191/m/**', (route) => {
  const p = new URL(route.request().url()).pathname.slice(3) || 'index.html'
  let f = join(WEB, decodeURIComponent(p))
  if (!existsSync(f) || p.endsWith('/')) f = join(WEB, 'index.html')
  route.fulfill({ status: 200, contentType: types[extname(f)] ?? 'application/octet-stream', body: readFileSync(f) })
})
// the demo shop is on the Basic plan; the guide shows the supplier pages too, which come with Pro
// With NOW in the past, what the Cloud stamped after it (changes, "last sent") is moved back by SHIFT minutes to match.
const shift = (text) => !process.env.SHIFT ? text : text.replace(/"(20\d\d-\d\d-\d\dT[\d:.]+Z?)"/g, (all, iso) => {
  const d = new Date(iso.endsWith('Z') ? iso : iso + 'Z')
  return d > new Date(process.env.NOW) ? `"${new Date(d - process.env.SHIFT * 60000).toISOString()}"` : all
})
await ctx.route('http://localhost:5191/owner/v1/**', async (route) => {
  if (route.request().method() !== 'GET') return route.continue()
  const r = await route.fetch(); const body = await r.text()
  route.fulfill({ response: r, body: shift(body.replace(/"shopPlan":"Basic"/g, '"shopPlan":"Pro"')) })
})
const page = await ctx.newPage()
if (process.env.NOW) await page.clock.setSystemTime(new Date(process.env.NOW))
const wait = (ms) => page.waitForTimeout(ms)

const nodes = () => page.evaluate(() => [...document.querySelectorAll('flt-semantics, flt-semantics input, flt-semantics textarea')].map((n) => {
  const r = n.getBoundingClientRect()
  const own = n.getAttribute('aria-label') || [...n.childNodes].filter((c) => c.nodeType === 3 || c.tagName === 'SPAN').map((c) => c.textContent).join('|')
  if (!own) return null
  return { role: n.tagName === 'INPUT' || n.tagName === 'TEXTAREA' ? 'input' : n.getAttribute('role') ?? '', label: own.replace(/\n/g, ' / '), box: [r.x, r.y, r.width, r.height].map((v) => Math.round(v * 10) / 10) }
}).filter(Boolean))

async function find(text, { nth = 0, role } = {}) {
  for (let i = 0; i < 20; i++) {
    const hit = (await nodes()).filter((n) => n.label.includes(text) && (!role || n.role === role))[nth]
    if (hit) return hit
    await wait(300)
  }
  throw new Error(`not on screen: ${text}\n` + (await nodes()).map((n) => n.label).join('\n'))
}
async function tap(text, opt) {
  const n = await find(text, opt)
  await page.mouse.click(n.box[0] + n.box[2] / 2, n.box[1] + n.box[3] / 2)
  await wait(opt?.then ?? 1200)
}
async function fill(text, value) { await tap(text, { role: 'input', then: 250 }); await page.keyboard.press('Control+A'); await page.keyboard.type(value, { delay: 20 }); await wait(250) }
async function height(h) { await page.setViewportSize({ width: W, height: h }); await wait(700) }

const shots = {}
/** Takes the whole page: measures it in a very tall window, then shoots it at exactly that height. */
async function shot(name, { nav = false, top = 0, fixed = false, pad = 20, h = VIEW } = {}) {
  await page.mouse.move(W / 2, 1) // no hover effects or tooltips in the picture
  if (!fixed && h === VIEW) {
    await height(2600)
    await wait(600)
    const list = (await nodes()).filter((n) => n.role !== 'tab' && n.box[3] < 1200)
    const bottom = Math.max(...list.map((n) => n.box[1] + n.box[3]))
    h = Math.max(VIEW, Math.min(2400, Math.ceil(bottom + pad + (nav ? NAV : 0))))
  }
  await height(h)
  await wait(1200)
  await page.screenshot({ path: `${OUT}${name}.png` })
  shots[name] = { h, top, nav: nav ? NAV : 0, nodes: await nodes() }
  console.log('shot', lang, name, h)
  await height(VIEW)
}
const back = async () => { await page.keyboard.press('Escape'); await page.evaluate(() => history.length); const b = (await nodes()).find((n) => n.role === 'button' && /^(Back|رجوع)/.test(n.label)); if (b) await page.mouse.click(b.box[0] + b.box[2] / 2, b.box[1] + b.box[3] / 2); else await page.mouse.click(lang === 'ar' ? W - 28 : 28, 28); await wait(1100) }

await page.goto('http://localhost:5191/m/')
await wait(8000)
await page.evaluate(() => document.querySelector('flt-semantics-placeholder')?.click())
await wait(800)
if (lang === 'ar') await tap('عربي')
const shooting = mode === 'shots'
const inputs = page.locator('flt-semantics input')
await inputs.nth(0).click(); await wait(300); await page.keyboard.type(process.env.LOGIN, { delay: 20 }); await wait(250)
await inputs.nth(1).click(); await wait(300); await page.keyboard.type(process.env.PASSWORD, { delay: 20 }); await wait(400)
if (shooting) await shot('signin', { fixed: true })
await tap(T('Sign in', 'تسجيل الدخول'), { role: 'button' })
await wait(10000)

const tabs = { today: T('Today', 'اليوم'), sales: T('Sales', 'المبيعات'), stock: T('Stock', 'المخزون'), debts: T('Debts', 'الديون'), manage: T('Manage', 'إدارة') }
const tab = (k) => tap(tabs[k], { role: 'tab', then: 1500 })

if (process.env.DUMP) { for (const k of Object.keys(tabs)) { await tab(k); await height(2400); console.log('=====', k); console.log((await nodes()).map((n) => `${n.role} | ${n.label} | ${n.box}`).join('\n')); await height(VIEW) } await browser.close(); process.exit(0) }

const flow = await import('./guide-flow.mjs')
await flow.default({ page, tap, fill, find, shot, back, tab, T, wait, nodes, height, mode, shooting })
if (shooting) writeFileSync(`${OUT}../guide-${lang}.json`, JSON.stringify(shots))
await browser.close()
