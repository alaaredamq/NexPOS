import { useId, useState } from 'react'
import { useTranslation } from 'react-i18next'
import { isApiError } from '@/api/http'
import { Permissions } from '@/api/permissions'
import { useCan } from '@/core/permissions/permissions'
import { Button } from '@/ui/Button'
import { ChipGroup } from '@/ui/ChipGroup'
import { confirm } from '@/ui/confirm'
import { DataTable, type Column } from '@/ui/DataTable'
import { formatDate, toDateInputValue } from '@/ui/format'
import { Loader } from '@/ui/Loader'
import { Modal, ModalBody, ModalFooter } from '@/ui/Modal'
import { PageHeader } from '@/ui/PageHeader'
import { Skeleton } from '@/ui/Skeleton'
import { StatusBadge } from '@/ui/StatusBadge'
import { toast } from '@/ui/toast'
import {
  ATTENDANCE_STATUSES,
  useAttendanceDay,
  useAttendanceMonth,
  useClearAttendance,
  useClock,
  useEmployeeAttendance,
  useAddAttendanceAttachment,
  useRecordAttendance,
  type AttendanceMonthRow,
  type AttendanceRow,
  type AttendanceStatus,
} from './api'
import { AttendanceFiles } from './AttendanceFiles'
import { EmployeesTabs } from './EmployeesTabs'
import { formatDuration } from './time'
import styles from './employees.module.css'

const today = () => toDateInputValue(new Date())

const STATUS_TONE: Record<AttendanceStatus, 'success' | 'danger' | 'info' | 'warning'> = {
  present: 'success',
  absent: 'danger',
  leave: 'info',
  sick: 'warning',
}

/**
 * `/app/employees/attendance`: a day's board - each employee's shift on the rota, whether they came, when they clocked in and out, how late
 * - with Clock in / Clock out for today and a manual entry for any past day; and the month added up per employee.
 */
