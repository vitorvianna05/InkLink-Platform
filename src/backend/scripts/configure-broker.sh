#!/bin/sh
set -eu
rabbitmqctl await_startup --timeout 60 >/dev/null
rabbitmqctl import_definitions /opt/inklink/broker-definitions.json >/dev/null
if rabbitmqctl list_users -q | cut -f1 | grep -qx inklink_publisher; then
  rabbitmqctl change_password inklink_publisher "$RABBITMQ_PUBLISHER_PASS" >/dev/null
else
  rabbitmqctl add_user inklink_publisher "$RABBITMQ_PUBLISHER_PASS" >/dev/null
fi
if rabbitmqctl list_users -q | cut -f1 | grep -qx inklink_consumer; then
  rabbitmqctl change_password inklink_consumer "$RABBITMQ_CONSUMER_PASS" >/dev/null
else
  rabbitmqctl add_user inklink_consumer "$RABBITMQ_CONSUMER_PASS" >/dev/null
fi
rabbitmqctl set_permissions -p / inklink_publisher '^$' '^inklink\.engagements\.events\.v1$' '^$' >/dev/null
rabbitmqctl set_permissions -p / inklink_consumer '^$' '^inklink\.messaging\.retry\.v1$' '^inklink\.messaging\.opened\.v1$' >/dev/null
printf 'RabbitMQ service users configured.\n'

# P06 accounts are optional for P05-only environments/test fixtures.
if [ -n "${RABBITMQ_SCHEDULING_PUBLISHER_PASS:-}" ] && [ -n "${RABBITMQ_RESERVATION_CONSUMER_PASS:-}" ]; then
  for username in inklink_scheduling_publisher inklink_reservation_consumer; do
    if [ "$username" = inklink_scheduling_publisher ]; then password="$RABBITMQ_SCHEDULING_PUBLISHER_PASS"; else password="$RABBITMQ_RESERVATION_CONSUMER_PASS"; fi
    if rabbitmqctl list_users -q | cut -f1 | grep -qx "$username"; then
      rabbitmqctl change_password "$username" "$password" >/dev/null
    else
      rabbitmqctl add_user "$username" "$password" >/dev/null
    fi
  done
  rabbitmqctl set_permissions -p / inklink_scheduling_publisher '^$' '^inklink\.scheduling\.events\.v1$' '^$' >/dev/null
  rabbitmqctl set_permissions -p / inklink_reservation_consumer '^$' '^inklink\.engagements\.reservations\.retry\.v1$' '^inklink\.engagements\.reservations\.v1$' >/dev/null
fi

# Fotos de perfil (decisão 0018): Identity publica; Catálogo consome a projeção da foto do artista.
if [ -n "${RABBITMQ_IDENTITY_PUBLISHER_PASS:-}" ] && [ -n "${RABBITMQ_CATALOG_CONSUMER_PASS:-}" ]; then
  for username in inklink_identity_publisher inklink_catalog_consumer; do
    if [ "$username" = inklink_identity_publisher ]; then password="$RABBITMQ_IDENTITY_PUBLISHER_PASS"; else password="$RABBITMQ_CATALOG_CONSUMER_PASS"; fi
    if rabbitmqctl list_users -q | cut -f1 | grep -qx "$username"; then
      rabbitmqctl change_password "$username" "$password" >/dev/null
    else
      rabbitmqctl add_user "$username" "$password" >/dev/null
    fi
  done
  rabbitmqctl set_permissions -p / inklink_identity_publisher '^$' '^inklink\.identity\.events\.v1$' '^$' >/dev/null
  rabbitmqctl set_permissions -p / inklink_catalog_consumer '^$' '^inklink\.catalog\.profile-photos\.retry\.v1$' '^inklink\.catalog\.profile-photos\.v1$' >/dev/null
fi

# Pagamentos (decisão 0022): Payments publica cobranças pagas ou falhas; Engagements consome para concluir ou liberar o aceite.
if [ -n "${RABBITMQ_PAYMENTS_PUBLISHER_PASS:-}" ] && [ -n "${RABBITMQ_PAYMENT_CONSUMER_PASS:-}" ]; then
  for username in inklink_payments_publisher inklink_payment_consumer; do
    if [ "$username" = inklink_payments_publisher ]; then password="$RABBITMQ_PAYMENTS_PUBLISHER_PASS"; else password="$RABBITMQ_PAYMENT_CONSUMER_PASS"; fi
    if rabbitmqctl list_users -q | cut -f1 | grep -qx "$username"; then
      rabbitmqctl change_password "$username" "$password" >/dev/null
    else
      rabbitmqctl add_user "$username" "$password" >/dev/null
    fi
  done
  rabbitmqctl set_permissions -p / inklink_payments_publisher '^$' '^inklink\.payments\.events\.v1$' '^$' >/dev/null
  rabbitmqctl set_permissions -p / inklink_payment_consumer '^$' '^inklink\.engagements\.payments\.retry\.v1$' '^inklink\.engagements\.payments\.v1$' >/dev/null
fi
