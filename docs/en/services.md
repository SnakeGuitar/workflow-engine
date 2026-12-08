# Services and files

[Español](../es/services.md) · [Documentation](README.md)

An Editor adds connections and operations in **Services**. Only their owner can use them, and only the owner can change the workflows that use them. Keys are stored encrypted.

| Service | How to use it |
|---|---|
| Shopify | In the store, create an **order creation** webhook in JSON format (Settings > Notifications > Webhooks) with the URL shown in **Services**. Save the signing key that Shopify shows in the connection. In the Event node, choose the store under **Source**. |
| OpenAI | Connect an API key and use the `openai.summarize` operation. The result is in `{nodes.<id>.response.text}`. |
| Another HTTP service | Create a connection and an operation with the same **Service ID**. Each change creates a version; active workflows keep theirs until they are activated again. |
| `local.document` | Creates a Word, PowerPoint or Excel file. |
| `local.analyze` | Summarizes a CSV by groups. The text is in `{nodes.<id>.response.report}`. |

Files are downloaded from **Executions**. Shopify needs the application to have a public HTTPS address.

If an external service receives a call but its answer is lost, the execution ends as Failed with `delivery_uncertain` and the call is not repeated.

The `app-keys` volume holds the encryption keys. Without it, connections must be created again.

## Pending

- Google Docs (part of RF-100). `local.document` creates a Word file instead.
- Adapter packages and custom triggers (part of RF-101).
- Writing and running scripts, and sending files to other services (part of RF-102).
