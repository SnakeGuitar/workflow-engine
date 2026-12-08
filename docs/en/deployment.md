# Deployment on a Raspberry Pi 5 with Cloudflare

[Español](../es/deployment.md) · [Documentation](README.md)

The Raspberry Pi runs the application, the simulator and PostgreSQL with Docker. Cloudflare Tunnel publishes only the application, over HTTPS. No router ports need to be opened.

## Requirements

- Raspberry Pi 5 with **64-bit** Raspberry Pi OS (`uname -m` must print `aarch64`). An SSD is recommended because the database writes often.
- A domain managed in a Cloudflare account.

## 1. Install Docker

```sh
curl -fsSL https://get.docker.com | sh
sudo usermod -aG docker $USER
```

Sign out and back in.

## 2. Configure

Clone the repository, enter its folder and run:

```sh
cp .env.example .env
chmod 600 .env
openssl rand -hex 24   # once for POSTGRES_PASSWORD and again for INTEGRATION_KEY
nano .env
```

Write the account passwords too. Choose usernames that are hard to guess: five failed attempts lock an account for 5 minutes, and anyone on the internet could cause that with a known name. `POSTGRES_PASSWORD` and the accounts only apply on the first start.

## 3. Start

```sh
docker compose up -d --build
curl -I http://localhost:8080
```

The answer must be `200`. Otherwise, check `docker compose logs app`.

## 4. Publish with Cloudflare

1. In the Cloudflare Zero Trust dashboard, create a **Cloudflared** tunnel.
2. Copy its token (the long text that starts with `eyJ`) to `TUNNEL_TOKEN` in `.env`.
3. Add a public hostname to the tunnel, for example `workflows.your-domain.com`, with the service `http://app:8080`.
4. Start the tunnel:

```sh
docker compose --profile tunnel up -d
```

5. Turn on **Always Use HTTPS** for the domain.

The simulator has no sign-in, so **do not create a hostname for it**. Editors open it from the application menu.

## Send an event from another system

```sh
curl https://workflows.your-domain.com/api/events \
  -H "X-Integration-Key: YOUR_KEY" -H "Content-Type: application/json" \
  -d '{"id":"evt-1","type":"user.registered","data":{"userId":"42","email":"ana@example.com"}}'
```

## Maintenance

| Task | Command |
|---|---|
| Update | `git pull && docker compose --profile tunnel up -d --build` |
| Back up | `docker compose exec -T postgres pg_dump -U workflow_engine workflow_engine > backup.sql` |
| Stop | `docker compose --profile tunnel down` (keeps the data; `down -v` deletes it) |

- Containers start again by themselves when the Raspberry Pi restarts. Sessions end and executions continue.
- The simulator keeps messages, failures and answers in memory, so a restart clears them.
- Webhooks cannot call private network addresses, except the simulator. Use `http://simulator:8080/http/<path>` to test them.
