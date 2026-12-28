# WorkforceIQ

**English** | [中文](README_ZH.md)

An insurance operations system that takes home, contents and car cover from first quote to closed claim, and shows every employee what they may do next.

![Home page of the executive approver, with policies in force, open claims and monthly charts](docs/images/home.png)

> The company, people, customers, policies, prices and payments are all invented. No real money moves and no real system is connected.

## The problem

In an insurance company, one claim passes through customer service, claims, managers and finance. It is easy to lose track of who has it, who is allowed to approve it, and why a decision was made.

WorkforceIQ keeps that in one place:

- Each open claim shows the next step, the person who has it and when it is due.
- Approval limits belong to people and are checked by the server, not only hidden in the page.
- The person who prepares a payment can never release it.
- Important actions are written to a history that the app never edits.

## What it does

| Area | Features |
|---|---|
| **Cover** | Customers, quotes with a price breakdown, underwriting with personal limits, policies, changes, renewals and cancellations |
| **Claims** | Registration, evidence, independent review, settlement or decline, customer review of a decline, closing |
| **Payments** | Prepare, release, record the result, reconcile. Failed and unknown payments have their own path |
| **People and work** | Suggested person for a task with reasons, days away with a stand-in, workload in hours, work concerns, overtime |
| **Costs** | Time records, supplier fees, cost per claim, monthly department budgets |
| **Accounts** | Simulated journals, a second person to check each batch, closed months, reconciliation with claim records |
| **Reports** | Charts, figures that open to the records behind them, CSV download |
| **Policy help** | Written rules on each claim, plus questions to the separate [policy assistant](https://github.com/Chase7070/workforceiq-policy-assistant) |

| | |
|---|---|
| ![A settlement waiting for a manager's decision](docs/images/decision.png) A manager decides a settlement | ![A list of people who can take the task, with reasons](docs/images/suggest.png) Who can take this task, and why |
| ![Report figures compared with the period before](docs/images/reports.png) Each figure says what it counts | ![Simulated journals waiting to be sent](docs/images/ledger.png) Simulated accounts |

## One claim from start to finish

```mermaid
flowchart TB
    A[Register: Customer Service] --> B[Check evidence: Claims Officer]
    B --> C[Propose an amount: Claims Officer]
    B -. concern .-> R[Independent review: Claims Manager]
    R -. cleared .-> B
    C --> D[Decide: person with enough authority]
    D --> E[Prepare payment: Finance Officer]
    E --> F[Release payment: Finance Manager]
    F --> G[Record result and reconcile: Finance]
    G --> H[Tell the customer and close: Claims Officer]
```

The full settlement decides who may approve it:

| Settlement | Lowest level that can approve |
|---|---|
| Up to NZ$5,000 | Claims Officer |
| Up to NZ$25,000 | Claims Manager |
| Up to NZ$100,000 | Head of Claims |
| More than NZ$100,000 | Executive Approver |

The person also needs a written personal limit that covers the amount. If the approved total is above NZ$20,000, the Head of Finance must release the payment.

## How it is built

```mermaid
flowchart LR
    U[Browser] --> W[Next.js website<br/>port 3100]
    W -->|/api| S[.NET service<br/>port 5100]
    S --> P[(PostgreSQL)]
    S -. optional .-> Q[Policy assistant<br/>port 8765]
    Q --> M[Qwen model<br/>on the same computer]
```

| Part | Technology |
|---|---|
| Website | Next.js 16, React 19, TypeScript, plain CSS |
| Service | .NET 10 minimal API, Entity Framework Core, ASP.NET Core Identity |
| Database | PostgreSQL 16 |
| Tests | xUnit on a real PostgreSQL database, Playwright in Chrome |

Some choices worth a look:

- **Tasks follow the claim.** They are created from the state of the claim, so nobody can close a task without doing the work. See [`Desk.cs`](backend/src/WorkforceIQ.Api/Desk.cs).
- **Money rules are plain code.** Amounts and authority never depend on the AI model. See [`Rules.cs`](backend/src/WorkforceIQ.Api/Rules.cs).
- **Two people can act at the same moment.** Row locks and unique request numbers stop double approvals and double payments.
- **Demo data is made by using the app.** The generator acts as each employee, day by day, through the same rules. See [`DemoHistory.cs`](backend/src/WorkforceIQ.Api/DemoHistory.cs).

## Run it

The start script is written for macOS, and has only been used on a Mac with Apple silicon.

**1. Install the tools.** You need PostgreSQL 16, the .NET 10 SDK and Node.js (version 23.11 was used). With [Homebrew](https://brew.sh), PostgreSQL is:

```bash
brew install postgresql@16
brew services start postgresql@16
export PATH="/opt/homebrew/opt/postgresql@16/bin:$PATH"
```

Get the others from [dotnet.microsoft.com](https://dotnet.microsoft.com/download/dotnet/10.0) and [nodejs.org](https://nodejs.org).

**2. Start WorkforceIQ** in the folder of this repository:

```bash
./scripts/start.sh
```

The first start downloads the packages, creates the database `workforceiq_demo` and fills it with two years of invented business. Open <http://localhost:3100> when the terminal says so. Press Control-C to stop.

**3. Sign in.** Pick a name on the sign-in page. The password for everyone is `harbour-kowhai-demo`.

| Person | Job | Good for |
|---|---|---|
| Mia Carter | Customer Service Officer | New customers, quotes and claims |
| Liam Walker | Claims Officer | Evidence and settlement proposals |
| Grace Wilson | Claims Manager | Decisions and giving work to others |
| Helen Moore | Head of Claims | The team page and larger claims |
| Priya Shah | Underwriter | Quotes that need a person to decide |
| Noah Bennett | Finance Officer | Preparing payments and journals |
| Ruby Evans | Finance Manager | Releasing payments and journals |
| David Clark | Executive Approver | Charts and the largest claims |

**4. Optional: policy questions.** Start the [policy assistant](https://github.com/Chase7070/workforceiq-policy-assistant) from its own folder. Everything else works without it.

### Docker

`compose.yaml` and the two Dockerfiles are written but have **never been built or run**. Use the steps above for now.

## Tests

The tests need their own empty database and Google Chrome. They erase `workforceiq_test` and never touch the demo data.

```bash
createdb workforceiq_test
(cd backend && dotnet test)
```

```bash
dropdb workforceiq_test && createdb workforceiq_test
(cd web && npm ci)
(cd e2e && npm ci && npx playwright test)
```

Run them one after the other, because both use the same database.

On 28 December 2026, all 152 service tests and all 22 browser tests passed. OpenAI Codex also tested the app in 13 rounds, one of which stopped before its report. The first round found 12 problems, four of them serious. One let a claim close while a payment was still unknown. The problems found were fixed, and most of the fixes were tested again. The [reports](reports) are in Chinese.

## Known limits

- Prices, underwriting rules and labour rates are invented. No insurance expert has checked them.
- Evidence is only marked as received. Files cannot be uploaded, and no messages are sent to customers.
- Premiums are not collected, and closed claims cannot be reopened.
- The policy assistant cannot see the claim, and its answers can be wrong.
- The Forecasts page is a placeholder. There is no machine learning yet.
- It has only run on one computer and has not been deployed. The demo password must not be used for anything real.

## Next

1. Build and test the Docker setup.
2. Add expiry reminders for approval limits, and a handover when someone changes job or leaves.
3. Try a first forecast on the demo data, for example how long a claim will take.

The [detailed guide](docs/GUIDE_ZH.md) (in Chinese) has walkthroughs for each job, 43 design decisions and the full list of what is missing.

## How AI was used

This is a personal project. I set the goals and scope and made the product decisions. Claude wrote most of the code and the automated tests under my direction. Codex tested the app separately and did not change the code.
