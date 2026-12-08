// Motion for the console. One rule makes the cards reliable: a page's cards are children of <Stagger>, and motion plays them one
// after the other from a single timeline, every time the page mounts (no scroll observers, no reload races).
import { createContext, useContext, useEffect, useRef, useState, type ReactNode } from 'react'
import { motion, type Variants } from 'motion/react'

const calm = typeof matchMedia !== 'undefined' && matchMedia('(prefers-reduced-motion: reduce)').matches
export const reducedMotion = calm
export const EASE = [0.2, 0.8, 0.2, 1] as const

// ---------------------------------------------------------------- full or lite
/** Frosted glass over a moving sky means every card is blurred again on every frame. A device that cannot keep up gets the lite
 *  look (html.fx-lite, console.css): the same sky, motion and cards, but the glass is tinted instead of blurred, the cards rise
 *  without the blur and the star field is lighter. Chosen once: by the device (few cores, little memory, data saver) or, failing
 *  that, by watching the first seconds of frames (watchFrames). ?fx=lite or ?fx=full in the address sets it for this browser. */
const FX_KEY = 'coduo.fx'
const liteSubs = new Set<() => void>()
export const fx = { lite: false }
function setLite(on: boolean, remember: boolean) {
  if (remember) try { localStorage.setItem(FX_KEY, on ? 'lite' : 'full') } catch { /* private mode */ }
  if (fx.lite === on) return
  fx.lite = on
  document.documentElement.classList.toggle('fx-lite', on)
  liteSubs.forEach((f) => f())
}
let measured = false
if (typeof window !== 'undefined') {
  let pick: string | null = null
  try {
    pick = location.search.match(/[?&]fx=(lite|full)\b/)?.[1] ?? null
    if (pick) localStorage.setItem(FX_KEY, pick)
    else pick = localStorage.getItem(FX_KEY)
  } catch { /* private mode */ }
  const n = navigator as Navigator & { deviceMemory?: number; connection?: { saveData?: boolean } }
  const weak = (n.hardwareConcurrency || 8) <= 4 || (n.deviceMemory ?? 8) <= 4 || !!n.connection?.saveData
  measured = pick !== null || weak
  setLite(pick ? pick === 'lite' : weak, false)
}

/** Watches ~2.5 s of frames once (after the opening, while the cards enter): too slow, and the console turns lite for good. */
export function watchFrames() {
  if (measured || calm) return
  measured = true
  const times: number[] = []
  let start = 0, last = 0, raf = 0
  const stop = () => { cancelAnimationFrame(raf); document.removeEventListener('visibilitychange', stop) }
  document.addEventListener('visibilitychange', stop) // a hidden tab has no frames to judge
  const tick = (now: number) => {
    if (!start) start = now
    else times.push(now - last)
    last = now
    if (now - start < 2500) { raf = requestAnimationFrame(tick); return }
    stop()
    const sorted = [...times].sort((a, b) => a - b), median = sorted[sorted.length >> 1] ?? 0
    const slow = times.filter((t) => t > 50).length / Math.max(1, times.length)
    if (median > 28 || slow > 0.2) setLite(true, true)
  }
  raf = requestAnimationFrame(tick)
}

// ---------------------------------------------------------------- "go" gate: held while the opening plays
const Gate = createContext(true)
export const GateProvider = Gate.Provider
export const useGate = () => useContext(Gate)

// ---------------------------------------------------------------- staggered cards
const container: Variants = {
  hidden: {},
  show: { transition: { staggerChildren: calm ? 0 : 0.085, delayChildren: calm ? 0 : 0.05 } },
}
const child: Variants = calm
  ? { hidden: { opacity: 1 }, show: { opacity: 1 } }
  : {
    hidden: { opacity: 0, y: 26, scale: 0.985, filter: 'blur(6px)' },
    show: { opacity: 1, y: 0, scale: 1, filter: 'blur(0px)', transition: { duration: 0.75, ease: EASE }, transitionEnd: { filter: 'none', transform: 'none' } },
  }
