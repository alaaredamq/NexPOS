import { useEffect, useLayoutEffect, useRef, useState } from 'react'
import { createPortal } from 'react-dom'
import { useTranslation } from 'react-i18next'
import type { TFunction } from 'i18next'
import { create } from 'zustand'
import { queryClient } from '@/api/queryClient'
import { Icon, type IconName } from './Icon'
import { copyText, readText } from './clipboard'
import { toast } from './toast'
import styles from './ContextMenu.module.css'

export interface ContextMenuAction {
  key: string
  label: string
  onSelect: () => void
  disabled?: boolean
  /** Styles the item as a destructive action (e.g. void, remove, delete). */
  danger?: boolean
  icon?: IconName
  /** An icon already drawn on the page, as markup: a mirrored button brings its own. Ignored when `icon` is set. */
  iconMarkup?: string
  /** Keyboard shortcut shown at the end of the item, e.g. "Ctrl+C". */
  hint?: string
}

/** A non-clickable caption at the top of a menu, e.g. the product or row the menu is about. */
export interface ContextMenuLabel {
  type: 'label'
  key: string
  label: string
}

export type ContextMenuEntry = ContextMenuAction | ContextMenuLabel | { type: 'separator'; key: string }

/** The parts of a mouse event the menu needs: React's and the DOM's both fit. */
interface PointerLike {
  clientX: number
  clientY: number
  preventDefault: () => void
  stopPropagation: () => void
  target: EventTarget | null
}

interface MenuState {
  x: number
  y: number
  entries: ContextMenuEntry[]
}

const useMenuStore = create<{ menu: MenuState | null }>(() => ({ menu: null }))

export const separator = (key: string): ContextMenuEntry => ({ type: 'separator', key })

/** Drops separators at either end and doubled ones, so callers can join optional groups without bookkeeping. */
function tidy(entries: ContextMenuEntry[]): ContextMenuEntry[] {
  const isSep = (entry: ContextMenuEntry | undefined) => !!entry && 'type' in entry && entry.type === 'separator'
  const out: ContextMenuEntry[] = []
  for (const entry of entries) {
    if (isSep(entry) && (out.length === 0 || isSep(out.at(-1)))) continue
    out.push(entry)
  }
  while (isSep(out.at(-1))) out.pop()
  return out.some((e) => !('type' in e)) ? out : []
}

const isEditable = (el: Element | null): el is HTMLElement =>
  !!el?.closest('input:not([type=checkbox]):not([type=radio]):not([type=button]):not([type=submit]):not([type=range]):not([type=color]):not([type=file]), textarea, [contenteditable="true"]')

/**
 * Opens the shared context menu at the event's position. An empty `entries` array is a no-op (the native menu is still suppressed).
 * Usage: `<tr onContextMenu={(e) => openContextMenu(e, entries)}>`. A right-click inside a text field is left to the field's own
 * Cut / Copy / Paste menu, so a row or card that holds an input does not take that away.
 */
export function openContextMenu(event: PointerLike, entries: ContextMenuEntry[]) {
  if (isEditable(event.target as Element | null)) return
  event.preventDefault()
  event.stopPropagation()
  const tidied = tidy(entries)
  if (tidied.length === 0) return
  // Keyboard-opened menus (Menu key, Shift+F10) report 0,0: place them at the element instead.
  let { clientX: x, clientY: y } = event
  if (x === 0 && y === 0 && event.target instanceof Element) {
    const rect = event.target.getBoundingClientRect()
    x = rect.left + Math.min(24, rect.width / 2)
    y = rect.top + rect.height / 2
  }
  useMenuStore.setState({ menu: { x, y, entries: tidied } })
}

/** Hook form of {@link openContextMenu}, for call sites that prefer it. */
export function useContextMenu() {
  return openContextMenu
}

const close = () => useMenuStore.setState({ menu: null })

// ---------------------------------------------------------------------------------------------------------------------------------
// Mirroring: a row's or card's own buttons become its menu, so the menu never drifts from what the screen offers.
// ---------------------------------------------------------------------------------------------------------------------------------

function labelOf(el: HTMLElement): string {
  const text = el.getAttribute('aria-label') || el.getAttribute('title') || el.textContent || ''
  return text.replace(/\s+/g, ' ').trim()
}

/** Hidden controls (a collapsed section, a `display: none` breakpoint variant) are not offered. */
const isShown = (el: HTMLElement) =>
  typeof el.checkVisibility === 'function' ? el.checkVisibility({ visibilityProperty: true }) : !el.closest('[hidden]')