export default function AttendancePage() {
  const { t } = useTranslation(['employees', 'common'])
  const canManage = useCan(Permissions.Employees_Manage)
  const [day, setDay] = useState(today)
  const board = useAttendanceDay(day)
  const [month, setMonth] = useState(() => today().slice(0, 7))
  const summary = useAttendanceMonth(month)
  const clock = useClock()
  const [editing, setEditing] = useState<AttendanceRow | null>(null)
  const [detail, setDetail] = useState<AttendanceMonthRow | null>(null)

  const runClock = async (row: AttendanceRow, action: 'in' | 'out') => {
    try {
      await clock.mutateAsync({ employeeId: row.employeeId, action })
      toast.success(t(action === 'in' ? 'ClockedIn' : 'ClockedOut', { name: row.name }))
    } catch (e) {
      toast.error(isApiError(e) ? e.message : t('SaveFailed'))
    }
  }

  const isToday = board.data?.isToday ?? day === today()
  const columns: Column<AttendanceRow>[] = [
    { key: 'name', header: t('Employee'), required: true, cell: (r) => <strong><bdi>{r.name}</bdi></strong> },
    { key: 'shift', header: t('Shift'), hideBelow: 700, cell: (r) => <ShiftLabel row={r} /> },
    { key: 'status', header: t('Status'), required: true, cell: (r) => <StatusCell row={r} /> },
    {
      key: 'times',
      header: t('InOut'),
      cell: (r) =>
        r.clockIn ? (
          <span dir="ltr">
            {r.clockIn} – {r.clockOut ?? '…'}
            {r.clockOutNextDay && <span className={styles.nextDay}>+1</span>}
          </span>
        ) : (
          <span className={styles.muted}>—</span>
        ),
    },
    {
      key: 'late',
      header: t('Late'),
      align: 'end',
      hideBelow: 800,
      cell: (r) => (r.lateMinutes ? <span className={styles.late}>{t('MinutesShort', { count: r.lateMinutes })}</span> : <span className={styles.muted}>—</span>),
    },
    {
      key: 'worked',
      header: t('Worked'),
      align: 'end',
      hideBelow: 800,
      cell: (r) => (r.workedMinutes != null ? <span dir="ltr">{formatDuration(r.workedMinutes)}</span> : <span className={styles.muted}>—</span>),
    },
    {
      key: 'actions',
      header: '',
      align: 'end',
      cell: (r) =>
        canManage && (
          <span className={styles.actions}>
            {isToday && !r.atWork && r.status !== 'present' && (
              <Button onClick={() => void runClock(r, 'in')} disabled={clock.isPending}>
                {t('ClockIn')}
              </Button>
            )}
            {isToday && r.atWork && (
              <Button onClick={() => void runClock(r, 'out')} disabled={clock.isPending}>
                {t('ClockOut')}
              </Button>
            )}
            <Button variant="ghost" onClick={() => setEditing(r)}>
              {t('Edit')}
            </Button>
          </span>
        ),
    },
  ]

  const monthColumns: Column<AttendanceMonthRow>[] = [
    { key: 'name', header: t('Employee'), required: true, cell: (r) => <strong><bdi>{r.name}</bdi></strong> },
    { key: 'scheduled', header: t('OnRota'), align: 'end', hideBelow: 700, cell: (r) => r.scheduledDays },
    { key: 'present', header: t('Status_present'), align: 'end', cell: (r) => r.presentDays },
    {
      key: 'absent',
      header: t('Status_absent'),
      align: 'end',
      required: true,
      cell: (r) => (r.absentDays > 0 ? <strong className={styles.owed}>{r.absentDays}</strong> : 0),
    },
    { key: 'leave', header: t('LeaveOrSick'), align: 'end', hideBelow: 800, cell: (r) => r.leaveDays + r.sickDays },
    {
      key: 'missing',
      header: t('NotRecorded'),
      align: 'end',
      hideBelow: 800,
      cell: (r) => (r.missingDays > 0 ? <span className={styles.late}>{r.missingDays}</span> : 0),
    },
    {
      key: 'late',
      header: t('Late'),
      align: 'end',
      cell: (r) => (r.lateDays > 0 ? <span className={styles.late}>{t('LateDays', { count: r.lateDays, minutes: r.lateMinutes })}</span> : 0),
    },
    {
      key: 'worked',
      header: t('Worked'),
      align: 'end',
      hideBelow: 700,
      cell: (r) => (
        <span dir="ltr">
          {formatDuration(r.workedMinutes)}
          {r.scheduledMinutes > 0 && <span className={styles.muted}> / {formatDuration(r.scheduledMinutes)}</span>}
        </span>
      ),
    },
    {
      key: 'actions',
      header: '',
      align: 'end',
      cell: (r) => (
        <Button variant="ghost" onClick={() => setDetail(r)}>
          {t('Days')}
        </Button>
      ),
    },
  ]

  return (
    <div className={styles.page}>
      <PageHeader title={t('Title')} />
      <EmployeesTabs />
      <p className={styles.intro}>{t('AttendanceIntro')}</p>

      <section className={styles.card} aria-labelledby="day-title">
        <div className={styles.head}>
          <h2 className={styles.cardTitle} id="day-title">
            {isToday ? t('Today') : formatDate(`${day}T12:00:00`)}
          </h2>
          <label className={styles.inline}>
            <span>{t('Date')}</span>
            <input type="date" className={styles.input} value={day} max={today()} onChange={(e) => e.target.value && setDay(e.target.value)} />
          </label>
        </div>
        {board.isPending ? (
          <Skeleton height={200} />
        ) : board.isError ? (
          <p role="alert">{board.error.message}</p>
        ) : (
          <DataTable<AttendanceRow> caption={t('Attendance')} columns={columns} rows={board.data.rows} rowKey={(r) => r.employeeId} emptyTitle={t('NoEmployees')} />
        )}
      </section>

      <section className={styles.card} aria-labelledby="month-title">
        <div className={styles.head}>
          <h2 className={styles.cardTitle} id="month-title">
            {t('MonthSummary')}
          </h2>
          <label className={styles.inline}>
            <span>{t('Month')}</span>
            <input type="month" className={styles.input} value={month} onChange={(e) => e.target.value && setMonth(e.target.value)} />
          </label>
        </div>
        {summary.isPending ? (
          <Skeleton height={160} />
        ) : summary.isError ? (
          <p role="alert">{summary.error.message}</p>
        ) : (
          <DataTable<AttendanceMonthRow> caption={t('MonthSummary')} columns={monthColumns} rows={summary.data.rows} rowKey={(r) => r.employeeId} emptyTitle={t('NoEmployees')} />
        )}
      </section>

      {editing && <RecordDialog row={editing} onClose={() => setEditing(null)} />}
      {detail && <MonthDialog employee={detail} month={month} onClose={() => setDetail(null)} />}
    </div>
  )
}

