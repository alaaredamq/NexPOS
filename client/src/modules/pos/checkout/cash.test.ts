import { beforeEach, describe, expect, it } from 'vitest'
import { cashRows, changeCurrencies, getChangeMode, restIn, setChangeMode, shortOf, splitChange, totalReceived, type CashCurrency } from './cash'

const USD: CashCurrency = { id: 1, code: 'USD', notation: '$', rateToUsd: 1 }
const LBP: CashCurrency = { id: 3, code: 'LBP', notation: 'LBP', rateToUsd: 89500 }
const both = [USD, LBP]

describe('cash in two currencies', () => {
  it('works out the bill on the website: 1,607,000 LBP paid with $10 and 800,000 LBP gives 88,000 LBP back', () => {
    const received = { 1: 10, 3: 800_000 }
    const total = totalReceived(received, both, LBP)!
    expect(total).toBe(1_695_000)
    expect(shortOf(received, both, LBP, 1_607_000)).toBe(0)
    expect(splitChange(total - 1_607_000, LBP, both, 'both', null)).toEqual({ 1: 0, 3: 88_000 })
  })

  it('gives whole dollars and the rest in pounds, all of one, or the dollars the cashier has', () => {
    // 5.50 paid with a ten: 4.50 back.
    expect(splitChange(4.5, USD, both, 'both', null)).toEqual({ 1: 4, 3: 45_000 }) // 44,750 to the nearest 1,000
    expect(splitChange(4.5, USD, both, 'strong', null)).toEqual({ 1: 4.5, 3: 0 })
    expect(splitChange(4.5, USD, both, 'weak', null)).toEqual({ 1: 0, 3: 403_000 }) // 402,750
    expect(splitChange(4.5, USD, both, 'both', 1)).toEqual({ 1: 1, 3: 313_000 }) // 3.50 = 313,250
    expect(splitChange(4.5, USD, both, 'both', 20)).toEqual({ 1: 4.5, 3: 0 }) // never more than the change
    expect(splitChange(0, USD, both, 'both', null)).toEqual({})
  })

  it('never loses a whole dollar to a rounding error', () => {
    expect(splitChange(10 - 6 + 1e-10, USD, both, 'both', null)).toEqual({ 1: 4, 3: 0 })
    expect(splitChange(3.9999999, USD, both, 'both', null)).toEqual({ 1: 4, 3: 0 })
  })

  it('a shop with one currency gets the plain difference', () => {
    expect(changeCurrencies([USD])).toEqual([null, null])
    expect(splitChange(1.25, USD, [USD], 'both', null)).toEqual({ 1: 1.25 })
  })

  it('is short until the notes cover the sale, give or take less than the smallest pound note', () => {
    expect(shortOf({}, both, USD, 6.4)).toBe(0) // nothing typed: the exact amount
    expect(shortOf({ 1: 5 }, both, USD, 6.4)).toBe(1.4)
    expect(shortOf({ 3: 572_000 }, both, USD, 6.4)).toBe(0) // 572,800 due: no note makes up 800
    expect(shortOf({ 3: 571_000 }, both, USD, 6.4)).toBe(0.02)
    expect(shortOf({ 1: 6.39 }, both, USD, 6.4)).toBe(0.01) // dollars have cents
  })

  it('offers what is left in either currency, rounded up to a note', () => {
    expect(restIn(LBP, USD, 1.4)).toBe(126_000) // 125,300
    expect(restIn(USD, LBP, 712_000)).toBe(7.96)
    expect(restIn(LBP, LBP, 712_000)).toBe(712_000)
  })

  it('sends only the currencies that moved, and nothing when nothing was typed', () => {
    expect(cashRows({}, {}, both)).toBeNull()
    expect(cashRows({ 1: 10 }, { 1: 4, 3: 0 }, both)).toEqual([{ currencyId: 1, received: 10, change: 4 }])
    expect(cashRows({ 1: 10 }, { 1: 4, 3: 45_000 }, both)).toEqual([
      { currencyId: 1, received: 10, change: 4 },
      { currencyId: 3, received: 0, change: 45_000 },
    ])
  })
})

describe('how change is given', () => {
  beforeEach(() => localStorage.clear())

  it('is remembered on this computer', () => {
    expect(getChangeMode()).toBe('both')
    setChangeMode('weak')
    expect(getChangeMode()).toBe('weak')
  })
})
