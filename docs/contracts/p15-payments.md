# Contratos de Pagamentos — P15

**Situação:** proposta, conforme o ponto 13 da [decisão 0022](../decisions/0022-monetization-pagarme.md); aguarda aprovação. Nenhuma das rotas abaixo existe ainda. Segue as convenções da [decisão 0005](../decisions/0005-api-conventions.md) e o envelope de eventos da [decisão 0010](../decisions/0010-p05-messaging.md).

## Fronteiras e identidade

- **Payments** é a origem do recebedor do artista, das cobranças, da divisão do valor, dos reembolsos e das notificações do provedor.
- **Engagements** continua a origem da proposta, do aceite e do atendimento. Payments nunca lê o banco de Engagements nem recebe o valor do navegador.
- Payments resolve o usuário interno e suas funções por chamada delegada a Identity, como os demais serviços, sem confiar em IDs ou funções do corpo da requisição.
- Nenhum contrato público, evento ou tela usa nomes, identificadores, estados ou códigos de erro do provedor. O campo `provider` existe apenas no banco do Payments.

### Credenciais técnicas

| Cliente técnico | Escopo | Uso |
| --- | --- | --- |
| `inklink-payments` | `engagements.payment-hold.write` | Reservar e liberar a proposta para pagamento em Engagements. |
| `inklink-engagements` | `payments.recipient-status.read` | Consultar se o artista pode receber antes de aceitar uma proposta nova. |

As duas rotas técnicas ficam apenas nos hosts dos serviços, sem encaminhamento pelo Gateway ou pelo BFF. Token ausente ou inválido: 401; cliente ou escopo incorreto: 403; falha técnica do chamado: o chamador traduz para 503 e não grava nada.

## Valores

- Os contratos expõem valores em reais com duas casas decimais e `currency: "BRL"`, como as propostas. Internamente, Payments guarda centavos inteiros.
- Toda cobrança expõe `total`, `platformFee` e `artistShare`, com `platformFee + artistShare = total`, e `feeBasisPoints` (1000 = 10%), a taxa aplicada naquela cobrança.
- Limites de valor mínimo e máximo dependem do ponto 22 da decisão.

## Estados da cobrança

| Estado | Significado | Próximos estados |
| --- | --- | --- |
| `processing` | Cobrança registrada no Payments; a resposta do provedor ainda não chegou ou é desconhecida. | `pending`, `paid`, `refused`, `failed` |
| `pending` | Aguardando o pagamento do Pix ou a autenticação do cartão. | `paid`, `refused`, `expired`, `canceled` |
| `paid` | Pagamento confirmado pelo provedor. | `refunded`, `disputed` |
| `refused` | Cartão recusado ou Pix rejeitado. Terminal. | — |
| `expired` | Pix não pago dentro da validade, ou cartão não autenticado no prazo. Terminal. | — |
| `canceled` | Cancelada pelo cliente antes do pagamento. Terminal. | — |
| `failed` | Erro definitivo do provedor ao criar a cobrança; nada foi cobrado. Terminal. | — |
| `refunded` | Valor devolvido ao cliente. Terminal. | — |
| `disputed` | Contestação aberta pelo cliente junto ao emissor do cartão. | Definidos com o ponto 2 da decisão. |

- Só `paid` conclui o aceite. `refused`, `expired`, `canceled` e `failed` liberam a proposta.
- Uma transição não pode voltar a um estado anterior. Notificações e reconsultas que indiquem um estado anterior ao atual são ignoradas e registradas para diagnóstico.
- Prazos: Pix válido por 30 minutos; cartão pendente de autenticação expira em 15 minutos.
- Reembolso parcial, regras de `disputed` e efeito do reembolso no atendimento dependem dos pontos 1 e 2 da decisão.

## API pública

Rotas em `/api/v1/payments`, publicadas pelo Gateway; o website as usa pelo BFF, com CSRF nas escritas. Escritas exigem `Idempotency-Key` UUID, com o escopo e as regras da decisão 0005.

### Recebedor do artista

| Rota | Regras |
| --- | --- |
| GET `/api/v1/payments/recipients/me` | Somente Artist. 200 com `status` (`notStarted`, `pending`, `inReview`, `active`, `refused` ou `suspended`), `canReceive`, `bankAccount` mascarado (banco e quatro últimos dígitos) e `updatedAt`. Artista sem cadastro recebe `notStarted`. |
| POST `/api/v1/payments/recipients/me` | Somente Artist. Envia documento (CPF ou CNPJ), dados cadastrais e conta bancária exigidos pelo provedor, validados no backend. 201 com a mesma representação do GET e, quando o provedor exigir, `verificationUrl` de curta duração. Repetição com a mesma chave devolve o resultado original; cadastro já existente: 409 `payments.recipient_already_exists`. |
| POST `/api/v1/payments/recipients/me/verification-link` | Somente Artist com recebedor em `pending` ou `inReview`. 200 com nova `verificationUrl` e `expiresAt`. |

