import { useCallback, useMemo } from 'react'
import { useSearchParams } from 'react-router-dom'
import type { DateRangeValue } from '@/ui/DateRange'
import { toDateInputValue } from '@/ui/format'
import type { Range } from './api'

const ISO_DAY = /^\d{4}-\d{2}-\d{2}$/

export function lastDays(days: number): Range {
  const to = new Date()
  const from = new Date(to.getFullYear(), to.getMonth(), to.getDate() - (days - 1))
  return { from: toDateInputValue(from), to: toDateInputValue(to) }
}

/** The calendar month `offset` months from this one (0 this month, -1 last month), first to last day. */
export function monthRange(offset: number, today = new Date()): Range {
  const from = new Date(today.getFullYear(), today.getMonth() + offset, 1)
  const to = new Date(today.getFullYear(), today.getMonth() + offset + 1, 0)
  return { from: toDateInputValue(from), to: toDateInputValue(to) }
}

/** The calendar quarter `offset` quarters from this one (0 this quarter, -1 last quarter), first to last day. */
export function quarterRange(offset: number, today = new Date()): Range {
  const first = Math.floor(today.getMonth() / 3) * 3 + offset * 3
  const from = new Date(today.getFullYear(), first, 1)
  const to = new Date(today.getFullYear(), first + 3, 0)
  return { from: toDateInputValue(from), to: toDateInputValue(to) }
}

/** Pass a module-level `fallback` (a new function each render would rebuild the range every time).
 * The range lives in the URL (`?from=2026-10-01&to=2026-10-31`): a refresh, the back button and a copied link show the same report. */
export function useRangeParam(fallback: () => Range) {
  const [search, setSearch] = useSearchParams()
  const from = search.get('from') ?? ''
  const to = search.get('to') ?? ''
  const range = useMemo<Range>(() => (ISO_DAY.test(from) && ISO_DAY.test(to) && from <= to ? { from, to } : fallback()), [from, to, fallback])
  const setRange = useCallback((next: DateRangeValue) => setSearch(next.from && next.to ? { from: next.from, to: next.to } : {}, { replace: true }), [setSearch])
  return [range, setRange] as const
}
