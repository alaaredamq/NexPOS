import type { RouteObject } from 'react-router-dom'
import { Permissions } from '@/api/permissions'
import { loadNamespaces } from '@/core/i18n'
import { RequirePermission } from '@/core/permissions/permissions'

/**
 * `/app/employees`: the month's payroll, the staff list, and paying salaries and advances (as expenses); `/app/employees/attendance`: who
 * came, clock in / out, lateness; `/app/employees/shifts`: the shifts and the week's rota. Every plan, like expenses.
 */
const routes: RouteObject[] = [
  {
    element: <RequirePermission permission={Permissions.Employees_View} />,
    children: [
      {
        path: 'employees',
        loader: () => loadNamespaces('employees', 'common').then(() => null),
        lazy: async () => ({ Component: (await import('./EmployeesPage')).default }),
      },
      {
        path: 'employees/attendance',
        loader: () => loadNamespaces('employees', 'common').then(() => null),
        lazy: async () => ({ Component: (await import('./AttendancePage')).default }),
      },
      {
        path: 'employees/shifts',
        loader: () => loadNamespaces('employees', 'common').then(() => null),
        lazy: async () => ({ Component: (await import('./ShiftsPage')).default }),
      },
    ],
  },
]

export default routes
