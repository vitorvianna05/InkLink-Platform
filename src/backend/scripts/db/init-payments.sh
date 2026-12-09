#!/bin/sh
set -eu
psql --username "$POSTGRES_USER" --dbname postgres --set=ON_ERROR_STOP=1 \
  --set=owner_password="$PAYMENTS_OWNER_PASSWORD" --set=app_password="$PAYMENTS_APP_PASSWORD" <<'SQL'
CREATE ROLE inklink_payments_owner LOGIN PASSWORD :'owner_password';
CREATE ROLE inklink_payments_app LOGIN PASSWORD :'app_password';
CREATE DATABASE inklink_payments OWNER inklink_payments_owner;
REVOKE CONNECT ON DATABASE inklink_payments FROM PUBLIC;
GRANT CONNECT ON DATABASE inklink_payments TO inklink_payments_owner, inklink_payments_app;
REVOKE CONNECT ON DATABASE postgres FROM PUBLIC;
\connect inklink_payments
REVOKE CREATE ON SCHEMA public FROM PUBLIC;
CREATE SCHEMA payments AUTHORIZATION inklink_payments_owner;
GRANT USAGE ON SCHEMA payments TO inklink_payments_app;
ALTER DEFAULT PRIVILEGES FOR ROLE inklink_payments_owner IN SCHEMA payments
  GRANT SELECT, INSERT, UPDATE, DELETE ON TABLES TO inklink_payments_app;
SQL
