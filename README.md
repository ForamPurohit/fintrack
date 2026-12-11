# FinTrack: Multi-Tenant Expense & Payment Reconciliation

![CI](https://github.com/ForamPurohit/fintrack/actions/workflows/ci.yml/badge.svg)
![.NET 8](https://img.shields.io/badge/.NET-8-512BD4)
![Angular 17](https://img.shields.io/badge/Angular-17-DD0031)
![PostgreSQL 16](https://img.shields.io/badge/PostgreSQL-16-336791)
![RabbitMQ](https://img.shields.io/badge/RabbitMQ-3.13-FF6600)

FinTrack helps small and mid-sized Canadian businesses track invoices, calculate provincial sales tax, and automatically reconcile incoming payments against open invoices. Each business (tenant) sees only its own data.

It is a portfolio project built to demonstrate event-driven microservices, multi-tenancy, and production-style security and observability on .NET 8, Angular, and PostgreSQL.

![FinTrack dashboard](docs/dashboard.png)

## Screenshots

| Invoice with live Canadian tax preview | Bank statement import |
|---|---|
| ![New invoice form showing HST calculated as the user types](docs/invoice-tax.png) | ![Import result: payments imported, withdrawals skipped](docs/statement-import.png) |
| **Payment review queue** | **Activity log** |
| ![A payment that could not be matched automatically, with a dropdown to match it by hand](docs/review-queue.png) | ![Audit trail of every change in the organization](docs/activity-log.png) |
| **Email notification (MailHog)** | **RabbitMQ queues** |
| ![Payment matched email sent by the Notifications service](docs/email.png) | ![RabbitMQ management view of the service queues and dead-letter queues](docs/rabbitmq-queues.png) |

## Architecture

```mermaid
flowchart LR
    Web[Angular SPA] -- OIDC + PKCE --> KC[Keycloak]
    Web -- JWT --> API[FinTrack.Api<br/>.NET 8 minimal APIs]
    API -- EF Core --> PG[(PostgreSQL)]
    API -- outbox rows --> PG
    API -. OutboxPublisher .-> MQ{{RabbitMQ<br/>fintrack.events}}
    MQ -- payment.recorded --> REC[FinTrack.Reconciliation<br/>matcher + overdue scanner]
    REC -- match + inbox + outbox<br/>one transaction --> PG
    MQ -- "payment.reconciled<br/>invoice.overdue" --> NOT[FinTrack.Notifications]
    NOT -- SMTP --> MAIL[MailHog / SMTP relay]
    MQ -. poison messages .-> DLQ[(DLQs)]
    API & REC & NOT -- secrets --> V[Vault]
    API & REC & NOT -- OTLP traces/metrics --> SZ[SigNoz]
    PG -- reporting views --> TB[Tableau]
```

### Request flow: recording a payment

1. An accountant records a payment in the UI. The API saves the payment **and** an outbox row in one transaction, then returns `202 Accepted`.
2. `OutboxPublisher` picks up unpublished rows (`FOR UPDATE SKIP LOCKED`, safe across replicas) and publishes them to RabbitMQ with publisher confirms.
3. The Reconciliation worker consumes `payment.recorded`, runs the matching rules, and commits the result, the inbox (processed message) row, and a `payment.reconciled` outbox event together.
4. If the match is ambiguous, the payment lands in the **Needs review** queue, where an admin resolves it manually.
5. The Notifications service consumes `payment.reconciled` and emails the tenant's billing contact.

## Features

- **Invoices with Canadian sales tax.** GST, PST, QST, RST and HST by province, with a live tax preview while typing.
- **Automatic payment reconciliation.** Payments are matched to invoices asynchronously; ambiguous ones go to a review queue.
- **Bank statement import.** Upload a CSV export from any bank. Deposits become payments and flow through the same reconciliation pipeline; withdrawals are skipped, bad rows are reported by line number, and re-importing the same file creates no duplicates (each line is fingerprinted with SHA-256).
- **Overdue reminders.** A scheduled job flags invoices past their due date and emits `invoice.overdue` events. It is safe to run on many replicas thanks to a PostgreSQL advisory lock.
- **Email notifications.** A dedicated microservice sends "payment matched", "needs review" and "invoice overdue" emails via SMTP (MailKit).
- **Activity log.** Admins can browse and filter an append-only record of every change in their organization.
- **CSV export.** Accountants can download invoices for their bookkeeping tools. Cells are escaped against spreadsheet formula injection.
- **Tableau reporting views** for aging, tax collected by province and reconciliation rate.

## Key design decisions

| Concern | Approach | Why |
|---|---|---|
| Reliable messaging | Transactional outbox + idempotent consumer (inbox table) | No lost or duplicated side effects, even if RabbitMQ or a service restarts mid-flight. |
| Multi-tenancy | `tenant_id` claim from Keycloak, scoped `TenantContext`, EF Core global query filters, cross-tenant write guard in `SaveChangesAsync` | Isolation enforced in one place instead of in every query. |
| Authorization | Realm roles (`fintrack-admin`, `fintrack-accountant`, `fintrack-viewer`) mapped to ASP.NET Core policies | Least privilege; approvals restricted to admins. |
| Secrets | Vault KV v2 loaded into configuration at startup | No connection strings in source or images. |
| Tax | `CanadianTaxCalculator` handles GST, PST, QST, RST and HST by province, rounding half-cents away from zero | Canadian-specific domain logic, fully unit tested. |
| Matching | Pure `PaymentMatcher` with no I/O | Business rules are testable without a database or broker. |
| Failure handling | Dead-letter queue for poison messages, EF retry on transient DB errors | Bad messages are quarantined instead of blocking the queue. |
| Observability | OpenTelemetry traces and metrics (ASP.NET Core, Npgsql, custom consumer spans) exported via OTLP | Works with SigNoz or any OTLP backend. |
| Privacy | Append-only audit trail of who changed what, with an admin-only activity page | Supports PIPEDA accountability principles. |
| Idempotent import | SHA-256 fingerprint per statement line (with an occurrence counter) and a filtered unique index | Re-uploading a statement is harmless, yet two genuine identical deposits are both kept. |
| Scheduled jobs | `PeriodicTimer` + `pg_try_advisory_xact_lock` + `OverdueNotifiedAt` marker | Exactly one reminder per invoice even with several worker replicas. |
| Consumer plumbing | Shared `RabbitConsumer` base class (queue + DLQ declaration, prefetch, tracing, ack/nack) | New consumers only implement business logic. |
| Notifications | Separate service, at-least-once delivery | Email outages never block reconciliation; a duplicate email is preferable to a lost reminder. |
| CSV export | Streams rows with `AsAsyncEnumerable`, escapes `= + - @` | Constant memory for large tenants, safe to open in Excel. |

## Tech stack

**Backend:** .NET 8, ASP.NET Core minimal APIs, EF Core 8 (Npgsql), RabbitMQ.Client, MailKit, VaultSharp, OpenTelemetry
**Frontend:** Angular 17 (standalone components, signals, new control flow), keycloak-js
**Infrastructure:** PostgreSQL 16, RabbitMQ 3.13, Keycloak 23, HashiCorp Vault, SigNoz, Tableau, Docker Compose, Jenkins, GitHub Actions
**Testing:** xUnit, FluentAssertions

## Running locally

Prerequisites: Docker Desktop (or Docker Engine with Compose v2).

```bash
docker compose up --build
```

| Service | URL | Credentials |
|---|---|---|
| Web app | http://localhost:4200 | see demo users below |
| API (Swagger) | http://localhost:5000/swagger | Bearer token from Keycloak |
| Keycloak admin | http://localhost:8080 | admin / admin |
| RabbitMQ admin | http://localhost:15672 | fintrack / fintrack |
| MailHog (outgoing email) | http://localhost:8025 | none |
| Vault | http://localhost:8200 | token `dev-root-token` |

**Demo users** (password `Passw0rd!` for all):

| User | Tenant | Role |
|---|---|---|
| alice | Maple Dental Group (ON) | Admin |
| bob | Maple Dental Group (ON) | Accountant |
| carol | Coastal Builders Ltd. (BC) | Admin |

Sign in as alice and carol in separate browser profiles to see tenant isolation in action.

### Try the reconciliation flow

1. As **alice**, create invoice `INV-1001` for a $500.00 subtotal in ON. The total is $565.00 (13% HST).
2. Record a payment of `565.00` with reference `EFT INV-1001`. Within a few seconds it shows as **Matched** and the invoice as **Paid**.
3. Create two invoices with the same total, then record a payment for that amount with no reference. It goes to **Needs review**, where you can match it by hand.
4. Create invoice `INV-1002` for $1,000.00 in ON (total $1,130.00), then on the Payments page import `samples/bank-statement-oct-2026.csv`. You will see 4 payments imported and 2 withdrawals skipped, and INV-1001/INV-1002 matched. Import the same file again: 0 imported, 4 already imported.
5. Open MailHog at http://localhost:8025 to read the "payment matched" and "needs review" emails.
6. Create an invoice with a due date in the past. Within five minutes (the demo scan interval) an overdue reminder arrives in MailHog.
7. As alice, open **Activity** to see every action, including system actions by the reconciliation service.

> Upgrading from an earlier version of this repo? The schema changed, so reset local data once with `docker compose down -v`.

### Observability with SigNoz

SigNoz runs as its own stack. Start it from the [SigNoz repository](https://github.com/SigNoz/signoz) (`deploy/docker`), which exposes OTLP on port 4317. FinTrack services export to `host.docker.internal:4317` by default; override with `OTEL_EXPORTER_OTLP_ENDPOINT`.

### Tableau reporting

After the API has started once (it creates the schema), create the reporting views and a read-only user:

```bash
docker compose exec postgres psql -U fintrack -d fintrack -f /reporting/tableau_views.sql
```

Then connect Tableau to PostgreSQL at `localhost:5432` as `tableau_reader` and use `rpt_invoice_aging`, `rpt_tax_collected_by_province`, and `rpt_reconciliation_rate`.

### Running without Docker

```bash
docker compose up postgres rabbitmq keycloak     # infrastructure only
cd backend && dotnet run --project src/FinTrack.Api
cd backend && dotnet run --project src/FinTrack.Reconciliation
cd frontend && npm install && npm start
```

Without `VAULT_ADDR`, services use `appsettings.json`. Set `RabbitMq__Uri=amqp://fintrack:fintrack@localhost:5672` to match the compose credentials.

## Testing

The project has three test suites, all run by CI on every push.

| Suite | What it covers | Needs |
|---|---|---|
| `backend/tests/FinTrack.Tests` | Pure logic: tax for all 13 provinces and territories, payment matching rules, CSV statement parsing, email templates, CSV export escaping, request validation, DTO mapping | nothing |
| `backend/tests/FinTrack.IntegrationTests` | The real API booted in memory against PostgreSQL in Docker: every endpoint, role and tenant-isolation rule, bank import and de-duplication, audit log, dashboard, CSV export; the reconciliation consumer, overdue scanner (including four replicas racing), notification service, outbox publisher, and a full RabbitMQ round trip including dead-lettering | Docker |
| `frontend` (Jest) | Services (Keycloak auth, HTTP interceptor, API client, error messages) and every page: dashboard, invoices (tax preview debounce, approve, CSV download), payments (import, review queue, polling), activity log, navigation by role | nothing |

```bash
cd backend && dotnet test tests/FinTrack.Tests              # unit, about a second
cd backend && dotnet test tests/FinTrack.IntegrationTests   # starts PostgreSQL + RabbitMQ containers via Testcontainers
cd frontend && npm test                                      # Jest; add -- --coverage for a report
```

Integration tests use [Testcontainers](https://dotnet.testcontainers.org/), so Docker must be running; no other setup is needed. Authentication is swapped for a header-based test scheme, so tests can act as any user, role or tenant without Keycloak. Each test works in its own randomly generated tenant, so tests sharing a database never see each other's data.

Writing the tests surfaced two real bugs that are now fixed: the outbox publisher and overdue scanner opened their own transactions while EF Core's retrying execution strategy was enabled, which EF Core rejects at runtime. Both now run their unit of work inside the execution strategy.

## Project structure

```
backend/
  src/
    FinTrack.Contracts/        integration events and routing keys
    FinTrack.Infrastructure/   domain, EF Core, tenancy, tax, matching, messaging, Vault
    FinTrack.Api/              HTTP endpoints, auth, tenant middleware, OpenTelemetry
    FinTrack.Reconciliation/   payment matching consumer and overdue invoice scanner
    FinTrack.Notifications/    email notifications (MailKit)
  tests/FinTrack.Tests/             unit tests (no dependencies)
  tests/FinTrack.IntegrationTests/  API, worker and messaging tests (Testcontainers)
frontend/                      Angular 17 SPA
samples/                       example bank statement CSV
keycloak/                      realm import (roles, client, mappers, demo users)
vault/                         dev secret seeding
reporting/                     Tableau views
Jenkinsfile, .github/          CI/CD
```

## Roadmap

- Replace `EnsureCreated` with EF Core migrations and add PostgreSQL row-level security as a second isolation layer.
- Split the reconciliation service onto its own database, communicating only through events.
- OFX/QFX statement import and smarter Interac e-Transfer reference parsing.
- Per-user notification preferences and a daily digest instead of one email per event.
- Load provincial tax rates from a dated table so historical invoices keep the rates in force when issued.
- Kubernetes manifests / Helm chart and deployment to Azure Container Apps.

## Disclaimer

Tax rates in this project are illustrative and current to the author's knowledge. Verify them against the Canada Revenue Agency and provincial sources before relying on them.