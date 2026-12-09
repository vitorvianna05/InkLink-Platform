# Decisão 0022 — Monetização por taxa sobre a transação com Pagar.me

**Tarefa:** T10.27 ([issue #5](https://github.com/vitorvianna05/InkLink-Platform/issues/5)); orienta P15 (T15.01–T15.06). **Situação:** escolhas da primeira seção aprovadas pelo responsável em 09/12/2026. As propostas técnicas e os pontos em aberto aguardam aprovação; nenhuma implementação de cobrança começa antes disso.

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

## Propostas a aprovar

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
| Recebedor do artista | Recebedor (recipient) | Conta conectada (Connect) |
| Cobrança | Pedido com cobrança (order/charge) | PaymentIntent |
| Taxa da plataforma | Regra de split com valor fixo para a InkLink | `application_fee_amount` em cobrança com destino (destination charge) |
| Tarifas com a InkLink | Opção do split que atribui as tarifas ao recebedor da plataforma | Comportamento padrão das cobranças com destino |
| Cartão tokenizado | Token de cartão gerado no cliente | PaymentMethod gerado pelo Stripe Elements |
| Confirmação | Webhook | Webhook assinado |
| Reembolso | Cancelamento ou estorno da cobrança | Refund com reversão da transferência e da taxa, conforme a política |

A correspondência é uma referência de desenho. Disponibilidade de Connect, Pix e recursos no Brasil deve ser confirmada com o Stripe quando houver decisão de migrar.

### Segurança e privacidade

- Chaves do provedor separadas por ambiente (RNF08). Fora de produção só existem chaves de teste ou o simulador.
- O InkLink não guarda dados de cartão; no máximo, bandeira e quatro últimos dígitos informados pelo provedor, para exibição.
- Logs não registram tokens de cartão, chaves, dados bancários nem documentos completos.
- O cliente consulta apenas as próprias cobranças. O artista consulta as cobranças dos seus atendimentos (valor total, taxa, parte do artista e situação), sem dados de pagamento do cliente.

## Pontos em aberto

Devem ser decididos antes das tarefas que dependem deles. Os pontos 1–9 vieram da decisão inicial; os pontos 10–22 foram acrescentados em 09/12/2026, depois da comparação desta decisão com a T10.27 e com os critérios de aceite da issue #5. As "propostas iniciais" também aguardam aprovação.

### Políticas de produto e contratação

1. **Reembolso e cancelamento:** desistência do cliente antes da sessão, desistência do artista e ausência; se a taxa de 10% é devolvida; tratamento do direito de arrependimento do Código de Defesa do Consumidor, a confirmar com assessoria jurídica.
2. **Contestação (chargeback):** quem responde perante o provedor e como o valor é recuperado do artista. Proposta inicial: a InkLink responde perante o provedor, como no padrão das cobranças com destino do Stripe, e a recuperação fica regulada nos termos de uso.
3. **Repasse ao artista:** seguir o cronograma de recebimento do provedor ou reter o valor até a sessão concluída; antecipação de recebíveis.
4. **Finance:** lançar automaticamente a parte do artista como receita de origem "plataforma", sem duplicidade, ou manter os lançamentos apenas manuais.
5. **Fiscal:** emissão de nota sobre a taxa da InkLink e responsabilidades fiscais do artista, com assessoria contábil.
6. **Termos de uso:** incluir taxa, momento do pagamento, reembolso e contestação no texto definitivo, hoje provisório (decisão 0020).
7. **Antifraude e autenticação do cartão (3DS):** recursos do Pagar.me a usar.
8. **Contratação:** conta empresarial no Pagar.me com split habilitado, recebedor da plataforma e tarifas negociadas.
9. **Aplicativos:** confirmar nas regras da App Store e do Google Play que o pagamento de serviço presencial pode usar o provedor próprio, sem compra integrada da loja, antes de P12 e P13.

### Exigidos pela issue #5 (impedem concluir a T10.27)

10. **Avaliação do Stripe e motivo da escolha:** a issue pede que o Stripe seja avaliado como provedor, e `tasks.md` exige registrar alternativas e motivos. Falta comparar Pagar.me e Stripe em tarifas de Pix e cartão, prazo de recebimento, disponibilidade do Stripe Connect e do Pix para uma plataforma brasileira, cadastro e verificação do artista, contrato e suporte, e registrar por que o Pagar.me foi escolhido. Os valores devem ser confirmados com os provedores na data da avaliação.
11. **Reconciliação:** a reconsulta a cada notificação não cobre notificações perdidas. Proposta inicial:
    - rotina periódica no Payments que reconsulta no provedor as cobranças pendentes há mais de alguns minutos e aplica o resultado pelo mesmo caminho idempotente das notificações;
    - proteção contra proposta presa em `PaymentPending`: vencida a validade da cobrança sem confirmação, Payments consulta o provedor e publica a falha ou o pagamento;
    - relatório diário de divergências entre Payments e provedor, e conferência dos repasses aos artistas com os extratos do provedor.
12. **Estados e falhas da cobrança:** a decisão não enumera os estados nem as compensações. Proposta inicial:
    - estados internos: criada, pendente, paga, recusada, expirada, reembolsada e contestada, com as transições permitidas definidas no domínio;
    - erro definitivo do provedor ao criar a cobrança: Payments libera a proposta reservada em Engagements, que volta a `Pending`;
    - resultado desconhecido (tempo esgotado): Payments consulta o provedor pelo código próprio da cobrança antes de qualquer nova tentativa, sem criar uma segunda cobrança;
    - provedor indisponível: 503 ao cliente, sem cobrança criada e com a proposta liberada.
13. **Contratos:** os eventos e os contratos internos foram apenas nomeados. Falta registrar em `docs/contracts/`, seguindo a [decisão 0005](0005-api-conventions.md):
    - campos e versão de `payments.charge-paid.v1` e `payments.charge-failed.v1`, e o eventual evento de reembolso;
    - rota, credencial técnica (cliente e escopos do Payments, no padrão de `inklink-engagements`) e erros da reserva da proposta em Engagements e da consulta da situação do recebedor em Payments;
    - rotas públicas do Payments, códigos de erro e a nova versão da rota de aceite em Engagements;
    - o mecanismo concreto de autenticação das notificações do Pagar.me.
14. **Papel da InkLink na venda:** a issue pede que a decisão distinga a cobrança da plataforma do pagamento do serviço ao tatuador. Falta definir se a InkLink é intermediária (o artista vende a tatuagem e a InkLink cobra a taxa) ou vendedora do serviço. Isso determina a responsabilidade perante o consumidor, a emissão de notas (ponto 5) e quem responde por contestações (ponto 2). Proposta inicial: intermediária, com o artista como prestador do serviço.

### Efeitos em fluxos já implementados (antes da T15.03)

15. **Agenda:** pela [decisão 0011](0011-p06-scheduling.md), o artista só confirma reserva com proposta aceita, e o contrato `scheduling-context` expõe `proposalState`, que passará a ter o valor `PaymentPending`. Falta também relacionar o valor pago com o valor de referência da reserva, o valor da sessão concluída e o indicador "valor agendado" do Finance. Proposta inicial: Agenda trata `PaymentPending` como proposta não aceita e continua exigindo `Accepted`; a relação entre os valores é decidida junto com o ponto 4.
16. **Encerramento (P07):** falta definir se é possível encerrar um atendimento com pagamento pendente e o que acontece com um atendimento pago encerrado sem nenhuma sessão, já que qualquer participante encerra sem aprovação do outro ([decisão 0013](0013-p07-lifecycle.md)). Proposta inicial: o encerramento é recusado enquanto houver cobrança pendente; atendimento pago encerrado sem sessão segue a política de reembolso do ponto 1.
17. **Valor alterado depois do aceite:** a proposta não pode ser editada depois do aceite. Se a tatuagem crescer ou exigir mais sessões, não há como cobrar a diferença pela plataforma, e o valor extra seria pago por fora, sem a taxa. Falta definir se haverá proposta complementar com nova cobrança.
18. **Pagamento por fora da plataforma:** cliente e artista podem combinar o pagamento direto pelo chat. Falta definir a política nos termos de uso (ponto 6) e se a interface orienta as partes.

### Operação, segurança e dados

19. **Quem opera:** falta definir quem faz reembolsos manuais, acompanha contestações e investiga cobranças com problema, e por qual meio: painel Admin no website ou ferramenta operacional, como a `InkLink.Identity.Admin`. Qualquer escrita continua autorizada no serviço.
20. **Escopo de segurança de cartão (PCI DSS):** falta escolher entre:
    - **cartão digitado na página da InkLink** com o script de tokenização do Pagar.me, que torna a página de pagamento sujeita aos requisitos do PCI DSS 4.0 sobre controle e integridade dos scripts carregados;
    - **checkout ou campos hospedados pelo provedor**, que reduzem esse escopo.

    Em qualquer caso, a publicação do website precisa de uma política de segurança de conteúdo (CSP), que o `Caddyfile` atual não define.
21. **Dados pessoais (LGPD) e retenção:** falta definir a finalidade e o prazo de guarda do CPF ou CNPJ do artista e dos registros de cobrança (inclusive prazos fiscais), e o que acontece com o histórico de pagamentos quando uma conta é excluída.
22. **Valores mínimo e máximo:** a proposta aceita até R$ 9.999.999,99, mas o provedor tem limites próprios para Pix e cartão. Não há valor mínimo: 10% de R$ 0,04 arredonda para R$ 0,00. Falta definir os limites da cobrança e, se necessário, ajustar o limite da proposta.

## Consequências

- O backend passa a ter sete serviços. Gateway, BFF, Compose de desenvolvimento e ambiente de integração da P09 incluem Payments.
- O aceite deixa de ser imediato: Engagements ganha o estado `PaymentPending`, o contrato interno de reserva da proposta e o consumo dos eventos de Payments. Esta decisão revisa a decisão 0009 nesse ponto.
- O artista só apresenta propostas com recebedor ativo.
- Finance continua gerencial e sem cobrança; a eventual integração depende do ponto em aberto 4. A decisão 0014 não muda.
- Uma futura troca para o Stripe exige que os artistas verifiquem novamente seus recebedores, porque contas de recebimento não migram entre provedores. A migração terá plano próprio.
- A T10.27 só é concluída com as propostas aprovadas e os pontos 10–14 resolvidos, porque são critérios de aceite da issue #5. Os pontos 15–17 precisam estar decididos antes da T15.03, e o ponto 20 antes da T15.04.
- A implementação fica em P15 (T15.01–T15.06) em `docs/tasks.md`. A prioridade de P15 em relação a P11–P13 será definida pelo responsável. Publicação em produção depende de T10.29.

## Referências

- [Requisitos](../requirements.md): RF10, RF17, RF25 e RF26; RNF04 e RNF08.
- [Arquitetura](../architecture.md): seções 4.3, 4.6, 4.8 e 8.7.
- [Decisão 0005 — Convenções das APIs](0005-api-conventions.md).
- [Decisão 0009 — Atendimentos, propostas e aceite](0009-p04-engagements.md).
- [Decisão 0010 — Mensageria e conversas de P05](0010-p05-messaging.md).
- [Decisão 0011 — Agenda e reservas da P06](0011-p06-scheduling.md).
- [Decisão 0013 — Ciclo integrado de atendimento](0013-p07-lifecycle.md).
- [Decisão 0014 — Gestão financeira, sessões e dashboard](0014-p08-finance.md).
- [Decisão 0020 — Cadastro e confirmação de contato](0020-p10-registration.md).