/**
 * Menu items for the buttons and links inside `container`: same label, same icon, same disabled / danger state, and choosing one
 * clicks the real control (so permissions, confirm dialogs and two-step flows behave exactly as on screen). Controls inside a
 * `[data-context-skip]` element are left out.
 */
export function mirrorActions(container: Element, keyPrefix = 'm'): ContextMenuAction[] {
  const seen = new Set<string>()
  const out: ContextMenuAction[] = []
  container.querySelectorAll<HTMLElement>('button, a[href], [role="button"]').forEach((el, i) => {
    if (el.closest('[data-context-skip]') || el.getAttribute('aria-hidden') === 'true' || !isShown(el)) return
    const label = labelOf(el)
    if (!label || seen.has(label)) return
    seen.add(label)
    out.push({
      key: `${keyPrefix}${i}`,
      label,
      disabled: (el as HTMLButtonElement).disabled === true || el.getAttribute('aria-disabled') === 'true',
      danger: el.dataset.tone === 'danger' || el.dataset.variant === 'danger',
      iconMarkup: el.querySelector('svg')?.outerHTML,
      onSelect: () => el.click(),
    })
  })
  return out
}

// ---------------------------------------------------------------------------------------------------------------------------------
// Page-wide contributions: the shell adds "Jump to page", the till adds its own commands, and so on.
// ---------------------------------------------------------------------------------------------------------------------------------

type Contributor = { build: () => ContextMenuEntry[] }
const contributors = new Set<Contributor>()

/** Adds entries to the menu shown on a right-click over empty page space (anything without a menu of its own). */
export function usePageContextMenu(build: () => ContextMenuEntry[]) {
  const ref = useRef<Contributor>({ build })
  useLayoutEffect(() => {
    ref.current.build = build
  })
  useEffect(() => {
    const contributor = ref.current
    contributors.add(contributor)
    return () => {
      contributors.delete(contributor)
    }
  }, [])
}

// ---------------------------------------------------------------------------------------------------------------------------------
// Default menus
// ---------------------------------------------------------------------------------------------------------------------------------

type Field = HTMLInputElement | HTMLTextAreaElement

function selectionRange(el: Field): [number, number] | null {
  try {
    if (el.selectionStart === null || el.selectionEnd === null) return null
    return [el.selectionStart, el.selectionEnd]
  } catch {
    return null // number / email inputs have no selection API
  }
}

function fieldEntries(target: HTMLElement, t: TFunction): ContextMenuEntry[] {
  const field = target.closest<Field>('input, textarea')
  const host = field ?? target.closest<HTMLElement>('[contenteditable="true"]')!
  const readOnly = field ? field.readOnly || field.disabled : false
  const secret = field instanceof HTMLInputElement && field.type === 'password'
  const range = field ? selectionRange(field) : null
  const selected = field ? (range ? field.value.slice(range[0], range[1]) : field.value) : (window.getSelection()?.toString() ?? '')
  const hasValue = field ? field.value.length > 0 : !!host.textContent

  const run = (command: string) => {
    host.focus()
    if (range && field) field.setSelectionRange(range[0], range[1])
    else if (field && !range) field.select()
    return document.execCommand(command)
  }

  return [
    {
      key: 'cut',
      label: t('Menu_Cut', 'Cut'),
      icon: 'cut',
      hint: 'Ctrl+X',
      disabled: readOnly || secret || !selected,
      onSelect: () => {
        if (!run('cut')) void copyText(selected)
      },
    },
    {
      key: 'copy',
      label: t('Menu_Copy', 'Copy'),
      icon: 'copy',
      hint: 'Ctrl+C',
      disabled: secret || !selected,
      onSelect: () => {
        if (!run('copy')) void copyText(selected)
      },
    },
    {
      key: 'paste',
      label: t('Menu_Paste', 'Paste'),
      icon: 'paste',
      hint: 'Ctrl+V',
      disabled: readOnly,
      onSelect: async () => {
        const text = await readText()
        host.focus()
        if (range && field) field.setSelectionRange(range[0], range[1])
        // insertText goes through the browser's own editing, so React's onChange fires and undo works.
        if (text !== null ? document.execCommand('insertText', false, text) : document.execCommand('paste')) return
        toast.info(t('Menu_PasteHint', 'Press Ctrl+V to paste'))
      },
    },
    separator('s1'),
    {
      key: 'select-all',
      label: t('Menu_SelectAll', 'Select all'),
      icon: 'select-all',
      hint: 'Ctrl+A',
      disabled: !hasValue,
      onSelect: () => {
        host.focus()
        if (field) field.select()
        else document.execCommand('selectAll')
      },
    },
    {
      key: 'clear',
      label: t('Menu_Clear', 'Clear'),
      icon: 'close',
      disabled: readOnly || !hasValue,
      onSelect: () => {
        host.focus()
        if (field) field.select()
        else document.execCommand('selectAll')
        document.execCommand('delete')
      },
    },
  ]
}

