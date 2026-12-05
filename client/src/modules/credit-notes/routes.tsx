import type { RouteObject } from 'react-router-dom'
import { Permissions } from '@/api/permissions'
import { loadNamespaces } from '@/core/i18n'
import { RequirePermission } from '@/core/permissions/permissions'

const page = (load: () => Promise<{ default: React.ComponentType }>) => async () => ({
  Component: (await load()).default,
  loader: () => loadNamespaces('creditNotes', 'common', 'print').then(() => null),
})

/**
 * `/app/credit-notes` and `/app/credit-notes/:id`: returns against sales. A return is made from its receipt's page. The guard is UX
 * only: the API reads need Sales.View, making a return needs Sales.Edit.
 */
const routes: RouteObject[] = [
  {
    path: 'credit-notes',
    element: <RequirePermission permission={Permissions.Sales_View} />,
    children: [
      { index: true, lazy: page(() => import('./CreditNotesPage')) },
      { path: ':id', lazy: page(() => import('./CreditNoteDetailsPage')) },
    ],
  },
]

export default routes