Os dados bancários e o documento completos são repassados ao provedor e não são devolvidos em nenhuma resposta nem registrados em logs.

### Cobranças

**POST `/api/v1/payments/charges`** — o cliente participante aceita e paga a proposta vigente.

```json
{
  "engagementId": "0199ed27-0000-7000-8000-000000000004",
  "proposalId": "0199ed27-0000-7000-8000-000000000010",
  "method": "pix",
  "cardToken": null
}
```

- `method`: `pix` ou `card`. Com `card`, `cardToken` é obrigatório e vem do componente de tokenização do provedor; o número do cartão nunca chega ao BFF nem ao Payments. No Pagar.me, o token é de uso único e vale 60 segundos, então o frontend o gera imediatamente antes desta chamada.
- Payments reserva a proposta em Engagements, calcula a divisão e cria a cobrança no provedor. Resposta 201 com `Location` e a representação abaixo. Repetição com a mesma chave devolve 200 com a cobrança original.
- Cartão recusado é um resultado de negócio: 201 com `status: "refused"` e `failureReason`, sem erro HTTP.

```json
{
  "id": "0199ed27-0000-7000-8000-000000000020",
  "engagementId": "0199ed27-0000-7000-8000-000000000004",
  "proposalId": "0199ed27-0000-7000-8000-000000000010",
  "method": "pix",
  "status": "pending",
  "amount": { "total": 800.00, "platformFee": 80.00, "artistShare": 720.00, "currency": "BRL" },
  "feeBasisPoints": 1000,
  "pix": { "copyPaste": "00020126...", "expiresAt": "2026-12-09T15:30:00Z" },
  "card": null,
  "failureReason": null,
  "createdAt": "2026-12-09T15:00:00Z",
  "paidAt": null
}
```

- O QR Code é desenhado pelo frontend a partir de `pix.copyPaste`; não há imagem hospedada pelo provedor.
- Com cartão, `card` traz apenas `brand` e `lastFourDigits`.
- `failureReason` usa valores neutros: `cardDeclined`, `insufficientFunds`, `authenticationFailed`, `expired`, `canceled`, `providerError`.

| Erro | Código |
| --- | --- |
| 400 | Campos ausentes ou inválidos, inclusive `cardToken` ausente com `card`. |
| 404 | Atendimento ou proposta inexistente, ou solicitante que não é o cliente participante. |
| 409 `payments.proposal_not_payable` | Proposta substituída, já aceita ou fora da situação `Pending`. |
| 409 `payments.charge_in_progress` | Já existe cobrança ativa para a proposta; a resposta informa `activeChargeId`. |
| 409 `payments.recipient_inactive` | O artista não pode receber no momento. |
| 409 `payments.amount_out_of_range` | Valor fora dos limites do ponto 22. |
| 503 `payments.provider_unavailable` | Provedor indisponível; nada foi cobrado e a proposta foi liberada. |
| 503 `payments.dependency_unavailable` | Engagements ou Identity indisponível; nada foi cobrado. |

**GET `/api/v1/payments/charges/{chargeId}`** — cliente e artista participantes do atendimento. O artista vê valores e situação, sem `card` nem `pix`. Terceiros: 404.

**GET `/api/v1/payments/charges?engagementId={id}`** — participantes; paginação por cursor da decisão 0005, ordem decrescente de criação.

**POST `/api/v1/payments/charges/{chargeId}/cancellation`** — somente o cliente, com a cobrança em `pending`. Cancela no provedor e libera a proposta, para trocar o meio de pagamento. Cobrança já paga: 409 `payments.charge_not_cancelable`.

## Notificações do provedor

**POST `/api/v1/payments/notifications/pagarme`** — publicada pelo Gateway sem sessão de usuário, sem CSRF e com limite de requisições e de tamanho do corpo.

1. Verifica a autenticidade pelo mecanismo que o Pagar.me indicar na contratação, já que a v5 não o documenta (avaliação do ponto 10 da decisão). Falha: 401, sem gravar nada. Mesmo autenticado, o corpo é só um aviso: nenhum estado é aplicado a partir dele.
2. Grava o identificador do evento do provedor no Inbox e responde 200. Evento repetido: 200 sem novo efeito. Tipos desconhecidos: 200 e registro para diagnóstico.
3. Fora da requisição, reconsulta a cobrança na API do provedor e aplica o estado consultado, não o recebido.

Uma futura rota `/api/v1/payments/notifications/stripe` segue as mesmas etapas com o adaptador do Stripe, verificando a assinatura HMAC-SHA256 do cabeçalho `Stripe-Signature`.

## Rotas técnicas

### Reserva da proposta para pagamento (Engagements)

