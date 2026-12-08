# Despliegue en Raspberry Pi 5 con Cloudflare

[English](../en/deployment.md) · [Documentación](README.md)

La Raspberry ejecuta la aplicación, el simulador y PostgreSQL con Docker. Cloudflare Tunnel publica solo la aplicación, con HTTPS. No hace falta abrir puertos en el router.

## Requisitos

- Raspberry Pi 5 con Raspberry Pi OS de **64 bits** (`uname -m` debe mostrar `aarch64`). Se recomienda un SSD, porque la base de datos escribe con frecuencia.
- Un dominio administrado en una cuenta de Cloudflare.

## 1. Instalar Docker

```sh
curl -fsSL https://get.docker.com | sh
sudo usermod -aG docker $USER
```

Cierra la sesión y vuelve a entrar.

## 2. Configurar

Clona el repositorio, entra en su carpeta y ejecuta:

```sh
cp .env.example .env
chmod 600 .env
openssl rand -hex 24   # una vez para POSTGRES_PASSWORD y otra para INTEGRATION_KEY
nano .env
```

Escribe también las contraseñas de las cuentas. Usa nombres de usuario difíciles de adivinar: cinco intentos fallidos bloquean una cuenta durante 5 minutos, y cualquiera en internet podría provocarlo con un nombre conocido. `POSTGRES_PASSWORD` y las cuentas solo se aplican en el primer arranque.

## 3. Iniciar

```sh
docker compose up -d --build
curl -I http://localhost:8080
```

La respuesta debe ser `200`. Si no, revisa `docker compose logs app`.

## 4. Publicar con Cloudflare

1. En el panel de Cloudflare Zero Trust, crea un túnel de tipo **Cloudflared**.
2. Copia su token (el texto largo que empieza con `eyJ`) en `TUNNEL_TOKEN` dentro de `.env`.
3. Agrega al túnel un nombre de host público, por ejemplo `workflows.tu-dominio.com`, con el servicio `http://app:8080`.
4. Inicia el túnel:

```sh
docker compose --profile tunnel up -d
```

5. En el dominio, activa **Always Use HTTPS**.

El simulador no tiene inicio de sesión, así que **no crees un nombre de host para él**. Los Editores lo abren desde el menú de la aplicación.

## Enviar un evento desde otro sistema

```sh
curl https://workflows.tu-dominio.com/api/events \
  -H "X-Integration-Key: TU_CLAVE" -H "Content-Type: application/json" \
  -d '{"id":"evt-1","type":"user.registered","data":{"userId":"42","email":"ana@example.com"}}'
```

## Mantenimiento

| Tarea | Comando |
|---|---|
| Actualizar | `git pull && docker compose --profile tunnel up -d --build` |
| Respaldar | `docker compose exec -T postgres pg_dump -U workflow_engine workflow_engine > respaldo.sql` |
| Detener | `docker compose --profile tunnel down` (los datos se conservan; `down -v` los borra) |

- Los contenedores vuelven a iniciarse solos cuando la Raspberry se reinicia. Las sesiones se cierran y las ejecuciones continúan.
- El simulador guarda mensajes, fallos y respuestas en memoria, así que un reinicio los borra.
- Los webhooks no pueden llamar a direcciones de la red privada, excepto el simulador. Usa `http://simulator:8080/http/<ruta>` para probarlos.
