import { keepPreviousData, useQuery } from '@tanstack/react-query'
import type { components } from '@/api/schema'
import { http } from '@/api/http'

type Schemas = components['schemas']
export type Statement = Schemas['StatementDto']
export type StatementEntry = Schemas['StatementEntryDto']

export type StatementParty = 'customers' | 'suppliers'

/** `from` empty = from the first entry; `to` is always a day (`yyyy-MM-dd`). */
export interface StatementPeriod {
  from: string
  to: string
}

/** `?from=…&to=…` for the statement, its PDF and its print (an empty `from` is left out: the whole history). */
export function periodQuery(period: StatementPeriod): string {
  const params = new URLSearchParams()
  if (period.from) params.set('from', period.from)
  params.set('to', period.to)
  return `?${params.toString()}`
}

export const statementPath = (party: StatementParty, id: number, period: StatementPeriod, suffix = '') =>
  `/${party}/${id}/statement${suffix}${periodQuery(period)}`

export function useStatement(party: StatementParty, id: number, period: StatementPeriod) {
  return useQuery({
    queryKey: ['statement', party, id, period] as const,
    queryFn: ({ signal }) => http.get<Statement>(statementPath(party, id, period), { signal }),
    enabled: Number.isFinite(id) && id > 0 && period.to !== '',
    placeholderData: keepPreviousData,
  })
}
