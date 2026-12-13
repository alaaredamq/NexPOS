// Contact sheet of the guide's pages for one language: node guide-sheet.mjs en out/x.png today,sales
import { createRequire } from 'node:module'
import { writeFileSync } from 'node:fs'
const { chromium } = createRequire(import.meta.url)('../demo-video/node_modules/playwright')
const [, , lang, out, names] = process.argv
const html = `<body style="margin:0;background:#222;display:flex;gap:8px;align-items:flex-start;font:14px sans-serif;color:#fff">${names.split(',').map((n) => `<figure style="margin:0;width:390px;flex:none">${n}<img src="../shots/guide/${lang}/${n}.png" style="width:100%;max-height:1600px;object-fit:cover;object-position:top;display:block"></figure>`).join('')}</body>`
const f = new URL('./out/sheet.html', import.meta.url); writeFileSync(f, html)
const b = await chromium.launch(); const p = await b.newPage({ viewport: { width: names.split(',').length * 398, height: 600 } })
await p.goto(f.href); await p.waitForTimeout(600); await p.screenshot({ path: out, fullPage: true }); await b.close()
