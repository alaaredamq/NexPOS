import { StatementPage } from '../_shared/statement/StatementPage'

/** `/suppliers/:id/statement`: what the shop owed the supplier at the start of a period, every purchase and payment, and what it owes at its end. */
export default function SupplierStatementPage() {
  return <StatementPage party="suppliers" />
}
