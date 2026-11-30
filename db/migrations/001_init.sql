-- 001_init.sql — initial schema. Frozen contract (orchestrator only).
-- All business timestamps are written by the application from IClock, never from now().

create table campaigns (
  id   text primary key,
  name text not null
);

create table agents (
  id              text primary key,
  name            text not null,
  status          text not null default 'OFFLINE'
                    check (status in ('OFFLINE', 'AVAILABLE', 'BUSY')),
  current_call_id uuid null,
  last_seen_at    timestamptz null,
  profile         jsonb not null default '{}'::jsonb,
  created_at      timestamptz not null,
  -- an agent holding a call must be BUSY (manual BUSY without a call is allowed)
  constraint ck_agent_call_implies_busy check (current_call_id is null or status = 'BUSY')
);

-- a call is held by at most one agent
create unique index ux_agents_current_call on agents (current_call_id) where current_call_id is not null;

create table agent_campaigns (
  agent_id    text not null references agents (id) on delete cascade,
  campaign_id text not null references campaigns (id),
  primary key (agent_id, campaign_id)
);
create index ix_agent_campaigns_campaign on agent_campaigns (campaign_id);

create table agent_products (
  agent_id text not null references agents (id) on delete cascade,
  product  text not null,
  primary key (agent_id, product)
);
create index ix_agent_products_product on agent_products (product);

create table calls (
  id                  uuid primary key,
  provider            text not null,
  provider_call_id    text not null,
  from_number         text not null,
  campaign_id         text not null references campaigns (id),
  product             text not null,
  status              text not null
                        check (status in ('RECEIVED', 'RINGING', 'ASSIGNED', 'COMPLETED',
                                          'UNANSWERED', 'NO_AGENT_AVAILABLE', 'ABANDONED', 'FAILED')),
  assigned_agent_id   text null references agents (id),
  provider_connect_ms integer null,           -- simulated provider connect time
  ring_expires_at     timestamptz null,
  received_at         timestamptz not null,
  ringing_at          timestamptz null,
  assigned_at         timestamptz null,
  ended_at            timestamptz null,
  end_reason          text null,
  -- idempotency of provider webhooks
  constraint ux_calls_provider_event unique (provider, provider_call_id),
  constraint ck_assigned_has_agent check (status <> 'ASSIGNED' or assigned_agent_id is not null),
  constraint ck_ringing_has_no_agent check (status <> 'RINGING' or assigned_agent_id is null)
);

-- agents is created before calls, so the reference is added here
alter table agents add constraint fk_agents_current_call foreign key (current_call_id) references calls (id);

-- invariant: an agent has at most one active call, even if application code is wrong
create unique index ux_calls_one_active_per_agent on calls (assigned_agent_id) where status = 'ASSIGNED';
create index ix_calls_ringing_expiry on calls (ring_expires_at) where status = 'RINGING';
create index ix_calls_received_at on calls (received_at desc);

create table call_offers (
  id           bigint generated always as identity primary key,
  call_id      uuid not null references calls (id),
  agent_id     text not null references agents (id),
  status       text not null default 'PENDING'
                 check (status in ('PENDING', 'ACCEPTED', 'REJECTED', 'EXPIRED', 'CANCELLED')),
  offered_at   timestamptz not null,
  responded_at timestamptz null,
  constraint ux_call_offers_call_agent unique (call_id, agent_id)
);
-- defense in depth: at most one accepted offer per call
create unique index ux_call_offers_one_accepted on call_offers (call_id) where status = 'ACCEPTED';
create index ix_call_offers_agent_pending on call_offers (agent_id) where status = 'PENDING';
create index ix_call_offers_call_pending on call_offers (call_id) where status = 'PENDING';

create table call_events (
  id       bigint generated always as identity primary key,
  call_id  uuid not null references calls (id),
  agent_id text null references agents (id),
  type     text not null,
  payload  jsonb not null default '{}'::jsonb,
  at       timestamptz not null
);
create index ix_call_events_call on call_events (call_id, id);
create index ix_call_events_type_at on call_events (type, at);
