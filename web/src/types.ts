// JSON shapes from docs/02-contracts.md (mirrors src/Dispatch.Application/Results.cs).

export type CallStatus =
  | 'RECEIVED' | 'RINGING' | 'ASSIGNED' | 'COMPLETED'
  | 'UNANSWERED' | 'NO_AGENT_AVAILABLE' | 'ABANDONED' | 'FAILED'
export type AgentStatus = 'OFFLINE' | 'AVAILABLE' | 'BUSY'

export interface AgentDto {
  id: string
  name: string
  status: AgentStatus
  campaigns: string[]
  products: string[]
  currentCallId: string | null
  lastSeenAt: string | null
  offersReceived: number
  callsAccepted: number
}

export interface CallDto {
  id: string
  providerCallId: string
  from: string
  campaignId: string
  product: string
  status: CallStatus
  assignedAgentId: string | null
  receivedAt: string
  ringingAt: string | null
  assignedAt: string | null
  endedAt: string | null
  endReason: string | null
  assignmentMs: number | null
  ringMs: number | null
  providerConnectMs: number | null
}

export interface MetricsDto {
  incoming: number
  ringing: number
  assigned: number
  unanswered: number
  noAgent: number
  abandoned: number
  agentsAvailable: number
  agentsBusy: number
  agentsOffline: number
  avgAssignmentMs: number | null
  p50AssignmentMs: number | null
  p95AssignmentMs: number | null
  p99AssignmentMs: number | null
  offersPerCall: number | null
  lostClaims: number
  abandonmentRate: number | null
  staleAgents: number
  transactionRetries: number
}

export interface OfferNotice {
  callId: string
  campaignId: string
  product: string
  from: string
  ringExpiresAt: string
}

export interface AgentSnapshotDto {
  agent: AgentDto
  pendingOffers: OfferNotice[]
}

export interface ApiError {
  error: { code: string; message: string }
}
