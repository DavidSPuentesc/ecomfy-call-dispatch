// Pure state logic for the dashboard and the agent panel. No React, no I/O, so node:test can run it.
import type { AgentDto, AgentStatus, CallDto, CallStatus, MetricsDto, OfferNotice } from './types.ts'

export const formatMs = (ms: number | null | undefined): string =>
  ms == null ? '—' : ms < 1000 ? `${Math.round(ms)} ms` : `${(ms / 1000).toFixed(2)} s`

export const formatPercent = (f: number | null | undefined): string =>
  f == null ? '—' : `${(f * 100).toFixed(1)} %`

export const formatTime = (iso: string | null): string =>
  iso == null ? '—' : new Date(iso).toLocaleTimeString()

/** Whole seconds left on an offer. Uses the browser clock, so it is display-only; the server decides expiry. */
export const secondsLeft = (ringExpiresAt: string, nowMs: number): number =>
  Math.max(0, Math.ceil((Date.parse(ringExpiresAt) - nowMs) / 1000))

/** Busy agent whose heartbeat is older than the TTL: the call may end FAILED by the reaper. */
export const isStale = (a: AgentDto, nowMs: number, ttlMs: number): boolean =>
  a.status === 'BUSY' && a.lastSeenAt != null && nowMs - Date.parse(a.lastSeenAt) > ttlMs


const terminalStatus: Record<string, CallStatus> = {
  'call.unanswered': 'UNANSWERED',
  'call.abandoned': 'ABANDONED',
  'call.no_agent': 'NO_AGENT_AVAILABLE',
  'call.completed': 'COMPLETED',
  'call.failed': 'FAILED',
}

// ---- dashboard ----

export interface DashboardState {
  metrics: MetricsDto | null
  calls: CallDto[]
  agents: AgentDto[]
}
export const emptyDashboard: DashboardState = { metrics: null, calls: [], agents: [] }
const MAX_CALLS = 100

// `d` is untyped SSE JSON; its shape per event type is in docs/02-contracts.md.
export function applyDashboardEvent(s: DashboardState, type: string, d: any): DashboardState {
  const patchCall = (id: string, p: Partial<CallDto>) => ({
    ...s, calls: s.calls.map(c => (c.id === id ? { ...c, ...p } : c)),
  })
  switch (type) {
    case 'snapshot':
      return { metrics: d.metrics ?? s.metrics, calls: d.calls ?? s.calls, agents: d.agents ?? s.agents }
    case 'metrics.tick':
      return { ...s, metrics: d }
    case 'call.created':
    case 'call.ringing':
      return { ...s, calls: [d, ...s.calls.filter(c => c.id !== d.id)].slice(0, MAX_CALLS) }
    case 'call.assigned':
      return patchCall(d.callId, { status: 'ASSIGNED', assignedAgentId: d.agentId, assignedAt: d.assignedAt })
    case 'agent.status_changed':
      return {
        ...s,
        agents: s.agents.map(a => (a.id === d.agentId ? { ...a, status: d.status, currentCallId: d.currentCallId } : a)),
      }
    default:
      return terminalStatus[type] ? patchCall(d.callId, { status: terminalStatus[type], endedAt: d.at }) : s
  }
}

// ---- agent panel ----

export interface AgentState {
  agent: AgentDto | null
  offers: OfferNotice[]
  notice: string | null
  /** Call ids whose offer ended here; a late snapshot or offer.created must not bring them back. */
  closed: string[]
}

export const emptyAgent: AgentState = { agent: null, offers: [], notice: null, closed: [] }
const MAX_CLOSED = 200

export function applyAgentEvent(s: AgentState, type: string, d: any): AgentState {
  const next = reduceAgent(s, type, d)
  // Every event except snapshot/offer.created that removes an offer closes it for good.
  if (type === 'snapshot' || type === 'offer.created' || d?.callId == null || next === s || s.closed.includes(d.callId)) return next
  return { ...next, closed: [d.callId, ...s.closed].slice(0, MAX_CLOSED) }
}

