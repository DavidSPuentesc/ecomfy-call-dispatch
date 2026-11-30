# Diagramas

## Componentes

Monolito modular; las flechas son dependencias de código (apuntan hacia adentro) o llamadas en tiempo de ejecución.

```mermaid
flowchart LR
    subgraph Clientes
        SIM["Simulador de telefonía<br/>tools/Dispatch.Simulator"]
        BOTS["Bots de agentes<br/>(simulador, semilla fija)"]
        WEB["Dashboard y panel de agente<br/>web/ (Vite + React)"]
    end

    subgraph API["Dispatch.Api (ASP.NET Core)"]
        WH["POST /api/webhooks/telephony/{provider}"]
        REST["REST /api/agents, /api/calls, /api/metrics/snapshot"]
        SSE["SSE /api/stream/dashboard<br/>/api/stream/agents/{id}"]
        SWEEP["SweeperHostedService<br/>(cada 1 s)"]
    end

    subgraph APP["Dispatch.Application"]
        UC["Casos de uso<br/>ReceiveCall, AcceptOffer, RejectOffer,<br/>Hangup, CompleteCall, ExpireRinging, ReapStaleAgents..."]
        PORTS["Puertos<br/>IClock, ICallRepository, IAgentRepository,<br/>IEventPublisher, ITelephonyProvider"]
    end

    DOM["Dispatch.Domain<br/>estados y transiciones puras"]

    subgraph INFRA["Dispatch.Infrastructure"]
        PG["Postgres/<br/>Dapper + SQL explícito"]
        HUB["Realtime/SseHub<br/>Channel&lt;T&gt; de 256 por suscriptor"]
        TEL["Telephony/SimulatedProvider<br/>+ mapper del webhook"]
    end

    DB[("PostgreSQL 16<br/>única fuente de verdad")]

    SIM -->|call.incoming / hangup / completed| WH
    BOTS -->|accept, reject, heartbeat| REST
    WEB -->|POST| REST
    SSE -->|text/event-stream| BOTS
    SSE -->|text/event-stream| WEB

    WH --> UC
    REST --> UC
    SWEEP --> UC
    UC --> DOM
    UC --> PORTS
    PG -. implementa .-> PORTS
    HUB -. implementa .-> PORTS
    TEL -. implementa .-> PORTS
    PG --> DB
    HUB --> SSE
```

## Secuencia: tres agentes aceptan a la vez

```mermaid
sequenceDiagram
    participant P as Proveedor (simulado)
    participant API as API
    participant DB as PostgreSQL
    participant A1 as Agente 1
    participant A2 as Agente 2
    participant A3 as Agente 3

    P->>API: POST webhook call.incoming
    API->>DB: TX: INSERT calls ON CONFLICT DO NOTHING,<br/>candidatos FOR SHARE, ofertas PENDING, RINGING
    API-->>P: 201 { callId, RINGING }
    API-->>A1: SSE offer.created
    API-->>A2: SSE offer.created
    API-->>A3: SSE offer.created

    par aceptan a la vez
        A1->>API: POST /calls/{id}/accept
        A2->>API: POST /calls/{id}/accept
        A3->>API: POST /calls/{id}/accept
    end

    Note over API,DB: TX de A1: agente FOR NO KEY UPDATE -><br/>UPDATE calls ... WHERE status='RINGING' (1 fila) -><br/>ofertas por id FOR UPDATE -> ACCEPTED / CANCELLED -> agente BUSY -> COMMIT
    Note over API,DB: TX de A2 y A3 esperan el lock de la fila de calls;<br/>tras el commit el WHERE se reevalúa: 0 filas -> ROLLBACK

    API-->>A1: 200 { status: ASSIGNED }
    API-->>A2: 409 ALREADY_TAKEN
    API-->>A3: 409 ALREADY_TAKEN
    API-->>A2: SSE call.taken
    API-->>A3: SSE call.taken
```
