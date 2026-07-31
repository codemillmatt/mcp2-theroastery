# The Roastery: stateless MCP + MRTR

A deliberately small MCP C# SDK 2.0 sample for the 2026-07-28 protocol revision.
It exposes two tools, keeps HTTP stateless, and uses Multi Round-Trip Requests
(MRTR) only when the server discovers information the model could not have known
before calling the tool.

## Run it locally

Prerequisite: .NET SDK 10.0.203 or newer.

Start the server:

```bash
export RequestState__SigningKey="$(openssl rand -hex 32)"
dotnet run --project src/Roastery.Server
```

In another terminal, run the native 2026-07-28 client:

```bash
dotnet run --project src/Roastery.Client
```

Choose `1` to see the price-change path, or `3` to see the out-of-stock
substitution path. Add `--verbose` to print every HTTP request, raw
`input_required` result, and signed `requestState`:

```bash
dotnet run --project src/Roastery.Client -- --verbose
```

The client makes one `CallToolAsync` call. The SDK handles the three tool POSTs
needed to choose a SKU, answer the newly discovered price or stock question, and
place the order.

## Prove it across three replicas

Prerequisites: Docker Compose and `openssl`.

```bash
export REQUEST_STATE_SIGNING_KEY="$(openssl rand -hex 32)"
docker compose up --build --detach --wait
dotnet run --project src/Roastery.Client -- \
  --endpoint http://localhost:8080/mcp
```

HAProxy round-robins the three tool landings across three server replicas. The
instance IDs in the two questions and final result should all differ. Stop the
stack with:

```bash
docker compose down
```

## Inspect the raw wire

The walkthrough requires `curl` and `jq`. It sends three plain POSTs: no
`initialize`, no session header, and no client library.

```bash
./curl/reorder.sh price
./curl/reorder.sh stock
```

The 2026-07-28 tool POST headers were derived from the shipped 2.0.0 client and
then checked by removing each one:

```http
Accept: application/json, text/event-stream
Content-Type: application/json
MCP-Protocol-Version: 2026-07-28
Mcp-Method: tools/call
Mcp-Name: reorder
```

Omitting `Accept` returned 406; omitting the protocol, method, or name header
returned 400. The request body also requires
`_meta/io.modelcontextprotocol/protocolVersion` and a JSON object at
`_meta/io.modelcontextprotocol/clientCapabilities`. `clientInfo` is optional.
There is no `Mcp-Session-Id`.

## What the tools do

| Tool | Behavior |
|---|---|
| `browse_catalog` | Read-only catalog lookup with no round trips. |
| `reorder` | Discovers an ambiguous order history, then a price change or stock-out, before placing an order. |

The seed customer is intentionally hardcoded as `cust_001`; real identity would
come from authentication. Catalog and order data are in memory to keep the
sample focused. Protocol state does not hold application state.

`requestState` crosses an untrusted client boundary. The server signs its
readable JSON state with HMAC-SHA256, verifies the signature in constant time,
and validates every stage before using it. All replicas must therefore share
`RequestState__SigningKey`.

## Down-level clients

`reorder` checks `McpServer.IsMrtrSupported`. A stateless down-level client gets
natural-language instructions to resend with `sku` and, when needed,
`acceptPriceChange` instead of receiving a failing MRTR result.

Empirical result on 2026-07-31: GitHub Copilot CLI 1.0.73 identified itself as
`github-copilot-developer`, negotiated `2025-11-25`, and reported
`IsMrtrSupported=false`. The native sample client negotiated `2026-07-28` and
reported `IsMrtrSupported=true`.

## Repository layout

```text
src/Roastery.Server/  ASP.NET Core MCP server
src/Roastery.Client/  native 2026-07-28 console client
compose.yaml          three replicas plus HAProxy
curl/reorder.sh       raw three-landing walkthrough
```

Both MCP package references are pinned explicitly to `2.0.0`.
