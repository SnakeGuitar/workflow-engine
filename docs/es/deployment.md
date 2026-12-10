# Despliegue con Docker y Cloudflare

[English](../en/deployment.md) · [Documentación](README.md)

Un servidor Linux de 64 bits ejecuta la aplicación, el simulador y PostgreSQL con Docker. Cloudflare Tunnel publica solo la aplicación, con HTTPS. El servidor no abre puertos web: `cloudflared` se conecta hacia Cloudflare, y las visitas llegan a la aplicación por esa conexión.

```
Visitante ──HTTPS──▶ Cloudflare ◀──túnel── cloudflared ──▶ app:8080 ──▶ postgres
                                                             └──────▶ simulator
```

Se describen dos servidores: una máquina virtual de Azure, donde corre el despliegue de referencia en https://workflowengine.dev, y una Raspberry Pi 5. Desde el paso 2, ambos siguen los mismos pasos.

## Requisitos

- Un servidor Linux de 64 bits (x64 o arm64) con al menos 4 GB de memoria: una [máquina virtual de Azure](#1a-máquina-virtual-de-azure) o una [Raspberry Pi 5](#1b-raspberry-pi-5).
- Un dominio en una cuenta de Cloudflare. Un dominio comprado en Cloudflare Registrar queda activo de inmediato; uno de otro registrador primero debe apuntar sus nameservers a Cloudflare.

## 1a. Máquina virtual de Azure

Una suscripción Azure for Students da crédito sin tarjeta. Su directiva **Allowed resource deployment regions** (**Directiva > Tareas**) limita las regiones donde se pueden crear recursos. En el despliegue de referencia, North Central US estaba permitida y ofrecía tamaños de la serie B; Central US no estaba permitida, y East US no ofrecía tamaños de la serie B.

En **Crear una máquina virtual**, usa estos valores y deja lo demás como está:

| Pestaña | Campo | Valor |
|---|---|---|
| Datos básicos | Grupo de recursos | Nuevo, por ejemplo `workflow-rg` |
| Datos básicos | Región | Una permitida, por ejemplo (US) North Central US |
| Datos básicos | Opciones de disponibilidad | No se requiere redundancia de la infraestructura |
| Datos básicos | Imagen | Ubuntu Server 24.04 LTS - x64 Gen2 |
| Datos básicos | Tamaño | Standard_B2als_v2 (2 vCPU, 4 GB) |
| Datos básicos | Autenticación | Clave pública SSH, par de claves RSA nuevo |
| Datos básicos | Puertos de entrada | Solo SSH (22) |
| Discos | Tipo de disco del SO | SSD estándar |
| Administración | Apagado automático | Desactivado |

No abras los puertos 80 ni 443: el tráfico web entra por el túnel. Cuando Azure ofrezca **Descargar la clave privada y crear el recurso**, descárgala; solo se ofrece una vez.

Conéctate desde Windows PowerShell. La primera vez, mueve la clave y deja que solo tu usuario la lea:

```powershell
mkdir $HOME\.ssh -Force | Out-Null
Move-Item $HOME\Downloads\<key-name>.pem $HOME\.ssh\<key-name>.pem
icacls $HOME\.ssh\<key-name>.pem /inheritance:r /grant:r "$($env:USERNAME):(R)"
ssh -i $HOME\.ssh\<key-name>.pem <user>@<public-ip>
```

Compilar las imágenes en una máquina de 4 GB es más seguro con swap:

```sh
sudo fallocate -l 2G /swapfile && sudo chmod 600 /swapfile
sudo mkswap /swapfile && sudo swapon /swapfile
echo '/swapfile none swap sw 0 0' | sudo tee -a /etc/fstab
```

**Ejecutar comando > RunShellScript** del portal ejecuta un script como root sin SSH. Sirve para instalar Docker y clonar el repositorio, pero nunca pegues secretos ahí.

**Detén** la máquina virtual en el portal para dejar de pagar cómputo, conservando su disco y sus datos; **Iniciar** la devuelve igual. Eliminar el grupo de recursos borra todo.

## 1b. Raspberry Pi 5

Usa Raspberry Pi OS de **64 bits**: `uname -m` debe mostrar `aarch64`. Se recomienda un SSD, porque la base de datos escribe con frecuencia.

## 2. Instalar Docker

```sh
sudo apt update && sudo apt install -y git
curl -fsSL https://get.docker.com | sh
sudo usermod -aG docker $USER
```

Cierra la sesión y vuelve a entrar.

## 3. Configurar

Clona el repositorio, entra en su carpeta y ejecuta:

```sh
cp .env.example .env
chmod 600 .env
openssl rand -hex 24   # una vez para POSTGRES_PASSWORD y otra para INTEGRATION_KEY
nano .env
```

Escribe también los usuarios y las contraseñas de las cuentas:

- Los usuarios solo pueden tener letras sin acento, números y `.` `_` `-` `@` `+`. Cualquier otro carácter detiene la aplicación con `Account creation failed: InvalidUserName`.
- Usa usuarios difíciles de adivinar: cinco intentos fallidos bloquean una cuenta durante 5 minutos, y cualquiera en internet podría provocarlo con un nombre conocido.
- Las contraseñas necesitan 6 o más caracteres, con mayúscula, minúscula, número y símbolo. Conserva las comillas simples.

`POSTGRES_PASSWORD` y las cuentas solo se aplican en el primer arranque. Una cuenta cuyo usuario ya existe conserva su contraseña; para reemplazarla, usa un usuario nuevo. En `nano` por SSH, pega con clic derecho o Ctrl+Shift+V.

## 4. Iniciar

```sh
docker compose up -d --build
curl -I http://localhost:8080
```

La respuesta debe ser `200`. Si no, revisa `docker compose logs app`.

## 5. Publicar con Cloudflare

1. En el panel de Cloudflare, abre **Networking > Tunnels > Create Tunnel** y ponle nombre al túnel.
2. Elige **Docker** y copia solo el token, el texto largo que empieza con `eyJ`, en `TUNNEL_TOKEN` dentro de `.env`. No ejecutes el comando que aparece.
3. Abre el túnel, entra en **Routes > Add route > Published application** y completa:

| Campo | Valor |
|---|---|
| Subdomain | Vacío para el dominio raíz, o un nombre como `workflows` |
| Domain | Tu dominio |
| Path | Vacío |
| Service URL | `http://app:8080` |

Cloudflare crea el registro DNS. El servicio es `app` y no `localhost`, porque `cloudflared` corre en su propio contenedor.

4. Inicia el túnel:

```sh
docker compose --profile tunnel up -d
docker compose ps
```

Los cuatro servicios deben decir **Up**, y el túnel debe aparecer como **Healthy** en Cloudflare.

5. En el dominio, activa **Always Use HTTPS**. Un dominio `.dev` ya exige HTTPS.

El simulador no tiene inicio de sesión, así que **no crees una ruta para él**. Los Editores lo abren desde el menú de la aplicación.

## Enviar un evento desde otro sistema

```sh
curl https://your-domain/api/events \
  -H "X-Integration-Key: YOUR_KEY" -H "Content-Type: application/json" \
  -d '{"id":"evt-1","type":"user.registered","data":{"userId":"42","email":"ana@example.com"}}'
```

Cambia `id` en cada llamada: los eventos repetidos se ignoran.

## Mantenimiento

| Tarea | Comando |
|---|---|
| Actualizar | `git pull && docker compose --profile tunnel up -d --build` |
| Aplicar cambios del `.env` | `docker compose --profile tunnel up -d` |
| Respaldar | `docker compose exec -T postgres pg_dump -U workflow_engine workflow_engine > backup.sql` |
| Detener | `docker compose --profile tunnel down` (los datos se conservan; `down -v` los borra) |

- Los contenedores vuelven a iniciarse solos cuando el servidor se reinicia. Las sesiones se cierran y las ejecuciones continúan.
- El simulador guarda mensajes, fallos y respuestas en memoria, así que un reinicio los borra.
- Los webhooks no pueden llamar a direcciones de la red privada, excepto el simulador. Usa `http://simulator:8080/http/<path>` para probarlos.

## Solución de problemas

Empieza por `docker compose ps` y `docker compose logs app --tail 50`.

| Síntoma | Solución |
|---|---|
| Error 1033 en el dominio; `cloudflared` se reinicia y registra `"cloudflared tunnel run" requires the ID or name of the tunnel` | `TUNNEL_TOKEN` está vacío. Pégalo y ejecuta `docker compose --profile tunnel up -d` |
| `app` se reinicia y registra `Account creation failed: InvalidUserName` | Un usuario tiene un carácter no permitido (ver el paso 3) |
| `app` se reinicia y registra `Account creation failed` con otro código | Una contraseña no cumple las reglas del paso 3 |
| El registro dice `password authentication failed` | `POSTGRES_PASSWORD` cambió después del primer arranque. Vuelve a poner la original |
| Error 502 en el dominio | La Service URL debe ser `http://app:8080`, y `app` debe estar en marcha |
| Azure rechaza la máquina virtual con `RequestDisallowedByAzure` | La región no está permitida por la directiva de la suscripción. Elige una permitida |
| Azure muestra un tamaño como `NotAvailableForSubscription` | Prueba otra región permitida u otro tamaño |
| `ssh` muestra `UNPROTECTED PRIVATE KEY FILE` | Vuelve a ejecutar el comando `icacls` del paso 1a |
| Una cuenta no entra con la contraseña correcta | Cinco intentos fallidos la bloquean durante 5 minutos |
