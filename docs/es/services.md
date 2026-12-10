# Servicios y archivos

[English](../en/services.md) · [Documentación](README.md)

Un Editor agrega conexiones y operaciones en **Services**. Solo su dueño puede usarlas, y solo él puede cambiar los flujos que las usan. Las claves se guardan cifradas.

| Servicio | Cómo usarlo |
|---|---|
| Shopify | En la tienda, crea un webhook de **creación de pedido** en formato JSON (Settings > Notifications > Webhooks) con la URL que muestra **Services**. Guarda en la conexión la clave de firma que muestra Shopify. En el nodo Event, elige la tienda en **Source**. |
| OpenAI | Conecta una clave de API y usa la operación `openai.summarize`. El resultado queda en `{nodes.<id>.response.text}`. |
| Otro servicio HTTP | Crea una conexión y una operación con el mismo **Service ID**. Cada cambio crea una versión; los flujos activos conservan la suya hasta volver a activarlos. |
| `local.document` | Crea un archivo Word, PowerPoint o Excel. |
| `local.analyze` | Resume un CSV por grupos. El texto queda en `{nodes.<id>.response.report}`. |
| `Check zone` | Dice qué zona contiene un punto (RF-103). Escribe una zona por línea: `name, latitude, longitude, radius in meters`. Los nodos siguientes leen `{nodes.<id>.response.zone}`, `inside`, `nearest`, `distanceMeters` y `mapUrl`. |
| `Create order` | Registra un pedido en el servicio de pedidos del simulador (RF-104). El número queda en `{nodes.<id>.response.orderId}`, junto con `status` y `etaMinutes`. |

## Probar los ejemplos de lugares y pedidos

La instalación activa *Incident alert* y *Purchase order*. En **Executions > Send test event**, envía uno de estos y abre el simulador:

```json
{ "latitude": 19.5411, "longitude": -96.9271, "kind": "security", "description": "Broken window" }
```

con el tipo de evento `incident.reported`. Usa `"kind": "event"` o un punto lejano, como la latitud `19.55`, para recorrer las otras ramas.

```json
{ "customer": "Ana", "items": "2 coffees", "address": "Av. Xalapa 100", "email": "ana@example.com" }
```

con el tipo de evento `purchase.requested`. La ejecución muestra el archivo del ticket y el simulador muestra el pedido y el correo.

Los archivos se descargan desde **Executions**. Shopify necesita que la aplicación tenga una dirección pública con HTTPS.

Si un servicio externo recibe una llamada pero su respuesta se pierde, la ejecución termina como Failed con `delivery_uncertain` y la llamada no se repite.

El volumen `app-keys` guarda las claves de cifrado. Sin él hay que volver a crear las conexiones.

## Pendiente

- Google Docs (parte de RF-100). `local.document` crea un archivo Word en su lugar.
- Paquetes de adaptadores y disparadores personalizados (parte de RF-101).
- Escribir y ejecutar scripts, y enviar archivos a otros servicios (parte de RF-102).
