import type { RouteObject } from 'react-router-dom'
import { Permissions } from '@/api/permissions'
import { loadNamespaces } from '@/core/i18n'
import { RequirePermission } from '@/core/permissions/permissions'

/** `/app/expiry`: every product's stock by expiry date, earliest first, and the alert period. Every plan, like stock counts. */
const routes: RouteObject[] = [
  {
    element: <RequirePermission permission={Permissions.Products_View} />,
    children: [
      {
        path: 'expiry',
        loader: () => loadNamespaces('expiry', 'common').then(() => null),
        lazy: async () => ({ Component: (await import('./ExpiryPage')).default }),
      },
    ],
  },
]

export default routes
