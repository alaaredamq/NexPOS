import { useId, useMemo, useState } from 'react'
import { useTranslation } from 'react-i18next'
import { isApiError } from '@/api/http'
import { Permissions } from '@/api/permissions'
import { useCan } from '@/core/permissions/permissions'
import { Button } from '@/ui/Button'
import { formatDate, toDateInputValue, fromDateInputValue } from '@/ui/format'
import { Loader } from '@/ui/Loader'
import { Modal, ModalBody, ModalFooter } from '@/ui/Modal'
import { PageHeader } from '@/ui/PageHeader'
import { Skeleton } from '@/ui/Skeleton'
import { StatusBadge } from '@/ui/StatusBadge'
import { toast } from '@/ui/toast'
import { useCopyWeek, useEmployees, useRota, useSaveShift, useSetRota, useShifts, type RotaEntry, type Shift } from './api'
import { EmployeesTabs } from './EmployeesTabs'
import { addDays, formatDuration, toMinutes, weekStart } from './time'
import styles from './employees.module.css'

const today = () => toDateInputValue(new Date())

/**
 * `/app/employees/shifts`: the shifts the shop works (name, start, end) and the week's rota - each employee's shift for each day, or a day
 * off - with "Copy last week".
 */
export default function ShiftsPage() {
  const { t } = useTranslation(['employees', 'common'])
  const canManage = useCan(Permissions.Employees_Manage)
  const [showOld, setShowOld] = useState(false)
  const shifts = useShifts(true)
  const [editing, setEditing] = useState<Shift | 'new' | null>(null)
  const listed = (shifts.data ?? []).filter((s) => showOld || s.isActive)

  return (
    <div className={styles.page}>
      <PageHeader title={t('Title')} primaryActionLabel={canManage ? t('AddShift') : undefined} onPrimaryAction={canManage ? () => setEditing('new') : undefined} />
      <EmployeesTabs />
      <p className={styles.intro}>{t('ShiftsIntro')}</p>

      <Rota shifts={shifts.data ?? []} canManage={canManage} />

      <section className={styles.card} aria-labelledby="shifts-title">
        <div className={styles.head}>
          <h2 className={styles.cardTitle} id="shifts-title">
            {t('Shifts')}
          </h2>
          <label className={styles.inline}>
            <input type="checkbox" checked={showOld} onChange={(e) => setShowOld(e.target.checked)} />
            {t('ShowUnusedShifts')}
          </label>
        </div>
        {shifts.isPending ? (
          <Loader size="sm" tone="muted" />
        ) : shifts.isError ? (
          <p role="alert">{shifts.error.message}</p>
        ) : listed.length === 0 ? (
          <p className={styles.muted}>{t('NoShifts')}</p>
        ) : (
          <ul className={styles.staff}>
            {listed.map((s) => (
              <li key={s.id}>
                <span>
                  <strong><bdi>{s.name}</bdi></strong>{' '}
                  <span className={styles.muted} dir="ltr">
                    {s.start}–{s.end}
                  </span>
                  <span className={styles.muted}> · {t('Hours', { time: formatDuration(s.lengthMinutes) })}</span>
                  {!s.isActive && <StatusBadge tone="neutral" label={t('NotUsed')} />}
                </span>
                {canManage && (
                  <Button variant="ghost" onClick={() => setEditing(s)}>
                    {t('Edit')}
                  </Button>
                )}
              </li>
            ))}
          </ul>
        )}
      </section>

      {editing && <ShiftDialog shift={editing === 'new' ? null : editing} onClose={() => setEditing(null)} />}
    </div>
  )
}

