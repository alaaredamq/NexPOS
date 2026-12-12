// Screenshots of the real app (demo data) for the promo video.
// Needs: the till at :5000 (seeded with --seed-demo), the client dev server at :5173, and for the phone shots
// the Cloud at :5191 with a phone login. Usage: node capture.mjs [only=pos,stock,...]
import { createRequire } from 'node:module'
import { mkdirSync } from 'node:fs'
const require = createRequire(import.meta.url)
const { chromium } = require('../demo-video/node_modules/playwright')

const APP = 'http://localhost:5173/app'
const OWNER = 'http://localhost:5191/owner/index.html'
const OUT = new URL('./shots/', import.meta.url).pathname.replace(/^\/([A-Z]:)/, '$1')
const only = (process.argv.find((a) => a.startsWith('only=')) ?? '').slice(5).split(',').filter(Boolean)
const want = (n) => only.length === 0 || only.includes(n)
mkdirSync(OUT, { recursive: true })

const HIDE = `
  [role=alert]:has(a[href$="/license"]) { display: none !important; }
  [data-sonner-toaster], .Toastify, [aria-live] [role=status]:has(button) { display: none !important; }
  * { caret-color: transparent !important; }
  ::-webkit-scrollbar { display: none; }
`

const browser = await chromium.launch()

async function till(lang = 'en') {
  const ctx = await browser.newContext({ viewport: { width: 1440, height: 900 }, deviceScaleFactor: 2, locale: lang === 'ar' ? 'ar' : 'en-US' })
  const page = await ctx.newPage()
  await page.goto(`${APP}/login`)
  await page.getByText('Layla Haddad', { exact: true }).first().click()
  for (const d of '1234') await page.getByRole('button', { name: d, exact: true }).click()
  await page.waitForURL((u) => !u.pathname.endsWith('/login'), { timeout: 15000 })
  await page.addStyleTag({ content: HIDE })
  return { ctx, page }
}

async function shot(page, name, { settle = 900, full = false } = {}) {
  await page.addStyleTag({ content: HIDE }).catch(() => {})
  await page.waitForTimeout(settle)
  await page.evaluate(() => document.querySelectorAll('img').forEach((i) => { if (i.complete && i.naturalWidth === 0) i.style.visibility = 'hidden' }))
  await page.screenshot({ path: `${OUT}${name}.png`, fullPage: full })
  console.log('shot', name)
}

async function go(page, path, settle) {
  await page.goto(`${APP}/${path}`, { waitUntil: 'networkidle' }).catch(() => {})
  await page.addStyleTag({ content: HIDE })
  await page.waitForTimeout(settle ?? 1200)
}