function selectionEntries(t: TFunction): ContextMenuEntry[] {
  const text = window.getSelection()?.toString().trim() ?? ''
  if (!text) return []
  return [
    {
      key: 'copy-selection',
      label: t('Menu_Copy', 'Copy'),
      icon: 'copy',
      hint: 'Ctrl+C',
      onSelect: () => void copyText(text).then((ok) => ok && toast.success(t('Menu_Copied', 'Copied'))),
    },
  ]
}

function linkEntries(link: HTMLAnchorElement, t: TFunction): ContextMenuEntry[] {
  // Only Open. No 'open in new window' (a second window of the app has the whole side menu and loses track of the first) and no
  // 'copy link': an address inside the app is of no use outside it, and shops are not meant to pass them around.
  return [
    { type: 'label', key: 'link-label', label: labelOf(link) || link.href },
    { key: 'open', label: t('Menu_Open', 'Open'), icon: 'arrow-end', onSelect: () => link.click() },
  ]
}

/** The router keeps its own position in `history.state.idx`; 0 means there is nowhere to go back to inside the app. */
const canGoBack = () => {
  const idx = (window.history.state as { idx?: number } | null)?.idx
  return typeof idx === 'number' ? idx > 0 : window.history.length > 1
}

function pageEntries(t: TFunction, refresh: () => void, target: Element): ContextMenuEntry[] {
  // The page header's buttons ("Add product", "Import", ...) are the page's own commands.
  const header = target.closest('main, [data-page]')?.querySelector('[data-page-actions]') ?? document.querySelector('[data-page-actions]')
  const contributed = [...contributors].flatMap((c, i) => [separator(`c${i}`), ...c.build()])
  return [
    ...(header ? mirrorActions(header, 'h') : []),
    ...contributed,
    separator('nav'),
    { key: 'back', label: t('Menu_Back', 'Back'), icon: 'arrow-start', hint: 'Alt+←', disabled: !canGoBack(), onSelect: () => window.history.back() },
    { key: 'forward', label: t('Menu_Forward', 'Forward'), icon: 'arrow-end', hint: 'Alt+→', onSelect: () => window.history.forward() },
    { key: 'refresh', label: t('Menu_Refresh', 'Refresh data'), icon: 'refresh', onSelect: refresh },
  ]
}

/** Mounted once (UiHost). Gives every right-click a menu: text fields, links, marked cards and rows, and the page itself. */
export function ContextMenuHost() {
  const menu = useMenuStore((s) => s.menu)
  const { t } = useTranslation(undefined, { useSuspense: false })
  const latest = useRef(t)
  useLayoutEffect(() => {
    latest.current = t
  })

  useEffect(() => {
    const onMenu = (e: MouseEvent) => {
      if (e.defaultPrevented) return // a row or card opened its own menu
      const t = latest.current
      const target = e.target instanceof Element ? e.target : null
      if (!target) return
      // Shift + right-click keeps the browser's own menu (spell-check, inspect) for whoever wants it.
      if (e.shiftKey) return

      let entries: ContextMenuEntry[]
      if (isEditable(target)) {
        entries = fieldEntries(target, t)
      } else {
        const marked = target.closest('[data-context-actions]')
        const link = target.closest<HTMLAnchorElement>('a[href]')
        const inDialog = target.closest('[role="dialog"], [role="alertdialog"], [aria-modal="true"]')
        const caption = marked?.getAttribute('data-context-actions')
        if (marked) {
          entries = [
            ...(caption ? [{ type: 'label', key: 'caption', label: caption } as const] : []),
            ...selectionEntries(t),
            separator('s'),
            ...mirrorActions(marked),
          ]
        } else if (link) {
          entries = [...linkEntries(link, t), separator('s'), ...selectionEntries(t)]
        } else if (inDialog) {
          // Back / forward under an open dialog would leave the dialog standing on another page.
          entries = selectionEntries(t)
        } else {
          entries = [...selectionEntries(t), separator('s'), ...pageEntries(t, () => void queryClient.invalidateQueries(), target)]
        }
      }

      e.preventDefault()
      const tidied = tidy(entries)
      if (tidied.length === 0) return
      let x = e.clientX
      let y = e.clientY
      if (x === 0 && y === 0) {
        const rect = target.getBoundingClientRect()
        x = rect.left + Math.min(24, rect.width / 2)
        y = rect.top + rect.height / 2
      }
      useMenuStore.setState({ menu: { x, y, entries: tidied } })
    }
    document.addEventListener('contextmenu', onMenu)
    return () => document.removeEventListener('contextmenu', onMenu)
  }, [])

  return menu ? <ContextMenuSurface key={`${menu.x},${menu.y}`} x={menu.x} y={menu.y} entries={menu.entries} /> : null
}

