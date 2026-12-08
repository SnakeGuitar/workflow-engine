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

Los archivos se descargan desde **Executions**. Shopify necesita que la aplicación tenga una dirección pública con HTTPS.

Si un servicio externo recibe una llamada pero su respuesta se pierde, la ejecución termina como Failed con `delivery_uncertain` y la llamada no se repite.

El volumen `app-keys` guarda las claves de cifrado. Sin él hay que volver a crear las conexiones.

## Pendiente

- Google Docs (parte de RF-100). `local.document` crea un archivo Word en su lugar.
- Paquetes de adaptadores y disparadores personalizados (parte de RF-101).
- Escribir y ejecutar scripts, y enviar archivos a otros servicios (parte de RF-102).