function ShiftLabel({ row }: { row: AttendanceRow }) {
  const { t } = useTranslation('employees')
  if (!row.shift) return <span className={styles.muted}>{t('DayOff')}</span>
  return (
    <span>
      <bdi>{row.shift.shiftName}</bdi>{' '}
      <span className={styles.muted} dir="ltr">
        {row.shift.start}–{row.shift.end}
      </span>
    </span>
  )
}

function StatusCell({ row }: { row: AttendanceRow }) {
  const { t } = useTranslation('employees')
  if (row.atWork) return <StatusBadge tone="success" filled label={t('AtWork')} />
  if (!row.status) return <span className={styles.muted}>{row.shift ? t('NotRecorded') : '—'}</span>
  const status = row.status as AttendanceStatus
  return (
    <span className={styles.actions}>
      <StatusBadge tone={STATUS_TONE[status]} label={t(`Status_${status}`)} />
      {row.attachmentCount > 0 && <StatusBadge tone="neutral" label={t('FilesCount', { count: row.attachmentCount })} />}
    </span>
  )
}

/** Writes what an employee did on a day: present (times in and out), absent, on leave or sick; or clears it. */
function RecordDialog({ row, onClose }: { row: AttendanceRow; onClose: () => void }) {
  const { t } = useTranslation('employees')
  const record = useRecordAttendance()
  const clear = useClearAttendance()
  const upload = useAddAttendanceAttachment()
  const [pending, setPending] = useState<File[]>([])
  const [recorded, setRecorded] = useState(row.status != null)
  const [status, setStatus] = useState<AttendanceStatus>((row.status as AttendanceStatus | null) ?? 'present')
  const [clockIn, setClockIn] = useState(row.clockIn ?? row.shift?.start ?? '')
  const [clockOut, setClockOut] = useState(row.clockOut ?? '')
  const [notes, setNotes] = useState(row.notes ?? '')
  const [error, setError] = useState<string | null>(null)
  const ids = { in: useId(), out: useId(), notes: useId() }
  const busy = record.isPending || clear.isPending || upload.isPending

  const submit = async () => {
    setError(null)
    if (status === 'present' && !clockIn) return setError(t('ErrClockIn'))
    try {
      await record.mutateAsync({
        employeeId: row.employeeId,
        day: row.day,
        body: {
          status,
          clockIn: status === 'present' ? clockIn : null,
          clockOut: status === 'present' && clockOut ? clockOut : null,
          notes: notes.trim() || null,
        },
      })
      setRecorded(true)
    } catch (e) {
      return setError(isApiError(e) ? e.message : t('SaveFailed'))
    }
    // The day is saved: now its documents. A file that is refused stays in the list with the reason, the others are kept.
    const left: File[] = []
    for (const file of pending) {
      try {
        await upload.mutateAsync({ employeeId: row.employeeId, day: row.day, file })
      } catch (e) {
        left.push(file)
        setError(t('FileFailed', { name: file.name, reason: isApiError(e) ? e.message : t('SaveFailed') }))
      }
    }
    setPending(left)
    if (left.length > 0) return
    toast.success(t('PaySaved'))
    onClose()
  }

  const remove = async () => {
    const ok = await confirm({ title: t('ClearTitle'), message: t('ClearMessage'), confirmLabel: t('Clear'), danger: true })
    if (!ok) return
    try {
      await clear.mutateAsync({ employeeId: row.employeeId, day: row.day })
      onClose()
    } catch (e) {
      setError(isApiError(e) ? e.message : t('SaveFailed'))
    }
  }

  return (
    <Modal onClose={onClose} width={440} title={t('RecordTitle', { name: row.name, day: formatDate(`${row.day}T12:00:00`) })}>
      <ModalBody>
        <div className={styles.form}>
          {error && (
            <p role="alert" className={styles.error}>
              {error}
            </p>
          )}
          {row.shift && (
            <p className={styles.muted}>
              {t('OnShift')} <ShiftLabel row={row} />
            </p>
          )}
          <ChipGroup
            size="sm"
            aria-label={t('Status')}
            options={ATTENDANCE_STATUSES.map((s) => ({ value: s, label: t(`Status_${s}`) }))}
            value={status}
            onChange={(v) => setStatus(v as AttendanceStatus)}
          />
          {status === 'present' && (
            <div className={styles.row}>
              <label className={styles.field} htmlFor={ids.in}>
                {t('ClockInTime')}
                <input id={ids.in} type="time" className={styles.input} value={clockIn} onChange={(e) => setClockIn(e.target.value)} />
              </label>
              <label className={styles.field} htmlFor={ids.out}>
                {t('ClockOutTime')}
                <input id={ids.out} type="time" className={styles.input} value={clockOut} onChange={(e) => setClockOut(e.target.value)} />
              </label>
            </div>
          )}
          {status === 'present' && <p className={styles.muted}>{t('ClockOutHint')}</p>}
          <label className={styles.field} htmlFor={ids.notes}>
            {t('Notes')}
            <input id={ids.notes} className={styles.input} value={notes} maxLength={500} onChange={(e) => setNotes(e.target.value)} />
          </label>
          <AttendanceFiles employeeId={row.employeeId} day={row.day} recorded={recorded} canManage pending={pending} onPendingChange={setPending} />
        </div>
      </ModalBody>
      <ModalFooter>
        {row.status && (
          <Button variant="ghost" onClick={() => void remove()} disabled={busy}>
            {t('Clear')}
          </Button>
        )}
        <Button variant="ghost" onClick={onClose} disabled={busy}>
          {t('Cancel')}
        </Button>
        <Button variant="primary" onClick={() => void submit()} loading={record.isPending || upload.isPending}>
          {t('Save')}
        </Button>
      </ModalFooter>
    </Modal>
  )
}

