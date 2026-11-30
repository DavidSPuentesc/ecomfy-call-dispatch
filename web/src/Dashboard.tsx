import { useCallback, useEffect, useReducer, useRef, useState } from 'react'
import { api, link, subscribe } from './api.ts'
import { applyDashboardEvent, emptyDashboard, formatMs, formatPercent, formatTime, isStale, short } from './logic.ts'
import type { AgentDto, CallDto, MetricsDto } from './types.ts'
import { DevControls } from './DevControls.tsx'
import { AgentPill, CallPill, Icon, type IconName, Pill, SectionHead, Shell } from './ui.tsx'

const HEARTBEAT_TTL_MS = 15_000 // Dispatch:HeartbeatTtlSeconds default

// tone colors a tile when its number signals trouble; the number itself still says it without color.
type Tile = { label: string; icon: IconName; value: (m: MetricsDto) => string; why: string; tone?: (m: MetricsDto) => 'warn' | 'bad' | undefined }
const MANDATORY: Tile[] = [
  { label: 'Incoming', icon: 'phoneIn', value: m => `${m.incoming}`, why: 'Total demand; the base for every rate.' },
  { label: 'In distribution', icon: 'phoneCall', value: m => `${m.ringing}`, why: 'Calls ringing right now; a growing number means agents are not answering.', tone: m => (m.ringing > 0 ? 'warn' : undefined) },
  { label: 'Assigned', icon: 'userCheck', value: m => `${m.assigned}`, why: 'Calls that reached exactly one agent.' },
  { label: 'Unanswered', icon: 'phoneMissed', value: m => `${m.unanswered}`, why: 'Rang for the full timeout with nobody accepting: lost revenue.', tone: m => (m.unanswered > 0 ? 'bad' : undefined) },
  { label: 'Agents available', icon: 'users', value: m => `${m.agentsAvailable}`, why: 'Capacity to take the next call.' },
  { label: 'Agents busy', icon: 'headphones', value: m => `${m.agentsBusy}`, why: 'Agents on a call; with "available" it shows utilisation.' },
  { label: 'Avg assignment time', icon: 'timer', value: m => formatMs(m.avgAssignmentMs), why: 'How long the caller waits before an agent claims the call.' },
]
const EXTRA: Tile[] = [
  { label: 'p50 assignment', icon: 'gauge', value: m => formatMs(m.p50AssignmentMs), why: 'Typical wait; less sensitive to outliers than the average.' },
  { label: 'p95 assignment', icon: 'gauge', value: m => formatMs(m.p95AssignmentMs), why: '1 caller in 20 waits longer than this.' },
  { label: 'p99 assignment', icon: 'gauge', value: m => formatMs(m.p99AssignmentMs), why: 'Tail latency; where lock contention would show first.' },
  { label: 'Offers per call', icon: 'share', value: m => (m.offersPerCall == null ? '—' : m.offersPerCall.toFixed(2)), why: 'Ring-all fan-out; higher means more agents interrupted per call.' },
  { label: 'Lost claims', icon: 'shield', value: m => `${m.lostClaims}`, why: 'Accepts that got 409 because someone else won: proof the race is real and handled.' },
  { label: 'Abandonment rate', icon: 'phoneOff', value: m => formatPercent(m.abandonmentRate), why: 'Callers who hung up while ringing; the customer-facing failure.' },
  { label: 'No-agent calls', icon: 'userX', value: m => `${m.noAgent}`, why: 'Calls with no eligible available agent: a staffing or routing gap.' },
  { label: 'Stale agents', icon: 'activity', value: m => `${m.staleAgents}`, why: 'Busy agents whose heartbeat stopped; their call may be reaped as FAILED.' },
  { label: 'Tx retries', icon: 'refresh', value: m => `${m.transactionRetries}`, why: 'Deadlock/serialization retries; should stay 0 with the fixed lock order.' },
]

