// Run with: npm --prefix web test  (node:test, no extra dependency)
import { test } from 'node:test'
import assert from 'node:assert/strict'
import {
  applyAgentEvent, applyDashboardEvent, conflictMessage, emptyDashboard,
  contenders, formatMs, formatPercent, isStale, judgeHangupRace, secondsLeft, summarizeAccepts,
} from './logic.ts'
import { conflictText, setLang, tr } from './i18n.ts'
import type { AgentDto, CallDto } from './types.ts'

const agent = (over: Partial<AgentDto> = {}): AgentDto => ({
  id: 'AGT-001', name: 'Agent 01', status: 'AVAILABLE', campaigns: ['C'], products: ['P'],
  currentCallId: null, lastSeenAt: '2026-11-28T22:00:00Z', offersReceived: 0, callsAccepted: 0, ...over,
})
const call = (over: Partial<CallDto> = {}): CallDto => ({
  id: 'c1', providerCallId: 'SIM-1', from: '+1', campaignId: 'C', product: 'P', status: 'RINGING',
  assignedAgentId: null, receivedAt: '2026-11-28T22:00:00Z', ringingAt: null, assignedAt: null,
  endedAt: null, endReason: null, assignmentMs: null, ringMs: null, providerConnectMs: 180, ...over,
})
const offer = { callId: 'c1', campaignId: 'C', product: 'P', from: '+1', ringExpiresAt: '2026-11-28T22:00:30Z' }

test('formatMs handles null, ms and seconds', () => {
  assert.equal(formatMs(null), '—')
  assert.equal(formatMs(42.4), '42 ms')
  assert.equal(formatMs(1534), '1.53 s')
})

test('formatPercent handles null and fraction', () => {
  assert.equal(formatPercent(null), '—')
  assert.equal(formatPercent(0.125), '12.5 %')
})

test('secondsLeft counts down and never goes negative', () => {
  const exp = '2026-11-28T22:00:30Z'
  const t0 = Date.parse('2026-11-28T22:00:00Z')
  assert.equal(secondsLeft(exp, t0), 30)
  assert.equal(secondsLeft(exp, t0 + 29_001), 1)
  assert.equal(secondsLeft(exp, t0 + 30_000), 0)
  assert.equal(secondsLeft(exp, t0 + 99_000), 0)
})

test('isStale only flags busy agents with an old heartbeat', () => {
  const now = Date.parse('2026-11-28T22:00:20Z')
  assert.equal(isStale(agent({ status: 'BUSY' }), now, 15_000), true)
  assert.equal(isStale(agent({ status: 'AVAILABLE' }), now, 15_000), false)
  assert.equal(isStale(agent({ status: 'BUSY', lastSeenAt: '2026-11-28T22:00:10Z' }), now, 15_000), false)
})

test('dashboard: ringing upserts, assigned and terminal events patch the call', () => {
  let s = applyDashboardEvent(emptyDashboard, 'call.ringing', call())
  s = applyDashboardEvent(s, 'call.ringing', call())
  assert.equal(s.calls.length, 1)
  s = applyDashboardEvent(s, 'call.assigned', { callId: 'c1', agentId: 'AGT-001', assignedAt: '2026-11-28T22:00:01Z' })
  assert.equal(s.calls[0].status, 'ASSIGNED')
  assert.equal(s.calls[0].assignedAgentId, 'AGT-001')
  s = applyDashboardEvent(s, 'call.completed', { callId: 'c1', at: '2026-11-28T22:05:00Z' })
  assert.equal(s.calls[0].status, 'COMPLETED')
  assert.equal(s.calls[0].endedAt, '2026-11-28T22:05:00Z')
})

test('dashboard: agent.status_changed patches the agent, snapshot replaces state', () => {
  let s = applyDashboardEvent(emptyDashboard, 'snapshot', { agents: [agent()], calls: [call()] })
  s = applyDashboardEvent(s, 'agent.status_changed', { agentId: 'AGT-001', status: 'BUSY', currentCallId: 'c1' })
  assert.equal(s.agents[0].status, 'BUSY')
  assert.equal(s.agents[0].currentCallId, 'c1')
  assert.equal(s.calls.length, 1)
})

test('agent: offer.created adds once, call.taken removes it with feedback', () => {
  let s = applyAgentEvent({ agent: agent(), offers: [], notice: null, closed: [] }, 'offer.created', offer)
  s = applyAgentEvent(s, 'offer.created', offer)
  assert.equal(s.offers.length, 1)
  s = applyAgentEvent(s, 'call.taken', { callId: 'c1', winnerAgentId: 'AGT-002' })
  assert.equal(s.offers.length, 0)
  assert.match(s.notice ?? '', /AGT-002/)
})