/** The week's rota: a row per active employee, a cell per day with their shift (or a day off). */
function Rota({ shifts, canManage }: { shifts: Shift[]; canManage: boolean }) {
  const { t, i18n } = useTranslation('employees')
  const [start, setStart] = useState(() => weekStart(today()))
  const end = addDays(start, 6)
  const days = useMemo(() => Array.from({ length: 7 }, (_, i) => addDays(start, i)), [start])
  const rota = useRota(start, end)
  const staff = useEmployees(false)
  const setRota = useSetRota()
  const copy = useCopyWeek()
  const active = shifts.filter((s) => s.isActive)
  const todayValue = today()

  const byCell = useMemo(() => {
    const map = new Map<string, RotaEntry>()
    for (const e of rota.data ?? []) map.set(`${e.employeeId}|${e.day}`, e)
    return map
  }, [rota.data])

  const dayName = (day: string) =>
    new Intl.DateTimeFormat(i18n.language, { weekday: 'short', day: 'numeric', month: 'numeric' }).format(fromDateInputValue(day))

  const change = async (employeeId: number, day: string, value: string) => {
    try {
      await setRota.mutateAsync({ employeeId, day, shiftId: value ? Number(value) : null })
    } catch (e) {
      toast.error(isApiError(e) ? e.message : t('SaveFailed'))
    }
  }

  const copyLastWeek = async () => {
    try {
      const result = await copy.mutateAsync({ from: addDays(start, -7), to: start })
      toast.success(t('Copied', { count: result.added }))
    } catch (e) {
      toast.error(isApiError(e) ? e.message : t('SaveFailed'))
    }
  }

  return (
    <section className={styles.card} aria-labelledby="rota-title">
      <div className={styles.head}>
        <h2 className={styles.cardTitle} id="rota-title">
          {t('Rota')}
        </h2>
        <div className={styles.weekNav}>
          <Button variant="ghost" className={styles.arrow} onClick={() => setStart(addDays(start, -7))} aria-label={t('PreviousWeek')}>
            ‹
          </Button>
          <span>{t('WeekOf', { from: formatDate(`${start}T12:00:00`), to: formatDate(`${end}T12:00:00`) })}</span>
          <Button variant="ghost" className={styles.arrow} onClick={() => setStart(addDays(start, 7))} aria-label={t('NextWeek')}>
            ›
          </Button>
          {start !== weekStart(todayValue) && (
            <Button variant="ghost" onClick={() => setStart(weekStart(todayValue))}>
              {t('ThisWeek')}
            </Button>
          )}
          {canManage && (
            <Button onClick={() => void copyLastWeek()} loading={copy.isPending}>
              {t('CopyLastWeek')}
            </Button>
          )}
        </div>
      </div>
      {canManage && active.length === 0 && <p className={styles.muted}>{t('AddShiftFirst')}</p>}
      {rota.isPending || staff.isPending ? (
        <Skeleton height={200} />
      ) : rota.isError ? (
        <p role="alert">{rota.error.message}</p>
      ) : staff.isError ? (
        <p role="alert">{staff.error.message}</p>
      ) : staff.data.length === 0 ? (
        <p className={styles.muted}>{t('NoEmployees')}</p>
      ) : (
        <div className={styles.rotaWrap}>
          <table className={styles.rota}>
            <caption className="sr-only">{t('Rota')}</caption>
            <thead>
              <tr>
                <th scope="col">{t('Employee')}</th>
                {days.map((d) => (
                  <th key={d} scope="col" data-today={d === todayValue || undefined}>
                    {dayName(d)}
                  </th>
                ))}
              </tr>
            </thead>
            <tbody>
              {staff.data.map((e) => (
                <tr key={e.id}>
                  <th scope="row">
                    <bdi>{e.name}</bdi>
                  </th>
                  {days.map((d) => {
                    const entry = byCell.get(`${e.id}|${d}`)
                    if (!canManage) {
                      return (
                        <td key={d}>
                          {entry ? (
                            <span title={`${entry.start}–${entry.end}`}>
                              <bdi>{entry.shiftName}</bdi>
                            </span>
                          ) : (
                            <span className={styles.muted}>{t('DayOff')}</span>
                          )}
                        </td>
                      )
                    }
                    // A shift no longer used stays listed on the days it is already on.
                    const options = entry && !active.some((s) => s.id === entry.shiftId) ? [{ id: entry.shiftId, name: entry.shiftName }, ...active] : active
                    return (
                      <td key={d}>
                        <select
                          aria-label={t('ShiftFor', { name: e.name, day: dayName(d) })}
                          value={entry?.shiftId ?? ''}
                          data-off={entry ? undefined : true}
                          disabled={setRota.isPending}
                          onChange={(ev) => void change(e.id, d, ev.target.value)}
                        >
                          <option value="">{t('DayOff')}</option>
                          {options.map((s) => (
                            <option key={s.id} value={s.id}>
                              {s.name}
                            </option>
                          ))}
                        </select>
                      </td>
                    )
                  })}
                </tr>
              ))}
            </tbody>
          </table>
        </div>
      )}
    </section>
  )
}

function ShiftDialog({ shift, onClose }: { shift: Shift | null; onClose: () => void }) {
  const { t } = useTranslation('employees')
  const save = useSaveShift()
  const [name, setName] = useState(shift?.name ?? '')
  const [start, setStart] = useState(shift?.start ?? '08:00')
  const [end, setEnd] = useState(shift?.end ?? '16:00')
  const [active, setActive] = useState(shift?.isActive ?? true)
  const [error, setError] = useState<string | null>(null)
  const ids = { name: useId(), start: useId(), end: useId() }
  const startMin = toMinutes(start)
  const endMin = toMinutes(end)
  const overnight = startMin !== null && endMin !== null && endMin < startMin

  const submit = async () => {
    setError(null)
    if (!name.trim()) return setError(t('ErrShiftName'))
    if (startMin === null || endMin === null || startMin === endMin) return setError(t('ErrShiftTimes'))
    try {
      await save.mutateAsync({ id: shift?.id ?? null, body: { name: name.trim(), start, end, isActive: active } })
      toast.success(t('ShiftSaved'))
      onClose()
    } catch (e) {
      setError(isApiError(e) ? e.message : t('SaveFailed'))
    }
  }

  return (
    <Modal onClose={onClose} width={420} title={shift ? t('EditShift') : t('AddShift')}>
      <ModalBody>
        <div className={styles.form}>
          {error && (
            <p role="alert" className={styles.error}>
              {error}
            </p>
          )}
          <label className={styles.field} htmlFor={ids.name}>
            {t('ShiftName')}
            <input id={ids.name} className={styles.input} value={name} maxLength={50} placeholder={t('ShiftNameExample')} onChange={(e) => setName(e.target.value)} />
          </label>
          <div className={styles.row}>
            <label className={styles.field} htmlFor={ids.start}>
              {t('Starts')}
              <input id={ids.start} type="time" className={styles.input} value={start} onChange={(e) => setStart(e.target.value)} />
            </label>
            <label className={styles.field} htmlFor={ids.end}>
              {t('Ends')}
              <input id={ids.end} type="time" className={styles.input} value={end} onChange={(e) => setEnd(e.target.value)} />
            </label>
          </div>
          {overnight && <p className={styles.muted}>{t('Overnight')}</p>}
          {shift && (
            <label className={styles.inline}>
              <input type="checkbox" checked={active} onChange={(e) => setActive(e.target.checked)} />
              {t('ShiftInUse')}
            </label>
          )}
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