export function Dashboard() {
  const [state, dispatch] = useReducer(
    (s: typeof emptyDashboard, a: { type: string; data: unknown }) => applyDashboardEvent(s, a.type, a.data),
    emptyDashboard,
  )
  const [connected, setConnected] = useState(false)
  const [updatedAt, setUpdatedAt] = useState<string | null>(null)
  const [now, setNow] = useState(() => Date.now())
  const pending = useRef<ReturnType<typeof setTimeout> | undefined>(undefined)

  const refresh = useCallback(async () => {
    const [m, c, a] = await Promise.all([
      api<MetricsDto>('GET', '/api/metrics/snapshot'),
      api<CallDto[]>('GET', '/api/calls?limit=100'),
      api<AgentDto[]>('GET', '/api/agents'),
    ])
    dispatch({ type: 'snapshot', data: { metrics: m.ok ? m.data : undefined, calls: c.ok ? c.data : undefined, agents: a.ok ? a.data : undefined } })
    setUpdatedAt(new Date().toLocaleTimeString())
  }, [])

  useEffect(() => subscribe('/api/stream/dashboard', (type, data) => {
    dispatch({ type, data })
    // Events carry ids only; refetch lists (at most every 2 s) to get timings and counters.
    if (type.startsWith('call.') && pending.current === undefined)
      pending.current = setTimeout(() => { pending.current = undefined; void refresh() }, 2000)
  }, () => void refresh(), setConnected), [refresh])

  useEffect(() => {
    const t = setInterval(() => setNow(Date.now()), 1000)
    return () => { clearInterval(t); clearTimeout(pending.current) }
  }, [])

  const m = state.metrics
  const firstAgent = state.agents[0]?.id
  return (
    <Shell screen="dashboard" connected={connected}
      agentHref={link(firstAgent ? `/agent/${encodeURIComponent(firstAgent)}` : '/agent')}>
      <div className="hero">
        <span className="corner tl" aria-hidden="true">+</span><span className="corner tr" aria-hidden="true">+</span>
        <span className="corner bl" aria-hidden="true">+</span><span className="corner br" aria-hidden="true">+</span>
        <p className="eyebrow">Ecomfy Lead · Live calls</p>
        <h1>Real calls. Real agents.<br /><span className="muted">Measured live.</span></h1>
        <p className="updated"><Icon name="clock" />Updated {updatedAt ?? '—'}</p>
      </div>

      <section aria-label="Indicators" className="section">
        <SectionHead n="01" title="Indicators" />
        <Tiles tiles={MANDATORY} m={m} primary />
      </section>

      <section aria-label="Diagnostics" className="section">
        <SectionHead n="02" title="Diagnostics" />
        <Tiles tiles={EXTRA} m={m} />
      </section>

      <DevControls />

      <section aria-label="Calls" className="section">
        <SectionHead n="04" title="Calls" note="latest 100" />
        <div className="card table-wrap">
          <table className="wide">
            <thead>
              <tr><th>Call</th><th>Campaign</th><th>Product</th><th>Received</th><th>Status</th><th>Winner</th>
                <th title="Time to assignment">To assign</th><th title="Ring time">Ring</th><th title="Provider connect">Provider</th></tr>
            </thead>
            <tbody>
              {state.calls.map(c => (
                <tr key={c.id}>
                  <td title={c.id} className="mono">{short(c.id)}</td>
                  <td>{c.campaignId}</td>
                  <td className="soft">{c.product}</td>
                  <td className="mono soft">{formatTime(c.receivedAt)}</td>
                  <td><CallPill status={c.status} /></td>
                  <td className="mono">{c.assignedAgentId ?? '—'}</td>
                  <td>{formatMs(c.assignmentMs)}</td>
                  <td>{formatMs(c.ringMs)}</td>
                  <td className="soft">{formatMs(c.providerConnectMs)}</td>
                </tr>
              ))}
            </tbody>
          </table>
          {state.calls.length === 0 && <p className="empty">No calls yet — simulate one from Dev controls.</p>}
        </div>
      </section>

      <section aria-label="Agents" className="section">
        <SectionHead n="05" title="Agents" />
        <div className="card table-wrap">
          <table>
            <thead>
              <tr><th>Agent</th><th>Status</th><th>Campaigns</th><th>Products</th><th>Received</th><th>Accepted</th><th /></tr>
            </thead>
            <tbody>
              {state.agents.map(a => (
                <tr key={a.id}>
                  <td><div className="mono">{a.id}</div><div className="muted small">{a.name}</div></td>
                  <td>
                    <span className="pills">
                      <AgentPill status={a.status} />
                      {isStale(a, now, HEARTBEAT_TTL_MS) && <Pill tone="warn" icon="activity" title="No heartbeat within the TTL">Stale</Pill>}
                    </span>
                  </td>
                  <td>{a.campaigns.join(', ')}</td>
                  <td className="soft">{a.products.join(', ')}</td>
                  <td>{a.offersReceived}</td>
                  <td>{a.callsAccepted}</td>
                  <td className="right">
                    <a className="btn ghost-link" href={link(`/agent/${encodeURIComponent(a.id)}`)} aria-label={`Open panel for ${a.id}`}>
                      Open panel<Icon name="arrowUR" />
                    </a>
                  </td>
                </tr>
              ))}
            </tbody>
          </table>
          {state.agents.length === 0 && <p className="empty">No agents — add one from Dev controls.</p>}
        </div>
      </section>
    </Shell>
  )
}

function Tiles({ tiles, m, primary = false }: { tiles: Tile[]; m: MetricsDto | null; primary?: boolean }) {
  return (
    <dl className={primary ? 'tiles primary' : 'tiles'}>
      {tiles.map(t => {
        const tone = m ? t.tone?.(m) : undefined
        return (
          <div key={t.label} className={tone ? `tile t-${tone}` : 'tile'} title={t.why}>
            <span className="ghost" aria-hidden="true"><Icon name={t.icon} size={primary ? 112 : 92} stroke={1.5} /></span>
            <dt>{primary && <span className="dot" />}{t.label}</dt>
            <dd className="value">{m ? t.value(m) : '—'}</dd>
            <dd className="why">{t.why}</dd>
          </div>
        )
      })}
    </dl>
  )
}
