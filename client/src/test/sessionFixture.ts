import type { NavItem, NavNode, Session } from '@/api/types'

export function navItem(key: string, overrides: Partial<NavItem> = {}): NavItem {
  const kebab = key.replace(/([a-z])([A-Z])/g, '$1-$2').toLowerCase()
  return {
    key,
    labelKey: key,
    label: key,
    icon: 'fa-box',
    permissions: [],
    alsoActiveOn: [],
    spaPath: `/app/${kebab}`,
    legacyPath: `/en/${key}`,
    migrated: false,
    href: `/en/${key}`,
    locked: false,
    ...overrides,
  }
}

/** A page entry of the menu tree. */
export function pageNode(item: NavItem): NavNode {
  return { key: item.key, labelKey: item.labelKey, label: item.label, icon: item.icon, item, children: [] }
}

/** A menu group holding pages and / or sub-groups (`section('Settings', [users, section('Money', [taxes])])`). */
export function section(key: string, entries: (NavItem | NavNode)[]): NavNode {
  return {
    key,
    labelKey: key,
    label: key,
    icon: 'fa-cog',
    children: entries.map((entry) => ('children' in entry ? entry : pageNode(entry))),
  }
}

/** A cashier-sized session: POS, Orders (migrated) and Notifications. Override pieces per test. */
export function makeSession(overrides: Partial<Session> = {}): Session {
  return {
    user: { id: 2, username: 'sara', fullName: 'Sara Cashier', initials: 'SC', mustChangePin: false },
    role: { id: 2, name: 'Cashier' },
    permissions: ['Orders.View'],
    nav: [
      section('Sales', [
        navItem('POS', { label: 'Point of Sale' }),
        navItem('Orders', { label: 'Orders', migrated: true, href: '/app/orders' }),
      ]),
      section('Insights', [navItem('Notifications', { label: 'Notifications' })]),
    ],
    license: {
      status: 'Active',
      allowsSales: true,
      showsWarning: false,
      enforcementDisabled: false,
      plan: 'Pro',
      title: 'Licensed',
      message: 'Coduo POS is activated on this computer.',
      severity: 'success',
    },
    branding: { appName: 'Coduo POS', hasCustomLogo: false, logoUrl: '/branding/logo', markUrl: '/branding/logo?variant=mark', faviconUrl: '/branding/favicon' },
    language: 'en',
    direction: 'ltr',
    drawer: { isOpen: true, openingCash: 100, cashInDrawer: 165, sessionId: 1 },
    unreadNotifications: 3,
    vat: { registered: false, ratePercent: 11 },
    ...overrides,
  }
}

export function problem(status: number, code: string, title = 'Problem') {
  return new Response(JSON.stringify({ status, code, title, traceId: 't' }), {
    status,
    headers: { 'Content-Type': 'application/problem+json' },
  })
}

export function json(body: unknown, status = 200) {
  return new Response(JSON.stringify(body), { status, headers: { 'Content-Type': 'application/json' } })
}
