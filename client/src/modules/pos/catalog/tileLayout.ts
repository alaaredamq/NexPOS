import { useCallback, useSyncExternalStore } from 'react'

/**
 * How the till lays out its product keys.
 * - `pictures`: a picture on top, name and price below. Products without a picture get a lettered tile in their category colour, so
 *   every key is the same height and the grid keeps its rhythm.
 * - `compact`: name and price only (the original keycap). Fits about twice as many keys on screen.
 *
 * A per-computer choice remembered in this browser (several tills can share one database, and a small screen may prefer compact keys).
 * Until a till chooses, it follows the shop: pictures as soon as one active product has a picture, compact otherwise.
 */
export type TileLayout = 'pictures' | 'compact'

const KEY = 'nexpos-pos-tile-layout'
const listeners = new Set<() => void>()

function read(): TileLayout | null {
  try {
    const value = localStorage.getItem(KEY)
    return value === 'pictures' || value === 'compact' ? value : null
  } catch {
    return null
  }
}

function write(layout: TileLayout): void {
  try {
    localStorage.setItem(KEY, layout)
  } catch {
    // storage blocked: kept for this visit only
  }
  memory = layout
  listeners.forEach((listener) => listener())
}

let memory: TileLayout | null = null

function subscribe(listener: () => void) {
  listeners.add(listener)
  return () => listeners.delete(listener)
}

const snapshot = () => memory ?? read()

/** The layout to draw (the till's own choice, or the shop's default) and a setter that remembers the choice. */
export function useTileLayout(shopHasPictures: boolean): [TileLayout, (layout: TileLayout) => void] {
  const chosen = useSyncExternalStore(subscribe, snapshot, () => null)
  const set = useCallback((layout: TileLayout) => write(layout), [])
  return [chosen ?? (shopHasPictures ? 'pictures' : 'compact'), set]
}

/** Up to two letters for a product without a picture: the first letter of its first two words ("Iced Latte" is "IL", "Cola" is "C"). */
export function monogram(name: string): string {
  const words = name
    .trim()
    .split(/\s+/)
    .map((word) => word.replace(/^[^\p{L}\p{N}]+/u, ''))
    .filter(Boolean)
  const letters = words.slice(0, 2).map((word) => Array.from(word)[0] ?? '')
  return letters.join('').toLocaleUpperCase()
}

/** Test hook: forget the in-memory choice so each test starts from storage. */
export function resetTileLayoutForTests() {
  memory = null
}