function ContextMenuSurface({ x, y, entries }: MenuState) {
  const ref = useRef<HTMLDivElement | null>(null)
  const [pos, setPos] = useState({ x, y, ready: false })

  useLayoutEffect(() => {
    const el = ref.current
    if (!el) return
    const rect = el.getBoundingClientRect()
    setPos({
      x: Math.max(8, Math.min(x, window.innerWidth - rect.width - 8)),
      y: Math.max(8, Math.min(y, window.innerHeight - rect.height - 8)),
      ready: true,
    })
  }, [x, y, entries])

  useEffect(() => {
    // Remember where focus was (a scan box, a search field) and give it back when the menu closes without an action taking over.
    const before = document.activeElement as HTMLElement | null
    ref.current?.querySelector<HTMLElement>('[role="menuitem"]:not(:disabled)')?.focus({ preventScroll: true })
    const handleKey = (e: KeyboardEvent) => {
      if (e.key === 'Escape') {
        e.preventDefault()
        e.stopPropagation()
        close()
      } else if (e.key === 'ArrowDown' || e.key === 'ArrowUp' || e.key === 'Home' || e.key === 'End') {
        e.preventDefault()
        const items = Array.from(ref.current?.querySelectorAll<HTMLElement>('[role="menuitem"]:not(:disabled)') ?? [])
        if (items.length === 0) return
        const i = items.indexOf(document.activeElement as HTMLElement)
        const next =
          e.key === 'Home' ? 0 : e.key === 'End' ? items.length - 1 : e.key === 'ArrowDown' ? (i + 1) % items.length : (i - 1 + items.length) % items.length
        items[next]?.focus()
      } else if (e.key === 'Tab') {
        e.preventDefault()
        close()
      }
    }
    window.addEventListener('keydown', handleKey, true)
    window.addEventListener('scroll', close, true)
    window.addEventListener('resize', close)
    window.addEventListener('blur', close)
    return () => {
      window.removeEventListener('keydown', handleKey, true)
      window.removeEventListener('scroll', close, true)
      window.removeEventListener('resize', close)
      window.removeEventListener('blur', close)
      // Only if focus is still on the (now gone) menu: an action that moved focus on purpose keeps it.
      if ((!document.activeElement || document.activeElement === document.body) && before?.isConnected) before.focus({ preventScroll: true })
    }
  }, [])

  return createPortal(
    <>
      <div
        className={styles.backdrop}
        onMouseDown={close}
        onContextMenu={(e) => {
          e.preventDefault()
          close()
        }}
      />
      <div
        ref={ref}
        className={styles.menu}
        role="menu"
        onContextMenu={(e) => e.preventDefault()}
        // Viewport coordinates from the pointer event are physical by nature, so left/top is correct in RTL too.
        style={{ left: pos.x, top: pos.y, visibility: pos.ready ? 'visible' : 'hidden' }}
      >
        {entries.map((entry) =>
          'type' in entry ? (
            entry.type === 'separator' ? (
              <div key={entry.key} className={styles.separator} role="separator" />
            ) : (
              <div key={entry.key} className={styles.label}>
                {entry.label}
              </div>
            )
          ) : (
            <button
              key={entry.key}
              type="button"
              role="menuitem"
              className={styles.item}
              data-danger={entry.danger || undefined}
              disabled={entry.disabled}
              onClick={() => {
                close()
                entry.onSelect()
              }}
            >
              <span className={styles.icon} aria-hidden="true">
                {entry.icon ? (
                  <Icon name={entry.icon} size={15} />
                ) : entry.iconMarkup ? (
                  // Markup of an icon this app drew itself (a mirrored button's svg), never text from data.
                  <span className={styles.iconMarkup} dangerouslySetInnerHTML={{ __html: entry.iconMarkup }} />
                ) : null}
              </span>
              <span className={styles.text}>{entry.label}</span>
              {entry.hint && (
                <span className={styles.hint} dir="ltr">
                  {entry.hint}
                </span>
              )}
            </button>
          ),
        )}
      </div>
    </>,
    document.body,
  )
}
