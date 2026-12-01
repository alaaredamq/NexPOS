import { useEffect, useMemo, useRef, useState, type ReactNode } from 'react'
import { createPortal } from 'react-dom'
import { Link, useLocation } from 'react-router-dom'
import { useTranslation } from 'react-i18next'
import type { NavNode } from '@/api/types'
import { useSession } from '@/core/auth/useSession'
import { NavIcon } from './NavIcon'
import { CHEVRON_ICON, LOCK_ICON, MENU_ICON, navIconPath } from './navIcons'
import { findCurrent, flattenNav, openGroup, toRouterPath } from './nav'
import { useShellStore } from './shellStore'
import { DRAWER_QUERY, useMediaQuery } from './useMediaQuery'
import styles from './NavRail.module.css'

/** Which groups the user left open, kept across page loads (a convenience: the current page's groups always open). */
const OPEN_KEY = 'coduo.nav.open'

function readOpen(): string[] {
  try {
    const raw = localStorage.getItem(OPEN_KEY)
    const parsed: unknown = raw ? JSON.parse(raw) : []
    return Array.isArray(parsed) ? parsed.filter((k): k is string => typeof k === 'string') : []
  } catch {
    return []
  }
}

function writeOpen(keys: Set<string>) {
  try {
    localStorage.setItem(OPEN_KEY, JSON.stringify([...keys]))
  } catch {
    // private mode: remembered for this page load only
  }
}

/** True when the current page is somewhere under this group. */
function holds(node: NavNode, currentKey: string | undefined): boolean {
  if (!currentKey) return false
  return node.children.some((child) => (child.item ? child.item.key === currentKey : holds(child, currentKey)))
}

/**
 * The rail, built from `session.nav`: a tree already filtered to what the user may open and labelled in their language.
 * Top-level entries are pages (POS, Dashboard) or groups (Sales, Reports, Settings); a group opens in place to show its
 * pages, and may hold one more level of groups (Settings, then Money). Collapsed to icons, a group opens a fly-out beside
 * the rail instead. Migrated pages are router links; the rest are plain anchors to the Razor page (same cookie).
 * A page the shop's plan does not include (`locked`) keeps its place with a lock; its route shows the upgrade screen.
 */
