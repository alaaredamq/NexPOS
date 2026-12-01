import type { RouteObject } from 'react-router-dom'
import { Permissions } from '@/api/permissions'
import { loadNamespaces } from '@/core/i18n'
import { RequirePermission } from '@/core/permissions/permissions'

/** `/app/donations`: goods given away (stock out, no sale, no money). Every plan, like stock counts. */
const routes: RouteObject[] = [
  {
    element: <RequirePermission permission={Permissions.Products_View} />,
    children: [
      {
        path: 'donations',
        loader: () => loadNamespaces('donations', 'common').then(() => null),
        lazy: async () => ({ Component: (await import('./DonationsPage')).default }),
      },
    ],
  },
]

export default routes
