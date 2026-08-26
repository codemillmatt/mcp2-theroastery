# The Roastery: stateless MCP + MRTR

A minimal C# sample for the MCP `2026-07-28` protocol revision. It demonstrates
two ideas:

1. Streamable HTTP requests are stateless.
2. Multi Round-Trip Requests (MRTR) let a stateless tool ask the user for input.

The server exposes one read-only tool, `get_reorder_quote`.

## Run the server

Prerequisite: .NET SDK 10.0.203 or newer.

```bash
dotnet run --project src/Roastery.Server
```

The MCP endpoint is `http://localhost:5233/mcp`. The repository's
`.vscode/mcp.json` configures it for GitHub Copilot.

## Try it in GitHub Copilot

Start a new chat and ask:

```text
Get a current reorder quote for my usual coffee.
```

The server finds two coffees in the seeded customer's purchase history. GitHub
Copilot presents those choices. After you select one, the same logical tool call
finishes with a current quote. No order is placed.

## What happens on the wire

1. The client sends a stateless `tools/call` request.
2. The tool discovers that it needs a choice and throws
   `InputRequiredException`.
3. The server returns an `input_required` result containing a form elicitation.
4. The client presents the form and retries `tools/call` with `inputResponses`.
5. The server recomputes the purchase history, validates the choice, and returns
   the quote.

The two HTTP requests are independent. There is no MCP session and no
`Mcp-Session-Id`.

This flow does not need `requestState`. The only client-provided value is the
selected SKU, and the server validates it against freshly computed purchase
history. Because the result is read-only, retrying it cannot duplicate a side
effect.

## Deliberate production boundaries

The sample hardcodes one fake customer and binds to localhost. It intentionally
omits authentication, persistence, rate limiting, and order placement so the
stateless and MRTR code remains visible.

A production tool that carries business state between rounds must treat
`requestState` as attacker-controlled input. Protect it with HMAC or AEAD, bind
it to the authenticated principal and original request, give it a short expiry,
and enforce one-time consumption for non-idempotent operations. Domain data and
idempotency records must live in shared durable storage when the server runs on
multiple instances.

Official guidance:

- [MCP C# SDK: Multi Round-Trip Requests](https://csharp.sdk.modelcontextprotocol.io/v2/concepts/mrtr/mrtr.html)
- [MCP specification: MRTR server requirements](https://modelcontextprotocol.io/specification/2026-07-28/basic/patterns/mrtr#server-requirements-basic-workflow)
- [MCP C# SDK: Identity and role propagation](https://csharp.sdk.modelcontextprotocol.io/v2/concepts/identity/identity.html)
- [MCP C# SDK: Streamable HTTP security](https://csharp.sdk.modelcontextprotocol.io/v2/concepts/transports/transports.html#host-name-validation)
