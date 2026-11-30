// In-browser fake of the REST + SSE contract (docs/02-contracts.md), used with ?mock=1 so the UI
// can be shown without the backend. It is NOT a model of the real concurrency guarantees: JS is
// single-threaded here, so "first accept wins" is trivially true. The real proof lives in the DB tests.
import type { AgentDto, CallDto, CallStatus, MetricsDto, OfferNotice } from '../src/types.ts'

export interface MockResponse { status: number; body: unknown }
type Listener = (type: string, data: unknown) => void
type Offer = OfferNotice & { agentId: string; status: 'PENDING' | 'ACCEPTED' | 'REJECTED' | 'EXPIRED' | 'CANCELLED' }

export interface MockOptions {
  ringTimeoutMs?: number
  now?: () => number
  schedule?: (fn: () => void, ms: number) => void
}

const err = (status: number, code: string, message = code): MockResponse => ({ status, body: { error: { code, message } } })

export function createMockBackend(opts: MockOptions = {}) {
  const ringTimeoutMs = opts.ringTimeoutMs ?? 30_000
  const now = opts.now ?? (() => Date.now())
  const schedule = opts.schedule ?? ((fn, ms) => { setTimeout(fn, ms) })
  const iso = () => new Date(now()).toISOString()

  const campaigns = new Map<string, { id: string; name: string }>()
  const agents = new Map<string, AgentDto>()
  const calls: CallDto[] = [] // newest first
  const offers: Offer[] = []
  const byProvider = new Map<string, string>()
  const listeners = new Map<string, Set<Listener>>()
  let lostClaims = 0
  let seq = 0

  const emit = (stream: string, type: string, data: unknown) => listeners.get(stream)?.forEach(l => l(type, data))
  const toDashboard = (type: string, data: unknown) => emit('/api/stream/dashboard', type, data)
  const toAgent = (id: string, type: string, data: unknown) => emit(`/api/stream/agents/${id}`, type, data)
  const findCall = (id: string) => calls.find(c => c.id === id)
  const pendingFor = (callId: string) => offers.filter(o => o.callId === callId && o.status === 'PENDING')

  function setAgent(a: AgentDto, status: AgentDto['status'], currentCallId: string | null) {
    a.status = status
    a.currentCallId = currentCallId
    toDashboard('agent.status_changed', { agentId: a.id, status, currentCallId })
  }

  function endCall(c: CallDto, status: CallStatus, offerStatus: 'EXPIRED' | 'CANCELLED', endReason: string) {
    c.status = status
    c.endedAt = iso()
    c.endReason = endReason
    const type = { UNANSWERED: 'call.unanswered', ABANDONED: 'call.abandoned', NO_AGENT_AVAILABLE: 'call.no_agent', COMPLETED: 'call.completed', FAILED: 'call.failed' }[status as string] ?? 'call.failed'
    for (const o of pendingFor(c.id)) {
      o.status = offerStatus
      toAgent(o.agentId, offerStatus === 'EXPIRED' ? 'offer.expired' : 'offer.cancelled', { callId: c.id })
    }
    toDashboard(type, { callId: c.id, at: c.endedAt })
    if (c.assignedAgentId) toAgent(c.assignedAgentId, type, { callId: c.id, at: c.endedAt })
  }

  function metrics(): MetricsDto {
    const assignedMs = calls.map(c => c.assignmentMs).filter((x): x is number => x != null).sort((a, b) => a - b)
    const pct = (p: number) => (assignedMs.length ? assignedMs[Math.min(assignedMs.length - 1, Math.ceil(p * assignedMs.length) - 1)] : null)
    const count = (s: CallStatus) => calls.filter(c => c.status === s).length
    const agentCount = (s: AgentDto['status']) => [...agents.values()].filter(a => a.status === s).length
    const offered = new Set(offers.map(o => o.callId)).size
    return {
      incoming: calls.length,
      ringing: count('RINGING'),
      assigned: calls.filter(c => c.assignedAt != null).length,
      unanswered: count('UNANSWERED'),
      noAgent: count('NO_AGENT_AVAILABLE'),
      abandoned: count('ABANDONED'),
      agentsAvailable: agentCount('AVAILABLE'),
      agentsBusy: agentCount('BUSY'),
      agentsOffline: agentCount('OFFLINE'),
      avgAssignmentMs: assignedMs.length ? assignedMs.reduce((a, b) => a + b, 0) / assignedMs.length : null,
      p50AssignmentMs: pct(0.5),
      p95AssignmentMs: pct(0.95),
      p99AssignmentMs: pct(0.99),
      offersPerCall: offered ? offers.length / offered : null,
      lostClaims,
      abandonmentRate: calls.length ? count('ABANDONED') / calls.length : null,
      staleAgents: 0,
      transactionRetries: 0,
    }
  }

  function incoming(b: any): MockResponse {
    const known = byProvider.get(b.providerCallId)
    if (known) return { status: 200, body: { callId: known, status: findCall(known)!.status, duplicate: true } }
    const id = `00000000-0000-4000-8000-${String(++seq).padStart(12, '0')}`
    const at = iso()
    const eligible = [...agents.values()].filter(a =>
      a.status === 'AVAILABLE' && a.campaigns.includes(b.campaignId) && a.products.includes(b.product))
    const c: CallDto = {
      id, providerCallId: b.providerCallId, from: b.from, campaignId: b.campaignId, product: b.product,
      status: eligible.length ? 'RINGING' : 'NO_AGENT_AVAILABLE', assignedAgentId: null,
      receivedAt: at, ringingAt: eligible.length ? at : null, assignedAt: null, endedAt: null, endReason: null,
      assignmentMs: null, ringMs: null, providerConnectMs: b.providerConnectMs ?? null,
    }
    calls.unshift(c)
    byProvider.set(c.providerCallId, id)
    toDashboard('call.created', c)
    if (!eligible.length) {
      endCall(c, 'NO_AGENT_AVAILABLE', 'CANCELLED', 'no_agent')
      return { status: 201, body: { callId: id, status: c.status, duplicate: false } }
    }
    const ringExpiresAt = new Date(now() + ringTimeoutMs).toISOString()
    for (const a of eligible) {
      const o: Offer = { callId: id, campaignId: c.campaignId, product: c.product, from: c.from, ringExpiresAt, agentId: a.id, status: 'PENDING' }
      offers.push(o)
      a.offersReceived++
      toAgent(a.id, 'offer.created', { callId: o.callId, campaignId: o.campaignId, product: o.product, from: o.from, ringExpiresAt })
    }
    toDashboard('call.ringing', c)
    schedule(() => { if (c.status === 'RINGING') endCall(c, 'UNANSWERED', 'EXPIRED', 'ring_timeout') }, ringTimeoutMs)
    return { status: 201, body: { callId: id, status: c.status, duplicate: false } }
  }

  function accept(callId: string, agentId: string): MockResponse {
    const c = findCall(callId)
    const a = agents.get(agentId)
    if (!c || !a) return err(404, 'NOT_FOUND')
    const o = offers.find(x => x.callId === callId && x.agentId === agentId)
    if (c.status === 'ASSIGNED' || (c.assignedAgentId && c.assignedAgentId !== agentId)) { lostClaims++; return err(409, 'ALREADY_TAKEN') }
    if (c.status !== 'RINGING') return err(409, 'CALL_EXPIRED')
    if (!o || o.status !== 'PENDING') return err(409, 'OFFER_NOT_PENDING')
    if (a.status !== 'AVAILABLE') return err(409, 'AGENT_NOT_AVAILABLE')
    const at = iso()
    o.status = 'ACCEPTED'
    c.status = 'ASSIGNED'
    c.assignedAgentId = agentId
    c.assignedAt = at
    c.assignmentMs = now() - Date.parse(c.receivedAt)
    c.ringMs = c.assignmentMs
    a.callsAccepted++
    setAgent(a, 'BUSY', callId)
    for (const other of pendingFor(callId)) {
      other.status = 'CANCELLED'
      toAgent(other.agentId, 'call.taken', { callId, winnerAgentId: agentId })
    }
    const ev = { callId, agentId, assignedAt: at }
    toDashboard('call.assigned', ev)
    toAgent(agentId, 'call.assigned', ev)
    return { status: 200, body: { callId, agentId, status: 'ASSIGNED', assignedAt: at } }
  }

  function handle(method: string, path: string, body: any = {}): MockResponse {
    const url = new URL(path, 'http://mock')
    const p = url.pathname.split('/').filter(Boolean) // ['api', ...]
    const hasId = p[1] === 'agents' || p[1] === 'calls'
    const route = `${method} /${p.slice(1).map((s, i) => (i === 1 && hasId ? ':id' : s)).join('/')}`
    const id = p[2]
    switch (route) {
      case 'GET /campaigns': return { status: 200, body: [...campaigns.values()] }
      case 'POST /campaigns':
        if (!body.id) return err(400, 'VALIDATION_ERROR')
        campaigns.set(body.id, { id: body.id, name: body.name ?? body.id })
        return { status: 201, body: campaigns.get(body.id) }
      case 'GET /agents': return { status: 200, body: [...agents.values()] }
      case 'POST /agents': {
        const a: AgentDto = {
          id: body.id ?? `AGT-${String(agents.size + 1).padStart(3, '0')}`, name: body.name ?? 'Agent',
          status: 'OFFLINE', campaigns: body.campaigns ?? [], products: body.products ?? [],
          currentCallId: null, lastSeenAt: iso(), offersReceived: 0, callsAccepted: 0,
        }
        agents.set(a.id, a)
        return { status: 201, body: a }
      }
      case 'PATCH /agents/:id/status': {
        const a = agents.get(id)
        if (!a) return err(404, 'NOT_FOUND')
        if (a.currentCallId) return err(409, 'INVALID_TRANSITION')
        if (body.status === 'OFFLINE') {
          for (const o of offers) if (o.agentId === id && o.status === 'PENDING') { o.status = 'EXPIRED'; toAgent(id, 'offer.expired', { callId: o.callId }) }
        }
        setAgent(a, body.status, null)
        return { status: 200, body: a }
      }
      case 'POST /agents/:id/heartbeat': {
        const a = agents.get(id)
        if (!a) return err(404, 'NOT_FOUND')
        a.lastSeenAt = iso()
        return { status: 204, body: null }
      }
      case 'GET /agents/:id/snapshot': {
        const a = agents.get(id)
        if (!a) return err(404, 'NOT_FOUND')
        const pendingOffers = offers.filter(o => o.agentId === id && o.status === 'PENDING')
          .map(({ callId, campaignId, product, from, ringExpiresAt }) => ({ callId, campaignId, product, from, ringExpiresAt }))
        return { status: 200, body: { agent: a, pendingOffers } }
      }
      case 'POST /webhooks/telephony/simulated': {
        if (body.type === 'call.incoming') return incoming(body)
        const c = findCall(byProvider.get(body.providerCallId) ?? '')
        if (!c) return { status: 202, body: null }
        if (body.type === 'call.hangup' && c.status === 'RINGING') endCall(c, 'ABANDONED', 'CANCELLED', 'caller_hangup')
        else if (c.status === 'ASSIGNED') complete(c, body.type === 'call.hangup' ? 'caller_hangup' : 'completed')
        return { status: 200, body: null }
      }
      case 'POST /calls/:id/accept': return accept(id, body.agentId)
      case 'POST /calls/:id/reject': {
        const o = offers.find(x => x.callId === id && x.agentId === body.agentId && x.status === 'PENDING')
        if (!o) return err(409, 'OFFER_NOT_PENDING')
        o.status = 'REJECTED'
        return { status: 200, body: { callId: id, agentId: body.agentId, at: iso() } }
      }
      case 'POST /calls/:id/ack': return { status: 204, body: null }
      case 'POST /calls/:id/complete': {
        const c = findCall(id)
        if (!c) return err(404, 'NOT_FOUND')
        if (c.status !== 'ASSIGNED' || c.assignedAgentId !== body.agentId) return err(409, 'INVALID_TRANSITION')
        complete(c, 'completed')
        return { status: 200, body: { callId: id, status: 'COMPLETED' } }
      }
      case 'GET /calls': return { status: 200, body: calls.slice(0, Number(url.searchParams.get('limit') ?? 100)) }
      case 'GET /calls/:id': return findCall(id) ? { status: 200, body: findCall(id) } : err(404, 'NOT_FOUND')
      case 'GET /metrics/snapshot': return { status: 200, body: metrics() }
      default: return err(404, 'NOT_FOUND', `mock: no route ${method} ${url.pathname}`)
    }
  }

  function complete(c: CallDto, reason: string) {
    endCall(c, 'COMPLETED', 'CANCELLED', reason)
    const a = c.assignedAgentId ? agents.get(c.assignedAgentId) : undefined
    if (a) setAgent(a, 'AVAILABLE', null)
  }

  /** Sends `snapshot` first, like the real SSE endpoints. Returns an unsubscribe function. */
  function subscribe(stream: string, l: Listener): () => void {
    if (!listeners.has(stream)) listeners.set(stream, new Set())
    listeners.get(stream)!.add(l)
    const agentId = stream.split('/')[4]
    l('snapshot', agentId
      ? handle('GET', `/api/agents/${agentId}/snapshot`).body
      : { metrics: metrics(), calls: calls.slice(0, 100), agents: [...agents.values()] })
    return () => { listeners.get(stream)?.delete(l) }
  }

  return { handle, subscribe, metrics }
}

