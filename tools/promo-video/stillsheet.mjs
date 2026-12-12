// node stillsheet.mjs <v>  -> out/stills-<v>.png, a strip of out/still-<v>-*.png
import { createRequire } from 'node:module'
import { readdirSync, writeFileSync } from 'node:fs'
import { resolve } from 'node:path'
const require = createRequire(import.meta.url)
const { chromium } = require('../demo-video/node_modules/playwright')
const v = process.argv[2]
const files = readdirSync('out').filter((f) => f.startsWith(`still-${v}-`)).sort((a, b) => parseFloat(a.slice(v.length + 7)) - parseFloat(b.slice(v.length + 7)))
writeFileSync('out/stills.html', `<body style="margin:0;background:#000;display:flex;gap:6px">${files.map((f) => `<img src="file:///${resolve('out', f).replace(/\\/g, '/')}" style="width:270px">`).join('')}</body>`)
const b = await chromium.launch(); const p = await b.newPage({ viewport: { width: 276 * files.length, height: 480 } })
await p.goto('file:///' + resolve('out/stills.html').replace(/\\/g, '/')); await p.waitForTimeout(500)
await p.screenshot({ path: `out/stills-${v}.png` }); await b.close()
