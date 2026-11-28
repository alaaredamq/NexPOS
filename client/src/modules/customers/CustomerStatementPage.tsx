import { StatementPage } from '../_shared/statement/StatementPage'

/** `/customers/:id/statement`: what the customer owed at the start of a period, every sale and payment, and what they owe at its end. */
export default function CustomerStatementPage() {
  return <StatementPage party="customers" />
}