function reduceAgent(s: AgentState, type: string, d: any): AgentState {
  const without = s.offers.filter(o => o.callId !== d.callId)
  const mine = s.agent?.currentCallId != null && s.agent.currentCallId === d.callId
  const open = (o: OfferNotice) => !s.closed.includes(o.callId)
  switch (type) {
    case 'snapshot':
      return { ...s, agent: d.agent, offers: (d.pendingOffers ?? []).filter(open) }
    case 'offer.created':
      return open(d) ? { ...s, offers: [...without, d] } : s
    case 'call.assigned':
      return s.agent && d.agentId === s.agent.id
        ? { ...s, offers: without, agent: { ...s.agent, status: 'BUSY', currentCallId: d.callId } }
        : { ...s, offers: without }
    case 'call.taken':
      return { ...s, offers: without, notice: `Call ${short(d.callId)} was taken by ${d.winnerAgentId}` }
    case 'offer.cancelled':
      return { ...s, offers: without, notice: `Offer for ${short(d.callId)} was cancelled` }
    case 'offer.expired':
      return { ...s, offers: without, notice: `Offer for ${short(d.callId)} expired` }
    case 'call.completed':
    case 'call.failed':
      if (mine && s.agent) {
        const status: AgentStatus = type === 'call.completed' ? 'AVAILABLE' : 'OFFLINE'
        return { ...s, offers: without, agent: { ...s.agent, status, currentCallId: null } }
      }
      return { ...s, offers: without }
    default:
      return terminalStatus[type] ? { ...s, offers: without } : s
  }
}

export const short = (id: string): string => id.slice(0, 8)

/** Human text for a 409/503 body code (docs/02-contracts.md, "Errores"). */
export function conflictMessage(code: string): string {
  switch (code) {
    case 'ALREADY_TAKEN': return 'Already taken: another agent won this call.'
    case 'CALL_EXPIRED': return 'Too late: the call stopped ringing.'
    case 'OFFER_NOT_PENDING': return 'This offer is no longer pending for you.'
    case 'AGENT_NOT_AVAILABLE': return 'You are not AVAILABLE (busy or offline).'
    case 'INVALID_TRANSITION': return 'That state change is not allowed now.'
    case 'RETRY_EXHAUSTED': return 'Server was busy (transaction retries exhausted). Please retry.'
    default: return `Request failed: ${code}`
  }
}

export interface AcceptOutcome { callId: string; ok: boolean; code: string | null }
export interface RaceSummary { calls: number; oneWinner: number; manyWinners: number; noWinner: number; lost: Record<string, number> }

/**
 * Who races each call in a bulk test: `perCall` agents per call, taken in turn from the (shuffled) list so different
 * calls get different agents first. Firing every agent at every call (calls × agents requests) overflows the browser.
 */
export function contenders<T>(agents: T[], callIndex: number, perCall: number): T[] {
  const n = Math.min(perCall, agents.length)
  return Array.from({ length: n }, (_, i) => agents[(callIndex * n + i) % agents.length])
}

/** Groups the accepts of a bulk test by call: every call must end with at most one winner. */
export function summarizeAccepts(outcomes: AcceptOutcome[]): RaceSummary {
  const winners = new Map<string, number>()
  const lost: Record<string, number> = {}
  for (const o of outcomes) {
    winners.set(o.callId, (winners.get(o.callId) ?? 0) + (o.ok ? 1 : 0))
    if (!o.ok) lost[o.code ?? 'UNKNOWN'] = (lost[o.code ?? 'UNKNOWN'] ?? 0) + 1
  }
  const counts = [...winners.values()]
  return {
    calls: counts.length,
    oneWinner: counts.filter(n => n === 1).length,
    manyWinners: counts.filter(n => n > 1).length,
    noWinner: counts.filter(n => n === 0).length,
    lost,
  }
}

export type HangupRaceVerdict = 'hangup' | 'accept' | 'violation'

/**
 * One round of "accepts and caller hang-up at the same moment". Only two outcomes are legal:
 * the hang-up wins (ABANDONED, nobody won) or one accept wins and the hang-up then ends the
 * assigned call (COMPLETED by caller_hangup) and frees that agent.
 */
export function judgeHangupRace(status: string, endReason: string | null, winners: number, winnerFreed: boolean): HangupRaceVerdict {
  if (winners === 0 && status === 'ABANDONED') return 'hangup'
  if (winners === 1 && status === 'COMPLETED' && endReason === 'caller_hangup' && winnerFreed) return 'accept'
  return 'violation'
}
