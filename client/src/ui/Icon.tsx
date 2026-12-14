/**
 * Icons are single stroke paths on a 24-grid, same idiom as the nav rail — a handful of glyphs
 * isn't worth an icon package, and keeping the paths in one map means every icon in the app shares
 * a stroke weight and cap style instead of drifting per component.
 *
 * Direction-implying glyphs (`chevron-end`, `arrow-end`) are drawn pointing toward the inline end
 * and mirror themselves under `dir="rtl"` (see `.flip` in Icon.module.css), so call sites never
 * branch on language.
 */
import styles from './Icon.module.css'

export const ICON_PATHS = {
  edit: 'M4 20h4L18.5 9.5a2.12 2.12 0 00-3-3L5 17v3z M13.5 6.5l4 4',
  trash: 'M4 7h16 M10 4h4 M6.5 7l.9 13h9.2l.9-13 M10 11v5.5 M14 11v5.5',
  print: 'M7.5 8.5V3.5h9v5 M7.5 17.5H5.5a2 2 0 01-2-2v-4a2 2 0 012-2h13a2 2 0 012 2v4a2 2 0 01-2 2h-2 M7.5 14.5h9v6h-9z',
  cart: 'M2.5 4h2.3l2.1 10.1a1.5 1.5 0 001.5 1.2h8.4a1.5 1.5 0 001.5-1.2L20 8H6 M9.7 20.5a1.2 1.2 0 100-2.4 1.2 1.2 0 000 2.4 M16.7 20.5a1.2 1.2 0 100-2.4 1.2 1.2 0 000 2.4',
  check: 'M4.5 12.5l5 5 10-11',
  cash: 'M2.5 6.5h19v11h-19z M12 14.5a2.5 2.5 0 100-5 2.5 2.5 0 000 5 M5.5 9.5v5 M18.5 9.5v5',
  close: 'M6 6l12 12 M18 6L6 18',
  plus: 'M12 5v14 M5 12h14',
  minus: 'M5 12h14',
  search: 'M10.5 17a6.5 6.5 0 100-13 6.5 6.5 0 000 13z M15.5 15.5L20 20',
  'chevron-down': 'M6 9.5l6 6 6-6',
  'chevron-up': 'M6 14.5l6-6 6 6',
  'chevron-end': 'M9.5 6l6 6-6 6',
  'chevron-start': 'M14.5 6l-6 6 6 6',
  'arrow-end': 'M5 12h14 M13 6l6 6-6 6',
  'arrow-start': 'M19 12H5 M11 6l-6 6 6 6',
  'sort-asc': 'M12 19V6 M6.5 11.5L12 6l5.5 5.5',
  'sort-desc': 'M12 5v13 M6.5 12.5L12 18l5.5-5.5',
  columns: 'M4 5h16v14H4z M9.5 5v14 M14.5 5v14',
  calendar: 'M4 6.5h16V20H4z M4 10.5h16 M8 4v4 M16 4v4',
  info: 'M12 21a9 9 0 100-18 9 9 0 000 18z M12 11v5 M12 7.8v.2',
  warning: 'M12 4l9 16H3z M12 10v4.5 M12 17.3v.2',
  error: 'M12 21a9 9 0 100-18 9 9 0 000 18z M9 9l6 6 M15 9l-6 6',
  more: 'M5 12h.01 M12 12h.01 M19 12h.01',
  download: 'M12 4v11 M7 10.5l5 5 5-5 M5 19.5h14',
  play: 'M8 5.5v13l10-6.5z',
  history: 'M3.5 12a8.5 8.5 0 108.5-8.5A8.5 8.5 0 005.8 6.2 M3.5 4v4.2h4.2 M12 7.5V12l3 1.8',
  bell: 'M6 16v-5a6 6 0 0112 0v5l1.5 2h-15z M10 20.5a2.2 2.2 0 004 0',
  image: 'M4 5h16v14H4z M4 16.5l4.5-4.5 3.5 3.5 2.5-2.5 5.5 5.5 M15.5 9.5h.01',
  keys: 'M4 5h7v6H4z M13 5h7v6h-7z M4 13h7v6H4z M13 13h7v6h-7z',
  copy: 'M8.5 8.5h11v11h-11z M15.5 8.5v-4h-11v11h4',
  paste: 'M9 4h6v3H9z M7 5.5H5v15h14v-15h-2 M9 12h6 M9 16h4',
  cut: 'M6.5 20a2.5 2.5 0 100-5 2.5 2.5 0 000 5z M17.5 20a2.5 2.5 0 100-5 2.5 2.5 0 000 5z M8.3 15.6L17 4 M15.7 15.6L7 4',
  refresh: 'M19.5 12a7.5 7.5 0 11-2.2-5.3 M19.5 4v4.5H15',
  'select-all': 'M4 4h3 M10.5 4h3 M17 4h3v3 M20 10.5v3 M20 17v3h-3 M13.5 20h-3 M7 20H4v-3 M4 13.5v-3 M4 7V4 M8 8h8v8H8z',
  wand:'M4.5 19.5L15 9 M13 7l4 4 M18 3v3.5 M16.25 4.75h3.5 M20.5 9.5v2.5 M19.25 10.75h2.5 M9 3.5v2 M8 4.5h2',
} as const

export type IconName = keyof typeof ICON_PATHS

/** Glyphs that point along the reading direction and therefore mirror in RTL. */
const DIRECTIONAL = new Set<IconName>(['chevron-end', 'chevron-start', 'arrow-end', 'arrow-start'])

interface IconProps {
  name: IconName
  size?: number
}

export function Icon({ name, size = 16 }: IconProps) {
  return (
    <svg
      className={DIRECTIONAL.has(name) ? styles.flip : undefined}
      width={size}
      height={size}
      viewBox="0 0 24 24"
      fill="none"
      stroke="currentColor"
      strokeWidth="2"
      strokeLinecap="round"
      strokeLinejoin="round"
      aria-hidden="true"
      focusable="false"
    >
      <path d={ICON_PATHS[name]} />
    </svg>
  )
}
