import { fromDateInputValue, toDateInputValue } from '@/ui/format'

/** `yyyy-mm-dd` moved by `days`. */
export function addDays(day: string, days: number): string {
  const d = fromDateInputValue(day)
  d.setDate(d.getDate() + days)
  return toDateInputValue(d)
}

/** The Monday of the week holding `day` (`yyyy-mm-dd`). */
export function weekStart(day: string): string {
  const d = fromDateInputValue(day)
  return addDays(day, -((d.getDay() + 6) % 7))
}

/** `HH:mm` to minutes after midnight (null when not a time). */
export function toMinutes(time: string): number | null {
  const m = /^(\d{1,2}):(\d{2})$/.exec(time)
  if (!m) return null
  const h = Number(m[1])
  const min = Number(m[2])
  return h < 24 && min < 60 ? h * 60 + min : null
}

/** Minutes as hours and minutes: `7:05`. */
export function formatDuration(minutes: number): string {
  const sign = minutes < 0 ? '-' : ''
  const abs = Math.abs(Math.round(minutes))
  return `${sign}${Math.floor(abs / 60)}:${String(abs % 60).padStart(2, '0')}`
}
