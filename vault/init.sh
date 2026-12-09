#!/bin/sh
# Seeds dev secrets into Vault (KV v2 at secret/). Dev mode only: never use the root token in production.
set -e
export VAULT_ADDR=http://vault:8200
export VAULT_TOKEN=dev-root-token

until vault status >/dev/null 2>&1; do echo "waiting for vault..."; sleep 1; done

vault kv put secret/fintrack \
  ConnectionStrings__Default="Host=postgres;Port=5432;Database=fintrack;Username=fintrack;Password=fintrack" \
  RabbitMq__Uri="amqp://fintrack:fintrack@rabbitmq:5672"

echo "Vault seeded."