/** One employee's days in the month: shift, what they did, times, lateness. */
function MonthDialog({ employee, month, onClose }: { employee: AttendanceMonthRow; month: string; onClose: () => void }) {
  const { t } = useTranslation('employees')
  const days = useEmployeeAttendance(employee.employeeId, month)

  return (
    <Modal onClose={onClose} width={560} title={t('DaysOf', { name: employee.name, month })}>
      <ModalBody>
        {days.isPending ? (
          <Loader size="sm" tone="muted" />
        ) : days.isError ? (
          <p role="alert">{days.error.message}</p>
        ) : days.data.length === 0 ? (
          <p className={styles.muted}>{t('NoDays')}</p>
        ) : (
          <ul className={styles.staff}>
            {days.data.map((d) => (
              <li key={d.day}>
                <span>
                  <strong>{formatDate(`${d.day}T12:00:00`)}</strong> <span className={styles.muted}>· </span>
                  <ShiftLabel row={d} />
                </span>
                <span className={styles.actions}>
                  {d.clockIn && (
                    <span dir="ltr" className={styles.muted}>
                      {d.clockIn} – {d.clockOut ?? '…'}
                      {d.clockOutNextDay && <span className={styles.nextDay}>+1</span>}
                    </span>
                  )}
                  {d.lateMinutes ? <span className={styles.late}>{t('MinutesShort', { count: d.lateMinutes })}</span> : null}
                  <StatusCell row={d} />
                </span>
              </li>
            ))}
          </ul>
        )}
      </ModalBody>
    </Modal>
  )
}
