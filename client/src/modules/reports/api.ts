import { keepPreviousData, useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import type { components } from '@/api/schema'
import { http } from '@/api/http'

type Schemas = components['schemas']
export type ReportsSummary = Schemas['ReportsSummaryDto']
export type SalesReport = Schemas['SalesReportDto']
export type SalesReportDay = Schemas['SalesReportDayDto']
export type SalesReportProduct = Schemas['SalesReportProductDto']
export type SalesReportPayment = Schemas['SalesReportPaymentDto']

export interface Range {
  /** Local days, `yyyy-mm-dd`. */
  from: string
  to: string
}

export const reportKeys = {
  summary: ['reports', 'summary'] as const,
  sales: (range: Range) => ['reports', 'sales', range] as const,
}

export function useReportsSummary() {
  return useQuery({ queryKey: reportKeys.summary, queryFn: ({ signal }) => http.get<ReportsSummary>('/reports/summary', { signal }) })
}

export function useSalesReport(range: Range) {
  return useQuery({
    queryKey: reportKeys.sales(range),
    queryFn: ({ signal }) => http.get<SalesReport>('/reports/sales', { query: { ...range }, signal }),
    enabled: range.from !== '' && range.to !== '',
    placeholderData: keepPreviousData,
  })
}

export const reportsApi = {
  csv: (range: Range) => http.download('/reports/sales.csv', { query: { ...range } }),
  pdf: (range: Range) => http.download('/reports/sales.pdf', { query: { ...range } }),
}

export type VatReport = Schemas['VatReportDto']
export type VatReportCurrency = Schemas['VatReportCurrencyDto']
export type VatForm = Schemas['VatFormDto']

/** The VAT return of a period (every plan, any length). */
export function useVatReport(range: Range) {
  return useQuery({
    queryKey: ['reports', 'vat', range] as const,
    queryFn: ({ signal }) => http.get<VatReport>('/reports/vat', { query: { ...range }, signal }),
    enabled: range.from !== '' && range.to !== '',
    placeholderData: keepPreviousData,
  })
}

export const vatReportApi = {
  csv: (range: Range) => http.download('/reports/vat.csv', { query: { ...range } }),
  formPdf: (range: Range) => http.download('/reports/vat/form.pdf', { query: { ...range } }),
}

export type VatThreshold = Schemas['VatThresholdDto']

/** Turnover over the last four quarters against the LBP 5 billion at which VAT registration becomes compulsory. */
export function useVatThreshold(enabled = true) {
  return useQuery({
    queryKey: ['reports', 'vat', 'threshold'] as const,
    queryFn: ({ signal }) => http.get<VatThreshold>('/reports/vat/threshold', { signal }),
    enabled,
    staleTime: 10 * 60_000,
  })
}

export type VatFiling = Schemas['VatFilingDto']

/** The VAT periods the shop filed, the latest first. The latest one not reopened locks every day up to its end. */
export function useVatFilings() {
  return useQuery({ queryKey: ['reports', 'vat', 'filings'] as const, queryFn: ({ signal }) => http.get<VatFiling[]>('/reports/vat/filings', { signal }) })
}

/** Filing or reopening changes what is locked: the report, receipts (void or not) and their returns go stale. */
function useVatFilingMutation<T>(run: (input: T) => Promise<VatFiling>) {
  const client = useQueryClient()
  return useMutation({
    mutationFn: run,
    onSuccess: () => {
      void client.invalidateQueries({ queryKey: ['reports', 'vat'] })
      void client.invalidateQueries({ queryKey: ['credit-notes'] })
    },
  })
}

export const useFileVatPeriod = () =>
  useVatFilingMutation((input: { from: string; to: string; reference: string | null; carriedInLbp: number | null }) => http.post<VatFiling>('/reports/vat/filings', input))

export const useReopenVatPeriod = () =>
  useVatFilingMutation(({ id, reason }: { id: number; reason: string }) => http.post<VatFiling>(`/reports/vat/filings/${id}/reopen`, { reason }))

export type ProfitLoss = Schemas['ProfitLossDto']
export type ProfitLossMonth = Schemas['ProfitLossMonthDto']

/** Profit and loss of a period (every plan, any length). */
export function useProfitLoss(range: Range) {
  return useQuery({
    queryKey: ['reports', 'profit-loss', range] as const,
    queryFn: ({ signal }) => http.get<ProfitLoss>('/reports/profit-loss', { query: { ...range }, signal }),
    enabled: range.from !== '' && range.to !== '',
    placeholderData: keepPreviousData,
  })
}

export const profitLossApi = {
  csv: (range: Range) => http.download('/reports/profit-loss.csv', { query: { ...range } }),
}

export type ProductReport = Schemas['ProductReportDto']
export type ProductSaleLine = Schemas['ProductSaleLineDto']
export type ProductPurchaseLine = Schemas['ProductPurchaseLineDto']

/** One product over a period (same period rules as the sales report). [enabled] false skips the request. */
export function useProductReport(productId: number | null, range: Range, enabled = true) {
  return useQuery({
    queryKey: ['reports', 'product', productId, range] as const,
    queryFn: ({ signal }) => http.get<ProductReport>('/reports/product', { query: { productId, ...range }, signal }),
    enabled: enabled && productId !== null && range.from !== '' && range.to !== '',
    placeholderData: keepPreviousData,
  })
}

export const productReportApi = {
  csv: (productId: number, range: Range) => http.download('/reports/product.csv', { query: { productId, ...range } }),
}
