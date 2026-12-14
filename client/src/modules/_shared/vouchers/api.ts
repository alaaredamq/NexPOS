import { keepPreviousData, useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { http } from '@/api/http'
import { useRefreshSession } from '@/core/auth/useSession'
import type { components } from '@/api/schema'

type Schemas = components['schemas']
export type Voucher = Schemas['VoucherDto']
export type VoucherList = Schemas['VoucherDtoPagedResult']
export type VoucherInput = Schemas['VoucherRequest']
export type VoucherSaved = Schemas['VoucherSavedDto']
export type PosCurrency = Schemas['PosCurrencyDto']

/**
 * Whose money it is: a customer paying the shop (receipt vouchers, RV-) or the shop paying a supplier (payment vouchers, PV-).
 * Both live under the account: `/customers/{id}/payments` and `/suppliers/{id}/payments`.
 */
export interface VoucherAccount {
  kind: 'customers' | 'suppliers'
  id: number
}

export type VoucherMethod = 'cash' | 'whish' | 'card' | 'bank' | 'cheque' | 'other'
export const VOUCHER_METHODS: readonly VoucherMethod[] = ['cash', 'whish', 'card', 'bank', 'cheque', 'other']

/** Methods whose money really moves through the shop's books: cash through the open drawer, Whish through the Whish wallet. */
export const movesDrawer = (m: VoucherMethod) => m === 'cash'

export const VOUCHER_PAGE_SIZE = 10

const base = (a: VoucherAccount) => `/${a.kind}/${a.id}/payments`

export const voucherKeys = {
  list: (a: VoucherAccount, page: number) => [a.kind, 'payments', a.id, page] as const,
}

/** The print and PDF addresses of one voucher, and the name its PDF is saved under. */
export const voucherPaper = (a: VoucherAccount, v: Pick<Voucher, 'id' | 'number'>) => ({
  print: `${base(a)}/${v.id}/print`,
  pdf: `${base(a)}/${v.id}/pdf`,
  fileName: `Voucher-${v.number}.pdf`,
})

export function useVouchers(account: VoucherAccount, page: number, enabled = true) {
  return useQuery({
    queryKey: voucherKeys.list(account, page),
    queryFn: ({ signal }) => http.get<VoucherList>(base(account), { query: { page, pageSize: VOUCHER_PAGE_SIZE }, signal }),
    placeholderData: keepPreviousData,
    enabled,
  })
}

/** Active currencies and their rates (every signed-in user may read them). */
export function useVoucherCurrencies() {
  return useQuery({
    queryKey: ['pos', 'currencies'],
    queryFn: ({ signal }) => http.get<PosCurrency[]>('/pos/currencies', { signal }),
    staleTime: 5 * 60_000,
  })
}

/**
 * Records a payment. Everything that shows the account's balance is refetched (the `customers` / `suppliers` queries, ledger and
 * vouchers included), and so are the drawer figures and the Whish wallet, which the money went into or out of.
 */
export function useSaveVoucher(account: VoucherAccount) {
  const client = useQueryClient()
  const refreshSession = useRefreshSession()
  return useMutation({
    mutationFn: (input: VoucherInput) => http.post<VoucherSaved>(base(account), input),
    onSuccess: () => refresh(client, account, refreshSession),
  })
}

export function useCancelVoucher(account: VoucherAccount) {
  const client = useQueryClient()
  const refreshSession = useRefreshSession()
  return useMutation({
    mutationFn: ({ id, reason }: { id: number; reason: string }) => http.post<VoucherSaved>(`${base(account)}/${id}/cancel`, { reason }),
    onSuccess: () => refresh(client, account, refreshSession),
  })
}

/** The shell's drawer chip ("$ 70.00 in drawer") reads the session payload, so that is refetched too. */
function refresh(client: ReturnType<typeof useQueryClient>, account: VoucherAccount, refreshSession: () => Promise<void>) {
  void client.invalidateQueries({ queryKey: [account.kind] })
  void client.invalidateQueries({ queryKey: ['cash-drawer'] })
  void client.invalidateQueries({ queryKey: ['wallets'] })
  void refreshSession()
}

/**
 * About how much `amount` in currency `from` counts as in currency `to`, from the rates to the dollar (1 USD = rateToUsd units).
 * For the preview only: the server converts, with a supplier's own rate when it has one.
 */
export function convert(amount: number, from: PosCurrency | undefined, to: PosCurrency | undefined): number | null {
  if (!from || !to || from.rateToUsd <= 0 || to.rateToUsd <= 0) return null
  if (from.id === to.id) return amount
  return Math.round(((amount / from.rateToUsd) * to.rateToUsd) * 100) / 100
}
