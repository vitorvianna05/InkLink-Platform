# Decisão 0022 — Monetização por taxa sobre a transação com Pagar.me

**Tarefa:** T10.27 ([issue #5](https://github.com/vitorvianna05/InkLink-Platform/issues/5)); orienta P15 (T15.01–T15.06). **Situação:** escolhas da primeira seção aprovadas pelo responsável em 09/12/2026. Na mesma data o responsável aprovou as propostas técnicas, inclusive os pontos 10–14 e as propostas iniciais dos pontos 2, 15 e 16, e decidiu os pontos 17, 20 e 22. A implementação segue em P15; os demais pontos em aberto continuam pendentes para as tarefas que dependem deles.

## Contexto

`requirements.md`, `spec.md` e `architecture.md` previam cobrança da plataforma, por taxa sobre a transação ou por assinatura, com modelo, contexto responsável e provedor definidos em decisão própria. A proposta tem descrição e valor em reais, e o aceite torna o atendimento `Agreed` sem criar reserva, receita ou pagamento ([decisão 0009](0009-p04-engagements.md)). Finance mantém lançamentos gerenciais do artista e não processa cobrança ([decisão 0014](0014-p08-finance.md)).

Para a cobrança por transação, o provedor precisa dividir cada pagamento (split) entre a plataforma e o artista, para que a InkLink não receba e repasse o dinheiro de terceiros. Foram consideradas as alternativas com split e Pix no Brasil: Stripe Connect, Pagar.me, Mercado Pago, Asaas, Iugu, Zoop e Adyen for Platforms; para assinatura, também Vindi e Efí.

O responsável escolheu a cobrança por transação com Pagar.me e pediu que a estrutura facilite uma eventual migração para o Stripe.

## Escolhas aprovadas

- **Modelo:** taxa sobre a transação. A cobrança por assinatura fica fora desta decisão.
- **Taxa:** 10% do valor total da tatuagem, que é o valor da proposta aceita. O artista recebe os 90% restantes.
- **Momento do pagamento:** o cliente paga 100% do valor ao aceitar a proposta. O aceite só se conclui com o pagamento confirmado.
- **Tarifas do provedor:** a InkLink arca com as tarifas do Pagar.me (cartão e Pix), que saem dos seus 10%. O artista recebe exatamente 90% do valor da proposta.
- **Meios de pagamento:** Pix e cartão de crédito à vista. Parcelamento e boleto ficam fora da primeira entrega.
- **Provedor:** Pagar.me, com split entre o recebedor da plataforma e o recebedor do artista.
- **Contexto responsável:** novo serviço Payments, o sétimo do backend.
- **Portabilidade:** trocar o Pagar.me pelo Stripe não pode exigir mudanças no domínio, nos contratos públicos, nos eventos nem nos fluxos dos outros serviços.

## Avaliação do Stripe e motivo da escolha

Levantamento feito em 09/12/2026 na documentação pública dos dois provedores (ponto 10). Tarifas, prazos e disponibilidade mudam com frequência e devem ser confirmados com os provedores na contratação. "Não publicado" significa que a informação não aparece nas páginas oficiais consultadas.

| Critério | Pagar.me (API v5) | Stripe no Brasil |
| --- | --- | --- |
| Divisão do pagamento | Split nativo por pagamento, em valor fixo ou percentual, com opções para atribuir tarifas, resto da divisão e chargeback a um recebedor. Disponível apenas para clientes PSP. | Cobrança com destino (`transfer_data`) e `application_fee_amount`; tarifas e chargeback ficam com a plataforma. |
| Disponibilidade para plataforma brasileira | Produto local, com recebedores brasileiros. | Connect com contas conectadas brasileiras aparece como "disponível em prévia". Os tipos Standard, Express e Custom são legados; a recomendação atual é Accounts v2. |
| Pix com divisão | Suportado. Validade configurável. | Suportado em cobranças com destino. Validade de 60 segundos a 14 dias. No extrato do cliente, o recebedor aparece como Ebanx. Limite padrão de cerca de US$ 3.000 por pagamento Pix. |
| Tarifas | Não publicadas; sob consulta. | Publicadas: cartão nacional 3,99% + R$ 0,39 e Pix 1,19%; Connect com preços definidos pela plataforma: R$ 6 por conta ativa ao mês, mais 0,25% + R$ 0,67 por repasse. A página do Connect cita "a partir de 3,99% + R$ 0,50", o que diverge. |
| Prazo de recebimento | Não publicado em D+X. Repasse ao recebedor diário, semanal ou mensal, e antecipação configurável no recebedor. | Cartão nacional em 30 dias e Pix em 2 dias; repasses diários. Antecipação por parceiro. |
| Cadastro do recebedor | API de recebedores com dados de pessoa física ou jurídica e conta bancária; prova de vida por link hospedado que expira em 20 minutos. | Cadastro hospedado por Account Links; requisitos de verificação para contas brasileiras reforçados em 07/2026. |
| Cartão e escopo PCI | Tokenização no navegador (`tokenizecard.js`, token de uso único válido por 60 segundos) ou checkout hospedado. Divisão dentro do checkout hospedado não confirmada. | Checkout e Elements com escopo SAQ A, segundo o próprio Stripe. |
| Autenticidade das notificações | Mecanismo não documentado nas páginas da v5. Reenvio configurável. | Assinatura HMAC-SHA256 no cabeçalho `Stripe-Signature`; reenvios por até 3 dias. |
| Idempotência | Cabeçalho `Idempotency-key` citado em artigo de 2023, ausente da referência v5; campo `code` próprio no pedido. | `Idempotency-Key` documentado em todas as criações; `metadata` para código próprio. |
| Reembolso com divisão | Estorno total ou parcial documentado; reversão da divisão não documentada na v5. | `reverse_transfer` e `refund_application_fee` documentados. |
| Ambiente de testes | Chaves de teste; o simulador de Pix não funciona com split. | Sandbox com Pix simulável. |

**Motivo da escolha do Pagar.me:**

- O Connect do Stripe para plataformas e contas brasileiras ainda está em prévia, e o modelo de contas está em transição para o Accounts v2.
- O split do Pagar.me atende diretamente às escolhas aprovadas: taxa em valor fixo, tarifas e resto da divisão com a plataforma e chargeback atribuível a um recebedor definido.
- No Stripe, o cartão nacional é recebido em 30 dias e a antecipação depende de parceiro; no Pagar.me, repasse e antecipação são configurados no próprio recebedor.
- No Stripe, o Pix aparece com o nome Ebanx no extrato do cliente e tem limite padrão de cerca de US$ 3.000 por pagamento, o que pode não cobrir tatuagens de valor alto.

**O que o Pagar.me precisa esclarecer na contratação (ponto 8):** enquadramento como PSP para usar o split; tarifas de Pix, cartão, repasse e antecipação; prazos de recebimento; mecanismo de autenticidade das notificações; suporte ao cabeçalho de idempotência na v5 e consulta de pedido pelo `code`; como o estorno reverte a divisão; limites de valor; e forma de testar Pix com split, já que o simulador não o suporta. Nesses pontos o Stripe é hoje melhor documentado, o que reforça manter a porta neutra para a migração.

**Efeitos no desenho:**

- Como a autenticidade das notificações do Pagar.me não está documentada, o corpo da notificação é tratado apenas como aviso: o estado aplicado sempre vem da reconsulta ao provedor (já previsto). A rota usa ainda o mecanismo que o Pagar.me indicar na contratação.
- Sem idempotência documentada na v5, a proteção contra cobrança duplicada continua sendo o registro em `processing` com código próprio e a consulta antes de qualquer nova tentativa.
- O token do cartão vale 60 segundos e uma única vez: o frontend o gera imediatamente antes de chamar a criação da cobrança.
- O link de prova de vida expira em 20 minutos: a rota `verification-link` gera um novo sempre que necessário.
- O Pagar.me permite transacionar com o recebedor ainda em cadastro, mas a proposta mantém a exigência de recebedor ativo para apresentar propostas.

**Fontes:** [split](https://docs.pagar.me/reference/split-1), [criar pedido](https://docs.pagar.me/reference/criar-pedido-2), [Pix](https://docs.pagar.me/reference/pix-2), [tokenizecard](https://docs.pagar.me/docs/tokenizecard), [checkout](https://docs.pagar.me/docs/checkout-about), [recebedores](https://docs.pagar.me/docs/recebedores-2), [criar recebedor](https://docs.pagar.me/reference/criar-recebedor-1), [prova de vida](https://docs.pagar.me/page/api-v5-adição-do-fluxo-de-prova-de-vida), [webhooks](https://docs.pagar.me/docs/webhooks), [cancelar cobrança](https://docs.pagar.me/reference/cancelar-cobrança), [simulador Pix](https://docs.pagar.me/docs/simulador-pix), [antecipações](https://docs.pagar.me/docs/antecipações) e [preços](https://pagar.me/precos) do Pagar.me; [como o Connect funciona](https://docs.stripe.com/connect/how-connect-works), [tipos de conta](https://docs.stripe.com/connect/accounts), [cobranças com destino](https://docs.stripe.com/connect/destination-charges), [Pix](https://docs.stripe.com/payments/pix), [PCI](https://stripe.com/guides/pci-compliance), [preços](https://stripe.com/br/pricing), [preços do Connect](https://stripe.com/br/connect/pricing), [prazos no Brasil](https://support.stripe.com/questions/brazil-specific-payout-schedule-and-payment-availability?locale=pt-BR), [antecipação](https://support.stripe.com/questions/partner-based-brazil-anticipations?locale=pt-BR), [webhooks](https://docs.stripe.com/webhooks) e [idempotência](https://docs.stripe.com/api/idempotent_requests) do Stripe.

## Propostas aprovadas

Aprovadas pelo responsável em 09/12/2026.

### Serviço Payments

- `InkLink.Payments` segue as quatro camadas dos demais serviços, com banco, credenciais e migrações próprios, Outbox e Inbox idempotente. As APIs públicas ficam em `/api/v1/payments` pelo Gateway; o website as usa pelo BFF, com CSRF e `Idempotency-Key`.
- Payments é dono da conta de recebimento do artista (recebedor), das cobranças, da divisão entre taxa e parte do artista, das tentativas, dos reembolsos e das notificações do provedor.
- Payments não é dono da proposta nem do aceite (Engagements), dos lançamentos gerenciais (Finance) nem das reservas (Scheduling). Relaciona-se com eles por contratos e eventos, sem acesso a bancos alheios.
- A chave secreta do provedor existe apenas no Payments. Os frontends recebem, no máximo, a chave pública usada para tokenizar o cartão.

### Cálculo da taxa

- Valores em centavos (inteiros). A taxa vigente fica na configuração em pontos-base (`Payments:PlatformFeeBasisPoints = 1000`, isto é, 10%).
- Cada cobrança guarda a taxa aplicada, o valor total, a taxa da plataforma e a parte do artista. Mudar a taxa não altera cobranças existentes.
- Taxa = valor total × 10%, arredondada ao centavo mais próximo (metade para cima). Parte do artista = valor total − taxa, para que a soma feche sempre com o total. Exemplos: R$ 800,00 → R$ 80,00 e R$ 720,00; R$ 1.234,55 → R$ 123,46 e R$ 1.111,09.
- O valor total vem da proposta registrada em Engagements, por contrato interno, e nunca do navegador ou do aplicativo.
- A InkLink calcula os valores e os envia ao provedor como quantias absolutas, não como percentuais do provedor. Assim, qualquer provedor produz o mesmo resultado.

### Recebedor do artista

- Antes de receber pagamentos, o artista cadastra sua conta de recebimento: dados cadastrais (CPF ou CNPJ) e conta bancária são enviados ao provedor, e a verificação de identidade (KYC) usa o fluxo do provedor, de preferência hospedado por ele.
- Payments guarda apenas a referência do provedor, a situação (pendente, em análise, ativo, recusado ou suspenso) e dados mascarados para exibição. Dados bancários completos não são guardados nem registrados em logs.
- Apresentar proposta exige recebedor ativo: Engagements consulta a situação em Payments por contrato interno técnico. Se Payments estiver indisponível, a apresentação responde 503 sem criar proposta.
- O Estúdio do artista no website mostra a situação do recebedor e o caminho para concluí-lo.

### Aceite com pagamento

O aceite direto da [decisão 0009](0009-p04-engagements.md) é substituído por este fluxo:

1. O cliente escolhe Pix ou cartão e aciona "Aceitar e pagar" na proposta vigente.
2. Payments pede a Engagements, por contrato interno, a reserva da proposta para pagamento. Engagements valida que o solicitante é o cliente participante e que a proposta é a vigente `Pending`; a proposta passa a `PaymentPending` e não pode ser substituída enquanto estiver nesse estado. A resposta traz o valor e o artista.
3. Payments cria a cobrança no provedor com a divisão calculada e um código próprio idempotente.
   - **Pix:** devolve o QR Code e o código copia e cola, válidos por 30 minutos.
   - **Cartão:** usa o token gerado no navegador ou no aplicativo pelo componente do provedor. Os dados do cartão nunca passam pelo BFF, pelo Gateway ou pelos serviços.
4. A confirmação chega por notificação do provedor. Payments verifica a autenticidade, reconsulta a cobrança na API do provedor antes de aplicar a mudança e registra o identificador do evento no Inbox, para que repetições e notificações fora de ordem não alterem o resultado. Com o pagamento confirmado, Payments publica `payments.charge-paid.v1` pela Outbox.
5. Engagements consome o evento e conclui o aceite: a proposta passa a `Accepted` e o atendimento a `Agreed`. Conversa, agenda e encerramento continuam como hoje. O aceite continua não reservando horário.
6. Recusa, expiração ou cancelamento geram `payments.charge-failed.v1`; Engagements devolve a proposta a `Pending`, e o cliente pode tentar de novo. Existe no máximo uma cobrança ativa por proposta.
7. Um pagamento confirmado para uma proposta que não está mais em `PaymentPending` é reembolsado integralmente e registrado para diagnóstico.

- O website distingue aguardando pagamento, pago, recusado e expirado. Recarregar a página consulta o estado no backend; o navegador nunca presume sucesso.
- A retirada do aceite direto é incompatível e segue a [decisão 0005](0005-api-conventions.md): a rota antiga responde 410 com orientação de migração. Atendimentos aceitos antes da cobrança existem apenas em dados sintéticos e não recebem cobrança.

### Portabilidade para o Stripe

- **Porta neutra e segregada em Application:**
  - `IPaymentRecipientGateway`: criar e consultar o recebedor e obter o endereço de verificação.
  - `IPaymentChargeGateway`: criar cobrança Pix ou cartão, consultar, cancelar e reembolsar.
  - `IPaymentNotificationTranslator`: validar a notificação do provedor e traduzi-la para um comando interno.
- O adaptador Pagar.me fica em Infrastructure. Um adaptador Stripe entra ao lado dele, sem alterar Domain ou Application.
- Domínio, contratos públicos, eventos e telas não usam nomes, identificadores, estados ou códigos de erro do provedor. Cada adaptador converte os estados do provedor para os estados internos.
- Cada recebedor e cada cobrança registram o provedor e o identificador externo. Novas cobranças usam o provedor configurado em `Payments:Provider`; cobranças anteriores continuam atendidas pelo adaptador de origem (notificações e reembolsos), de modo que os dois adaptadores coexistam durante uma transição.
- Notificações têm rota por provedor (`/api/v1/payments/notifications/pagarme` e, no futuro, `/stripe`), públicas no Gateway, sem sessão de usuário, com autenticidade verificada e limite de requisições.
- Uma mesma suíte de testes de contrato valida cada adaptador. Em Development e Testing há um adaptador simulado (`Simulated`), como o simulador de SMS da decisão 0020; o sandbox do provedor valida a integração real com chaves de teste.
- Nos frontends, a tokenização do cartão fica isolada em um módulo do canal, trocado com a chave pública por configuração. As demais telas usam apenas a API do Payments.

| Conceito InkLink | Pagar.me | Stripe (referência para a migração) |
| --- | --- | --- |
| Recebedor do artista | Recebedor (recipient) | Conta conectada do Connect (Accounts v2) |
| Cobrança | Pedido com cobrança (order/charge) | PaymentIntent |
| Taxa da plataforma | Regra de split com valor fixo para a InkLink | `application_fee_amount` em cobrança com destino (destination charge) |
| Tarifas com a InkLink | Opção do split que atribui as tarifas ao recebedor da plataforma | Comportamento padrão das cobranças com destino |
| Cartão tokenizado | Token de cartão gerado no cliente | PaymentMethod gerado pelo Stripe Elements |
| Confirmação | Webhook | Webhook assinado |
| Reembolso | Cancelamento ou estorno da cobrança | Refund com reversão da transferência e da taxa, conforme a política |

A correspondência é uma referência de desenho. Em 09/12/2026 o Connect para contas brasileiras estava em prévia (seção "Avaliação do Stripe e motivo da escolha"); disponibilidade, Pix e recursos devem ser confirmados com o Stripe quando houver decisão de migrar.

### Segurança e privacidade

- Chaves do provedor separadas por ambiente (RNF08). Fora de produção só existem chaves de teste ou o simulador.
- O InkLink não guarda dados de cartão; no máximo, bandeira e quatro últimos dígitos informados pelo provedor, para exibição.
- Logs não registram tokens de cartão, chaves, dados bancários nem documentos completos.
- O cliente consulta apenas as próprias cobranças. O artista consulta as cobranças dos seus atendimentos (valor total, taxa, parte do artista e situação), sem dados de pagamento do cliente.

### Contratos

Rotas públicas e técnicas, credenciais, estados, eventos e mudanças em contratos existentes estão em [contracts/p15-payments.md](../contracts/p15-payments.md), proposto junto com esta decisão (ponto 13).

### Estados e falhas da cobrança

- Estados internos, com as transições da tabela dos contratos: `processing` (resposta do provedor ainda não recebida ou desconhecida), `pending`, `paid`, `refused`, `expired`, `canceled`, `failed` (erro definitivo ao criar; nada cobrado), `refunded` e `disputed`. Uma transição nunca volta a um estado anterior.
- Validade: Pix por 30 minutos; cartão pendente de autenticação por 15 minutos.
- A cobrança é gravada em `processing`, com seu código próprio, antes da chamada ao provedor. Assim, uma falha no meio do caminho sempre deixa um registro a reconciliar.
- **Erro definitivo do provedor** (dados rejeitados, recebedor bloqueado): a cobrança vai a `failed`, Payments libera a reserva da proposta em Engagements de forma síncrona e publica `payments.charge-failed.v1`, que garante a liberação se a chamada síncrona falhar.
- **Resultado desconhecido** (tempo esgotado ou conexão interrompida depois do envio): a cobrança fica em `processing` e a proposta continua reservada. Payments consulta o provedor pelo código próprio antes de qualquer nova tentativa; só cria outra cobrança no provedor se a consulta confirmar que a primeira não existe. O cliente recebe a cobrança em `processing` e acompanha a situação.
- **Provedor indisponível antes do envio:** 503 `payments.provider_unavailable`, cobrança em `failed` e proposta liberada.
- **Engagements ou Identity indisponíveis:** 503 sem cobrança no provedor.
- **Pagamento confirmado para cobrança já encerrada como falha** (por exemplo, uma cobrança que o provedor só registrou depois de a reconciliação considerá-la inexistente): Payments mantém o estado terminal, reembolsa integralmente o valor e registra o caso para diagnóstico, sem publicar `payments.charge-paid.v1`.

### Reconciliação

- **Rotina periódica no Payments, a cada 5 minutos:**
  - cobranças em `processing` há mais de 2 minutos são consultadas no provedor pelo código próprio; sem registro no provedor depois de 15 minutos, vão a `failed` e liberam a proposta;
  - cobranças em `pending` com validade vencida há mais de 2 minutos são consultadas e levadas ao estado informado pelo provedor;
  - o resultado é aplicado pelo mesmo caso de uso idempotente das notificações, com o mesmo controle de transições.
- **Proposta presa em `PaymentPending`:** com a rotina acima, toda cobrança chega a um estado terminal. Como proteção extra, Engagements lista em diagnóstico as propostas reservadas há mais de 1 hora, e a Outbox de Payments mantém a quarentena e o reprocessamento individual já usados nos demais serviços.
- **Relatório diário de divergências:** compara as cobranças do dia no Payments com a listagem do provedor (estado e valores, inclusive taxa e parte do artista) e registra divergências para a operação (ponto 19).
- **Repasses:** os pagamentos e transferências ao artista informados pelo provedor são conferidos com a soma de `artistShare` das cobranças pagas. O cronograma esperado depende do ponto 3.

### Papel da InkLink na venda

- **Proposta:** a InkLink atua como intermediária. O artista é o prestador do serviço de tatuagem e define o preço na proposta; a InkLink oferece a plataforma e cobra a taxa de 10% pela intermediação. O split envia a parte do artista diretamente ao recebedor dele, e a InkLink não recebe nem repassa o valor do serviço.
- **Consequências da proposta:**
  - **Fiscal (ponto 5):** a InkLink emite nota sobre a sua taxa; a nota do serviço de tatuagem é responsabilidade do artista.
  - **Contestação (ponto 2):** a InkLink responde perante o provedor, por ser a titular da cobrança, e a recuperação junto ao artista fica regulada nos termos de uso.
  - **Termos de uso (ponto 6):** descrevem a InkLink como intermediária, o artista como prestador e a taxa cobrada.
- **Limite:** mesmo como intermediária, a extensão da responsabilidade da InkLink perante o consumidor deve ser confirmada com assessoria jurídica antes da publicação em produção.

## Pontos em aberto

Devem ser decididos antes das tarefas que dependem deles. Os pontos 1–9 vieram da decisão inicial; os pontos 10–22 foram acrescentados em 09/12/2026, depois da comparação desta decisão com a T10.27 e com os critérios de aceite da issue #5. Em 09/12/2026 o responsável aprovou os pontos 10–14 e as propostas iniciais dos pontos 2, 15 e 16, e decidiu os pontos 17, 20 e 22; os demais continuam em aberto.

### Políticas de produto e contratação

1. **Reembolso e cancelamento:** desistência do cliente antes da sessão, desistência do artista e ausência; se a taxa de 10% é devolvida; tratamento do direito de arrependimento do Código de Defesa do Consumidor, a confirmar com assessoria jurídica.
2. **Contestação (chargeback):** quem responde perante o provedor e como o valor é recuperado do artista. Proposta inicial: a InkLink responde perante o provedor, como no padrão das cobranças com destino do Stripe, e a recuperação fica regulada nos termos de uso. **Aprovada em 09/12/2026**; o fluxo operacional da contestação segue para a T15.05, e o texto dos termos para o ponto 6.
3. **Repasse ao artista:** seguir o cronograma de recebimento do provedor ou reter o valor até a sessão concluída; antecipação de recebíveis.
4. **Finance:** lançar automaticamente a parte do artista como receita de origem "plataforma", sem duplicidade, ou manter os lançamentos apenas manuais.
5. **Fiscal:** emissão de nota sobre a taxa da InkLink e responsabilidades fiscais do artista, com assessoria contábil.
6. **Termos de uso:** incluir taxa, momento do pagamento, reembolso e contestação no texto definitivo, hoje provisório (decisão 0020).
7. **Antifraude e autenticação do cartão (3DS):** recursos do Pagar.me a usar.
8. **Contratação:** conta empresarial no Pagar.me com split habilitado (o split exige enquadramento como PSP), recebedor da plataforma e tarifas negociadas, além dos esclarecimentos listados na seção "Avaliação do Stripe e motivo da escolha".
9. **Aplicativos:** confirmar nas regras da App Store e do Google Play que o pagamento de serviço presencial pode usar o provedor próprio, sem compra integrada da loja, antes de P12 e P13.

### Exigidos pela issue #5 (impedem concluir a T10.27)

10. **Avaliação do Stripe e motivo da escolha:** registrada na seção "Avaliação do Stripe e motivo da escolha", com levantamento de 09/12/2026. **Aprovada em 09/12/2026.** Os valores devem ser confirmados com os provedores na contratação.
11. **Reconciliação:** detalhada na seção "Reconciliação" das propostas. **Aprovada em 09/12/2026.**
12. **Estados e falhas da cobrança:** detalhados na seção "Estados e falhas da cobrança" das propostas e na tabela de estados dos [contratos](../contracts/p15-payments.md). **Aprovados em 09/12/2026.**
13. **Contratos:** registrados em [contracts/p15-payments.md](../contracts/p15-payments.md). **Aprovados em 09/12/2026.** O mecanismo de autenticação das notificações do Pagar.me depende da avaliação do ponto 10.
14. **Papel da InkLink na venda:** proposta na seção "Papel da InkLink na venda": intermediária, com o artista como prestador do serviço. **Aprovada em 09/12/2026**; a confirmação jurídica indicada na própria seção continua exigida antes da publicação em produção (T10.29).

### Efeitos em fluxos já implementados (antes da T15.03)

15. **Agenda:** pela [decisão 0011](0011-p06-scheduling.md), o artista só confirma reserva com proposta aceita, e o contrato `scheduling-context` expõe `proposalState`, que passará a ter o valor `PaymentPending`. Falta também relacionar o valor pago com o valor de referência da reserva, o valor da sessão concluída e o indicador "valor agendado" do Finance. Proposta inicial: Agenda trata `PaymentPending` como proposta não aceita e continua exigindo `Accepted`; a relação entre os valores é decidida junto com o ponto 4. **Aprovada em 09/12/2026.**
16. **Encerramento (P07):** falta definir se é possível encerrar um atendimento com pagamento pendente e o que acontece com um atendimento pago encerrado sem nenhuma sessão, já que qualquer participante encerra sem aprovação do outro ([decisão 0013](0013-p07-lifecycle.md)). Proposta inicial: o encerramento é recusado enquanto houver cobrança pendente; atendimento pago encerrado sem sessão segue a política de reembolso do ponto 1. **Aprovada em 09/12/2026:** com a proposta vigente em `PaymentPending`, o encerramento responde 409 `engagements.payment_pending`.
17. **Valor alterado depois do aceite:** a proposta não pode ser editada depois do aceite. Se a tatuagem crescer ou exigir mais sessões, não há como cobrar a diferença pela plataforma, e o valor extra seria pago por fora, sem a taxa. Falta definir se haverá proposta complementar com nova cobrança. **Decidido em 09/12/2026:** fora da primeira entrega. A P15 cobra apenas a proposta aceita; uma eventual proposta complementar terá decisão própria.
18. **Pagamento por fora da plataforma:** cliente e artista podem combinar o pagamento direto pelo chat. Falta definir a política nos termos de uso (ponto 6) e se a interface orienta as partes.

### Operação, segurança e dados

19. **Quem opera:** falta definir quem faz reembolsos manuais, acompanha contestações e investiga cobranças com problema, e por qual meio: painel Admin no website ou ferramenta operacional, como a `InkLink.Identity.Admin`. Qualquer escrita continua autorizada no serviço.
20. **Escopo de segurança de cartão (PCI DSS):** falta escolher entre:
    - **cartão digitado na página da InkLink** com o script de tokenização do Pagar.me, que torna a página de pagamento sujeita aos requisitos do PCI DSS 4.0 sobre controle e integridade dos scripts carregados;
    - **checkout ou campos hospedados pelo provedor**, que reduzem esse escopo.

    No Pagar.me, a tokenização na própria página usa o `tokenizecard.js`, e o checkout hospedado existe, mas não foi confirmado se aceita split. Em qualquer caso, a publicação do website precisa de uma política de segurança de conteúdo (CSP), que o `Caddyfile` atual não define.

    **Decidido em 09/12/2026:** cartão digitado na página da InkLink com o `tokenizecard.js`, carregado apenas pelo módulo de tokenização do website. A publicação do website passa a ter CSP que limita scripts e conexões ao próprio site e ao domínio de tokenização do Pagar.me. Na implementação (T15.04), o script vem de `checkout.pagar.me` e envia o cartão a `api.mundipagg.com`, a API de tokens do Pagar.me, e as imagens de bandeira vêm de `checkout.mundipagg.com`; a CSP libera esses hosts. A confirmação com o script real, inclusive se a autenticação 3-D Secure exige `frame-src`, fica na T15.06.
21. **Dados pessoais (LGPD) e retenção:** falta definir a finalidade e o prazo de guarda do CPF ou CNPJ do artista e dos registros de cobrança (inclusive prazos fiscais), e o que acontece com o histórico de pagamentos quando uma conta é excluída.
22. **Valores mínimo e máximo:** a proposta aceita até R$ 9.999.999,99, mas o provedor tem limites próprios: o Pagar.me não os publica, e o Stripe aceita a partir de R$ 0,50, com Pix limitado por padrão a cerca de US$ 3.000 por pagamento. Não há valor mínimo: 10% de R$ 0,04 arredonda para R$ 0,00. Falta definir os limites da cobrança e, se necessário, ajustar o limite da proposta.

    **Decidido em 09/12/2026:** cobrança mínima de R$ 100,00 (`Payments:MinimumAmountCents = 10000`) e máxima igual ao limite atual da proposta, R$ 9.999.999,99, até o Pagar.me informar o seu limite na contratação (ponto 8). Para que nenhuma proposta fique impossível de pagar, Engagements recusa propostas novas abaixo de R$ 100,00.

## Consequências

- O backend passa a ter sete serviços. Gateway, BFF, Compose de desenvolvimento e ambiente de integração da P09 incluem Payments.
- O aceite deixa de ser imediato: Engagements ganha o estado `PaymentPending`, o contrato interno de reserva da proposta e o consumo dos eventos de Payments. Esta decisão revisa a decisão 0009 nesse ponto.
- O artista só apresenta propostas com recebedor ativo.
- Finance continua gerencial e sem cobrança; a eventual integração depende do ponto em aberto 4. A decisão 0014 não muda.
- Uma futura troca para o Stripe exige que os artistas verifiquem novamente seus recebedores, porque contas de recebimento não migram entre provedores. A migração terá plano próprio.
- A T10.27 foi concluída em 09/12/2026, com as propostas aprovadas e os pontos 10–14 resolvidos, que são os critérios de aceite da issue #5. Os pontos 15–17, exigidos antes da T15.03, e o ponto 20, exigido antes da T15.04, foram decididos na mesma data.
- A implementação fica em P15 (T15.01–T15.06) em `docs/tasks.md`. A prioridade de P15 em relação a P11–P13 será definida pelo responsável. Publicação em produção depende de T10.29.

## Referências

- [Requisitos](../requirements.md): RF10, RF17, RF25 e RF26; RNF04 e RNF08.
- [Arquitetura](../architecture.md): seções 4.3, 4.6, 4.8 e 8.7.
- [Contratos de Pagamentos — P15](../contracts/p15-payments.md).
- [Decisão 0005 — Convenções das APIs](0005-api-conventions.md).
- [Decisão 0009 — Atendimentos, propostas e aceite](0009-p04-engagements.md).
- [Decisão 0010 — Mensageria e conversas de P05](0010-p05-messaging.md).
- [Decisão 0011 — Agenda e reservas da P06](0011-p06-scheduling.md).
- [Decisão 0013 — Ciclo integrado de atendimento](0013-p07-lifecycle.md).
- [Decisão 0014 — Gestão financeira, sessões e dashboard](0014-p08-finance.md).
- [Decisão 0020 — Cadastro e confirmação de contato](0020-p10-registration.md).
