/**
 * A tab left open across an update still runs the old build. Each build replaces the page files (scripts and styles named by their content),
 * so when that tab opens a page it has not loaded yet, it asks for files that no longer exist: the page fails, or draws without its styles.
 * Vite reports both as `vite:preloadError`. The tab then reloads once to pick up the current build.
 *
 * The reload waits a moment so the router can finish the failed navigation first: the address bar then shows the page that was clicked, and
 * the reload lands there. Only pages load lazily, so nothing typed into a form is lost. If the page still fails within a few seconds of the
 * last reload, the files are not coming back (the server is down or the build is broken): the error is left to show instead of reloading in
 * a loop.
 */

const STORAGE_KEY = 'coduo.staleBuildReloadAt'

/** A second failure this soon after a reload is not a stale tab. */
export const RELOAD_GUARD_MS = 10_000

interface StaleBuildDeps {
  target: Pick<Window, 'addEventListener'>
  reload: () => void
  storage: Pick<Storage, 'getItem' | 'setItem'> | null
  now: () => number
  schedule: (run: () => void) => void
}

function sessionStore(): Storage | null {
  try {
    return window.sessionStorage
  } catch {
    return null // storage turned off: no guard, but a broken page still gets one reload per failure
  }
}

export function reloadOnStaleBuild(deps: Partial<StaleBuildDeps> = {}): void {
  const {
    target = window,
    reload = () => window.location.reload(),
    storage = sessionStore(),
    now = Date.now,
    schedule = (run) => setTimeout(run, 50),
  } = deps

  let pending = false
  target.addEventListener('vite:preloadError', () => {
    if (pending) return
    const last = Number(storage?.getItem(STORAGE_KEY) ?? 0)
    if (now() - last < RELOAD_GUARD_MS) return
    try {
      storage?.setItem(STORAGE_KEY, String(now()))
    } catch {
      // full or blocked storage: reload anyway
    }
    pending = true
    schedule(reload)
  })
}
