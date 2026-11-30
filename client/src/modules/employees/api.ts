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

export type EmployeeUserOption = Schemas['EmployeeUserOptionDto']

/** The app's users and who each is linked to, to pick an employee's login (only for people who manage staff). */
export function useUserOptions(enabled = true) {
  return useQuery({
    queryKey: [...root, 'user-options'],
    queryFn: ({ signal }) => http.get<EmployeeUserOption[]>('/employees/user-options', { signal }),
    enabled,
  })
}

/** The currencies a salary can be paid in (the till's list: every signed-in user may read it). */
export function useCurrencies() {
  return useQuery({
    queryKey: ['pos', 'currencies'],
    queryFn: ({ signal }) => http.get<Schemas['PosCurrencyDto'][]>('/pos/currencies', { signal }),
  })
}

// ---------------------------------------------------------------- shifts, rota, attendance

export type Shift = Schemas['ShiftDto']
export type ShiftRequest = Schemas['ShiftRequest']
export type RotaEntry = Schemas['RotaEntryDto']
export type AttendanceRow = Schemas['AttendanceRowDto']
export type AttendanceDay = Schemas['AttendanceDayDto']
export type AttendanceMonthRow = Schemas['AttendanceMonthRowDto']
export type AttendanceMonth = Schemas['AttendanceMonthDto']

export type AttendanceStatus = 'present' | 'absent' | 'leave' | 'sick'
export const ATTENDANCE_STATUSES: readonly AttendanceStatus[] = ['present', 'absent', 'leave', 'sick']

export function useShifts(includeInactive = false) {
  return useQuery({
    queryKey: [...root, 'shifts', includeInactive],
    queryFn: ({ signal }) => http.get<Shift[]>('/employees/shifts', { query: { includeInactive }, signal }),
  })
}

export function useSaveShift() {
  const client = useQueryClient()
  return useMutation({
    mutationFn: ({ id, body }: { id: number | null; body: ShiftRequest }) =>
      id === null ? http.post<Shift>('/employees/shifts', body) : http.put<Shift>(`/employees/shifts/${id}`, body),
    onSuccess: () => client.invalidateQueries({ queryKey: root }),
  })
}

/** The rota from `from` to `to` (`yyyy-mm-dd`). */
export function useRota(from: string, to: string) {
  return useQuery({
    queryKey: [...root, 'rota', from, to],
    queryFn: ({ signal }) => http.get<RotaEntry[]>('/employees/rota', { query: { from, to }, signal }),
    placeholderData: keepPreviousData,
  })
}

/** Puts an employee on a shift for a day, or (`shiftId` null) gives them the day off. */
export function useSetRota() {
  const client = useQueryClient()
  return useMutation({
    mutationFn: ({ employeeId, day, shiftId }: { employeeId: number; day: string; shiftId: number | null }) =>
      http.put<RotaEntry | undefined>(`/employees/${employeeId}/rota/${day}`, { shiftId }),
    onSuccess: () => client.invalidateQueries({ queryKey: root }),
  })
}

/** Copies the week starting `from` onto the week starting `to` (days already set are kept). */
export function useCopyWeek() {
  const client = useQueryClient()
  return useMutation({
    mutationFn: (body: { from: string; to: string }) => http.post<Schemas['CopyWeekResultDto']>('/employees/rota/copy-week', body),
    onSuccess: () => client.invalidateQueries({ queryKey: root }),
  })
}

export function useAttendanceDay(day: string) {
  return useQuery({
    queryKey: [...root, 'attendance', 'day', day],
    queryFn: ({ signal }) => http.get<AttendanceDay>('/employees/attendance', { query: { day }, signal }),
    placeholderData: keepPreviousData,
  })
}

export function useAttendanceMonth(month: string) {
  return useQuery({
    queryKey: [...root, 'attendance', 'month', month],
    queryFn: ({ signal }) => http.get<AttendanceMonth>('/employees/attendance/month', { query: { month }, signal }),
    placeholderData: keepPreviousData,
  })
}

export function useEmployeeAttendance(employeeId: number, month: string) {
  return useQuery({
    queryKey: [...root, 'attendance', 'employee', employeeId, month],
    queryFn: ({ signal }) => http.get<AttendanceRow[]>(`/employees/${employeeId}/attendance`, { query: { month }, signal }),
  })
}

export function useClock() {
  const client = useQueryClient()
  return useMutation({
    mutationFn: ({ employeeId, action }: { employeeId: number; action: 'in' | 'out' }) =>
      http.post<AttendanceRow>(`/employees/${employeeId}/clock-${action}`),
    onSuccess: () => client.invalidateQueries({ queryKey: root }),
  })
}

export interface AttendanceInput {
  status: AttendanceStatus
  clockIn: string | null
  clockOut: string | null
  notes: string | null
}

export function useRecordAttendance() {
  const client = useQueryClient()
  return useMutation({
    mutationFn: ({ employeeId, day, body }: { employeeId: number; day: string; body: AttendanceInput }) =>
      http.put<AttendanceRow>(`/employees/${employeeId}/attendance/${day}`, body),
    onSuccess: () => client.invalidateQueries({ queryKey: root }),
  })
}

export function useClearAttendance() {
  const client = useQueryClient()
  return useMutation({
    mutationFn: ({ employeeId, day }: { employeeId: number; day: string }) => http.delete<void>(`/employees/${employeeId}/attendance/${day}`),
    onSuccess: () => client.invalidateQueries({ queryKey: root }),
  })
}

// ---------------------------------------------------------------- documents kept with an attendance day

export type AttendanceAttachment = Schemas['AttendanceAttachmentDto']

const filesPath = (employeeId: number, day: string) => `/employees/${employeeId}/attendance/${day}/attachments`

/** The documents of an employee's recorded day (`enabled`: only once the day is recorded). */
export function useAttendanceAttachments(employeeId: number, day: string, enabled: boolean) {
  return useQuery({
    queryKey: [...root, 'attendance', 'files', employeeId, day],
    queryFn: ({ signal }) => http.get<AttendanceAttachment[]>(filesPath(employeeId, day), { signal }),
    enabled,
  })
}

export function useAddAttendanceAttachment() {
  const client = useQueryClient()
  return useMutation({
    mutationFn: ({ employeeId, day, file, note }: { employeeId: number; day: string; file: File; note?: string }) => {
      const form = new FormData()
      form.append('file', file)
      if (note) form.append('note', note)
      return http.post<AttendanceAttachment>(filesPath(employeeId, day), form)
    },
    onSuccess: () => client.invalidateQueries({ queryKey: root }),
  })
}

export function useRemoveAttendanceAttachment() {
  const client = useQueryClient()
  return useMutation({
    mutationFn: ({ employeeId, day, id }: { employeeId: number; day: string; id: number }) => http.delete<void>(`${filesPath(employeeId, day)}/${id}`),
    onSuccess: () => client.invalidateQueries({ queryKey: root }),
  })
}

/** The file itself, fetched with the session. */
export const attendanceAttachmentFile = (employeeId: number, day: string, id: number) => http.download(`${filesPath(employeeId, day)}/${id}`)
