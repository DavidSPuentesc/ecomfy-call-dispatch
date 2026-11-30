// Thin I/O layer: real backend via fetch + EventSource, or the in-browser mock with ?mock=1.
import type { MockBackend } from '../mock/mockBackend.ts'
import type { OfferNotice } from './types.ts'

export const isMock = new URLSearchParams(location.search).get('mock') === '1'
/** Keeps ?mock=1 on internal links. */
export const link = (path: string) => (isMock ? `${path}?mock=1` : path)

// Dynamic import keeps the mock in its own chunk, loaded only with ?mock=1.
let mock: Promise<MockBackend> | null = null
function getMock(): Promise<MockBackend> {
  mock ??= import('../mock/mockBackend.ts').then(m => {
    const b = m.createMockBackend()
    m.startMockTraffic(b)
    return b
  })
  return mock
}

export interface ApiResult<T = unknown> { status: number; ok: boolean; data: T; code: string | null }

export async function api<T = unknown>(method: string, path: string, body?: unknown): Promise<ApiResult<T>> {
  if (isMock) {
    const r = (await getMock()).handle(method, path, body ?? {})
    return { status: r.status, ok: r.status < 300, data: r.body as T, code: errorCode(r.body) }
  }
  try {
    const res = await fetch(path, {
      method,
      headers: body === undefined ? undefined : { 'Content-Type': 'application/json' },
      body: body === undefined ? undefined : JSON.stringify(body),
    })
    const text = await res.text()
    const data = text ? JSON.parse(text) : null
    return { status: res.status, ok: res.ok, data: data as T, code: errorCode(data) }
  } catch {
    return { status: 0, ok: false, data: null as T, code: 'NETWORK_ERROR' }
  }
}

const errorCode = (b: unknown): string | null =>
  (b as { error?: { code?: string } } | null)?.error?.code ?? null

const EVENT_TYPES = [
  'snapshot', 'call.created', 'call.ringing', 'offer.created', 'call.assigned', 'call.taken',
  'call.unanswered', 'call.abandoned', 'call.no_agent', 'call.completed', 'call.failed',
  'offer.cancelled', 'offer.expired', 'agent.status_changed', 'metrics.tick',
]

/**
 * Subscribes to an SSE stream. `onOpen` runs on every (re)connect so the caller can refetch the REST
 * snapshot. The browser retries transient errors itself; if it gives up (CLOSED), we reopen after 2 s.
 */
export function subscribe(
  path: string,
  onEvent: (type: string, data: unknown) => void,
  onOpen: () => void,
  onConnection: (connected: boolean) => void = () => {},
): () => void {
  if (isMock) {
    let unsub: (() => void) | null = null
    let stopped = false
    void getMock().then(m => {
      if (stopped) return
      unsub = m.subscribe(path, onEvent)
      onConnection(true)
      onOpen()
    })
    return () => { stopped = true; unsub?.() }
  }
  let es: EventSource | null = null
  let retry: ReturnType<typeof setTimeout> | undefined
  let stopped = false
  const open = () => {
    es = new EventSource(path)
    es.onopen = () => { onConnection(true); onOpen() }
    es.onerror = () => {
      onConnection(false)
      if (es?.readyState === EventSource.CLOSED && !stopped) retry = setTimeout(open, 2000)
    }
    for (const t of EVENT_TYPES) es.addEventListener(t, e => onEvent(t, JSON.parse((e as MessageEvent).data)))
  }
  open()
  return () => { stopped = true; clearTimeout(retry); es?.close() }
}

/** The simulated provider tells us the caller hung up (call.hangup webhook, docs/02-contracts.md). */
export const callerHangup = (providerCallId: string) => api('POST', '/api/webhooks/telephony/simulated', {
  type: 'call.hangup', providerCallId, occurredAt: new Date().toISOString(),
})

/** The assigned agent ends the call: call COMPLETED, agent back to AVAILABLE and offered the calls still ringing. */
export const agentComplete = (callId: string, agentId: string) =>
  api<{ lateOffers?: OfferNotice[] | null }>('POST', `/api/calls/${callId}/complete`, { agentId })