**PUT `/api/v1/internal/engagements/{engagementId}/proposals/{proposalId}/payment-hold`** — `inklink-payments` com `engagements.payment-hold.write`.

```json
{ "chargeId": "0199ed27-0000-7000-8000-000000000020", "clientId": "0199ed27-0000-7000-8000-000000000005" }
```

- Engagements valida que `clientId` é o cliente participante e que a proposta é a vigente em `Pending`, e a coloca em `PaymentPending` vinculada a `chargeId`, sob o mesmo bloqueio local usado na apresentação e no aceite.
- 200 com `engagementId`, `proposalId`, `clientId`, `artistAccountId`, `amount`, `currency` e `revision`. Repetir com o mesmo `chargeId` devolve o mesmo resultado.
- Erros: 404 (atendimento ou proposta inexistente, ou cliente não participante); 409 `engagements.proposal_not_payable`; 409 `engagements.proposal_payment_in_progress` (outra cobrança já reservou a proposta).

**DELETE `/api/v1/internal/engagements/{engagementId}/proposals/{proposalId}/payment-hold/{chargeId}`** — mesmo cliente e escopo. Devolve a proposta a `Pending` se ela estiver reservada por esse `chargeId`; caso contrário, 204 sem efeito. Usada quando a cobrança falha antes de qualquer evento; o evento `payments.charge-failed.v1` garante a liberação se esta chamada falhar.

### Situação do recebedor (Payments)

**GET `/api/v1/internal/recipients/{artistAccountId}/status`** — `inklink-engagements` com `payments.recipient-status.read`. 200 com `artistAccountId`, `status` e `canReceive`. Artista sem cadastro: 200 com `notStarted` e `canReceive: false`. Engagements chama esta rota ao apresentar proposta; indisponibilidade resulta em 503 sem criar proposta.

## Eventos

Exchange direto durável `inklink.payments.events.v1`, envelope v1 da decisão 0010 (`messageId`, `type`, `schemaVersion`, `occurredAt`, `correlationId`, `causationId`, `traceParent` opcional). Publicação pela Outbox na mesma transação da mudança de estado. Os eventos não carregam nomes, dados de cartão, Pix, documentos ou dados bancários.

**`payments.charge-paid.v1`** — routing key `payment.charge-paid`. Consumidor: Engagements; Finance, se o ponto 4 for aprovado.

```json
{
  "chargeId": "0199ed27-0000-7000-8000-000000000020",
  "engagementId": "0199ed27-0000-7000-8000-000000000004",
  "proposalId": "0199ed27-0000-7000-8000-000000000010",
  "clientId": "0199ed27-0000-7000-8000-000000000005",
  "artistAccountId": "0199ed27-0000-7000-8000-000000000002",
  "method": "pix",
  "amount": { "total": 800.00, "platformFee": 80.00, "artistShare": 720.00, "currency": "BRL" },
  "feeBasisPoints": 1000,
  "paidAt": "2026-12-09T15:05:00Z"
}
```

Engagements conclui o aceite apenas se a proposta estiver em `PaymentPending` com o mesmo `chargeId`: proposta `Accepted` com `acceptedAt = paidAt` e atendimento `Agreed`. Repetição não muda nada. Divergência é erro de contrato enviado a diagnóstico, porque Payments só confirma cobranças que mantêm a reserva.

**`payments.charge-failed.v1`** — routing key `payment.charge-failed`. Consumidor: Engagements.

```json
{
  "chargeId": "0199ed27-0000-7000-8000-000000000020",
  "engagementId": "0199ed27-0000-7000-8000-000000000004",
  "proposalId": "0199ed27-0000-7000-8000-000000000010",
  "status": "expired",
  "failedAt": "2026-12-09T15:30:00Z"
}
```

`status` é `refused`, `expired`, `canceled` ou `failed`. Engagements devolve a proposta a `Pending` se ainda estiver reservada por esse `chargeId`; caso contrário, nada muda.

**`payments.charge-refunded.v1`** — reservado. Campos e consumidores definidos com os pontos 1 e 4 da decisão.

## Mudanças em contratos existentes

- **Aceite direto:** PUT `/api/v2/engagements/{id}/proposals/{proposalId}/acceptance` passa a responder 410 `engagements.direct_acceptance_retired`, indicando POST `/api/v1/payments/charges`.
- **Estado `PaymentPending`:** aparece nas representações de proposta (v2) e de atendimento (v3) e em `proposalState` do contrato técnico `scheduling-context`. Agenda o trata como proposta não aceita (ponto 15). O website é o único consumidor público e migra junto; os aplicativos móveis ainda não existem. Por isso não há período de coexistência, como na retirada da escrita por URL da decisão 0018.
- **Apresentação de proposta:** passa a responder 409 `engagements.artist_cannot_receive` quando o recebedor do artista não está ativo, e 503 quando Payments está indisponível.
