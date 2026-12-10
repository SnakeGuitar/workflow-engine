# Deployment with Docker and Cloudflare

[Español](../es/deployment.md) · [Documentation](README.md)

A 64-bit Linux host runs the application, the simulator and PostgreSQL with Docker. Cloudflare Tunnel publishes only the application, over HTTPS. The host opens no web ports: `cloudflared` connects out to Cloudflare, and visitors reach the application through that connection.

```
Visitor ──HTTPS──▶ Cloudflare ◀──tunnel── cloudflared ──▶ app:8080 ──▶ postgres
                                                            └──────▶ simulator
```

Two hosts are described: an Azure virtual machine, which serves the reference deployment at https://workflowengine.dev, and a Raspberry Pi 5. From step 2 on, both follow the same steps.

## Requirements

- A 64-bit Linux host (x64 or arm64) with at least 4 GB of memory: an [Azure virtual machine](#1a-azure-virtual-machine) or a [Raspberry Pi 5](#1b-raspberry-pi-5).
- A domain in a Cloudflare account. A domain bought through Cloudflare Registrar is active at once; a domain from another registrar must first point its nameservers to Cloudflare.

## 1a. Azure virtual machine

An Azure for Students subscription gives credit without a credit card. Its **Allowed resource deployment regions** policy (**Policy > Assignments**) limits the regions where resources can be created. In the reference deployment, North Central US was allowed and offered B-series sizes; Central US was not allowed, and East US offered no B-series sizes.

In **Create a virtual machine**, use these values and keep the rest:

| Tab | Field | Value |
|---|---|---|
| Basics | Resource group | New, for example `workflow-rg` |
| Basics | Region | An allowed region, for example (US) North Central US |
| Basics | Availability options | No infrastructure redundancy required |
| Basics | Image | Ubuntu Server 24.04 LTS - x64 Gen2 |
| Basics | Size | Standard_B2als_v2 (2 vCPU, 4 GB) |
| Basics | Authentication | SSH public key, generate a new RSA key pair |
| Basics | Inbound ports | SSH (22) only |
| Disks | OS disk type | Standard SSD |
| Management | Auto-shutdown | Off |

Do not open ports 80 or 443: web traffic arrives through the tunnel. When Azure offers **Download private key and create resource**, download the key; it is offered only once.

Connect from Windows PowerShell. The first time, move the key and let only your user read it:

```powershell
mkdir $HOME\.ssh -Force | Out-Null
Move-Item $HOME\Downloads\<key-name>.pem $HOME\.ssh\<key-name>.pem
icacls $HOME\.ssh\<key-name>.pem /inheritance:r /grant:r "$($env:USERNAME):(R)"
ssh -i $HOME\.ssh\<key-name>.pem <user>@<public-ip>
```

Building the images on a 4 GB machine is safer with swap:

```sh
sudo fallocate -l 2G /swapfile && sudo chmod 600 /swapfile
sudo mkswap /swapfile && sudo swapon /swapfile
echo '/swapfile none swap sw 0 0' | sudo tee -a /etc/fstab
```

The portal's **Run command > RunShellScript** runs a script as root without SSH. It is useful for installing Docker and cloning the repository, but never paste secrets into it.

**Stop** the virtual machine in the portal to stop compute charges while keeping its disk and data; **Start** brings it back unchanged. Deleting the resource group deletes everything.

## 1b. Raspberry Pi 5

Use Raspberry Pi OS **64-bit**: `uname -m` must print `aarch64`. An SSD is recommended because the database writes often.

## 2. Install Docker

```sh
sudo apt update && sudo apt install -y git
curl -fsSL https://get.docker.com | sh
sudo usermod -aG docker $USER
```

Sign out and back in.

## 3. Configure

Clone the repository, enter its folder and run:

```sh
cp .env.example .env
chmod 600 .env
openssl rand -hex 24   # once for POSTGRES_PASSWORD and again for INTEGRATION_KEY
nano .env
```

Write the account usernames and passwords too:

- Usernames may contain only letters without accents, digits and `.` `_` `-` `@` `+`. Any other character stops the application with `Account creation failed: InvalidUserName`.
- Choose usernames that are hard to guess: five failed attempts lock an account for 5 minutes, and anyone on the internet could cause that with a known name.
- Passwords need 6 or more characters with an uppercase letter, a lowercase letter, a number and a symbol. Keep the single quotes.

`POSTGRES_PASSWORD` and the accounts only apply on the first start. An account whose username already exists keeps its password; to replace it, use a new username. In `nano` over SSH, paste with a right click or Ctrl+Shift+V.

## 4. Start

```sh
docker compose up -d --build
curl -I http://localhost:8080
```

The answer must be `200`. Otherwise, check `docker compose logs app`.

## 5. Publish with Cloudflare

1. In the Cloudflare dashboard, open **Networking > Tunnels > Create Tunnel** and name the tunnel.
2. Choose **Docker** and copy only the token, the long text that starts with `eyJ`, to `TUNNEL_TOKEN` in `.env`. Do not run the command shown.
3. Open the tunnel, go to **Routes > Add route > Published application** and fill in:

| Field | Value |
|---|---|
| Subdomain | Empty for the bare domain, or a name such as `workflows` |
| Domain | Your domain |
| Path | Empty |
| Service URL | `http://app:8080` |

Cloudflare creates the DNS record. The service is `app`, not `localhost`, because `cloudflared` runs in its own container.

4. Start the tunnel:

```sh
docker compose --profile tunnel up -d
docker compose ps
```

All four services must show **Up**, and the tunnel must show **Healthy** in Cloudflare.

5. Turn on **Always Use HTTPS** for the domain. A `.dev` domain already requires HTTPS.

The simulator has no sign-in, so **do not create a route for it**. Editors open it from the application menu.

## Send an event from another system

```sh
curl https://your-domain/api/events \
  -H "X-Integration-Key: YOUR_KEY" -H "Content-Type: application/json" \
  -d '{"id":"evt-1","type":"user.registered","data":{"userId":"42","email":"ana@example.com"}}'
```

Change `id` on every call: repeated events are ignored.

## Maintenance

| Task | Command |
|---|---|
| Update | `git pull && docker compose --profile tunnel up -d --build` |
| Apply `.env` changes | `docker compose --profile tunnel up -d` |
| Back up | `docker compose exec -T postgres pg_dump -U workflow_engine workflow_engine > backup.sql` |
| Stop | `docker compose --profile tunnel down` (keeps the data; `down -v` deletes it) |

- Containers start again by themselves when the host restarts. Sessions end and executions continue.
- The simulator keeps messages, failures and answers in memory, so a restart clears them.
- Webhooks cannot call private network addresses, except the simulator. Use `http://simulator:8080/http/<path>` to test them.

## Troubleshooting

Start with `docker compose ps` and `docker compose logs app --tail 50`.

| Symptom | Fix |
|---|---|
| Error 1033 on the domain; `cloudflared` restarts and logs `"cloudflared tunnel run" requires the ID or name of the tunnel` | `TUNNEL_TOKEN` is empty. Paste it and run `docker compose --profile tunnel up -d` |
| `app` restarts and logs `Account creation failed: InvalidUserName` | A username has a character that is not allowed (see step 3) |
| `app` restarts and logs `Account creation failed` with another code | A password does not meet the rules in step 3 |
| The log says `password authentication failed` | `POSTGRES_PASSWORD` changed after the first start. Restore the original |
| Error 502 on the domain | The Service URL must be `http://app:8080`, and `app` must be running |
| Azure rejects the virtual machine with `RequestDisallowedByAzure` | The region is not allowed by the subscription policy. Choose an allowed one |
| Azure shows a size as `NotAvailableForSubscription` | Try another allowed region or size |
| `ssh` reports `UNPROTECTED PRIVATE KEY FILE` | Run the `icacls` command from step 1a again |
| An account cannot sign in with the right password | Five failed attempts lock it for 5 minutes |
