[![CI](https://github.com/Akselfab2003/azure-fraud-detection-pipeline/actions/workflows/ci.yml/badge.svg)](https://github.com/Akselfab2003/azure-fraud-detection-pipeline/actions/workflows/ci.yml)

# Azure Fraud Detection Pipeline

Event-driven card-fraud detection on Azure (.NET 11, Aspire, Service Bus). A simulator publishes labelled synthetic transactions to a queue, a scoring worker scores them with rules and stores cases for analysts. Synthetic data only.

Status: local pipeline (steps 0.1 to 0.5 of the build spec) works end to end. The Azure infrastructure is defined in Bicep and deploys with `azd`; GitHub Actions deploys it and then runs the smoke test.

## Run it locally

You need the .NET SDK (see `global.json`) and Docker running.

```bash
dotnet run --project src/Fraud.AppHost
```

This starts everything and opens the Aspire dashboard: the Service Bus emulator, Postgres (pgvector), Redis, and the Api, Scoring and Simulator projects. In Development the database migrations run on startup.

## How a transaction flows

```
Simulator ──► Service Bus queue ──► Scoring ──► Postgres (transactions, cases)
    │                                  │
    └─► ground_truth (label)           └─► Redis (per-customer state)
```

1. The Simulator writes the fraud label to `ground_truth`, then publishes a `TransactionCreated` message. The label never travels on the message.
2. Scoring loads the customer's state from Redis, runs the rules, stores the transaction with its score, and opens a case if the score reaches the threshold.
3. Scoring then updates the customer state and completes the message. A duplicate delivery is detected through the unique transaction id and skipped.

## Azure infrastructure

Defined in `infra/`.
![infra diagram](docs/infra.png)

All three services run as one user-assigned managed identity:

| Target             | Access                                            |
| ------------------ | ------------------------------------------------- |
| Service Bus        | Data Sender and Data Receiver on the namespace    |
| PostgreSQL         | Entra administrator; password sign-in is disabled |
| Container Registry | AcrPull                                           |

- **Redis is a container app,** not a managed service: it is the cheapest option, and it only holds scoring state that can be lost. It has no password and is reachable only inside the environment.
- **The API** has the connection settings but does not use them yet.
- **Application Insights** is created, but the services do not export to it yet.

To deploy, and to remove everything again:

```bash
azd up
azd env set POSTGRES_LOCATION <region>   # only if the main region has no Postgres capacity, then azd up again
azd down
```

## Rules

Each rule is a class behind `IRule` and returns points plus a reason code. The risk score is the sum of the points; a score at or above `ReviewThreshold` opens a case (Review), and at or above `BlockThreshold` it is a Block, which also opens a case. Both thresholds are inclusive.

| Rule                   | Reason code          | Fires when                                                                                                                                                                                                                             |
| ---------------------- | -------------------- | -------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------- |
| `VelocityRule`         | `VELOCITY_HIGH`      | More than `VelocityMaxCount` transactions (including this one) within `VelocityWindow`                                                                                                                                                 |
| `AmountBaselineRule`   | `AMOUNT_SPIKE`       | Amount is above `AmountMultiplier` times the customer's average, once they have at least `MinHistory` transactions                                                                                                                     |
| `ImpossibleTravelRule` | `IMPOSSIBLE_TRAVEL`  | Different country than the last transaction, within `ImpossibleTravelWindow`                                                                                                                                                           |
| `NewMerchantBurstRule` | `NEW_MERCHANT_BURST` | At least `NewMerchantBurstThreshold` merchants the customer never used before, within `NewMerchantBurstWindowSeconds` (the current transaction counts). Needs `MinHistory` transactions first; reads stored transactions from Postgres |

All thresholds, windows and points live in the `Scoring` section of `src/Fraud.Scoring/appsettings.json` (`ScoringOptions`).

Customer state in Redis (recent transaction times, last country and time, rolling average, count) expires 24 hours after the customer's last transaction.

## Database schema

Postgres (pgvector image), managed by EF Core in `Fraud.Data`. Migrations are applied automatically on startup in Development, or when `Database__MigrateOnStartup=true` (as in the Azure deploy). Names are snake_case, enums are stored as strings, timestamps are `timestamptz`.

| Table          | Written by                               | Holds                                                                                                                                                                                                                                                                         |
| -------------- | ---------------------------------------- | ----------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------- |
| `transactions` | Scoring                                  | Every scored transaction with its risk score and decision. Primary key is the transaction id, so redelivered messages can't create duplicates. Indexed on `(customer_id, occurred_at)`.                                                                                       |
| `cases`        | Scoring (create), Api (status and label) | One case per Review/Block transaction (unique FK to `transactions`): risk score, reason codes (jsonb), rule set and model versions, status, analyst label, created time. Indexed on `status` and `(status, created_at)`. `xmin` is used as the concurrency token.             |
| `case_events`  | Scoring, Api, explainer                  | Append-only audit trail per case (opened, explained, status changed, labelled).                                                                                                                                                                                               |
| `ground_truth` | Simulator only                           | The true `is_fraud` label, the fraud pattern and when it was written (`created_at`, indexed) per transaction. Deliberately separate from `transactions` and `cases`, with no foreign key, so the scorer can never see the label. It exists only to measure recall afterwards. |

## Smoke test

`tests/smoke` sends about two dozen labelled transactions into a **deployed** pipeline and checks the verdicts, the duplicate, the dead-letter queue and the reasons. It runs after every deploy (also via *Run workflow* on Deploy), writes `tests/smoke/out/results.json` and publishes it with a small page to GitHub Pages. Pages must be enabled once, with source "GitHub Actions".

| Exit code | Meaning |
| --- | --- |
| 0 | All assertions passed |
| 1 | One or more assertions failed |
| 2 | Preflight or sending failed: an endpoint or credential could not be reached |
| 3 | Timed out waiting for results |

To run it from your machine (PowerShell), grant yourself access once and open the Postgres firewall for your IP:

```powershell
azd env set SMOKE_TEST_PRINCIPAL_ID (az ad signed-in-user show --query id -o tsv)
azd env set SMOKE_TEST_PRINCIPAL_TYPE User
azd provision
az postgres flexible-server firewall-rule create -g (azd env get-value AZURE_RESOURCE_GROUP) --server-name (azd env get-value POSTGRES_FQDN).Split('.')[0] --name my-ip --start-ip-address <your ip> --end-ip-address <your ip>
$env:SMOKE_SERVICEBUS = azd env get-value SERVICEBUS_NAMESPACE
$env:SMOKE_DB = "Host=$(azd env get-value POSTGRES_FQDN);Database=$(azd env get-value POSTGRES_DATABASE);Username=fraud-smoke-test;SSL Mode=Require"
dotnet run --project tests/smoke
```

Optional variables: `SMOKE_QUEUE`, `SMOKE_ENVIRONMENT`, `SMOKE_POLL_SECONDS` (2), `SMOKE_TIMEOUT_SECONDS` (60), `SMOKE_OUTPUT`.

Each run leaves its rows in the database and its one malformed message on the dead-letter queue, tagged with the application property `smokeRunId`.

## Tests

Integration tests use Testcontainers (Postgres and Redis), so Docker must be running.

```bash
dotnet test                                          # everything
dotnet test --project tests/Fraud.Scoring.Tests      # rules, scorer, Redis store, handler
dotnet test --project tests/Fraud.Data.Tests         # schema and repositories
dotnet test --project tests/Fraud.Simulator.Tests    # traffic generation and fraud patterns
```

The build treats warnings as errors.

## License

MIT, see [LICENSE](LICENSE).