export type MockBackend = ReturnType<typeof createMockBackend>

/** Seeds a few agents and a slow stream of calls; bots (all agents but AGT-001) answer some of them. */
export function startMockTraffic(m: MockBackend, seed = 42) {
  let x = seed >>> 0
  const rnd = () => ((x = (Math.imul(x, 1664525) + 1013904223) >>> 0) / 2 ** 32) // LCG, reproducible per seed
  m.handle('POST', '/api/campaigns', { id: 'HEALTH_INSURANCE', name: 'Health insurance' })
  for (let i = 1; i <= 5; i++) {
    const id = `AGT-00${i}`
    m.handle('POST', '/api/agents', { id, name: `Agent 0${i}`, campaigns: ['HEALTH_INSURANCE'], products: i === 5 ? ['AUTO'] : ['MEDICARE'] })
    m.handle('PATCH', `/api/agents/${id}/status`, { status: 'AVAILABLE' })
  }
  let n = 0
  setInterval(() => {
    const pid = `SIM-${String(++n).padStart(6, '0')}`
    const r = m.handle('POST', '/api/webhooks/telephony/simulated', {
      type: 'call.incoming', providerCallId: pid, from: '+1305555' + String(1000 + n).slice(-4),
      campaignId: 'HEALTH_INSURANCE', product: rnd() < 0.85 ? 'MEDICARE' : 'DENTAL',
      occurredAt: new Date().toISOString(), providerConnectMs: Math.round(100 + rnd() * 200),
    }).body as { callId: string; status: string }
    if (r.status !== 'RINGING') return
    const roll = rnd()
    if (roll < 0.1) setTimeout(() => m.handle('POST', '/api/webhooks/telephony/simulated', { type: 'call.hangup', providerCallId: pid }), 2000)
    else if (roll < 0.85) {
      const bot = ['AGT-002', 'AGT-003', 'AGT-004'][Math.floor(rnd() * 3)]
      setTimeout(() => {
        if (m.handle('POST', `/api/calls/${r.callId}/accept`, { agentId: bot }).status === 200)
          setTimeout(() => m.handle('POST', `/api/calls/${r.callId}/complete`, { agentId: bot }), 4000 + rnd() * 6000)
      }, 500 + rnd() * 2500)
    }
  }, 3000)
}
