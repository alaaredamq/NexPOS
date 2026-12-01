import { useId, useState } from 'react'
import { useTranslation } from 'react-i18next'
import { isApiError } from '@/api/http'
import { Permissions } from '@/api/permissions'
import { useCan } from '@/core/permissions/permissions'
import { Button } from '@/ui/Button'
import { ChipGroup } from '@/ui/ChipGroup'
import { confirm } from '@/ui/confirm'
import { DataTable, type Column } from '@/ui/DataTable'
import { formatDate, formatMoney, toDateInputValue } from '@/ui/format'
import { NumericInput } from '@/ui/form/NumericInput'
import { Loader } from '@/ui/Loader'
import { Modal, ModalBody, ModalFooter } from '@/ui/Modal'
import { PageHeader } from '@/ui/PageHeader'
import { Skeleton } from '@/ui/Skeleton'
import { StatusBadge } from '@/ui/StatusBadge'
import { toast } from '@/ui/toast'
import {
  PAID_FROM,
  PAYMENT_TYPES,
  useCancelPayment,
  useCurrencies,
  useEmployeePayments,
  useEmployees,
  usePayEmployee,
  usePayroll,
  useSaveEmployee,
  useUserOptions,
  type Employee,
  type PaidFrom,
  type PaymentType,
  type PayrollRow,
} from './api'
import { EmployeesTabs } from './EmployeesTabs'
import styles from './employees.module.css'

const today = () => toDateInputValue(new Date())
const thisMonth = () => today().slice(0, 7)

/**
 * `/app/employees`: the payroll of a month - each employee's salary, bonuses and deductions against the salary and advances paid, and what
 * is left - with "Pay" on each row, the staff list, and each employee's pay history. Money paid is an expense in "Salaries".
 */
export default function EmployeesPage() {
  const { t } = useTranslation(['employees', 'common'])
  const canManage = useCan(Permissions.Employees_Manage)
  const [month, setMonth] = useState(thisMonth)
  const payroll = usePayroll(month)
  const [showLeft, setShowLeft] = useState(false)
  const staff = useEmployees(showLeft)
  const [editing, setEditing] = useState<Employee | 'new' | null>(null)
  const [paying, setPaying] = useState<PayrollRow | null>(null)
  const [history, setHistory] = useState<{ id: number; name: string; notation: string } | null>(null)

  const money = (row: { currencyNotation: string }, value: number) => formatMoney(value, row.currencyNotation)
  const columns: Column<PayrollRow>[] = [
    { key: 'name', header: t('Employee'), required: true, cell: (r) => <strong><bdi>{r.name}</bdi></strong> },
    { key: 'due', header: t('Due'), align: 'end', cell: (r) => money(r, r.due) },
    { key: 'advances', header: t('Advances'), align: 'end', hideBelow: 800, cell: (r) => money(r, r.advances) },
    { key: 'paid', header: t('Paid'), align: 'end', cell: (r) => money(r, r.paid) },
    {
      key: 'absent',
      header: t('AbsentDays'),
      align: 'end',
      hideBelow: 900,
      cell: (r) => (r.absentDays > 0 ? <span className={styles.owed}>{r.absentDays}</span> : <span className={styles.muted}>0</span>),
    },
    {
      key: 'left',
      header: t('Left'),
      align: 'end',
      required: true,
      cell: (r) => <strong className={r.left > 0 ? styles.owed : undefined}>{money(r, r.left)}</strong>,
    },
    {
      key: 'actions',
      header: '',
      align: 'end',
      cell: (r) => (
        <span className={styles.actions}>
          <Button variant="ghost" onClick={() => setHistory({ id: r.employeeId, name: r.name, notation: r.currencyNotation })}>
            {t('History')}
          </Button>
          {canManage && <Button onClick={() => setPaying(r)}>{t('Pay')}</Button>}
        </span>
      ),
    },
  ]

  return (
    <div className={styles.page}>
      <PageHeader title={t('Title')} primaryActionLabel={canManage ? t('AddEmployee') : undefined} onPrimaryAction={canManage ? () => setEditing('new') : undefined} />
      <EmployeesTabs />
      <p className={styles.intro}>{t('Intro')}</p>

      <section className={styles.card} aria-labelledby="payroll-title">
        <div className={styles.head}>
          <h2 className={styles.cardTitle} id="payroll-title">
            {t('Payroll')}
          </h2>
          <label className={styles.inline}>
            <span>{t('Month')}</span>
            <input type="month" className={styles.input} value={month} onChange={(e) => e.target.value && setMonth(e.target.value)} />
          </label>
        </div>
        {payroll.isPending ? (
          <Skeleton height={200} />
        ) : payroll.isError ? (
          <p role="alert">{payroll.error.message}</p>
        ) : (
          <DataTable<PayrollRow> caption={t('Payroll')} columns={columns} rows={payroll.data.rows} rowKey={(r) => r.employeeId} emptyTitle={t('NoEmployees')} />
        )}
      </section>

      <section className={styles.card} aria-labelledby="staff-title">
        <div className={styles.head}>
          <h2 className={styles.cardTitle} id="staff-title">
            {t('Staff')}
          </h2>
          <label className={styles.inline}>
            <input type="checkbox" checked={showLeft} onChange={(e) => setShowLeft(e.target.checked)} />
            {t('ShowLeft')}
          </label>
        </div>
        {staff.isPending ? (
          <Loader size="sm" tone="muted" />
        ) : staff.isError ? (
          <p role="alert">{staff.error.message}</p>
        ) : staff.data.length === 0 ? (
          <p className={styles.muted}>{t('NoEmployees')}</p>
        ) : (
          <ul className={styles.staff}>
            {staff.data.map((e) => (
              <li key={e.id}>
                <span>
                  <strong><bdi>{e.name}</bdi></strong>
                  {e.position && <span className={styles.muted}> · {e.position}</span>}
                  {e.username && (
                    <span className={styles.muted}>
                      {' · '}
                      {t('LoginOf', { username: e.username, role: e.userRole ?? '' })}
                    </span>
                  )}
                  {!e.isActive && <StatusBadge tone="neutral" label={t('LeftTheShop')} />}
                </span>
                <span className={styles.actions}>
                  <span className={styles.muted}>{t('SalaryOf', { amount: formatMoney(e.monthlySalary, e.currencyNotation) })}</span>
                  {canManage && (
                    <Button variant="ghost" onClick={() => setEditing(e)}>
                      {t('Edit')}
                    </Button>
                  )}
                </span>
              </li>
            ))}
          </ul>
        )}
      </section>

      {editing && <EmployeeDialog employee={editing === 'new' ? null : editing} onClose={() => setEditing(null)} />}
      {paying && <PayDialog row={paying} month={month} onClose={() => setPaying(null)} />}
      {history && <HistoryDialog employee={history} canManage={canManage} onClose={() => setHistory(null)} />}
    </div>
  )
}