// Lite: the same rise, without the blur (a blurred glass card is redrawn whole on every frame of it).
const childLite: Variants = calm ? child : {
  hidden: { opacity: 0, y: 26, scale: 0.985 },
  show: { opacity: 1, y: 0, scale: 1, transition: { duration: 0.75, ease: EASE }, transitionEnd: { transform: 'none' } },
}

/** Every direct <Item> inside enters in order. Nest a <Stagger as="div" className="g"> for a grid row: it counts as one step. */
export function Stagger({ children, className, as = 'div' }: { children: ReactNode; className?: string; as?: 'div' | 'section' }) {
  const go = useGate()
  const M = as === 'section' ? motion.section : motion.div
  return <M className={className} variants={container} initial="hidden" animate={go ? 'show' : 'hidden'}>{children}</M>
}

type ItemProps = {
  children: ReactNode; className?: string; as?: 'div' | 'section' | 'form'; id?: string; style?: React.CSSProperties
  onSubmit?: (e: React.FormEvent<HTMLFormElement>) => void; 'aria-labelledby'?: string
}
export function Item({ children, className, as = 'section', onSubmit, ...rest }: ItemProps) {
  const v = fx.lite ? childLite : child
  if (as === 'form') return <motion.form className={className} variants={v} onSubmit={onSubmit} {...rest}>{children}</motion.form>
  const M = as === 'div' ? motion.div : motion.section
  return <M className={className} variants={v} {...rest}>{children}</M>
}

/** A row in a list: slides in from the start side, a little after the one before. */
export const rowMotion = (i: number) => calm ? {} : ({
  initial: { opacity: 0, x: -16 },
  animate: { opacity: 1, x: 0 },
  transition: { duration: 0.55, ease: EASE, delay: 0.15 + Math.min(i, 14) * 0.045 },
})

// ---------------------------------------------------------------- numbers that count up
/** Counts from 0 (first time) or from the old value (when it changes) to `value`, formatted by `format`. */
export function CountUp({ value, format = (n) => Math.round(n).toLocaleString('en-US'), delay = 0.25, duration = 1.5 }:
  { value: number; format?: (n: number) => string; delay?: number; duration?: number }) {
  const go = useGate()
  const el = useRef<HTMLDataElement>(null)
  const from = useRef(calm ? value : 0)
  const fmt = useRef(format)
  fmt.current = format
  // The figure is written straight into its element on each frame: a page of counters re-rendering React 60 times a second
  // was a good part of the stutter while a page enters.
  useEffect(() => {
    const node = el.current
    if (calm || !go || !node) return
    const start = performance.now() + delay * 1000, a = from.current, b = value
    let raf = 0, text = ''
    const tick = (now: number) => {
      const t = Math.max(0, Math.min(1, (now - start) / (duration * 1000)))
      const e = t >= 1 ? 1 : 1 - Math.pow(2, -10 * t)
      const next = fmt.current(a + (b - a) * e)
      if (next !== text) node.textContent = text = next
      if (t < 1) raf = requestAnimationFrame(tick)
      else from.current = b
    }
    raf = requestAnimationFrame(tick)
    return () => { cancelAnimationFrame(raf); from.current = b }
  }, [value, go, delay, duration])
  // A <data> (not a span) so no stylesheet rule for spans inside figures ever catches it.
  return <data ref={el} value={value}>{format(calm ? value : from.current)}</data>
}

// ---------------------------------------------------------------- the pointer, shared
export const pointer = { x: -1e4, y: -1e4 }
const pointerSubs = new Set<() => void>()
if (typeof window !== 'undefined' && !calm) {
  let queued = false
  addEventListener('pointermove', (e) => {
    pointer.x = e.clientX; pointer.y = e.clientY
    if (!queued) { queued = true; requestAnimationFrame(() => { queued = false; pointerSubs.forEach((f) => f()) }) }
  }, { passive: true })
  document.documentElement.addEventListener('pointerleave', () => { pointer.x = pointer.y = -1e4; pointerSubs.forEach((f) => f()) })
}
export const onPointer = (f: () => void) => { pointerSubs.add(f); return () => { pointerSubs.delete(f) } }

