#!/usr/bin/env bash
set -euo pipefail

branch=${1:-price}
endpoint=${2:-http://localhost:8080/mcp}

case "$branch" in
  price)
    selected_sku=ETH-YIRG-12
    ;;
  stock)
    selected_sku=SUM-MANDH-12
    ;;
  *)
    echo "Usage: $0 [price|stock] [endpoint]" >&2
    exit 2
    ;;
esac

meta='{
  "io.modelcontextprotocol/protocolVersion": "2026-07-28",
  "io.modelcontextprotocol/clientInfo": {
    "name": "roastery-curl",
    "version": "1.0.0"
  },
  "io.modelcontextprotocol/clientCapabilities": {
    "elicitation": {
      "form": {}
    }
  }
}'

post()
{
  local landing=$1
  local body=$2

  printf '\n=== LANDING %s ===\n' "$landing"
  printf '> POST %s\n' "$endpoint"
  printf '> Accept: application/json, text/event-stream\n'
  printf '> Content-Type: application/json\n'
  printf '> MCP-Protocol-Version: 2026-07-28\n'
  printf '> Mcp-Method: tools/call\n'
  printf '> Mcp-Name: reorder\n'
  printf '> %s\n\n' "$body"

  LAST_RESPONSE=$(
    curl --silent --show-error --fail-with-body --no-buffer "$endpoint" \
      -H 'Accept: application/json, text/event-stream' \
      -H 'Content-Type: application/json' \
      -H 'MCP-Protocol-Version: 2026-07-28' \
      -H 'Mcp-Method: tools/call' \
      -H 'Mcp-Name: reorder' \
      --data "$body"
  )
  printf '< %s\n' "$LAST_RESPONSE"
}

response_json()
{
  printf '%s\n' "$LAST_RESPONSE" | sed -n 's/^data: //p'
}

body=$(
  jq -nc --argjson meta "$meta" '{
    jsonrpc: "2.0",
    id: 1,
    method: "tools/call",
    params: {
      name: "reorder",
      arguments: {
        what: "my usual coffee"
      },
      _meta: $meta
    }
  }'
)
post 1 "$body"
state=$(
  response_json |
    jq -er '
      select(.result.resultType == "input_required")
      | select(.result.inputRequests.skuChoice != null)
      | .result.requestState
    '
)

body=$(
  jq -nc \
    --argjson meta "$meta" \
    --arg state "$state" \
    --arg sku "$selected_sku" '{
      jsonrpc: "2.0",
      id: 2,
      method: "tools/call",
      params: {
        name: "reorder",
        arguments: {
          what: "my usual coffee"
        },
        inputResponses: {
          skuChoice: {
            action: "accept",
            content: {
              sku: $sku
            }
          }
        },
        requestState: $state,
        _meta: $meta
      }
    }'
)
post 2 "$body"
if [ "$branch" = price ]; then
  expected_input=priceConfirm
else
  expected_input=substitute
fi
state=$(
  response_json |
    jq -er \
      --arg expected "$expected_input" '
        select(.result.resultType == "input_required")
        | select(.result.inputRequests[$expected] != null)
        | .result.requestState
      '
)

if [ "$branch" = price ]; then
  input_response='{
    "priceConfirm": {
      "action": "accept",
      "content": {
        "accept": true
      }
    }
  }'
else
  input_response='{
    "substitute": {
      "action": "accept",
      "content": {
        "selection": "COL-HUILA-12"
      }
    }
  }'
fi

body=$(
  jq -nc \
    --argjson meta "$meta" \
    --argjson inputResponses "$input_response" \
    --arg state "$state" '{
      jsonrpc: "2.0",
      id: 3,
      method: "tools/call",
      params: {
        name: "reorder",
        arguments: {
          what: "my usual coffee"
        },
        inputResponses: $inputResponses,
        requestState: $state,
        _meta: $meta
      }
    }'
)
post 3 "$body"
response_json |
  jq -e '
    select(.result.resultType == "complete")
    | select(.result.isError != true)
  ' >/dev/null