function EmployeeDialog({ employee, onClose }: { employee: Employee | null; onClose: () => void }) {
  const { t } = useTranslation('employees')
  const currencies = useCurrencies()
  const users = useUserOptions()
  const save = useSaveEmployee()
  const [userId, setUserId] = useState<number | null>(employee?.userId ?? null)
  const [firstName, setFirstName] = useState(employee?.firstName ?? '')
  const [lastName, setLastName] = useState(employee?.lastName ?? '')
  const [phone, setPhone] = useState(employee?.phone ?? '')
  const [position, setPosition] = useState(employee?.position ?? '')
  const [hireDate, setHireDate] = useState(employee?.hireDate ?? '')
  const [salary, setSalary] = useState<number | null>(employee?.monthlySalary ?? null)
  const [currencyChoice, setCurrencyId] = useState<number | null>(employee?.currencyId ?? null)
  const [active, setActive] = useState(employee?.isActive ?? true)
  const [error, setError] = useState<string | null>(null)
  const ids = { first: useId(), last: useId(), phone: useId(), position: useId(), hire: useId(), salary: useId(), currency: useId(), user: useId(), userHint: useId() }
  const currencyId = currencyChoice ?? currencies.data?.find((c) => c.isDefault)?.id ?? currencies.data?.[0]?.id ?? null

  const submit = async () => {
    setError(null)
    if (!firstName.trim()) return setError(t('ErrFirstName'))
    if (salary === null || salary < 0 || currencyId === null) return setError(t('ErrSalary'))
    try {
      await save.mutateAsync({
        id: employee?.id ?? null,
        body: {
          firstName: firstName.trim(),
          lastName: lastName.trim(),
          phone: phone.trim() || null,
          position: position.trim() || null,
          hireDate: hireDate || null,
          monthlySalary: salary,
          currencyId,
          isActive: active,
          notes: employee?.notes ?? null,
          userId,
        },
      })
      toast.success(t('Saved'))
      onClose()
    } catch (e) {
      setError(isApiError(e) ? e.message : t('SaveFailed'))
    }
  }

  return (
    <Modal onClose={onClose} width={480} title={employee ? t('EditEmployee') : t('AddEmployee')}>
      <ModalBody>
        <div className={styles.form}>
          {error && (
            <p role="alert" className={styles.error}>
              {error}
            </p>
          )}
          <div className={styles.row}>
            <label className={styles.field} htmlFor={ids.first}>
              {t('FirstName')}
              <input id={ids.first} className={styles.input} value={firstName} maxLength={100} onChange={(e) => setFirstName(e.target.value)} />
            </label>
            <label className={styles.field} htmlFor={ids.last}>
              {t('LastName')}
              <input id={ids.last} className={styles.input} value={lastName} maxLength={100} onChange={(e) => setLastName(e.target.value)} />
            </label>
          </div>
          <div className={styles.row}>
            <label className={styles.field} htmlFor={ids.position}>
              {t('Position')}
              <input id={ids.position} className={styles.input} value={position} maxLength={100} onChange={(e) => setPosition(e.target.value)} />
            </label>
            <label className={styles.field} htmlFor={ids.phone}>
              {t('Phone')}
              <input id={ids.phone} className={styles.input} value={phone} maxLength={30} dir="ltr" onChange={(e) => setPhone(e.target.value)} />
            </label>
          </div>
          <div className={styles.row}>
            <span className={styles.field}>
              {t('MonthlySalary')}
              <NumericInput value={salary} onChange={setSalary} decimals={2} min={0} aria-label={t('MonthlySalary')} />
            </span>
            <label className={styles.field} htmlFor={ids.currency}>
              {t('Currency')}
              <select id={ids.currency} className={styles.input} value={currencyId ?? ''} onChange={(e) => setCurrencyId(Number(e.target.value))}>
                {(currencies.data ?? []).map((c) => (
                  <option key={c.id} value={c.id}>
                    {c.code} ({c.notation})
                  </option>
                ))}
              </select>
            </label>
          </div>
          <label className={styles.field} htmlFor={ids.user}>
            {t('AppLogin')}
            <select id={ids.user} aria-describedby={ids.userHint} className={styles.input} value={userId ?? ''} onChange={(e) => setUserId(e.target.value ? Number(e.target.value) : null)}>
              <option value="">{t('NoLogin')}</option>
              {(users.data ?? []).map((u) => {
                const takenBy = u.employeeId != null && u.employeeId !== employee?.id ? u.employeeName : null
                return (
                  <option key={u.id} value={u.id} disabled={takenBy != null}>
                    {u.username} ({u.role}){takenBy ? ` - ${t('LinkedTo', { name: takenBy })}` : ''}
                    {!u.isActive ? ` - ${t('LoginDisabled')}` : ''}
                  </option>
                )
              })}
            </select>
          </label>
          <p id={ids.userHint} className={styles.hint}>
            {t('AppLoginHint')}
          </p>
          <label className={styles.field} htmlFor={ids.hire}>
            {t('HireDate')}
            <input id={ids.hire} type="date" className={styles.input} value={hireDate} onChange={(e) => setHireDate(e.target.value)} />
          </label>
          <label className={styles.inline}>
            <input type="checkbox" checked={active} onChange={(e) => setActive(e.target.checked)} />
            {t('StillWorking')}
          </label>
        </div>
      </ModalBody>
      <ModalFooter>
        <Button variant="ghost" onClick={onClose} disabled={save.isPending}>
          {t('Cancel')}
        </Button>
        <Button variant="primary" onClick={() => void submit()} loading={save.isPending}>
          {t('Save')}
        </Button>
      </ModalFooter>
    </Modal>
  )
}

