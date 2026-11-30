import { useCallback, useEffect, useReducer, useRef, useState } from 'react'
import { api, link, subscribe } from './api.ts'
import {
  agentStatusIcon, applyDashboardEvent, callStatusIcon, emptyDashboard, formatMs, formatPercent,
  formatTime, isStale, short,
} from './logic.ts'
import type { AgentDto, CallDto, MetricsDto } from './types.ts'
import { DevControls } from './DevControls.tsx'

const HEARTBEAT_TTL_MS = 15_000 // Dispatch:HeartbeatTtlSeconds default

type Tile = { label: string; value: (m: MetricsDto) => string; why: string }
const MANDATORY: Tile[] = [
  { label: 'Incoming', value: m => `${m.incoming}`, why: 'Total demand; the base for every rate.' },
  { label: 'In distribution', value: m => `${m.ringing}`, why: 'Calls ringing right now; a growing number means agents are not answering.' },
  { label: 'Assigned', value: m => `${m.assigned}`, why: 'Calls that reached exactly one agent.' },
  { label: 'Unanswered', value: m => `${m.unanswered}`, why: 'Rang for the full timeout with nobody accepting: lost revenue.' },
  { label: 'Agents available', value: m => `${m.agentsAvailable}`, why: 'Capacity to take the next call.' },
  { label: 'Agents busy', value: m => `${m.agentsBusy}`, why: 'Agents on a call; with "available" it shows utilisation.' },
  { label: 'Avg assignment time', value: m => formatMs(m.avgAssignmentMs), why: 'How long the caller waits before an agent claims the call.' },
]
const EXTRA: Tile[] = [
  { label: 'p50 assignment', value: m => formatMs(m.p50AssignmentMs), why: 'Typical wait; less sensitive to outliers than the average.' },
  { label: 'p95 assignment', value: m => formatMs(m.p95AssignmentMs), why: '1 caller in 20 waits longer than this.' },
  { label: 'p99 assignment', value: m => formatMs(m.p99AssignmentMs), why: 'Tail latency; where lock contention would show first.' },
  { label: 'Offers per call', value: m => (m.offersPerCall == null ? '—' : m.offersPerCall.toFixed(2)), why: 'Ring-all fan-out; higher means more agents interrupted per call.' },
  { label: 'Lost claims', value: m => `${m.lostClaims}`, why: 'Accepts that got 409 because someone else won: proof the race is real and handled.' },
  { label: 'Abandonment rate', value: m => formatPercent(m.abandonmentRate), why: 'Callers who hung up while ringing; the customer-facing failure.' },
  { label: 'No-agent calls', value: m => `${m.noAgent}`, why: 'Calls with no eligible available agent: a staffing or routing gap.' },
  { label: 'Stale agents', value: m => `${m.staleAgents}`, why: 'Busy agents whose heartbeat stopped; their call may be reaped as FAILED.' },
  { label: 'Tx retries', value: m => `${m.transactionRetries}`, why: 'Deadlock/serialization retries; should stay 0 with the fixed lock order.' },
]

export function Dashboard() {
  const [state, dispatch] = useReducer(
    (s: typeof emptyDashboard, a: { type: string; data: unknown }) => applyDashboardEvent(s, a.type, a.data),
    emptyDashboard,
  )
  const [connected, setConnected] = useState(false)
  const [now, setNow] = useState(() => Date.now())
  const pending = useRef<ReturnType<typeof setTimeout> | undefined>(undefined)

  const refresh = useCallback(async () => {
    const [m, c, a] = await Promise.all([
      api<MetricsDto>('GET', '/api/metrics/snapshot'),
      api<CallDto[]>('GET', '/api/calls?limit=100'),
      api<AgentDto[]>('GET', '/api/agents'),
    ])
    dispatch({ type: 'snapshot', data: { metrics: m.ok ? m.data : undefined, calls: c.ok ? c.data : undefined, agents: a.ok ? a.data : undefined } })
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
  return (
    <main>
      <header className="bar">
        <h1>Call dispatch — dashboard</h1>
        <span role="status" className={connected ? 'conn ok' : 'conn bad'}>
          {connected ? '● Live' : '○ Reconnecting…'}
        </span>
      </header>

      <section aria-label="Indicators">
        <h2>Indicators</h2>
        <Tiles tiles={MANDATORY} m={m} />
        <h3>Extra</h3>
        <Tiles tiles={EXTRA} m={m} />
      </section>

      <DevControls />

      <section aria-label="Calls">
        <h2>Calls (latest 100)</h2>
        <div className="scroll">
          <table>
            <thead>
              <tr><th>Call</th><th>Campaign</th><th>Product</th><th>Received</th><th>Status</th><th>Winner</th>
                <th>Time to assignment</th><th>Ring time</th><th>Provider connect</th></tr>
            </thead>
            <tbody>
              {state.calls.map(c => (
                <tr key={c.id}>
                  <td title={c.id}><code>{short(c.id)}</code></td>
                  <td>{c.campaignId}</td>
                  <td>{c.product}</td>
                  <td>{formatTime(c.receivedAt)}</td>
                  <td><span className={`badge s-${c.status}`}>{callStatusIcon[c.status]} {c.status}</span></td>
                  <td>{c.assignedAgentId ?? '—'}</td>
                  <td>{formatMs(c.assignmentMs)}</td>
                  <td>{formatMs(c.ringMs)}</td>
                  <td>{formatMs(c.providerConnectMs)}</td>
                </tr>
              ))}
            </tbody>
          </table>
        </div>
      </section>

      <section aria-label="Agents">
        <h2>Agents</h2>
        <table>
          <thead>
            <tr><th>Agent</th><th>Status</th><th>Campaigns</th><th>Products</th><th>Calls received</th><th>Accepted</th><th>Panel</th></tr>
          </thead>
          <tbody>
            {state.agents.map(a => (
              <tr key={a.id}>
                <td>{a.id} · {a.name}</td>
                <td>
                  <span className={`badge a-${a.status}`}>{agentStatusIcon[a.status]} {a.status}</span>
                  {isStale(a, now, HEARTBEAT_TTL_MS) && <span className="badge stale"> ⚠ stale</span>}
                </td>
                <td>{a.campaigns.join(', ')}</td>
                <td>{a.products.join(', ')}</td>
                <td>{a.offersReceived}</td>
                <td>{a.callsAccepted}</td>
                <td><a href={link(`/agent/${encodeURIComponent(a.id)}`)} aria-label={`Open panel for ${a.id}`}>open</a></td>
              </tr>
            ))}
          </tbody>
        </table>
      </section>
    </main>
  )
}

function Tiles({ tiles, m }: { tiles: Tile[]; m: MetricsDto | null }) {
  return (
    <dl className="tiles">
      {tiles.map(t => (
        <div key={t.label} className="tile" title={t.why}>
          <dt>{t.label}</dt>
          <dd>{m ? t.value(m) : '—'}</dd>
          <dd className="why">{t.why}</dd>
        </div>
      ))}
    </dl>
  )
}
