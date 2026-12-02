# Dapr Pub/Sub Deep Dive

This repository contains demo applications in .NET to show many aspects of the [Dapr Pub/Sub API](https://docs.dapr.io/developing-applications/building-blocks/pubsub/pubsub-overview/).

## Topics

- Publishing JSON & bytes
- Switching message brokers
- Declarative subscriptions
- Programmatic subscriptions
- Streaming subscriptions
- Bulk publishing
- CloudEvents
- Routing
- Resiliency
- Deadlettering
- Outbox pattern

## Prerequisites

You can run the demos locally, or in the devcontainer that comes with the repo, which has all of this installed.

- [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0)
- [Dapr CLI](https://docs.dapr.io/getting-started/install-dapr-cli/) v1.19.1 or higher, with Dapr runtime 1.19.2.
- [Docker Desktop](https://www.docker.com/products/docker-desktop/)
- [VSCode](https://code.visualstudio.com/) with the [DemoTime](https://marketplace.visualstudio.com/items?itemName=eliostruyf.vscode-demo-time) and [REST Client](https://marketplace.visualstudio.com/items?itemName=humao.rest-client) extensions.

If you already initialized an older Dapr version (for example 1.16 from an earlier demo), remove it first:

```bash
dapr uninstall
```

Initialize Dapr with the runtime version these demos are tested with (Docker needs to be running):

```bash
dapr init --runtime-version 1.19.2
```

Check the versions. The output should show `Runtime version: 1.19.2`:

```bash
dapr --version
```

## How to run

1. Use the devcontainer that comes with the repo either locally (requires VSCode and Docker Desktop) or with GitHub CodeSpaces. It uses a .NET 10 image, includes the Dapr CLI and runs `dapr init --runtime-version 1.19.2` when the container is created.
2. Accept the installation of the recommended VSCode extensions: [DemoTime](https://marketplace.visualstudio.com/items?itemName=eliostruyf.vscode-demo-time) and [REST Client](https://marketplace.visualstudio.com/items?itemName=humao.rest-client).
3. Start the DemoTime presentation.

## Run a demo without DemoTime

Demo1-Declarative loads a local secret store from the git-ignored `Resources/secrets.json`. Create it from the example once (the devcontainer does this for you):

```bash
cp -n Demo1-Declarative/Resources/secrets.json.example Demo1-Declarative/Resources/secrets.json
```

Every demo folder has a `dapr.yaml` run file. Start a demo from its folder, send the request from the `.http` file with the REST Client (or `curl`) and look for the line in the receiver output:

```bash
cd Demo1-Declarative
dapr run -f .
```

```bash
curl -X POST http://localhost:5231/send -H "Content-Type: application/json" \
  -d '{"id": "11111111-1111-1111-1111-111111111111", "timeStamp": "2026-12-01T10:00:00Z"}'
```

| Demo | Request | The receiver logs |
|---|---|---|
| Demo1-Declarative | `POST http://localhost:5231/send` | `Received message <id>.` |
| Demo2-Programmatic | `POST http://localhost:5233/send` | `Received message <id> via programmatic subscription.` |
| Demo3-Streaming | `POST http://localhost:5235/send` | `Received {"id":"<id>",...} via streaming subscription.` |
| Demo4-Bulk | `POST http://localhost:5237/send` with a JSON array of messages | `Received message <id>.` (receiver1) and `Received <n> messages.` (receiver2) |
| Demo5-CloudEvents | `POST http://localhost:5233/send` | `Received CloudEvent of type: com.dapr.event.sent from source: sender.` |
| Demo6-Routing | `POST http://localhost:5233/send` with `"type": "dapr.demo.type1"` | `Type1 - Received message <id>: dapr.demo.type1.` |
| Demo7-Resiliency | `POST http://localhost:5233/send` | `Received message <id>.` |
| Demo8-Outbox | `POST http://localhost:5231/save` (needs PostgreSQL, see below) | `Received message <id>.` |

Demo8-Outbox stores state in PostgreSQL. Start it before `dapr run -f .`:

```bash
docker run --rm --name postgresql -e POSTGRES_PASSWORD=postgres123 -p 5432:5432 postgres:17.6
```

## Inspect the apps with the Dapr Dev Dashboard

The [Dapr Dev Dashboard](https://github.com/diagridio/dev-dashboard) is a local dev tool that shows the Dapr apps running on your machine. Look at the `sender` and `receiver` apps of the demo you run, and the topic subscriptions the receivers register, such as `incoming-messages` in Demo1-Declarative.

Install it on macOS or Linux:

```sh
curl -sSL https://raw.githubusercontent.com/diagridio/dev-dashboard/main/scripts/install.sh | sh
```

Or on Windows (PowerShell):

```powershell
iwr -useb https://raw.githubusercontent.com/diagridio/dev-dashboard/main/scripts/install.ps1 | iex
```

Start it while the demo is running:

```sh
diagrid-dev-dashboard
```

It opens your browser at `http://localhost:9090`.

<picture>
  <source media="(prefers-color-scheme: dark)" srcset="https://raw.githubusercontent.com/diagridio/dev-dashboard/main/docs/images/subscriptions-dark.png">
  <img alt="Dapr Dev Dashboard: subscriptions" src="https://raw.githubusercontent.com/diagridio/dev-dashboard/main/docs/images/subscriptions-light.png">
</picture>

<picture>
  <source media="(prefers-color-scheme: dark)" srcset="https://raw.githubusercontent.com/diagridio/dev-dashboard/main/docs/images/publish-message-dark.png">
  <img alt="Dapr Dev Dashboard: publish message" src="https://raw.githubusercontent.com/diagridio/dev-dashboard/main/docs/images/publish-message-light.png">
</picture>


## Tests

```bash
dotnet test --solution dapr-pub-sub-deep-dive.sln
```

The unit tests in `tests/PubSubDeepDive.Tests` host the receivers and senders in memory and check the message handlers. The `ci/smoke-demo.sh <DemoFolder>` script runs one demo for real with `dapr run -f` and checks that the message arrives. GitHub Actions runs both for every pull request.

## Other Resources

- Join the [Dapr Discord](https://bit.ly/dapr-discord)
- Learn Dapr in an online sandbox environment with [Dapr University](https://www.diagrid.io/dapr-university)
- Check [Diagrid.io](https://www.diagrid.io/) for
  - Enterprise Dapr Support
  - Managed Dapr APIs via Diagrid