/** Glass edges light up near the pointer (cloud.css reads --mx/--my). */
export function useGlassLight() {
  useEffect(() => {
    // The light is 240px wide: only a card the pointer is near needs it, and one it has left needs it put out once. Every rect is
    // read before anything is written, so the page is laid out once per move instead of once per card.
    const lit = new WeakSet<HTMLElement>()
    const R = 260
    return onPointer(() => {
      const cards = [...document.querySelectorAll<HTMLElement>('.card, .list, .auth .form .box')]
      const rects = cards.map((el) => el.getBoundingClientRect())
      cards.forEach((el, i) => {
        const r = rects[i]
        if (pointer.x > r.left - R && pointer.x < r.right + R && pointer.y > r.top - R && pointer.y < r.bottom + R) {
          el.style.setProperty('--mx', (pointer.x - r.left).toFixed(0) + 'px')
          el.style.setProperty('--my', (pointer.y - r.top).toFixed(0) + 'px')
          lit.add(el)
        } else if (lit.delete(el)) {
          el.style.removeProperty('--mx'); el.style.removeProperty('--my')
        }
      })
    })
  }, [])
}

// ---------------------------------------------------------------- the cloud mark, with a face that follows the pointer
const CLOUD = 'M-20 18A14 14 0 0 1 -20.97 -9.97A19 19 0 0 1 16.43 -13.6A16 16 0 0 1 20 18Z'
export const CLOUD_PATH = CLOUD

/** The eyes look toward the pointer (up to 8 units sideways, 6 up and down) and the cloud leans and turns with them, eased. */
export function useFace(shut = false) {
  const face = useRef<SVGGElement>(null)
  const eyes = useRef<SVGGElement>(null)
  useEffect(() => {
    if (calm) return
    let x = 0, y = 0, tx = 0, ty = 0, raf = 0, running = false
    const step = () => {
      x += (tx - x) * 0.14; y += (ty - y) * 0.14
      if (eyes.current) eyes.current.style.transform = `translate(${(x * 8).toFixed(2)}px, ${(y * 6).toFixed(2)}px)`
      if (face.current) face.current.style.transform = `translate(${(x * 2.4).toFixed(2)}px, ${(y * 1.8).toFixed(2)}px) rotate(${(x * 7).toFixed(2)}deg)`
      running = Math.abs(tx - x) > 0.005 || Math.abs(ty - y) > 0.005
      if (running) raf = requestAnimationFrame(step)
    }
    const aim = () => {
      const el = face.current
      if (!el || shut || pointer.x < -1e3) { tx = ty = 0 } else {
        const r = el.getBoundingClientRect()
        const dx = pointer.x - (r.left + r.width / 2), dy = pointer.y - (r.top + r.height / 2)
        const d = Math.hypot(dx, dy) || 1, k = Math.min(1, d / 220)
        tx = (dx / d) * k; ty = (dy / d) * k
      }
      if (!running) { running = true; raf = requestAnimationFrame(step) }
    }
    aim()
    const off = onPointer(aim)
    return () => { off(); cancelAnimationFrame(raf) }
  }, [shut])
  return { face, eyes }
}

/** The mark alone (rail, sign-in). `frame`/`eye` colours come from CSS so both themes work. */
export function CloudMark({ className, shut = false }: { className?: string; shut?: boolean }) {
  const { face, eyes } = useFace(shut)
  return (
    <svg className={className} viewBox="-138 -146 276 276" aria-hidden="true">
      <g transform="scale(3)">
        <g data-face ref={face}>
          <g transform="translate(-1.12 5) scale(1.12)"><path className="mk-frame" d={CLOUD} fill="none" strokeWidth="7.143" strokeLinejoin="round" /></g>
          <g data-look ref={eyes} className={shut ? 'shut' : undefined}>
            <circle className="eye l mk-eye" cx="-9.5" cy="1.64" r="5.5" />
            <circle className="eye r mk-eye" cx="9.5" cy="1.64" r="5.5" />
          </g>
        </g>
      </g>
    </svg>
  )
}

