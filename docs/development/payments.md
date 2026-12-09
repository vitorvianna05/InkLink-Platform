# Payments — cobrança no aceite (P15)

Serviço novo da [decisão 0022](../decisions/0022-monetization-pagarme.md), com contratos em [p15-payments.md](../contracts/p15-payments.md). O cliente paga o valor total da proposta no aceite, por Pix ou cartão à vista. A plataforma retém 10% (`Payments:FeeBasisPoints` = 1000) e o restante vai ao artista pelo split do provedor. As tarifas do provedor ficam com a InkLink.

## Ambiente local

1. `Initialize-Local.ps1`: gera as senhas novas em `.env.local` (`PAYMENTS_*`, `INKLINK_PAYMENTS_SECRET`, `INKLINK_PAYMENTS_PUBLISHER_PASSWORD` e `INKLINK_PAYMENT_CONSUMER_PASSWORD`). Também grava os user-secrets do Payments, o endereço do Payments no Engagements e no Gateway e o consumidor de pagamentos do Engagements.
2. `Start-Database.ps1`: sobe `payments-db` (PostgreSQL, porta 54336) e configura no RabbitMQ os usuários `inklink_payments_publisher` e `inklink_payment_consumer`.
3. `Apply-Migrations.ps1`: aplica `InitialPayments` no Payments e `PaymentHold` no Engagements com a credencial owner.
4. `Configure-Keycloak.ps1`: cria no realm existente o cliente `inklink-payments` e os escopos `payments.recipient-status.read` e `engagements.payment-hold.write`. Um realm novo já os recebe na importação.
5. Iniciar Identity, Catalog, Engagements, Payments (http://127.0.0.1:5198) e Gateway. No Swagger do Gateway, o documento `payments` lista as rotas públicas.

Localmente o provedor é sempre o simulado (`Payments:Provider` = `Simulated`). Fora de Development e Testing, o simulador é recusado na inicialização.

## Pagar.me

O adaptador fica em `Infrastructure/Providers/PagarMe` e usa a API v5 (orders com `closed: true`, split `flat`, recebedores com `register_information` e verificação por `kyc_link`). A configuração fica na seção `Payments:PagarMe`: `SecretKey`, `PublicKey`, `PlatformRecipientId` (`rp_…`), `WebhookUser`, `WebhookPassword` (no mínimo 24 caracteres) e `StatementDescriptor`.

As chaves ficam só em user-secrets ou em segredos do ambiente, nunca no repositório nem em `.env.local` versionado. Com `Payments:Provider` = `PagarMe`, a inicialização falha se faltar qualquer chave. A validação contra o sandbox é a T15.06 e ainda não foi feita: o adaptador está coberto pela suíte de contrato contra respostas no formato da documentação.

A troca futura pelo Stripe se limita a um novo adaptador de `IPaymentProvider`. Domain e Application não conhecem nomes, estados nem erros de provedor, e os testes de arquitetura verificam isso. Esse novo adaptador herda a mesma suíte `PaymentProviderContract`.

## Endpoints

| Rota | Uso |
| --- | --- |
| GET `/api/v1/payments/configuration` | Valor mínimo (R$ 100,00) e máximo, taxa em pontos-base e módulo de tokenização do cartão (`simulated` ou `pagarme` com a chave pública). |
| GET/POST `/api/v1/payments/recipients/me` | Artista consulta ou cadastra o próprio recebedor. POST exige `Idempotency-Key`. A resposta não devolve documento nem conta completos. |
| POST `/api/v1/payments/recipients/me/verification-link` | Novo link de verificação de identidade, quando o provedor exigir. |
| POST `/api/v1/payments/charges` | Cliente participante cria a cobrança da proposta vigente: `engagementId`, `proposalId`, `method` (`pix`/`card`) e `cardToken` para cartão. O valor vem só do Engagements. |
| GET `/api/v1/payments/charges?engagementId=` e `/charges/{id}` | Participantes consultam. O artista não recebe o copia e cola do Pix nem dados do cartão. |
| POST `/api/v1/payments/charges/{id}/cancellation` | Cliente desiste de uma cobrança pendente; a proposta volta a `Pending`. |
| POST `/api/v1/payments/notifications/{provider}` | Notificações do provedor. A rota é anônima no Gateway, aceita corpo de até 64 KB e passa pela verificação de autenticidade do adaptador. |
| GET `/api/v1/internal/recipients/{artistAccountId}/status` | Técnica, só para `inklink-engagements` com `payments.recipient-status.read`. Não passa pelo Gateway. |
| POST `/api/v1/payments/simulator/charges/{id}/outcome` | Só em Development/Testing com o simulador. Corpo `{ "outcome": "paid" }` ou `"expired"`; o resultado passa pelo mesmo Inbox das notificações reais. |

## Simulador

- O cartão usa o token `sim_<bandeira>_<4 dígitos>`, com bandeira `visa`, `mastercard`, `elo` ou `amex`. Final `0002` é recusado, `0051` dá saldo insuficiente e `3220` fica pendente; qualquer outro final é aprovado na hora.
- O Pix fica pendente com copia e cola e validade de 30 minutos, até a rota do simulador confirmar ou expirar.
- Um recebedor com conta `0000001` fica em verificação por 30 segundos; qualquer outra conta fica ativa na hora.

## Fluxo do aceite

1. O artista só apresenta proposta com recebedor ativo e valor a partir de R$ 100,00. Sem recebedor ativo, a resposta é 409 `engagements.artist_cannot_receive`; com o Payments indisponível, 503 `engagements.payments_unavailable`. Em nenhum desses casos a proposta é criada.
2. A cobrança reserva a proposta em Engagements (`PaymentPending`) pela rota técnica `payment-hold`. Enquanto a reserva durar, não é possível substituir a proposta nem encerrar o atendimento.
3. O resultado do provedor chega por notificação. O Payments verifica a autenticidade, registra o evento no Inbox, reconsulta a cobrança no provedor e aplica a mudança uma única vez.
4. A Outbox publica `payments.charge-paid.v1` ou `payments.charge-failed.v1` em `inklink.payments.events.v1`. O Engagements consome a fila `inklink.engagements.payments.v1`, conclui o aceite (`acceptedAt` = pagamento) ou devolve a proposta a `Pending`.
5. O aceite direto (`PUT …/acceptance`) responde 410 `engagements.direct_acceptance_retired`.

A reconciliação roda a cada 5 minutos e faz quatro coisas:

- reconsulta cobranças em processamento e pendentes sem mudança há 3 minutos, o que recupera notificações perdidas;
- cancela no provedor o Pix vencido;
- reembolsa integralmente pagamentos confirmados depois de a cobrança ter terminado como falha;
- atualiza os recebedores em verificação.

## Fora desta entrega

- T15.05: reembolso solicitado, contestação, repasse e lançamento automático no Finance (pontos 1–4 e 19 da decisão 0022).
- Ponto 17: fica fora da primeira entrega.
- T15.06: sandbox do Pagar.me, inclusive os dados do pagador que o Pix pode exigir (CPF e telefone).
