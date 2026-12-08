import { StrictMode, lazy } from 'react'
import { createRoot } from 'react-dom/client'
import { BrowserRouter, Navigate, Route, Routes } from 'react-router-dom'
import { QueryClient, QueryClientProvider } from '@tanstack/react-query'
import { auth, setChangedHandler, setUnauthorizedHandler } from './api'
import { Overlays, Sprite } from './ui'
import { Shell } from './Shell'
import { Login } from './pages/Login'
import { Clients } from './pages/Clients'
import './console.css'

// The sign-in and the client list come with the first load; every other page is its own file, fetched while the console is idle
// after the first paint (so opening one is still instant), which makes the first load smaller and quicker to start on a phone.
const pages = {
  client: () => import('./pages/Client'), site: () => import('./pages/Site'), newClient: () => import('./pages/NewClient'),
  licences: () => import('./pages/Licences'), finance: () => import('./pages/Finance'), menus: () => import('./pages/Menus'), demos: () => import('./pages/Demos'),
}
const ClientPage = lazy(() => open(pages.client).then((m) => ({ default: m.ClientPage })))
const SitePage = lazy(() => open(pages.site).then((m) => ({ default: m.SitePage })))
const NewClient = lazy(() => open(pages.newClient).then((m) => ({ default: m.NewClient })))
const Licences = lazy(() => open(pages.licences).then((m) => ({ default: m.Licences })))
const Finance = lazy(() => open(pages.finance).then((m) => ({ default: m.Finance })))
const Menus = lazy(() => open(pages.menus).then((m) => ({ default: m.Menus })))
const Demos = lazy(() => open(pages.demos).then((m) => ({ default: m.Demos })))
// A tab open across a publish asks for page files that are gone: load the new build once instead of showing a blank page.
function open<T>(load: () => Promise<T>): Promise<T> {
  return load().catch((e) => {
    let last = 0
    try { last = Number(sessionStorage.getItem('coduo.console.reload') ?? 0) } catch { /* private mode */ }
    if (Date.now() - last < 15_000) throw e
    try { sessionStorage.setItem('coduo.console.reload', String(Date.now())) } catch { /* private mode */ }
    location.reload()
    return new Promise<T>(() => { })
  })
}
const prefetch = () => Object.values(pages).forEach((load) => { void load().catch(() => { /* fetched again when opened */ }) })
addEventListener('load', () => { const idle = (window as Window & { requestIdleCallback?: (f: () => void) => void }).requestIdleCallback; if (idle) idle(prefetch); else setTimeout(prefetch, 1500) }, { once: true })

// Fresh for 20 s: moving between pages is instant, and anything you change refreshes every page that shows it.
const queries = new QueryClient({ defaultOptions: { queries: { staleTime: 20_000, retry: 1, refetchOnWindowFocus: true } } })
setChangedHandler(() => { void queries.invalidateQueries() })
setUnauthorizedHandler(() => {
  auth.set(null)
  queries.clear()
  if (!location.pathname.startsWith('/console/login')) location.assign('/console/login')
})

const Private = ({ children }: { children: React.ReactNode }) => (auth.token ? <>{children}</> : <Navigate to="/login" replace />)

createRoot(document.getElementById('root')!).render(
  <StrictMode>
    <QueryClientProvider client={queries}>
      <BrowserRouter basename="/console">
        <Sprite />
        <Overlays>
          <Routes>
            <Route path="/login" element={<Login />} />
            <Route element={<Private><Shell /></Private>}>
              <Route index element={<Clients />} />
              <Route path="clients/:id" element={<ClientPage />} />
              <Route path="sites/:id" element={<SitePage />} />
              <Route path="new" element={<NewClient />} />
              <Route path="menus" element={<Menus />} />
              <Route path="demos" element={<Demos />} />
              <Route path="licences" element={<Licences />} />
              <Route path="finance" element={<Finance />} />
              <Route path="*" element={<Navigate to="/" replace />} />
            </Route>
          </Routes>
        </Overlays>
      </BrowserRouter>
    </QueryClientProvider>
  </StrictMode>,
)
