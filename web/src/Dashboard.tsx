import { useCallback, useEffect, useReducer, useRef, useState } from 'react'
import { agentComplete, api, callerHangup, link, subscribe } from './api.ts'
import { applyDashboardEvent, emptyDashboard, formatMs, formatPercent, formatTime, isStale, short } from './logic.ts'
import type { AgentDto, CallDto, MetricsDto } from './types.ts'
import { DevControls } from './DevControls.tsx'
import { AgentPill, CallPill, Icon, type IconName, Pill, SectionHead, Shell } from './ui.tsx'
import { tr, useLang } from './i18n.ts'

const HEARTBEAT_TTL_MS = 15_000 // Dispatch:HeartbeatTtlSeconds default

// tone colors a tile when its number signals trouble; the number itself still says it without color.
// Label and hint come from i18n.ts: `tile.<id>` and `tile.<id>.why`.
type TileId = 'incoming' | 'ringing' | 'assigned' | 'unanswered' | 'available' | 'busy' | 'avg'
  | 'p50' | 'p95' | 'p99' | 'offers' | 'lost' | 'abandon' | 'noAgent' | 'stale' | 'retries'
type Tile = { id: TileId; icon: IconName; value: (m: MetricsDto) => string; tone?: (m: MetricsDto) => 'warn' | 'bad' | undefined }
const MANDATORY: Tile[] = [
  { id: 'incoming', icon: 'phoneIn', value: m => `${m.incoming}` },
  { id: 'ringing', icon: 'phoneCall', value: m => `${m.ringing}`, tone: m => (m.ringing > 0 ? 'warn' : undefined) },
  { id: 'assigned', icon: 'userCheck', value: m => `${m.assigned}` },
  { id: 'unanswered', icon: 'phoneMissed', value: m => `${m.unanswered}`, tone: m => (m.unanswered > 0 ? 'bad' : undefined) },
  { id: 'available', icon: 'users', value: m => `${m.agentsAvailable}` },
  { id: 'busy', icon: 'headphones', value: m => `${m.agentsBusy}` },
  { id: 'avg', icon: 'timer', value: m => formatMs(m.avgAssignmentMs) },
]
const EXTRA: Tile[] = [
  { id: 'p50', icon: 'gauge', value: m => formatMs(m.p50AssignmentMs) },
  { id: 'p95', icon: 'gauge', value: m => formatMs(m.p95AssignmentMs) },
  { id: 'p99', icon: 'gauge', value: m => formatMs(m.p99AssignmentMs) },
  { id: 'offers', icon: 'share', value: m => (m.offersPerCall == null ? '—' : m.offersPerCall.toFixed(2)) },
  { id: 'lost', icon: 'shield', value: m => `${m.lostClaims}` },
  { id: 'abandon', icon: 'phoneOff', value: m => formatPercent(m.abandonmentRate) },
  { id: 'noAgent', icon: 'userX', value: m => `${m.noAgent}` },
  { id: 'stale', icon: 'activity', value: m => `${m.staleAgents}` },
  { id: 'retries', icon: 'refresh', value: m => `${m.transactionRetries}` },
]

