// Contact sheet of shots/*.png for a quick look: node sheet.mjs out.png [names]
import { createRequire } from 'node:module'
import { readdirSync } from 'node:fs'
const require = createRequire(import.meta.url)
const { chromium } = require('../demo-video/node_modules/playwright')
const dir = new URL('./shots/', import.meta.url).href
const names = (process.argv[3] ? process.argv[3].split(',') : readdirSync(new URL('./shots/', import.meta.url)).filter((f) => f.endsWith('.png')).map((f) => f.slice(0, -4)))
const html = `<body style="margin:0;background:#222;display:grid;grid-template-columns:repeat(3,1fr);gap:6px;font:14px sans-serif;color:#fff">${names.map((n) => `<figure style="margin:0"><img src="${dir}${n}.png" style="width:100%;display:block"><figcaption>${n}</figcaption></figure>`).join('')}</body>`
const b = await chromium.launch(); const p = await b.newPage({ viewport: { width: 1500, height: 600 } })
const f = new URL('./out/sheet.html', import.meta.url); (await import('node:fs')).writeFileSync(f, html); await p.goto(f.href); await p.waitForTimeout(800)
await p.screenshot({ path: process.argv[2], fullPage: true }); await b.close()