/** Pays a salary, an advance or a bonus (as a "Salaries" expense) or records a deduction, for the month on screen. */
function PayDialog({ row, month, onClose }: { row: PayrollRow; month: string; onClose: () => void }) {
  const { t } = useTranslation('employees')
  const pay = usePayEmployee(row.employeeId)
  const [type, setType] = useState<PaymentType>(row.left > 0 ? 'salary' : 'advance')
  const [amount, setAmount] = useState<number | null>(row.left > 0 ? row.left : null)
  const [paidFrom, setPaidFrom] = useState<PaidFrom>('drawer')
  const [day, setDay] = useState(today)
  const [notes, setNotes] = useState('')
  const [error, setError] = useState<string | null>(null)
  const ids = { day: useId(), notes: useId() }

  const submit = async () => {
    setError(null)
    if (!amount || amount <= 0) return setError(t('ErrAmount'))
    try {
      await pay.mutateAsync({ type, month, amount, day, paidFrom, notes: notes.trim() || null })
      toast.success(t('PaySaved'))
      onClose()
    } catch (e) {
      setError(isApiError(e) ? e.message : t('SaveFailed'))
    }
  }

  return (
    <Modal onClose={onClose} width={460} title={t('PayTitle', { name: row.name, month })}>
      <ModalBody>
        <div className={styles.form}>
          {error && (
            <p role="alert" className={styles.error}>
              {error}
            </p>
          )}
          <p className={styles.muted}>{t('PayLeft', { amount: formatMoney(row.left, row.currencyNotation) })}</p>
          <ChipGroup size="sm" aria-label={t('Type')} options={PAYMENT_TYPES.map((p) => ({ value: p, label: t(`Type_${p}`) }))} value={type} onChange={(v) => setType(v as PaymentType)} />
          <span className={styles.field}>
            {t('Amount')}
            <NumericInput value={amount} onChange={setAmount} decimals={2} min={0} prefix={row.currencyNotation || undefined} aria-label={t('Amount')} />
          </span>
          {type === 'deduction' ? (
            <>
              <p className={styles.muted}>{t('DeductionHint')}</p>
              {row.absentDays > 0 && <p className={styles.muted}>{t('AbsentThisMonth', { count: row.absentDays })}</p>}
            </>
          ) : (
            <span className={styles.field}>
              {t('PaidFrom')}
              <ChipGroup size="sm" aria-label={t('PaidFrom')} options={PAID_FROM.map((p) => ({ value: p, label: t(`PaidFrom_${p}`) }))} value={paidFrom} onChange={(v) => setPaidFrom(v as PaidFrom)} />
            </span>
          )}
          <label className={styles.field} htmlFor={ids.day}>
            {t('Day')}
            <input id={ids.day} type="date" className={styles.input} value={day} max={today()} onChange={(e) => setDay(e.target.value)} />
          </label>
          <label className={styles.field} htmlFor={ids.notes}>
            {t('Notes')}
            <input id={ids.notes} className={styles.input} value={notes} maxLength={500} onChange={(e) => setNotes(e.target.value)} />
          </label>
        </div>
      </ModalBody>
      <ModalFooter>
        <Button variant="ghost" onClick={onClose} disabled={pay.isPending}>
          {t('Cancel')}
        </Button>
        <Button variant="primary" onClick={() => void submit()} loading={pay.isPending}>
          {type === 'deduction' ? t('Record') : t('Pay')}
        </Button>
      </ModalFooter>
    </Modal>
  )
}

