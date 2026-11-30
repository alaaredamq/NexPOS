import { useTranslation } from 'react-i18next'
import { NavLink } from 'react-router-dom'
import styles from './employees.module.css'

/** The sections of the employees area: payroll, attendance, shifts and the rota. */
export function EmployeesTabs() {
  const { t } = useTranslation('employees')
  return (
    <nav className={styles.tabs} aria-label={t('Sections')}>
      <NavLink to="/employees" end className={styles.tab}>
        {t('Payroll')}
      </NavLink>
      <NavLink to="/employees/attendance" className={styles.tab}>
        {t('Attendance')}
      </NavLink>
      <NavLink to="/employees/shifts" className={styles.tab}>
        {t('ShiftsAndRota')}
      </NavLink>
    </nav>
  )
}