export function Dashboard() {
  useLang()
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
        <p className="eyebrow">{tr('hero.eyebrow')}</p>
        <h1>{tr('hero.title1')}<br /><span className="muted">{tr('hero.title2')}</span></h1>
        <p className="updated"><Icon name="clock" />{tr('hero.updated', { t: updatedAt ?? '—' })}</p>
      </div>

      <section aria-label={tr('sec.indicators')} className="section">
        <SectionHead n="01" title={tr('sec.indicators')} />
        <Tiles tiles={MANDATORY} m={m} primary />
      </section>

      <section aria-label={tr('sec.diagnostics')} className="section">
        <SectionHead n="02" title={tr('sec.diagnostics')} />
        <Tiles tiles={EXTRA} m={m} />
      </section>

      <DevControls />

      <section aria-label={tr('sec.calls')} className="section">
        <SectionHead n="04" title={tr('sec.calls')} note={tr('sec.latest')} />
        <div className="card table-wrap">
          <table className="wide">
            <thead>
              <tr><th>{tr('col.call')}</th><th>{tr('col.campaign')}</th><th>{tr('col.product')}</th><th>{tr('col.received')}</th>
                <th>{tr('col.status')}</th><th>{tr('col.winner')}</th><th title={tr('col.toAssign.title')}>{tr('col.toAssign')}</th>
                <th title={tr('col.ring.title')}>{tr('col.ring')}</th><th title={tr('col.provider.title')}>{tr('col.provider')}</th><th>{tr('col.actions')}</th></tr>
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
                  <td>
                    {(c.status === 'RINGING' || c.status === 'ASSIGNED') && (
                      <span className="buttons">
                        <button className="btn small-btn" onClick={() => void callerHangup(c.providerCallId)}
                          aria-label={tr('calls.hangup.aria', { id: short(c.id) })}><Icon name="phoneOff" size={14} />{tr('calls.hangup')}</button>
                        {c.status === 'ASSIGNED' && c.assignedAgentId && (
                          <button className="btn small-btn" onClick={() => void agentComplete(c.id, c.assignedAgentId!)}
                            aria-label={tr('calls.complete.aria', { id: short(c.id) })}><Icon name="square" size={14} />{tr('calls.complete')}</button>
                        )}
                      </span>
                    )}
                  </td>
                </tr>
              ))}
            </tbody>
          </table>
          {state.calls.length === 0 && <p className="empty">{tr('calls.empty')}</p>}
        </div>
      </section>

      <section aria-label={tr('sec.agents')} className="section">
        <SectionHead n="05" title={tr('sec.agents')} />
        <div className="card table-wrap">
          <table>
            <thead>
              <tr><th>{tr('col.agent')}</th><th>{tr('col.status')}</th><th>{tr('col.campaigns')}</th><th>{tr('col.products')}</th>
                <th>{tr('panel.received')}</th><th>{tr('col.accepted')}</th><th /></tr>
            </thead>
            <tbody>
              {state.agents.map(a => (
                <tr key={a.id}>
                  <td><div className="mono">{a.id}</div><div className="muted small">{a.name}</div></td>
                  <td>
                    <span className="pills">
                      <AgentPill status={a.status} />
                      {isStale(a, now, HEARTBEAT_TTL_MS) && <Pill tone="warn" icon="activity" title={tr('agents.stale.title')}>{tr('agents.stale')}</Pill>}
                    </span>
                  </td>
                  <td>{a.campaigns.join(', ')}</td>
                  <td className="soft">{a.products.join(', ')}</td>
                  <td>{a.offersReceived}</td>
                  <td>{a.callsAccepted}</td>
                  <td className="right">
                    <a className="btn ghost-link" href={link(`/agent/${encodeURIComponent(a.id)}`)} aria-label={tr('agents.open.aria', { id: a.id })}>
                      {tr('agents.open')}<Icon name="arrowUR" />
                    </a>
                  </td>
                </tr>
              ))}
            </tbody>
          </table>
          {state.agents.length === 0 && <p className="empty">{tr('agents.empty')}</p>}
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
          <div key={t.id} className={tone ? `tile t-${tone}` : 'tile'} title={tr(`tile.${t.id}.why`)}>
            <span className="ghost" aria-hidden="true"><Icon name={t.icon} size={primary ? 112 : 92} stroke={1.5} /></span>
            <dt>{primary && <span className="dot" />}{tr(`tile.${t.id}`)}</dt>
            <dd className="value">{m ? t.value(m) : '—'}</dd>
            <dd className="why">{tr(`tile.${t.id}.why`)}</dd>
          </div>
        )
      })}
    </dl>
  )
}
