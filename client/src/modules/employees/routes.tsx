import type { RouteObject } from 'react-router-dom'
import { Permissions } from '@/api/permissions'
import { loadNamespaces } from '@/core/i18n'
import { RequirePermission } from '@/core/permissions/permissions'

/** `/app/employees`: the month's payroll, the staff list, and paying salaries and advances (as expenses). Every plan, like expenses. */
const routes: RouteObject[] = [
  {
    element: <RequirePermission permission={Permissions.Employees_View} />,
    children: [
      {
        path: 'employees',
        loader: () => loadNamespaces('employees', 'common').then(() => null),
        lazy: async () => ({ Component: (await import('./EmployeesPage')).default }),
      },
    ],
  },
]

export default routes
