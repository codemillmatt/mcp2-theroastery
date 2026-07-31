# Sample App Build Plan — MCP C# SDK v2.0 (Stateless + MRTR)

**Status:** plan only, nothing built. To be built in a **separate repo**.
**Date:** 2026-07-31
**Companion blog post:** "why do I care" + practical how, for the [v2.0 MCP C# SDK announcement](https://devblogs.microsoft.com/dotnet/announcing-v20-of-the-official-mcp-csharp-sdk/) (spec revision 2026-07-28).

---

## 1. Thesis the app has to prove

Three claims, in order. The app exists to make each one concrete.

1. **An MCP server's consumer is an agent, never a human customer.** Nobody's website calls this thing. If your own first-party app called it, you'd have bolted runtime tool discovery onto a call you already know how to make at compile time. MCP earns its keep only when the caller is late-bound: unknown at design time, picking tools at runtime, unable to be redeployed when your service changes.
2. **Stateless by default means your MCP server is finally just a web app.** N instances, round-robin, rolling deploys, no sticky routing, no session store, no conversation lost when a pod recycles.
3. **MRTR is what keeps that from costing you interactivity** — and specifically for the case a confirmation dialog structurally cannot cover.

### The bar every scenario had to clear

VS Code already shows a confirmation dialog for every non-`readOnlyHint` tool call and lets the user edit the parameters. So **any MRTR demo whose payload is "are you sure?" is redundant with the harness**, and a skeptical reader will say so.

> MRTR is justified when the server **discovers mid-execution** that it needs a decision the model could not have anticipated when it made the call.

Not permission. *Information* — information that did not exist until the server did some work. Ambiguity found in a lookup. A price computed after the fact. A stock-out. That is the only kind of input that cannot be hoisted into the up-front confirmation dialog, because nobody knew to ask.

The whole app is built around honoring that bar.

---

## 2. The scenario

A coffee roaster's storefront, exposed to agents. Agentic commerce is the loudest real use case for remote MCP right now, and it makes claim #1 structural rather than rhetorical: this endpoint has no human UI and never will.

The user types into their agent: *"reorder my usual coffee."* Everything interesting follows from the fact that "my usual" is ambiguous and the server is the only party that knows it.

---

## 3. Verified environment

Confirmed on 2026-07-31 on this machine. Do not re-derive.

| Item | Value |
|---|---|
| .NET SDK | 10.0.203 |
| `ModelContextProtocol.AspNetCore` | 2.0.0 (live on nuget.org) |
| `ModelContextProtocol.Core` | 2.0.0 |
| SDK target frameworks | net8.0, net9.0, net10.0, netstandard2.0 |

The API surface in §8 was verified by reflection against the shipped 2.0.0 assemblies, not copied from the announcement post.

---

## 4. Repo layout

```
/src/Roastery.Server/          ModelContextProtocol.AspNetCore  (the MCP server)
/src/Roastery.Client/          ModelContextProtocol.Core        (console client, speaks 2026-07-28 natively)
/compose.yaml                  3 server replicas behind a round-robin proxy
/curl/                         raw wire walkthrough scripts
/README.md
```

Two projects, one compose file. Resist growth.

---

## 5. Domain model and seed data

In-memory, seeded at startup. It exists to make one point out loud: **the protocol is stateless, the application is not.** State lives in a store; it does not live in transport metadata.

### Catalog

| SKU | Product | Price | Stock |
|---|---|---|---|
| `ETH-YIRG-12` | Ethiopia Yirgacheffe, 12oz whole bean | $18.50 | in stock |
| `ETH-YIRG-2LB` | Ethiopia Yirgacheffe, 2lb whole bean | $52.00 | in stock |
| `COL-HUILA-12` | Colombia Huila, 12oz | $16.00 | in stock |
| `SUM-MANDH-12` | Sumatra Mandheling, 12oz | $17.25 | **out of stock** |
| `DECAF-COL-12` | Colombia Decaf, 12oz | $17.00 | in stock |

### Order history — single seeded customer `cust_001`

| Date | SKU | Price paid |
|---|---|---|
| 2026-03-14 | `ETH-YIRG-12` | $15.75 |
| 2026-05-02 | `ETH-YIRG-2LB` | $47.00 |
| 2026-06-20 | `SUM-MANDH-12` | $16.50 |

This seed is load-bearing, and every branch it produces is interesting:

- Three past purchases match "coffee" → **ambiguity** in round 1.
- `ETH-YIRG-12` is +17.5% since they last paid → **price-change** discovery in round 2.
- `ETH-YIRG-2LB` is +10.6% → also trips the threshold.
- `SUM-MANDH-12` is **out of stock** → substitution discovery, a *different shape* of round 2.

Price-change threshold: **5%**.

### Identity — the one wart, handled in a sentence

A real storefront resolves "my usual" from an OAuth token. The sample hardcodes `cust_001` and says so explicitly. Identity is auth's job, and end-to-end auth is the SDK's declared next milestone for 2.x. Do not let this eat the sample.

---

## 6. Tool surface

Deliberately two tools.

### `browse_catalog`

`readOnlyHint = true`. No round trips. Exists purely as the contrast case, so the reader sees what a boring tool looks like before the interesting one.

### `reorder` — the entire post lives in this method

```
reorder(
    what:               string   // what the customer wants, in their own words
    quantity:           int = 1
    sku:                string?  // down-level escape hatch
    acceptPriceChange:  bool?    // down-level escape hatch
) -> string
```

Injected: `McpServer server`, `RequestContext<CallToolRequestParams> context`, plus catalog / history / order services from DI.

The optional `sku` and `acceptPriceChange` parameters are the case-4 escape hatch (session-less down-level client), mirroring `closeReason` in the announcement post's `CloseSupportTicket`. They are not decoration; see §9.

---

## 7. The three-landing flow

Each landing is an independent HTTP POST that may hit a different instance. Nothing is pinned.

### Landing 1 — `reorder(what: "my usual coffee")`

Server queries order history, finds **three** matching past SKUs. The model had no way to know a choice existed.

Throws `InputRequiredException` with one input request keyed `"skuChoice"`, built from `InputRequest.ForElicitation(...)` using a **`TitledSingleSelectEnumSchema`**:

```
OneOf = [
  EnumSchemaOption { Const = "ETH-YIRG-12",  Title = "Ethiopia Yirgacheffe 12oz — $18.50 (you paid $15.75 in March)" },
  EnumSchemaOption { Const = "ETH-YIRG-2LB", Title = "Ethiopia Yirgacheffe 2lb — $52.00 (you paid $47.00 in May)" },
  EnumSchemaOption { Const = "SUM-MANDH-12", Title = "Sumatra Mandheling 12oz — out of stock" },
]
```

`requestState`:
```json
{"stage":"choose-sku","customerId":"cust_001","candidates":["ETH-YIRG-12","ETH-YIRG-2LB","SUM-MANDH-12"],"qty":1}
```

### Landing 2 — same call re-issued with `inputResponses` + `requestState`

Server reads the choice from `context.Params.InputResponses["skuChoice"]`, deserialized with `InputResponse.ElicitResultJsonTypeInfo`. Branch on `IsAccepted` first — `decline` or `cancel` ends the flow without an order.

Then it prices the selection and discovers something that did not exist a moment ago. Two shapes, depending on the SKU:

- **Price moved past the threshold** → second `InputRequiredException`, key `"priceConfirm"`, `BooleanSchema` titled "Order at the new price of $18.50? (up from $15.75)".
- **Out of stock** → second `InputRequiredException`, key `"substitute"`, `TitledSingleSelectEnumSchema` offering `COL-HUILA-12` as substitute or an explicit cancel option.

`requestState`:
```json
{"stage":"confirm-price","customerId":"cust_001","sku":"ETH-YIRG-12","quotedUnitPrice":18.50,"qty":1}
```

This landing is what proves MRTR is genuinely multi-round rather than a dressed-up confirm.

### Landing 3 — re-issued again

Order placed against the store. Returns confirmation with order id, line total, and **the instance id that served it**.

### `requestState` is untrusted input

It round-trips through the client, so it can be tampered with. The sample must either HMAC-sign it or re-validate every field server-side on return. Call this out in the post in a short paragraph. It is the kind of thing that used to be implicitly protected by a server-held session and now is not, and it is a real engineering consequence of going stateless rather than a footnote.

---

## 8. Verified v2.0 API reference

Confirmed by reflection against the shipped assemblies. Use these exact names.

**Server side**

| Member | Signature / shape |
|---|---|
| `InputRequiredException` | `.ctor(IDictionary<string, InputRequest> inputRequests, string requestState)` and `.ctor(InputRequiredResult)` |
| `InputRequest` | static `ForElicitation(ElicitRequestParams)`, `ForSampling(CreateMessageRequestParams)`, `ForRootsList(ListRootsRequestParams)` |
| `InputRequiredResult` | `IDictionary InputRequests`, `string RequestState`, `string ResultType` |
| `CallToolRequestParams` | `Name`, `Arguments`, **`InputResponses`**, **`RequestState`**, `Meta`, `ProgressToken` (last four inherited from `RequestParams`) |
| `InputResponse` | `Deserialize<T>(JsonTypeInfo<T>)`, static `ElicitResultJsonTypeInfo`, `FromElicitResult(...)`, `RawValue` |
| `ElicitResult` | `Action`, **`IsAccepted`**, `Content`, `ResultType` |
| `McpServer` | **`IsMrtrSupported`**, `NegotiatedProtocolVersion`, `ClientCapabilities`, `SessionId` |
| `HttpServerTransportOptions` | **`Stateless`** (defaults `true` in v2), `EnableLegacySse`, `IdleTimeout` |
| `McpHeaderAttribute` | `.ctor(string name)` — not used in this sample, mentioned in the post only |
| `UrlElicitationRequiredException` | `.ctor(string, IEnumerable<ElicitRequestParams>)` — named but not built |

**Elicitation schema types** (nested under `ElicitRequestParams`)

`RequestSchema`, `PrimitiveSchemaDefinition`, `StringSchema`, `NumberSchema`, `BooleanSchema`,
`UntitledSingleSelectEnumSchema`, **`TitledSingleSelectEnumSchema`** (`OneOf`, `Default`, `Title`, `Description`),
`EnumSchemaOption` (`Const`, `Title`), plus multi-select and legacy variants.
`ElicitRequestParams` also carries `Mode` and `Url` for URL-mode elicitation.

**Client side**

`McpClientHandlers.ElicitationHandler` is `Func<ElicitRequestParams, CancellationToken, ValueTask<ElicitResult>>`. Also `SamplingHandler`, `RootsHandler`, `NotificationHandlers`.

---

## 9. The down-level branch (do not skip this)

As of 2026-07-31, VS Code's MCP documentation still describes the **2025-06-18** feature set, treating elicitation / sampling / roots as server-initiated requests. Assume Copilot is a **down-level client** until proven otherwise, and verify empirically during the build.

From the announcement's compatibility table:

| Negotiated | Session mode | Behavior |
|---|---|---|
| `2026-07-28` | stateless | native MRTR |
| `2026-07-28` | stateful | native MRTR |
| `2025-11-25` and earlier | stateful | SDK bridges to legacy elicitation |
| `2025-11-25` and earlier | **stateless** | **not supported** — surfaces as `McpException` |

That fourth row is why `reorder` guards with `server.IsMrtrSupported` and falls back to returning natural-language guidance ("resend with `sku`, and set `acceptPriceChange` if the price has moved"). The escape-hatch parameters exist for exactly that caller. This is not ceremony; on today's clients it is the difference between a working tool and a dead end.

**Verification task during build:** connect the real VS Code / Copilot to the server and record `server.NegotiatedProtocolVersion`. Whatever it reports goes in the post as a dated, sourced fact.

---

## 10. The console client

Its job is to be almost nothing, and that is the point.

- `McpClient.CreateAsync(transport, options)` with an `ElicitationHandler` registered.
- One `await client.CallToolAsync("reorder", new { what = "my usual coffee" })` returns the **final** confirmation. The SDK satisfies both input requests and re-issues the call. Three HTTP round trips happen invisibly under a single await.
- The handler inspects `RequestedSchema.Properties` and renders: single-select enum → numbered list; boolean → y/n. Reads from `Console`. Returns `ElicitResult { Action = "accept", Content = ... }`, and supports typing `cancel` so the decline path is demonstrable.
- `--verbose` flag dumps the raw `input_required` payloads and `requestState` so the wire is visible on demand. This makes the client double as the teaching instrument.

It also solves the down-level problem honestly: the client speaks 2026-07-28 natively, so the post can show the real MRTR path working **today**, and then separately show what a down-level Copilot gets from the fallback. Both halves true, neither hypothetical.

---

## 11. The proof section

**Instance stamping.** Every tool response and every elicitation message carries the serving instance id (`Environment.MachineName` or an env var). The reader sees three different instances serve the three landings of one logical conversation. Cheap to build, immediately persuasive.

**The kill test.** `compose.yaml` runs 3 replicas behind a round-robin proxy. Start the reorder, answer round 1, then kill the container that served it. Round 2 lands elsewhere and the flow completes. Under v1 sessions this was a lost conversation.

**The curl walkthrough.** Because the `initialize` handshake is gone, the entire exchange is curl-able: three plain POSTs, no client library, no handshake, no session header. This is the single most persuasive artifact in the post for a skeptical reader — show the `input_required` result body and the `requestState` blob in raw JSON.

> **Confirm during build:** the exact required headers for a 2026-07-28 stateless POST (`Mcp-Method`, `Mcp-Name`, and whatever the protocol-version header is now named). Derive them empirically from a real client exchange rather than assuming they carried over from 2025-06-18.

---

## 12. Explicitly out of scope

Named in the post, not built: payment consent via `UrlElicitationRequiredException` (one snippet, no flow), `[McpHeader]` routing, the Tasks extension, MCP Apps, real auth.

---

## 13. Risks

| Risk | Handling |
|---|---|
| Copilot is down-level, so native MRTR won't demo in it | Ship the console client; show the fallback path separately as its own honest section |
| Exact stateless wire headers unconfirmed | Derive empirically before writing the curl section |
| `requestState` tampering | HMAC or full server-side re-validation; call it out in the post |
| Scenario reads as "shopping cart demo" | Frame as agentic commerce and lead with the mid-execution-discovery bar, so the ambiguity — not the cart — is the subject |

---

## 14. How the app maps to the post

1. **Hook** — your MCP server's customer is an agent, and your website should never call it.
2. **The promise** — stateless by default; `initialize` and `Mcp-Session-Id` are gone; it's just an ASP.NET Core app now. Show `browse_catalog` and the four-line server.
3. **The catch** — "then how does a tool ask the user anything?" Name the objection directly: the harness already confirms tool calls, so this had better not be a confirm dialog.
4. **The real case** — "reorder my usual coffee" and three matching SKUs the model never knew about. Mid-execution discovery.
5. **MRTR** — `InputRequiredException`, `requestState`, the client re-issuing the call. Round 2 proves it's multi-round.
6. **The nuance** — stateless protocol ≠ stateless application; where state actually goes; `requestState` is untrusted.
7. **The proof** — instance stamping, the kill test, the curl exchange.
8. **The honest bit** — down-level clients today, `IsMrtrSupported`, and what disappears once clients adopt 2026-07-28.

---

## 15. Build checklist

- [ ] Scaffold the two projects, pin SDK 2.0.0
- [ ] Seed catalog + order history exactly as §5 (the seed is load-bearing)
- [ ] `browse_catalog` with `readOnlyHint`
- [ ] `reorder` landing 1: ambiguity → `TitledSingleSelectEnumSchema`
- [ ] `reorder` landing 2: price-delta branch **and** out-of-stock branch
- [ ] `reorder` landing 3: place order, stamp instance id
- [ ] `requestState` signing/validation
- [ ] `IsMrtrSupported` guard + escape-hatch parameters
- [ ] Console client with elicitation handler and `--verbose`
- [ ] Verify all three landings end to end
- [ ] compose.yaml, 3 replicas, round-robin proxy
- [ ] Run the kill test and capture terminal output
- [ ] Capture raw curl exchange for all three landings
- [ ] Connect real VS Code / Copilot, record `NegotiatedProtocolVersion`, capture the fallback path
- [ ] README that a reader can follow in under five minutes
