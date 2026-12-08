// The frame that never reloads: background and stars, the glass rail, the console strip. Only the page inside changes, and it
// changes with a short fade; its cards then enter one after the other (see Stagger in fx.tsx).
import { Suspense, useEffect, useRef, useState } from 'react'
import { Link, NavLink, useLocation, useNavigate, useOutlet } from 'react-router-dom'
import { AnimatePresence, motion } from 'motion/react'
import { useQuery, useQueryClient } from '@tanstack/react-query'
import { api, auth } from './api'
import { setCurrency } from './format'
import { Background, CloudMark, EASE, GateProvider, ThemeToggle, fx, reducedMotion, useGlassLight, watchFrames } from './fx'
import { Intro } from './Intro'
import { Icon, useToast } from './ui'

const NAV = [
  { to: '/', label: 'Clients', icon: 'store', end: true },
  { to: '/menus', label: 'Online menus', icon: 'book' },
  { to: '/demos', label: 'Demo requests', icon: 'bell' },
  { to: '/licences', label: 'Licences', icon: 'key' },
  { to: '/finance', label: 'Finance', icon: 'chart' },
  { to: '/new', label: 'New client', icon: 'plus' },
]

const INTRO_KEY = 'coduo.console.intro'
const wantsIntro = () => {
  if (reducedMotion) return false
  try { return /[?&]intro\b/.test(location.search) || !sessionStorage.getItem(INTRO_KEY) } catch { return false }
}

export function Shell() {
  useGlassLight()
  const location = useLocation()
  const outlet = useOutlet()
  const shell = useRef<HTMLDivElement>(null)
  const [intro, setIntro] = useState(wantsIntro)
  const [go, setGo] = useState(!intro)
  const me = useQuery({ queryKey: ['me'], queryFn: api.me, staleTime: 5 * 60_000 })
  if (me.data) setCurrency(me.data.currency)

  useEffect(() => { if (intro) try { sessionStorage.setItem(INTRO_KEY, '1') } catch { /* private mode */ } }, [intro])
  // Once the cards start entering, a few seconds of frames tell whether this device needs the lite look (fx.tsx).
  useEffect(() => { if (go) { const t = setTimeout(watchFrames, 300); return () => clearTimeout(t) } }, [go])
  useNewVersion(location.pathname)
  // A new page starts at the top, after the old one has faded out.
  useEffect(() => { const t = setTimeout(() => window.scrollTo({ top: 0 }), 200); return () => clearTimeout(t) }, [location.pathname])
  const title = pageTitle(location.pathname)
  const unseen = useDemoAlerts()
  useEffect(() => { document.title = (unseen > 0 ? `(${unseen}) ` : '') + title + ' · Coduo Cloud' }, [title, unseen])

  return (
    <>
      <Background />
      {intro && <Intro shell={shell} onOpen={() => setGo(true)} onDone={() => setIntro(false)} />}
      <div className="shell" ref={shell}>
        <Rail username={me.data?.username ?? ''} badges={{ '/demos': unseen }} />
        <main id="main">
          <div className="hud" aria-hidden="true">
            <span className="live"><i />Provider console</span>
            <span className="path">Coduo Cloud / <b>{title}</b></span>
            <span className="line" />
            <Clock />
          </div>
          <GateProvider value={go}>
            <AnimatePresence mode="wait" initial={false}>
              <motion.div key={location.pathname} className="page"
                initial={reducedMotion ? false : { opacity: 1 }}
                exit={reducedMotion ? undefined : { opacity: 0, y: -10, ...(fx.lite ? {} : { filter: 'blur(6px)' }), transition: { duration: 0.2, ease: EASE } }}>
                <Suspense fallback={null}>{outlet}</Suspense>
              </motion.div>
            </AnimatePresence>
          </GateProvider>
        </main>
      </div>
    </>
  )
}

/** A console tab keeps the code it loaded, even after a publish. This looks for a newer build (on page changes and when the tab
 *  comes back, at most every 30 s) and, once one exists, loads it at the next page change, never in the middle of a form. */
function useNewVersion(path: string) {
  const newer = useRef(false)
  const last = useRef(0)
  const first = useRef(true)
  const check = useRef(async () => {
    const mine = document.querySelector<HTMLScriptElement>('script[type=module][src*="/console/assets/"]')?.getAttribute('src')
    if (!mine || newer.current || Date.now() - last.current < 30_000) return // no `mine` in `npm run dev`: nothing to compare
    last.current = Date.now()
    try {
      const html = await (await fetch('/console/', { cache: 'no-store' })).text()
      const live = html.match(/src="(\/console\/assets\/[^"]+\.js)"/)?.[1]
      if (live && live !== mine) newer.current = true
    } catch { /* offline: try again later */ }
  })
  useEffect(() => {
    const onVisible = () => { if (!document.hidden) void check.current() }
    document.addEventListener('visibilitychange', onVisible)
    return () => document.removeEventListener('visibilitychange', onVisible)
  }, [])
  useEffect(() => {
    if (!first.current && newer.current) { location.reload(); return } // the page just changed: a safe moment
    first.current = false
    void check.current()
  }, [path])
}

