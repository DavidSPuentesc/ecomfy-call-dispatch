-- An agent whose offer was CANCELLED because it won another call can be offered the same call again once it is free
-- (late offers). One row per offer round, so the uniqueness moves to the live offer: at most one PENDING per call+agent.
alter table call_offers drop constraint ux_call_offers_call_agent;
create unique index ux_call_offers_one_pending on call_offers (call_id, agent_id) where status = 'PENDING';
