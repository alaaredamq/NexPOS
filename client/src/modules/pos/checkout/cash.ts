import { roundHalfEven } from '@/ui/format'
import { money } from '../cart/cartUi'

/**
 * Cash in more than one currency (no React, no network). A bill can be paid with dollars and pounds together, and the change given
 * in either. The server checks the sum again; this only works out what the cashier sees.
 */

export interface CashCurrency {
  id: number
  code: string
  notation: string
  /** Units of this currency one US dollar buys. */
  rateToUsd: number
}

/** Notes of one currency, as the API takes them. */
export interface CashRow {
  currencyId: number
  received: number
  change: number
}

/** What was typed per currency id; a currency that is missing or null has nothing in it. */
export type Received = Record<number, number | null>

/** How the change is split: whole notes of the strong currency and the rest in the weak one, or all in one of them. */
export type ChangeMode = 'both' | 'strong' | 'weak'

/** The smallest note worth handing over: 1,000 pounds, one cent otherwise. */
export const smallestNote = (c: CashCurrency) => (c.rateToUsd >= 1000 ? 1000 : 0.01)

export const decimalsOf = (c: CashCurrency) => (c.rateToUsd >= 1000 ? 0 : 2)

export function convert(amount: number, from: CashCurrency, to: CashCurrency): number {
  return from.id === to.id ? amount : (amount / from.rateToUsd) * to.rateToUsd
}

const toNotes = (amount: number, c: CashCurrency, round: (n: number) => number = Math.round) => {
  const note = smallestNote(c)
  return roundHalfEven(round(amount / note + (round === Math.ceil ? -1e-6 : 1e-6)) * note, 2)
}

/** Everything that was handed over, in `to`'s money. Null when nothing was typed. */
export function totalReceived(received: Received, currencies: CashCurrency[], to: CashCurrency): number | null {
  let sum: number | null = null
  for (const c of currencies) {
    const amount = received[c.id]
    if (amount !== null && amount !== undefined) sum = (sum ?? 0) + convert(amount, c, to)
  }
  return sum
}

/** What is still owed when `received` falls short; 0 when it covers the sale to the nearest note of the currencies it came in. */
export function shortOf(received: Received, currencies: CashCurrency[], sale: CashCurrency, due: number): number {
  const total = totalReceived(received, currencies, sale)
  if (total === null) return 0
  const coarsest = Math.max(0, ...currencies.filter((c) => c.id !== sale.id && (received[c.id] ?? 0) > 0).map((c) => convert(smallestNote(c), c, sale)))
  const short = due - total
  return short > Math.max(coarsest - 1e-9, 0.004) ? roundHalfEven(short, 2) : 0
}

/** The amount that would settle what is left, in `c`'s notes, rounded up so it covers it. */
export function restIn(c: CashCurrency, sale: CashCurrency, rest: number): number {
  return toNotes(convert(rest, sale, c), c, Math.ceil)
}

/**
 * The change, per currency id. With one currency it is simply the difference. With two, `strongNotes` (what the cashier typed) or `mode`
 * says how much goes back in the strong currency, and the weak one gets whatever is left.
 */
export function splitChange(excess: number, sale: CashCurrency, currencies: CashCurrency[], mode: ChangeMode, strongNotes: number | null): Record<number, number> {
  if (!(excess > 0.004)) return {}
  const [strong, weak] = changeCurrencies(currencies)
  if (!strong || !weak) return { [sale.id]: roundHalfEven(excess, 2) }

  const inStrong = convert(excess, sale, strong)
  const wanted = strongNotes !== null ? Math.min(strongNotes, inStrong) : mode === 'weak' ? 0 : mode === 'strong' ? inStrong : Math.floor(inStrong + 1e-6)
  const given = roundHalfEven(Math.max(0, wanted), 2)
  const left = mode === 'strong' && strongNotes === null ? 0 : toNotes(convert(Math.max(0, inStrong - given), strong, weak), weak)
  return { [strong.id]: given, [weak.id]: left }
}

/** The two currencies change is given in: the one worth most and the one worth least. Nothing to choose with fewer than two. */
export function changeCurrencies(currencies: CashCurrency[]): [CashCurrency | null, CashCurrency | null] {
  const usable = [...currencies].sort((a, b) => a.rateToUsd - b.rateToUsd)
  const strong = usable.find((c) => c.code === 'USD') ?? usable[0]
  const weak = usable[usable.length - 1]
  return strong && weak && strong.id !== weak.id ? [strong, weak] : [null, null]
}

/** What goes to the server: the currencies something moved in. Null when nothing was typed (the exact amount, in the sale's currency). */
export function cashRows(received: Received, change: Record<number, number>, currencies: CashCurrency[]): CashRow[] | null {
  if (!currencies.some((c) => received[c.id] !== null && received[c.id] !== undefined)) return null
  const rows = currencies
    .map((c) => ({ currencyId: c.id, received: received[c.id] ?? 0, change: change[c.id] ?? 0 }))
    .filter((r) => r.received > 0 || r.change > 0)
  return rows.length > 0 ? rows : null
}

/** `$ 4.00 + LBP 45,000`: the amounts that are not zero. Empty when they all are. */
export function moneyParts(parts: { amount: number; notation: string }[]): string {
  return parts
    .filter((p) => p.amount > 0)
    .map((p) => money(p.amount, p.notation))
    .join(' + ')
}

// How change was last given on this computer: a shop hands it back the same way all day.
const KEY = 'nexpos-change-mode'

export function getChangeMode(): ChangeMode {
  try {
    const saved = localStorage.getItem(KEY)
    return saved === 'strong' || saved === 'weak' ? saved : 'both'
  } catch {
    return 'both'
  }
}

export function setChangeMode(mode: ChangeMode): void {
  try {
    localStorage.setItem(KEY, mode)
  } catch {
    // storage blocked: not remembered
  }
}
