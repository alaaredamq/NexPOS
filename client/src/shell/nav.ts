import type { NavItem, NavNode, Session } from '@/api/types'

/** The router `basename` (vite `base`); `session.nav[].spaPath` is an absolute URL path including it. */
export const SPA_BASE = '/app'

/** `/app/cash-drawer` -> `/cash-drawer`: the path as the router and `<Link>` want it. */
export function toRouterPath(spaPath: string): string {
  if (spaPath === SPA_BASE) return '/'
  return spaPath.startsWith(`${SPA_BASE}/`) ? spaPath.slice(SPA_BASE.length) : spaPath
}

export interface FlatNavItem extends NavItem {
  /** The top-level group the page sits under (`Sales`, `Settings`); empty for a top-level page. */
  sectionKey: string
  /** The page's groups as one label, outermost first (`Settings › Money`); empty for a top-level page. */
  sectionLabel: string
  /** The keys of the groups the page sits in, outermost first. */
  groupKeys: string[]
  /** `spaPath` as a router path. */
  routerPath: string
}

/** Every page of the menu tree, in menu order, each with the groups above it. */
export function flattenNav(nodes: readonly NavNode[]): FlatNavItem[] {
  const out: FlatNavItem[] = []
  const walk = (list: readonly NavNode[], trail: NavNode[]) => {
    for (const node of list) {
      if (node.item) {
        out.push({
          ...node.item,
          sectionKey: trail[0]?.key ?? '',
          sectionLabel: trail.map((group) => group.label).join(' › '),
          groupKeys: trail.map((group) => group.key),
          routerPath: toRouterPath(node.item.spaPath),
        })
      } else {
        walk(node.children, [...trail, node])
      }
    }
  }
  walk(nodes, [])
  return out
}

/** The keys of every group in this list and below it. */
function groupKeysUnder(nodes: readonly NavNode[]): string[] {
  return nodes.flatMap((node) => (node.item ? [] : [node.key, ...groupKeysUnder(node.children)]))
}

/**
 * The open groups after opening `key`, accordion style: the groups beside it (same parent) close, and so do the groups
 * inside them, so reopening a sibling later starts folded. Groups elsewhere in the tree are left as they are.
 */
export function openGroup(nodes: readonly NavNode[], open: ReadonlySet<string>, key: string): Set<string> {
  const siblingsOf = (list: readonly NavNode[]): readonly NavNode[] | null => {
    if (list.some((node) => !node.item && node.key === key)) return list
    for (const node of list) {
      if (node.item) continue
      const found = siblingsOf(node.children)
      if (found) return found
    }
    return null
  }
  const next = new Set(open)
  const siblings = siblingsOf(nodes) ?? []
  for (const k of groupKeysUnder(siblings.filter((node) => node.key !== key))) next.delete(k)
  next.add(key)
  return next
}

/** Same segment-boundary rule as the old rail: `/pos` must not light up `/pos-display`. */
export function isActivePath(pathname: string, routerPath: string): boolean {
  return pathname === routerPath || pathname.startsWith(`${routerPath}/`)
}

/** The nav entry the current URL belongs to; the longest match wins. */
export function findCurrent(items: readonly FlatNavItem[], pathname: string): FlatNavItem | undefined {
  return items
    .filter((item) => isActivePath(pathname, item.routerPath))
    .sort((a, b) => b.routerPath.length - a.routerPath.length)[0]
}

/**
 * Where a user lands after signing in: the point of sale for whoever may open it (the Razor app's home), otherwise the first
 * page their role grants. Null for a role that grants no page at all - the shell shows "nothing assigned" instead of looping.
 */
export function landingPath(session: Session): string | null {
  const items = flattenNav(session.nav)
  const pos = items.find((item) => item.key === 'POS')
  return (pos ?? items[0])?.routerPath ?? null
}
