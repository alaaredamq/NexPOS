import { keepPreviousData, useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import type { components } from '@/api/schema'
import { http } from '@/api/http'

type Schemas = components['schemas']
export type Employee = Schemas['EmployeeDto']
export type EmployeeRequest = Schemas['EmployeeRequest']
export type EmployeePayment = Schemas['EmployeePaymentDto']
export type PayrollRow = Schemas['PayrollRowDto']
export type Payroll = Schemas['PayrollDto']

export type PaymentType = 'salary' | 'advance' | 'bonus' | 'deduction'
export type PaidFrom = 'drawer' | 'whish' | 'bank' | 'other'
export const PAYMENT_TYPES: readonly PaymentType[] = ['salary', 'advance', 'bonus', 'deduction']
export const PAID_FROM: readonly PaidFrom[] = ['drawer', 'whish', 'bank', 'other']

const root = ['employees'] as const

export function useEmployees(includeInactive: boolean) {
  return useQuery({
    queryKey: [...root, 'list', includeInactive],
    queryFn: ({ signal }) => http.get<Employee[]>('/employees', { query: { includeInactive }, signal }),
  })
}

/** Every employee's month (`yyyy-mm`): due, paid, left. */
export function usePayroll(month: string) {
  return useQuery({
    queryKey: [...root, 'payroll', month],
    queryFn: ({ signal }) => http.get<Payroll>('/employees/payroll', { query: { month }, signal }),
    placeholderData: keepPreviousData,
  })
}

export function useEmployeePayments(employeeId: number) {
  return useQuery({
    queryKey: [...root, 'payments', employeeId],
    queryFn: ({ signal }) => http.get<EmployeePayment[]>(`/employees/${employeeId}/payments`, { signal }),
  })
}

export function useSaveEmployee() {
  const client = useQueryClient()
  return useMutation({
    mutationFn: ({ id, body }: { id: number | null; body: EmployeeRequest }) =>
      id === null ? http.post<Employee>('/employees', body) : http.put<Employee>(`/employees/${id}`, body),
    onSuccess: () => client.invalidateQueries({ queryKey: root }),
  })
}

export interface PayInput {
  type: PaymentType
  month: string
  amount: number
  day: string
  paidFrom: PaidFrom
  notes: string | null
}

export function usePayEmployee(employeeId: number) {
  const client = useQueryClient()
  return useMutation({
    mutationFn: (body: PayInput) => http.post<EmployeePayment>(`/employees/${employeeId}/payments`, body),
    onSuccess: () => client.invalidateQueries({ queryKey: root }),
  })
}

export function useCancelPayment() {
  const client = useQueryClient()
  return useMutation({
    mutationFn: (paymentId: number) => http.post<EmployeePayment>(`/employees/payments/${paymentId}/cancel`),
    onSuccess: () => client.invalidateQueries({ queryKey: root }),
  })
}

/** The currencies a salary can be paid in (the till's list: every signed-in user may read it). */
export function useCurrencies() {
  return useQuery({
    queryKey: ['pos', 'currencies'],
    queryFn: ({ signal }) => http.get<Schemas['PosCurrencyDto'][]>('/pos/currencies', { signal }),
  })
}