// ---------------------------------------------------------------- the star field (lives in the shell, so it never restarts)
export function Stars() {
  const ref = useRef<HTMLCanvasElement>(null)
  useEffect(() => {
    const canvas = ref.current
    const ctx = canvas?.getContext('2d')
    if (!canvas || !ctx) return
    const DARK = { link: '125,155,255', reach: '61,219,203', teal: '61,219,203', star: '185,200,255', k: 1 }
    const LIGHT = { link: '30,58,138', reach: '14,154,141', teal: '14,154,141', star: '30,58,138', k: 0.85 }
    type P = { x: number; y: number; vx: number; vy: number; r: number; ph: number; sp: number; teal: boolean }
    let w = 0, h = 0, pts: P[] = [], last = 0, raf = 0, running = !document.hidden
    const make = (): P => ({ x: Math.random() * w, y: Math.random() * h, vx: (Math.random() - 0.5) * 0.14, vy: (Math.random() - 0.5) * 0.14,
      r: Math.random() * 1.2 + 0.35, ph: Math.random() * 6.283, sp: 0.5 + Math.random() * 1.5, teal: Math.random() < 0.42 })
    const LINK = 135, REACH = 190
    // Lines are sorted into a few brightness steps and each step is stroked once: a handful of strokes a frame instead of one
    // per line, and no colour string to build and parse for each. Ten steps look the same as a smooth fade at these strengths.
    const STEPS = 10
    const links: number[][] = Array.from({ length: STEPS }, () => [])
    const reach: number[][] = Array.from({ length: STEPS }, () => [])
    const strokeAll = (sets: number[][], rgb: string, peak: number) => {
      ctx.strokeStyle = `rgb(${rgb})`
      for (let s = 0; s < STEPS; s++) {
        const l = sets[s]
        if (!l.length) continue
        ctx.globalAlpha = ((s + 0.5) / STEPS) * peak
        ctx.beginPath()
        for (let i = 0; i < l.length; i += 4) { ctx.moveTo(l[i], l[i + 1]); ctx.lineTo(l[i + 2], l[i + 3]) }
        ctx.stroke()
        l.length = 0
      }
    }
    const draw = (now: number) => {
      const c = document.documentElement.dataset.theme === 'light' ? LIGHT : DARK
      ctx.globalAlpha = 1
      ctx.clearRect(0, 0, w, h)
      ctx.lineWidth = 0.6
      for (let i = 0; i < pts.length; i++) {
        const a = pts[i]
        for (let j = i + 1; j < pts.length; j++) {
          const b = pts[j], dx = a.x - b.x, dy = a.y - b.y
          if (dx > LINK || dx < -LINK || dy > LINK || dy < -LINK) continue
          const d2 = dx * dx + dy * dy
          if (d2 >= LINK * LINK) continue
          links[Math.min(STEPS - 1, ((1 - Math.sqrt(d2) / LINK) * STEPS) | 0)].push(a.x, a.y, b.x, b.y)
        }
        const mx = a.x - pointer.x, my = a.y - pointer.y, md2 = mx * mx + my * my
        if (md2 < REACH * REACH) reach[Math.min(STEPS - 1, ((1 - Math.sqrt(md2) / REACH) * STEPS) | 0)].push(a.x, a.y, pointer.x, pointer.y)
      }
      strokeAll(links, c.link, 0.2 * c.k)
      strokeAll(reach, c.reach, 0.45 * c.k)
      const t = now / 1000
      for (const teal of [true, false]) {
        ctx.fillStyle = `rgb(${teal ? c.teal : c.star})`
        for (const p of pts) {
          if (p.teal !== teal) continue
          const tw = 0.5 + 0.5 * Math.sin(t * p.sp + p.ph)
          ctx.globalAlpha = (teal ? 0.3 + 0.55 * tw : 0.25 + 0.5 * tw) * c.k
          ctx.beginPath(); ctx.arc(p.x, p.y, p.r, 0, 6.283); ctx.fill()
        }
      }
      ctx.globalAlpha = 1
    }
    const size = (force: boolean) => {
      // A phone's toolbars sliding in and out resize the window while it scrolls: only a wider window, or a taller one than any
      // seen so far, needs a new canvas (it is stretched over the tallest view, so a shorter view just shows less of it).
      if (!force && innerWidth === w && innerHeight <= h) return
      // Lite: plain pixels and fewer stars (the lines between them grow with the square of their number).
      const dpr = fx.lite ? 1 : Math.min(devicePixelRatio || 1, 1.5)
      h = force || innerWidth !== w ? innerHeight : Math.max(h, innerHeight); w = innerWidth
      canvas.width = Math.round(w * dpr); canvas.height = Math.round(h * dpr)
      ctx.setTransform(dpr, 0, 0, dpr, 0, 0)
      const n = Math.round(Math.max(fx.lite ? 26 : 34, Math.min(fx.lite ? 55 : 95, (w * h) / (fx.lite ? 26000 : 19000))))
      while (pts.length < n) pts.push(make())
      pts = pts.slice(0, n)
      draw(performance.now())
    }
    const resize = () => size(false), relook = () => size(true)
    liteSubs.add(relook)
    const html = document.documentElement
    const step = (now: number) => {
      if (!running) return
      raf = requestAnimationFrame(step)
      // Nothing to draw while the opening covers the screen; lite draws 25 times a second, full 30.
      if (now - last < (fx.lite ? 40 : 33) || html.classList.contains('fx-intro')) return
      const dt = Math.min(3, (now - last) / 16.7)
      last = now
      for (const p of pts) {
        const mx = pointer.x - p.x, my = pointer.y - p.y
        if (mx * mx + my * my < REACH * REACH) { p.x += mx * 0.0016 * dt; p.y += my * 0.0016 * dt }
        p.x += p.vx * dt; p.y += p.vy * dt
        if (p.x < -20) p.x = w + 20; else if (p.x > w + 20) p.x = -20
        if (p.y < -20) p.y = h + 20; else if (p.y > h + 20) p.y = -20
      }
      draw(now)
    }
    size(true)
    addEventListener('resize', resize)
    const vis = () => { running = !document.hidden; if (running && !calm) raf = requestAnimationFrame(step) }
    document.addEventListener('visibilitychange', vis)
    const themeWatch = new MutationObserver(() => draw(performance.now()))
    themeWatch.observe(document.documentElement, { attributes: true, attributeFilter: ['data-theme'] })
    if (!calm) raf = requestAnimationFrame(step)
    return () => { cancelAnimationFrame(raf); liteSubs.delete(relook); removeEventListener('resize', resize); document.removeEventListener('visibilitychange', vis); themeWatch.disconnect() }
  }, [])
  return <canvas ref={ref} className="fx-stars" />
}

