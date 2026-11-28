import type { RouteObject } from 'react-router-dom'
import { Permissions } from '@/api/permissions'
import { loadNamespaces } from '@/core/i18n'
import { RequirePermission } from '@/core/permissions/permissions'

const page = (load: () => Promise<{ default: React.ComponentType }>) => async () => ({
  Component: (await load()).default,
  loader: () => loadNamespaces('expenses', 'common').then(() => null),
})

/**
 * `/app/expenses` and `/app/expenses/:id`: the shop's running costs, in every plan. The guard is UX only: every API action carries its
 * own permission (Expenses.View to read, Expenses.Manage to record and cancel - the "new expense" dialog checks it in the page).
 */
const routes: RouteObject[] = [
  {
    path: 'expenses',
    element: <RequirePermission permission={Permissions.Expenses_View} />,
    children: [
      { index: true, lazy: page(() => import('./ExpensesPage')) },
      { path: ':id', lazy: page(() => import('./ExpenseDetailsPage')) },
    ],
  },
]

export default routes