// ---------------- till, English ----------------
if (['pos', 'pay', 'receipt', 'sales', 'dashboard', 'stock', 'debts', 'purchases', 'pl', 'vat', 'expiry', 'expenses'].some(want)) {
  const { page } = await till()

  if (want('pos') || want('pay') || want('receipt')) {
    await go(page, 'pos')
    const clear = page.getByRole('button', { name: 'Clear Cart' })
    if (await clear.isEnabled().catch(() => false)) { await clear.click(); await page.keyboard.press('Enter').catch(() => {}) }
    for (const name of ['Arabic Coffee 250g', 'Akkawi Cheese (per kg)', 'Arabic Bread (Khubz) Pack', 'Apple Juice 1L', 'Arabic Bread (Khubz) Pack']) {
      await page.getByRole('list', { name: 'Product Catalog' }).getByText(name, { exact: true }).first().click()
      await page.waitForTimeout(350)
      // weighed items ask for a quantity
      const dlg = page.getByRole('dialog')
      if (await dlg.isVisible().catch(() => false)) {
        const input = dlg.getByRole('textbox').first()
        if (await input.isVisible().catch(() => false)) { await input.fill('0.75') }
        await dlg.getByRole('button', { name: /add|ok|confirm/i }).last().click().catch(() => page.keyboard.press('Enter'))
        await page.waitForTimeout(400)
      }
    }
    await shot(page, 'pos')
    if (want('pay') || want('receipt')) {
      await page.getByRole('button', { name: 'Checkout' }).click()
      await page.waitForTimeout(1200)
      await shot(page, 'pay')
      await page.getByRole('button', { name: 'Complete' }).click()
      await page.waitForTimeout(1500)
      await shot(page, 'receipt')
      await page.getByRole('button', { name: 'New sale' }).click()
    }
  }

  // a few more sales today so the owner screens have numbers
  if (want('sales')) {
    const baskets = [['Arabic Coffee 250g', 'Laundry Detergent 3kg'], ['Baklava Box 500g', 'Canned Tuna 160g', 'Labneh 500g'], ['Potato Chips 150g', 'Dish Soap 750ml'], ['Baklava Box 500g', 'Arabic Coffee 250g', 'Shampoo 400ml', 'Digestive Biscuits'], ['Labneh 500g', 'AA Batteries 4-Pack']]
    for (const basket of baskets) {
      await go(page, 'pos', 800)
      for (const name of basket) {
        const tile = page.getByRole('list', { name: 'Product Catalog' }).getByText(name, { exact: false }).first()
        if (await tile.isVisible().catch(() => false)) { await tile.click(); await page.waitForTimeout(300) }
      }
      await page.getByRole('button', { name: 'Checkout' }).click()
      await page.waitForTimeout(900)
      await page.getByRole('button', { name: 'Complete' }).click()
      await page.waitForTimeout(1500)
      await page.getByRole('button', { name: 'New sale' }).click().catch(() => {})
    }
    await go(page, 'settings/online', 1500)
    await page.getByRole('button', { name: 'Send now' }).click().catch(() => {})
    await page.waitForTimeout(5000)
    console.log('sales done')
  }

  if (want('dashboard')) { await go(page, 'dashboard', 2500); await shot(page, 'dashboard') }
  if (want('stock')) { await go(page, 'inventory/low-stock', 1500); await shot(page, 'stock') }
  if (want('debts')) {
    await go(page, 'customers', 1500)
    await shot(page, 'customers')
    const row = page.getByText('Karim Mansour', { exact: true }).first()
    if (await row.isVisible().catch(() => false)) {
      await row.click(); await page.waitForTimeout(1500)
      await shot(page, 'customer')
      const st = page.getByRole('link', { name: /statement/i }).or(page.getByRole('button', { name: /statement/i })).first()
      if (await st.isVisible().catch(() => false)) { await st.click(); await page.waitForTimeout(1800); await shot(page, 'statement') }
    }
  }
  if (want('purchases')) { await go(page, 'purchases', 1500); await shot(page, 'purchases') }
  if (want('expenses')) { await go(page, 'expenses', 1500); await shot(page, 'expenses') }
  if (want('pl')) { await go(page, 'reports/profit-loss', 2500); await shot(page, 'pl') }
  if (want('vat')) { await go(page, 'reports/vat', 2500); await shot(page, 'vat') }
  if (want('expiry')) { await go(page, 'expiry', 1500); await shot(page, 'expiry') }
}

// ---------------- till, Arabic ----------------
if (want('pos-ar')) {
  const { page } = await till()
  await go(page, 'pos')
  await page.getByRole('button', { name: 'عربي' }).click()
  await page.waitForTimeout(1500)
  for (const name of ['Arabic Coffee 250g', 'Apple Juice 1L']) {
    const tile = page.getByRole('list').getByText(name, { exact: false }).first()
    if (await tile.isVisible().catch(() => false)) { await tile.click(); await page.waitForTimeout(300) }
  }
  await shot(page, 'pos-ar')
  await page.getByRole('button', { name: 'EN', exact: true }).click() // leave the shared user setting in English
  await page.waitForTimeout(800)
}

// ---------------- owner website on a phone ----------------
if (['phone-signin', 'phone-today', 'phone-stock', 'phone-sales'].some(want)) {
  const ctx = await browser.newContext({ viewport: { width: 390, height: 844 }, deviceScaleFactor: 3, isMobile: true, hasTouch: true })
  const page = await ctx.newPage()
  await page.goto(OWNER)
  await page.waitForTimeout(800)
  await page.getByLabel(/email, phone or username/i).fill('layla@shop.test')
  await page.getByLabel(/^password$/i).fill('Correct horse 42 ☕')
  await shot(page, 'phone-signin', { settle: 400 })
  await page.keyboard.press('Enter')
  await page.waitForURL(/#today/, { timeout: 30000 })
  await page.waitForTimeout(2500)
  await shot(page, 'phone-today')
  for (const h of ['stock', 'sales']) {
    if (!want(`phone-${h}`)) continue
    await page.goto(`${OWNER}#${h}`); await page.waitForTimeout(2500)
    await shot(page, `phone-${h}`)
  }
}

await browser.close()