function HistoryDialog({ employee, canManage, onClose }: { employee: { id: number; name: string; notation: string }; canManage: boolean; onClose: () => void }) {
  const { t } = useTranslation('employees')
  const lines = useEmployeePayments(employee.id)
  const cancel = useCancelPayment()

  const askCancel = async (id: number) => {
    const ok = await confirm({ title: t('CancelLineTitle'), message: t('CancelLineMessage'), confirmLabel: t('CancelLine'), danger: true })
    if (!ok) return
    try {
      await cancel.mutateAsync(id)
    } catch (e) {
      toast.error(isApiError(e) ? e.message : t('SaveFailed'))
    }
  }

  return (
    <Modal onClose={onClose} width={560} title={t('HistoryOf', { name: employee.name })}>
      <ModalBody>
        {lines.isPending ? (
          <Loader size="sm" tone="muted" />
        ) : lines.isError ? (
          <p role="alert">{lines.error.message}</p>
        ) : lines.data.length === 0 ? (
          <p className={styles.muted}>{t('NoPayments')}</p>
        ) : (
          <ul className={styles.staff}>
            {lines.data.map((p) => (
              <li key={p.id} data-cancelled={p.isCancelled || undefined}>
                <span>
                  <strong>{t(`Type_${p.type}`)}</strong> <span className={styles.muted}>· {p.month} · {formatDate(p.paidAt)}</span>
                  {p.isCancelled && <StatusBadge tone="neutral" label={t('Cancelled')} />}
                </span>
                <span className={styles.actions}>
                  <strong dir="ltr">{(p.type === 'deduction' ? '−' : '') + formatMoney(p.amount, employee.notation)}</strong>
                  {canManage && !p.isCancelled && (
                    <Button variant="ghost" onClick={() => void askCancel(p.id)} disabled={cancel.isPending}>
                      {t('CancelLine')}
                    </Button>
                  )}
                </span>
              </li>
            ))}
          </ul>
        )}
      </ModalBody>
    </Modal>
  )
}
