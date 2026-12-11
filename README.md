# Workflow Engine

An event-driven workflow platform with a visual node editor, DAG compilation, durable asynchronous execution, timers, retries and an HTTP-based third-party simulator. Editors can design workflows for services with an accessible interface through extensible operations (RF-101), and run offline tasks on the engine host that publish reusable artifacts (RF-102). Shopify, OpenAI and Google Docs in Drive form one reference flow (RF-100). Access uses fixed Editor and Reader roles.

The repository contains the specification, architecture, diagrams, committed scope and an executable delivery gate. Run `python3 harness/verify.py contract` for structural consistency or `python3 harness/verify.py release` for delivery status. The editor, compiler, execution engine, simulator and Docker Compose setup are implemented. RF-100, RF-101 and RF-102 are partly implemented (see [services](docs/en/services.md)). The independent acceptance project and the full experiment CLI are pending.

## Run

With Docker, copy `.env.example` to `.env`, fill in the empty values (`TUNNEL_TOKEN` can stay empty) and run:

```sh
docker compose up -d --build
```

Open http://localhost:8080 and sign in with the Editor account. The "Activation reminder" workflow is already active. For remote access on an Azure virtual machine or a Raspberry Pi 5, follow the [deployment guide](docs/en/deployment.md) ([español](docs/es/deployment.md)).

For development on Windows, with the .NET 10 SDK and Node.js 24, run `scripts/start-dev.ps1`, then `npm ci` and `npm run dev` in `src/web`, and open http://localhost:5173. It uses the local accounts `editor` / `Editor-2026!` and `reader` / `Reader-2026!`.

Tests: `dotnet test tests/Unit`, `dotnet test tests/Architecture` and `dotnet test tests/Integration`. Integration tests need PostgreSQL: the one from `start-dev.ps1`, or the server in `TEST_POSTGRES` (a connection string).

## Documentation

- [English documentation](docs/en/README.md)
- [Documentación en español](docs/es/README.md)
- [Agent instructions](AGENTS.md)
- [Assignment](project-idea.txt)
- [Committed acceptance criteria](harness/scope.json)

English is the language for the product UI, code, identifiers, comments, API contracts, configuration and file names. Documentation is maintained in English and Spanish; code examples use English in both. English requirements are authoritative. Stable requirement and acceptance IDs remain unchanged across languages.

Target stack: .NET/ASP.NET Core, PostgreSQL, React/TypeScript and React Flow. Deadline: 2026-12-10.
