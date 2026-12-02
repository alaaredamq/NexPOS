import { RELOAD_GUARD_MS, reloadOnStaleBuild } from './staleBuild'

function setup(start = 1_000_000) {
  const target = new EventTarget()
  const store = new Map<string, string>()
  const storage = { getItem: (k: string) => store.get(k) ?? null, setItem: (k: string, v: string) => void store.set(k, v) }
  const reload = vi.fn()
  const queued: Array<() => void> = []
  let clock = start
  reloadOnStaleBuild({
    target: target as unknown as Window,
    reload,
    storage,
    now: () => clock,
    schedule: (run) => void queued.push(run),
  })
  const fail = () => target.dispatchEvent(new Event('vite:preloadError', { cancelable: true }))
  const flush = () => queued.splice(0).forEach((run) => run())
  return { reload, fail, flush, store, tick: (ms: number) => (clock += ms), event: () => new Event('vite:preloadError', { cancelable: true }), target }
}

describe('reloadOnStaleBuild', () => {
  it('reloads once, after the failed navigation has settled, when a page file of an older build is missing', () => {
    const t = setup()
    t.fail()
    expect(t.reload).not.toHaveBeenCalled()
    t.flush()
    expect(t.reload).toHaveBeenCalledTimes(1)
  })

  it('leaves the error to the page (does not cancel it), so the router still moves to the page that was clicked', () => {
    const t = setup()
    const event = t.event()
    t.target.dispatchEvent(event)
    expect(event.defaultPrevented).toBe(false)
  })

  it('schedules a single reload when several files fail at once', () => {
    const t = setup()
    t.fail()
    t.fail()
    t.flush()
    expect(t.reload).toHaveBeenCalledTimes(1)
  })

  it('does not reload again when the page still fails right after a reload (server down, broken build)', () => {
    const first = setup()
    first.fail()
    first.flush()
    // the reloaded tab: same session storage, a few seconds later
    const again = setup()
    again.store.set('coduo.staleBuildReloadAt', [...first.store.values()][0]!)
    again.tick(3_000)
    again.fail()
    again.flush()
    expect(again.reload).not.toHaveBeenCalled()
  })

  it('reloads again for a later update, once the guard has passed', () => {
    const later = setup(0)
    later.store.set('coduo.staleBuildReloadAt', '0') // the reload of an earlier update
    later.tick(RELOAD_GUARD_MS + 1)
    later.fail()
    later.flush()
    expect(later.reload).toHaveBeenCalledTimes(1)
  })
})