/** Asks the cloud for demo requests every 30 s, even while the tab is in the background. When a new one arrives it says so in a
 *  toast and, if the browser allows it (the Demo requests page asks), in a desktop notification. Returns how many no one has opened. */
function useDemoAlerts() {
  const toast = useToast()
  const navigate = useNavigate()
  const demos = useQuery({ queryKey: ['demos', 'open'], queryFn: () => api.demoRequests('open'), refetchInterval: 30_000, refetchIntervalInBackground: true })
  const known = useRef<number | null>(null)
  const latest = demos.data?.latestId
  useEffect(() => {
    if (latest === undefined || !demos.data) return
    const before = known.current
    known.current = latest
    if (before === null || latest <= before) return // the first answer, or nothing new
    const fresh = demos.data.items.filter((d) => d.id > before && !d.seenAtUtc)
    if (fresh.length === 0) return
    const first = fresh[0]
    const text = fresh.length === 1 ? `New demo request: ${first.name ? first.name + ', ' : ''}${first.business}` : `${fresh.length} new demo requests`
    toast(text)
    if (typeof Notification !== 'undefined' && Notification.permission === 'granted') {
      try {
        const n = new Notification('Demo request', { body: fresh.length === 1 ? `${first.business}\n${first.phone}` : text, tag: 'coduo-demo', icon: '/cloud-icon.svg' })
        n.onclick = () => { window.focus(); navigate('/demos'); n.close() }
      } catch { /* some browsers only notify from a service worker */ }
    }
  }, [latest]) // eslint-disable-line react-hooks/exhaustive-deps
  return demos.data?.unseen ?? 0
}

function pageTitle(path: string) {
  if (path.startsWith('/demos')) return 'Demo requests'
  if (path.startsWith('/menus')) return 'Online menus'
  if (path.startsWith('/licences')) return 'Licences'
  if (path.startsWith('/finance')) return 'Finance'
  if (path.startsWith('/new')) return 'New client'
  if (path.startsWith('/sites')) return 'Branch'
  if (path.startsWith('/clients')) return 'Client'
  return 'Clients'
}

function Rail({ username, badges }: { username: string; badges: Record<string, number> }) {
  const [hover, setHover] = useState<string | null>(null)
  const location = useLocation()
  const navigate = useNavigate()
  const queries = useQueryClient()
  const activeTo = NAV.find((n) => (n.end ? location.pathname === '/' || location.pathname.startsWith('/clients') || location.pathname.startsWith('/sites') : location.pathname.startsWith(n.to)))?.to
  const glowAt = hover ?? activeTo
  const signOut = async () => {
    try { await api.logout() } catch { /* signed out here either way */ }
    auth.set(null)
    queries.clear()
    navigate('/login')
  }
  return (
    <aside className="rail">
      <Link className="brand" to="/" aria-label="Coduo Cloud, clients">
        <CloudMark className="mark" />
        <span><b>Coduo</b><span>Cloud</span></span>
      </Link>
      <nav aria-label="Main" className="has-glow" onMouseLeave={() => setHover(null)}>
        {NAV.map((n) => (
          <NavLink key={n.to} to={n.to} end={n.end} onMouseEnter={() => setHover(n.to)} onFocus={() => setHover(n.to)} onBlur={() => setHover(null)}
            aria-current={activeTo === n.to ? 'page' : undefined}>
            {glowAt === n.to && <motion.span layoutId="nav-glow" className="nav-glow on" transition={{ type: 'spring', stiffness: 420, damping: 34 }} />}
            <Icon id={n.icon} /><span className="t">{n.label}</span>
            {(badges[n.to] ?? 0) > 0 && <span className="nav-badge" aria-label={`${badges[n.to]} new`}>{badges[n.to]}</span>}
          </NavLink>
        ))}
      </nav>
      <a className="ext" href="/owner" target="_blank" rel="noopener"><Icon id="link" /><span className="t">Owner website</span></a>
      <div className="who">
        <span className="avatar" aria-hidden="true">{username ? username[0] : '?'}</span>
        <span className="who-name">{username}<small>Provider</small></span>
        <ThemeToggle />
        <button type="button" aria-label="Sign out" title="Sign out" onClick={signOut}><Icon id="out" /></button>
      </div>
    </aside>
  )
}

function Clock() {
  const [now, setNow] = useState(() => new Date())
  useEffect(() => { const t = setInterval(() => setNow(new Date()), 1000); return () => clearInterval(t) }, [])
  const two = (n: number) => String(n).padStart(2, '0')
  return <span className="clock">{now.toLocaleDateString('en-GB', { weekday: 'short', day: '2-digit', month: 'short' })}  ·  {two(now.getHours())}:{two(now.getMinutes())}:{two(now.getSeconds())}</span>
}
