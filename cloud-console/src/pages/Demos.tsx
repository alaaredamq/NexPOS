// Shops that sent the demo slip on the landing page. Opening this page clears the rail's badge; each request is called or
// messaged back from here, then marked done. The rail polls for new ones and announces them (see useDemoAlerts in Shell.tsx).
import { useEffect, useState } from 'react'
import { useQuery } from '@tanstack/react-query'
import { motion } from 'motion/react'
import { api, type DemoRequest } from '../api'
import { ago, utc } from '../format'
import { Item, Stagger, rowMotion } from '../fx'
import { Icon, Loading, Pill, Problem, useAction, useConfirm } from '../ui'

type Show = 'open' | 'done' | 'all'
const CHIPS: [Show, string][] = [['open', 'To call back'], ['done', 'Done'], ['all', 'All']]

const canNotify = () => typeof Notification !== 'undefined'

export function Demos() {
  const [show, setShow] = useState<Show>('open')
  const demos = useQuery({ queryKey: ['demos', show], queryFn: () => api.demoRequests(show), refetchInterval: 30_000 })
  // The ones nobody had opened when they reached this page keep a "New" mark while the page stays open.
  const [fresh, setFresh] = useState<Set<number>>(() => new Set())
  const [alerts, setAlerts] = useState(() => (canNotify() ? Notification.permission : 'denied'))

  const unseen = demos.data?.items.filter((d) => !d.seenAtUtc).map((d) => d.id) ?? []
  const unseenKey = unseen.join(',')
  useEffect(() => {
    if (!unseenKey && !demos.data?.unseen) return
    setFresh((s) => new Set([...s, ...unseen]))
    void api.seeDemoRequests().catch(() => { /* the badge just stays until the next visit */ })
  }, [unseenKey, demos.data?.unseen]) // eslint-disable-line react-hooks/exhaustive-deps

  const askAlerts = async () => { if (canNotify()) setAlerts(await Notification.requestPermission()) }

  if (demos.isPending) return <Loading />
  if (demos.isError) return <Problem error={demos.error} retry={() => demos.refetch()} />
  const items = demos.data.items

  return (
    <Stagger>
      <Item as="div" className="page-head">
        <div>
          <h1>Demo requests</h1>
          <p className="sub">Shops that sent the slip on the landing page. Call or WhatsApp them back, then mark them done.</p>
        </div>
        {canNotify() && alerts !== 'granted' && (
          <button type="button" className="btn secondary" onClick={askAlerts} disabled={alerts === 'denied'}
            title={alerts === 'denied' ? 'This browser blocks notifications for this site. Allow them in the address bar.' : undefined}>
            <Icon id="bell" />{alerts === 'denied' ? 'Desktop alerts blocked' : 'Turn on desktop alerts'}
          </button>
        )}
      </Item>

      <Item as="div" className="toolbar">
        <div className="chips" role="group" aria-label="Which requests">
          {CHIPS.map(([key, label]) => (
            <button key={key} type="button" className="chip" aria-pressed={show === key} onClick={() => setShow(key)}>{label}</button>
          ))}
        </div>
        {alerts === 'granted' && <span className="sub demo-alerts"><Icon id="check" />Desktop alerts are on while a console tab is open</span>}
      </Item>

      <Item as="div" className="demo-email">
        <EmailAlerts email={demos.data.email} />
      </Item>

      <Item as="div" className="list">
        {items.length === 0 ? (
          <div className="empty">
            <h3>{show === 'done' ? 'Nothing marked done yet' : show === 'all' ? 'No demo requests yet' : 'No one to call back'}</h3>
            <p>When a shop sends the slip at the bottom of the landing page, it shows here and the rail lights up.</p>
          </div>
        ) : <>
          <div className="list-head drow"><span>Who</span><span>What they sell</span><span>Phone</span><span>Sent</span><span /></div>
          {items.map((d, i) => <Row key={d.id} d={d} i={i} isNew={fresh.has(d.id)} />)}
        </>}
      </Item>
    </Stagger>
  )
}

/** Whether each new request is also emailed (set on the server, in cloud.settings.json), with a button to try the settings. */
function EmailAlerts({ email }: { email: { on: boolean; to: string[] } }) {
  const { run, busy } = useAction()
  if (!email.on) return (
    <p className="sub"><Icon id="alert" /><span>Email alerts are off. To get an email for every request, set <code>Cloud:Mail</code> (the account to
      send from) and <code>Cloud:DemoAlertEmails</code> (who gets them) in the server's <code>cloud.settings.json</code>, then restart the site.</span></p>
  )
  return <>
    <p className="sub"><Icon id="send" /><span>Each new request is also emailed to <b>{email.to.join(', ')}</b>.</span></p>
    <button type="button" className="btn sm secondary" disabled={busy}
      onClick={() => run(api.sendDemoTestEmail, (r) => 'Test email sent to ' + r.sentTo.join(', '))}>
      <Icon id="send" />{busy ? 'Sending…' : 'Send a test email'}
    </button>
  </>
}

function Row({ d, i, isNew }: { d: DemoRequest; i: number; isNew: boolean }) {
  const { run, busy } = useAction()
  const confirm = useConfirm()
  const sent = utc(d.createdAtUtc)
  const done = !!d.doneAtUtc
  const remove = async () => {
    if (await confirm({ title: 'Delete this request?', yes: 'Delete', danger: true, text: `${d.name ?? d.phone}'s request goes for good.` }))
      await run(() => api.deleteDemoRequest(d.id), 'Request deleted')
  }
  return (
    <motion.div className={'item drow' + (done ? ' is-done' : '')} {...rowMotion(i)}>
      <span>
        <span className="name">{d.name ?? 'No name given'}</span>
        <span className="sub">{isNew && <Pill tone="ok">New</Pill>}{done && <Pill tone="none">Done</Pill>}{d.plan && <Pill tone="none" plain>{d.plan}</Pill>}</span>
      </span>
      <span className="demo-biz" dir="auto">{d.business}</span>
      <span className="demo-phone"><a href={d.phoneLink ?? undefined} dir="ltr">{d.phone}</a></span>
      <span className="seen" title={sent?.toLocaleString('en-GB')}>{ago(sent)}</span>
      <span className="mrow-acts">
        {d.whatsAppLink && <a className="btn sm" href={d.whatsAppLink} target="_blank" rel="noopener"><Icon id="send" />WhatsApp</a>}
        {d.phoneLink && <a className="btn sm secondary" href={d.phoneLink} aria-label={'Call ' + d.phone}><Icon id="phone" />Call</a>}
        <button type="button" className="btn sm secondary" disabled={busy} onClick={() => run(() => api.setDemoDone(d.id, !done), done ? 'Back on the list' : 'Marked done')}>
          <Icon id={done ? 'back' : 'check'} />{done ? 'Reopen' : 'Done'}
        </button>
        <button type="button" className="btn sm ghost" disabled={busy} onClick={remove} aria-label="Delete this request" title="Delete"><Icon id="x" /></button>
      </span>
    </motion.div>
  )
}