test('agent: winning call.assigned makes the agent busy', () => {
  let s = applyAgentEvent({ agent: agent(), offers: [offer], notice: null, closed: [] }, 'call.assigned',
    { callId: 'c1', agentId: 'AGT-001', assignedAt: '2026-11-28T22:00:01Z' })
  assert.equal(s.agent?.status, 'BUSY')
  assert.equal(s.agent?.currentCallId, 'c1')
  assert.equal(s.offers.length, 0)
  s = applyAgentEvent(s, 'call.completed', { callId: 'c1', at: '2026-11-28T22:05:00Z' })
  assert.equal(s.agent?.status, 'AVAILABLE')
  assert.equal(s.agent?.currentCallId, null)
})

test('agent: a closed call never comes back from a stale snapshot or a late offer.created', () => {
  let s = applyAgentEvent({ agent: agent(), offers: [offer], notice: null, closed: [] }, 'call.taken',
    { callId: 'c1', winnerAgentId: 'AGT-002' })
  s = applyAgentEvent(s, 'snapshot', { agent: agent(), pendingOffers: [offer] })
  assert.equal(s.offers.length, 0)
  s = applyAgentEvent(s, 'offer.created', offer)
  assert.equal(s.offers.length, 0)
  s = applyAgentEvent(s, 'offer.created', { ...offer, callId: 'c2' })
  assert.equal(s.offers.length, 1)
})

test('conflictMessage maps contract codes', () => {
  assert.match(conflictMessage('ALREADY_TAKEN'), /already taken/i)
  assert.match(conflictMessage('RETRY_EXHAUSTED'), /retry/i)
  assert.match(conflictMessage('SOMETHING_NEW'), /SOMETHING_NEW/)
})

test('summarizeAccepts counts winners per call and losses by code', () => {
  const s = summarizeAccepts([
    { callId: 'a', ok: true, code: null }, { callId: 'a', ok: false, code: 'ALREADY_TAKEN' },
    { callId: 'b', ok: false, code: 'AGENT_NOT_AVAILABLE' }, { callId: 'b', ok: false, code: 'AGENT_NOT_AVAILABLE' },
    { callId: 'c', ok: true, code: null }, { callId: 'c', ok: true, code: null },
  ])
  assert.deepEqual(s, { calls: 3, oneWinner: 1, manyWinners: 1, noWinner: 1, lost: { ALREADY_TAKEN: 1, AGENT_NOT_AVAILABLE: 2 } })
})

test('tr fills placeholders and follows the selected language', () => {
  assert.equal(tr('log.created', { id: 'AGT-1' }), 'Created agent AGT-1 (AVAILABLE)')
  setLang('es')
  assert.equal(tr('log.created', { id: 'AGT-1' }), 'Agente AGT-1 creado (AVAILABLE)')
  assert.equal(conflictText('ALREADY_TAKEN'), 'Ya tomada: otro agente ganó esta llamada.')
  setLang('en')
  assert.equal(conflictText('ALREADY_TAKEN'), conflictMessage('ALREADY_TAKEN'))
})

test('judgeHangupRace accepts only the two legal outcomes', () => {
  assert.equal(judgeHangupRace('ABANDONED', 'caller_hangup', 0, true), 'hangup')
  assert.equal(judgeHangupRace('COMPLETED', 'caller_hangup', 1, true), 'accept')
  assert.equal(judgeHangupRace('COMPLETED', 'caller_hangup', 2, true), 'violation') // double winner
  assert.equal(judgeHangupRace('COMPLETED', 'caller_hangup', 1, false), 'violation') // agent left BUSY
  assert.equal(judgeHangupRace('ASSIGNED', null, 1, false), 'violation') // hang-up lost
  assert.equal(judgeHangupRace('ABANDONED', 'caller_hangup', 1, true), 'violation') // accepted an abandoned call
})

test('contenders spreads agents across calls and caps each race', () => {
  const agents = ['a', 'b', 'c', 'd', 'e', 'f', 'g', 'h']
  assert.deepEqual(contenders(agents, 0, 4), ['a', 'b', 'c', 'd'])
  assert.deepEqual(contenders(agents, 1, 4), ['e', 'f', 'g', 'h'])
  assert.deepEqual(contenders(agents, 2, 4), ['a', 'b', 'c', 'd']) // more calls than agents/4: agents reused
  assert.deepEqual(contenders(['a', 'b'], 3, 4), ['a', 'b'])
  assert.deepEqual(contenders([], 0, 4), [])
})