export function Background() {
  return (
    <div className="fx-bg" aria-hidden="true">
      <div className="fx-orb o1" /><div className="fx-orb o2" /><div className="fx-orb o3" />
      <div className="fx-grid" />
      <Stars />
    </div>
  )
}

// ---------------------------------------------------------------- light or dark
/** Phones: the circle wipe without page snapshots (those made the page jump as the phone's toolbars slid in and out). A copy of
 *  the page is laid over it and the circle is cut through that copy. The light theme's rules apply to everything inside a light
 *  element, so the copy can only wear light over a dark page: going to light, a light copy's circle grows over the dark page;
 *  going to dark, the page turns dark under a light copy and a growing hole in the copy shows it. Both look the same. */
function copyWipe(x: number, y: number, end: number, next: string, apply: (t: string) => void) {
  const html = document.documentElement
  const cover = Object.assign(document.createElement('div'), { className: 'theme-wipe' })
  cover.dataset.theme = 'light'
  cover.setAttribute('aria-hidden', 'true')
  for (const src of document.querySelectorAll<HTMLElement>('.fx-bg, .shell, .auth, .theme-toggle.float')) {
    const copy = src.cloneNode(true) as HTMLElement
    if (getComputedStyle(src).position !== 'fixed') {
      const r = src.getBoundingClientRect()
      Object.assign(copy.style, { position: 'absolute', top: r.top + 'px', left: r.left + 'px', width: r.width + 'px', margin: '0', transform: 'none' })
    }
    const canvases = copy.querySelectorAll('canvas')
    src.querySelectorAll('canvas').forEach((c, i) => { try { canvases[i].getContext('2d')?.drawImage(c, 0, 0) } catch { /* nothing to copy */ } })
    cover.append(copy)
  }
  document.body.append(cover)
  // A sticky bar does not stick inside the copy: move it to where it is on screen.
  const rail = document.querySelector('.shell .rail'), copyRail = cover.querySelector<HTMLElement>('.rail')
  if (rail && copyRail) copyRail.style.transform = `translateY(${rail.getBoundingClientRect().top - copyRail.getBoundingClientRect().top}px)`
  const toLight = next === 'light'
  const W = innerWidth, H = innerHeight
  const shape = (r: number) => toLight ? `circle(${r}px at ${x}px ${y}px)`
    : `path(evenodd, "M0 0H${W}V${H}H0Z M${x - r} ${y}a${r} ${r} 0 1 0 ${2 * r} 0a${r} ${r} 0 1 0 ${-2 * r} 0Z")`
  cover.style.clipPath = shape(0)
  html.classList.add('theme-instant') // colours change at once under the copy: no transitions to catch up afterwards
  if (!toLight) apply('dark')
  const t0 = performance.now()
  const frame = (now: number) => {
    const p = Math.min(1, (now - t0) / 750)
    cover.style.clipPath = shape(end * (p < 0.5 ? 4 * p * p * p : 1 - Math.pow(-2 * p + 2, 3) / 2))
    if (p < 1) { requestAnimationFrame(frame); return }
    if (toLight) apply('light')
    requestAnimationFrame(() => requestAnimationFrame(() => { cover.remove(); html.classList.remove('theme-instant') }))
  }
  requestAnimationFrame(frame)
}