export function NavRail() {
  const { t } = useTranslation()
  const { pathname } = useLocation()
  const { nav, branding } = useSession()
  const collapsed = useShellStore((s) => s.railCollapsed)
  const drawerOpen = useShellStore((s) => s.drawerOpen)
  const toggleRail = useShellStore((s) => s.toggleRail)
  const setDrawerOpen = useShellStore((s) => s.setDrawerOpen)
  const drawerMode = useMediaQuery(DRAWER_QUERY)

  const expanded = drawerMode || !collapsed
  const items = useMemo(() => flattenNav(nav), [nav])
  const current = findCurrent(items, pathname)
  const currentKey = current?.key

  const [open, setOpen] = useState<Set<string>>(() => new Set(readOpen()))
  const [flyoutState, setFlyout] = useState<{ node: NavNode; top: number; start: number; path: string } | null>(null)

  // Landing on a page opens the groups it sits in (closing their siblings), so the highlighted row is never hidden. Adjusted
  // while rendering (React's "state from a previous render" pattern) rather than in an effect, so there is no extra pass.
  const trail = current?.groupKeys.join('/') ?? ''
  const [seenTrail, setSeenTrail] = useState('')
  if (trail !== seenTrail) {
    setSeenTrail(trail)
    const keys = trail ? trail.split('/') : []
    if (keys.some((k) => !open.has(k))) setOpen(keys.reduce((acc, k) => openGroup(nav, acc, k), open))
  }

  // The fly-out belongs to the collapsed rail at one page: navigating or opening the rail drops it.
  const flyout = flyoutState && !expanded && flyoutState.path === pathname ? flyoutState : null

  const toggleGroup = (key: string) =>
    setOpen((prev) => {
      let next: Set<string>
      if (prev.has(key)) {
        next = new Set(prev)
        next.delete(key)
      } else {
        // Accordion: opening a group closes the open groups beside it.
        next = openGroup(nav, prev, key)
      }
      writeOpen(next)
      return next
    })

  const pageRow = (node: NavNode, level: number, inFlyout = false): ReactNode => {
    const item = node.item!
    const active = item.key === currentKey
    const className = `${styles.row} ${level > 1 && !inFlyout ? styles.sub : ''} ${active ? styles.active : ''}`
    const content = (
      <>
        <span className={styles.icon}>
          <NavIcon d={navIconPath(item.icon)} size={level > 1 && !inFlyout ? 16 : 20} />
        </span>
        <span className={styles.label}>{item.label}</span>
        {item.locked && (
          <span className={styles.lock} title={t('Plan_ProOnly')}>
            <NavIcon d={LOCK_ICON} size={14} />
            <span className={styles.srOnly}>{t('Plan_ProOnly')}</span>
          </span>
        )}
      </>
    )
    const common = { title: item.label, className, 'data-level': level, 'aria-current': active ? ('page' as const) : undefined }
    return item.migrated ? (
      <Link key={item.key} to={toRouterPath(item.spaPath)} {...common}>
        {content}
      </Link>
    ) : (
      <a key={item.key} href={item.href} {...common}>
        {content}
      </a>
    )
  }

  const groupRow = (node: NavNode, level: number): ReactNode => {
    const isOpen = expanded && open.has(node.key)
    const hasActive = holds(node, currentKey)
    const panelId = `nav-group-${node.key}`
    const onClick = (e: React.MouseEvent<HTMLButtonElement>) => {
      if (expanded) {
        toggleGroup(node.key)
        return
      }
      const rect = e.currentTarget.getBoundingClientRect()
      const rtl = document.documentElement.dir === 'rtl'
      setFlyout(flyout?.node.key === node.key ? null : { node, top: rect.top, start: rtl ? window.innerWidth - rect.left : rect.right, path: pathname })
    }
    return (
      <div key={node.key} className={styles.group} data-level={level}>
        <button
          type="button"
          className={`${styles.row} ${level > 1 ? styles.sub : ''} ${hasActive && !isOpen ? styles.holdsActive : ''}`}
          data-level={level}
          data-open={isOpen}
          data-nav-group={node.key}
          title={node.label}
          aria-expanded={expanded ? isOpen : flyout?.node.key === node.key}
          aria-controls={expanded ? panelId : undefined}
          onClick={onClick}
        >
          <span className={styles.icon}>
            <NavIcon d={navIconPath(node.icon)} size={level > 1 ? 16 : 20} />
          </span>
          <span className={styles.label}>{node.label}</span>
          <span className={styles.chevron} aria-hidden="true">
            <NavIcon d={CHEVRON_ICON} size={14} />
          </span>
        </button>
        {isOpen && (
          <div id={panelId} className={styles.children} role="group" aria-label={node.label}>
            {node.children.map((child) => renderNode(child, level + 1))}
          </div>
        )}
      </div>
    )
  }

  const renderNode = (node: NavNode, level: number): ReactNode => (node.item ? pageRow(node, level) : groupRow(node, level))

  return (
    <nav
      className={styles.rail}
      data-open={expanded}
      data-drawer={drawerMode ? drawerOpen : undefined}
      aria-label={t('Navigation')}
    >
      <div className={styles.brandRow}>
        <div className={styles.brandIcon}>
          <img className={styles.brandImg} src={branding.markUrl} alt="" />
        </div>
        <div className={styles.brandText}>
          <div className={styles.brandName}>{branding.appName}</div>
          <div className={styles.brandTag}>{t('PointOfSaleSystem')}</div>
        </div>
      </div>

      <div className={styles.scroll}>{nav.map((node) => renderNode(node, 1))}</div>

      {drawerMode ? (
        <button type="button" className={`${styles.row} ${styles.toggle}`} onClick={() => setDrawerOpen(false)}>
          <span className={styles.icon}>
            <NavIcon d="M6 6l12 12 M18 6L6 18" />
          </span>
          <span className={styles.label}>{t('Shell_CloseMenu', 'Close menu')}</span>
        </button>
      ) : (
        <button type="button" className={`${styles.row} ${styles.toggle}`} onClick={toggleRail} aria-expanded={expanded}>
          <span className={styles.icon}>
            <NavIcon d={MENU_ICON} />
          </span>
          <span className={styles.label}>{expanded ? t('CollapseMenu') : t('ExpandMenu')}</span>
        </button>
      )}

      {flyout && (
        <Flyout node={flyout.node} top={flyout.top} start={flyout.start} onClose={() => setFlyout(null)}>
          {flyout.node.children.map((child) =>
            child.item ? (
              pageRow(child, 2, true)
            ) : (
              <div key={child.key} className={styles.flyoutSection}>
                <div className={styles.flyoutHeading}>{child.label}</div>
                {child.children.filter((c) => c.item).map((c) => pageRow(c, 3, true))}
              </div>
            ),
          )}
        </Flyout>
      )}
    </nav>
  )
}

/** The collapsed rail's group menu: beside the rail at the group's height, closed by Escape or a click elsewhere. */
function Flyout({ node, top, start, onClose, children }: { node: NavNode; top: number; start: number; onClose: () => void; children: ReactNode }) {
  const ref = useRef<HTMLDivElement>(null)

  useEffect(() => {
    const onKey = (e: KeyboardEvent) => e.key === 'Escape' && onClose()
    const onDown = (e: MouseEvent) => {
      const target = e.target as Element | null
      // The group button toggles the fly-out itself; closing here first would reopen it on the same click.
      if (ref.current?.contains(target) || target?.closest?.('[data-nav-group]')) return
      onClose()
    }
    window.addEventListener('keydown', onKey)
    window.addEventListener('mousedown', onDown)
    return () => {
      window.removeEventListener('keydown', onKey)
      window.removeEventListener('mousedown', onDown)
    }
  }, [onClose])

  // Kept inside the window: a group low on the rail opens its menu upwards as far as needed.
  const [shift, setShift] = useState(0)
  useEffect(() => {
    const box = ref.current?.getBoundingClientRect()
    if (box) setShift(Math.min(0, window.innerHeight - 8 - (top + box.height)))
  }, [top, node.key])

  return createPortal(
    <div
      ref={ref}
      className={styles.flyout}
      role="group"
      aria-label={node.label}
      style={{ top: Math.max(8, top + shift), insetInlineStart: start + 6 }}
    >
      <div className={styles.flyoutTitle}>{node.label}</div>
      {children}
    </div>,
    document.body,
  )
}