export function useTheme() {
  const [theme, setThemeState] = useState(() => document.documentElement.dataset.theme === 'light' ? 'light' : 'dark')
  const apply = (t: string) => {
    document.documentElement.dataset.theme = t
    try { localStorage.setItem('coduo.theme', t) } catch { /* private mode */ }
    document.querySelector('meta[name=theme-color]')?.setAttribute('content', t === 'light' ? '#eef2fb' : '#050a1c')
    setThemeState(t)
  }
  /** The new theme spreads out in a circle from the button that was pressed. */
  const toggle = (from: HTMLElement) => {
    const next = theme === 'light' ? 'dark' : 'light'
    const doc = document as Document & { startViewTransition?: (cb: () => void) => { ready: Promise<void>; finished: Promise<void> } }
    if (calm) { apply(next); return }
    const r = from.getBoundingClientRect()
    const x = r.left + r.width / 2, y = r.top + r.height / 2
    const end = Math.hypot(Math.max(x, innerWidth - x), Math.max(y, innerHeight - y))
    // Phones: no page snapshots (their sliding toolbars made the page jump). The page stays in view and its colours fade.
    const touchy = navigator.maxTouchPoints > 0 || matchMedia('(pointer: coarse)').matches || matchMedia('(hover: none)').matches || innerWidth < 860
    if (touchy || !doc.startViewTransition) { copyWipe(x, y, end, next, apply); return }
    document.documentElement.classList.add('theme-switching')
    const vt = doc.startViewTransition(() => apply(next))
    vt.ready.then(() => document.documentElement.animate(
      { clipPath: [`circle(0px at ${x}px ${y}px)`, `circle(${end}px at ${x}px ${y}px)`] },
      { duration: 800, easing: 'cubic-bezier(.65, 0, .35, 1)', pseudoElement: '::view-transition-new(root)' })).catch(() => { })
    vt.finished.finally(() => document.documentElement.classList.remove('theme-switching'))
  }
  return { theme, toggle }
}

export function ThemeToggle({ float = false }: { float?: boolean }) {
  const { theme, toggle } = useTheme()
  return (
    <button type="button" className={'theme-toggle' + (float ? ' float' : '')} onClick={(e) => toggle(e.currentTarget)}
      aria-label={theme === 'light' ? 'Switch to dark mode' : 'Switch to light mode'} title="Light or dark">
      <svg className="icon t-sun" aria-hidden="true"><use href="#i-sun" /></svg>
      <svg className="icon t-moon" aria-hidden="true"><use href="#i-moon" /></svg>
    </button>
  )
}
