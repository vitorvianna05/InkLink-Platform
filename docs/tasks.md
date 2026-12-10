# Tarefas de implementação do InkLink

## 1. Objetivo e convenções

Este documento detalha o [plan.md](plan.md), com referência ao [requirements.md](requirements.md) e ao [architecture.md](architecture.md). A nova aplicação será criada do zero; o protótipo é referência de experiência e não uma implementação a migrar.

O backend .NET 10 tem prioridade nas etapas P00–P09. O website React será implementado após a validação do backend em P10. A base React Native e as entregas iOS e Android aparecem em P11–P13.

Cada linha abaixo é uma tarefa com ID estável, dependências diretas, entregável e aceite verificável. Os itens começam pendentes e são atualizados conforme as decisões e entregas forem verificadas. Criar este documento não inicia implementação ou seleciona ferramentas ainda em aberto.

- IDs seguem o formato `T00.01`, vinculado à etapa P00. Preservar os IDs ao revisar ou dividir tarefas e registrar relações de substituição quando necessário.
- As dependências exigem resultados disponíveis, não apenas arquivos criados. As referências documentais são entradas implícitas de todas as tarefas.
- Cada tarefa de decisão deve produzir registro revisável com contexto, alternativas, escolha e consequências. Uma política de produto não definida não deve ser presumida pelo implementador.
- Cada tarefa de implementação inclui testes proporcionais ao comportamento, atualização de contratos e configuração pertinente. Tarefas de verificação consolidam evidências e não adiam testes, autorização ou tratamento de falhas.
- Para concluir, marcar o checkbox e registrar evidência no item ou no sistema de acompanhamento: decisão revisada, teste, commit, revisão ou publicação conforme o caso. Código ou tela sem comportamento validado não basta.
- Responsável, estimativa e situação intermediária podem ser adicionados posteriormente. Nenhum prazo ou atribuição foi presumido.
- A sequência principal segue o plano. Trabalho independente pode ser antecipado quando suas dependências estiverem atendidas, preservando o marco backend antes de P10.
- Se uma tarefa não couber em uma entrega pequena, dividi-la antes da execução. Alterações devem manter coerência entre os documentos de SDD.

## 2. Etapas de backend

### P00 — Preparação e decisões mínimas

**Referências:** RNF01, RNF04, RNF07 e RNF08. **Marco:** M0. **Situação:** concluída; T00.01 a T00.07 verificadas no nível de decisão e revisão.

| ID / tarefa | Dependências | Entregável | Aceite e verificação |
| --- | --- | --- | --- |
| T00.01 — [x] Definir destino da nova solução | Nenhuma tarefa anterior | Caminho `C:\Users\INFIS001125\Documents\ChatGPT\InkLink-Platform`, repositório próprio `InkLink-Platform`, documentação em `docs/` e código em `src/`. | Decisão aprovada pelo responsável; pasta, separação e transferência do SDD verificadas. Git local independente inicializado. Repositório remoto criado no GitHub como `vitorvianna05/InkLink-Platform`. |
| T00.02 — [x] Definir organização e primeiro caso de uso | T00.01 | Estrutura por serviço em src/backend e frontends em src/frontends; nomes técnicos e camadas definidos; primeiro caso GetMyProfile em Identity. | Sugestões aprovadas pelo responsável. Entrada, saída, validação e execução controlada registradas em [decisão 0001](decisions/0001-organization.md). |
| T00.03 — [x] Selecionar persistência e migrações | T00.02 | PostgreSQL, EF Core 10 e Npgsql 10, bancos e migrações por serviço, proteção de intervalos na Agenda. | Proposta aprovada e registrada na [decisão 0002](decisions/0002-persistence.md). Testes de concorrência usarão PostgreSQL real na implementação. |
| T00.04 — [x] Selecionar autenticação e identidade | T00.02 | Keycloak, OIDC/OAuth 2.0, Authorization Code com PKCE, JWT nas APIs e BFF web. | Decisão aprovada e registrada em [decisão 0003](decisions/0003-authentication.md), incluindo identidade interna e autorização por serviço. |
| T00.05 — [x] Definir ferramentas locais e de testes | T00.03, T00.04 | SDK .NET 10, Compose, xUnit, WebApplicationFactory, Testcontainers PostgreSQL, ArchUnitNET, User Secrets, analisadores e GitHub Actions. | Ferramentas aprovadas na [decisão 0004](decisions/0004-tooling.md). Instalação/configuração e validação do motor Docker serão verificadas na preparação da implementação. |
| T00.06 — [x] Definir convenções de API | T00.02 | JSON/camelCase, recursos em inglês, UUIDv7, Problem Details, cursor, idempotência seletiva, OpenAPI e /api/v1. | Convenções aprovadas pelo responsável e registradas na [decisão 0005](decisions/0005-api-conventions.md). |
| T00.07 — [x] Revisar as decisões para iniciar P01 | T00.03, T00.04, T00.05, T00.06 | Decisões consolidadas, GetMyProfile delimitado e pré-requisitos operacionais identificados. | [Revisão P00](decisions/0006-p00-review.md) concluída; implementação e validação do ambiente continuam nas tarefas de P01. |

#### Registro da decisão T00.01 — 27/10/2026

- Destino local aprovado e criado: `C:\Users\INFIS001125\Documents\ChatGPT\InkLink-Platform`.
- Repositório próprio aprovado: `InkLink-Platform`; Git local inicializado na branch `main`.
- Documentação SDD oficial transferida para `docs/`: requirements.md, architecture.md, plan.md e tasks.md.
- Código da nova aplicação ficará em `src/`, atualmente sem implementação.
- Código, artefatos e Git do protótipo continuam no projeto original, sem cópia para a nova aplicação.
- A transferência dos quatro documentos foi verificada por SHA-256 antes das atualizações desta decisão.
- A URL prevista do remoto é `https://github.com/vitorvianna05/InkLink-Platform.git`. O repositório remoto foi criado pelo responsável e está conectado ao Git local.
- Evidência: autorização do responsável para o destino sugerido e verificação da estrutura local. T00.01 é uma tarefa de definição; a configuração do remoto não é apresentada como publicação concluída.

**Conclusão de P00:** decisões mínimas disponíveis sem presumir ferramentas futuras.

### P01 — Fundação técnica do primeiro serviço

**Referências:** RNF01, RNF04–RNF08. **Marco:** M1. **Situação:** concluída; evidências em [verificação P01](verification/p01.md).

| ID / tarefa | Dependências | Entregável | Aceite e verificação |
| --- | --- | --- | --- |
| T01.01 — [x] Inicializar Identidade em .NET 10 | T00.07 | Solução nova com projetos necessários, composição e referências de camadas. | Build passa em net10.0; Domain não depende de transporte ou infraestrutura. Nenhum projeto referencia o código do protótipo. |
| T01.02 — [x] Configurar ambientes e segredos | T01.01 | Configuração de desenvolvimento/teste e exemplos sem credenciais. | Ausência de configuração obrigatória é identificada sem expor segredos. Não há substituição silenciosa de ambiente por configurações de teste. |
| T01.03 — [x] Criar a persistência privada inicial | T01.02 | Modelo de perfil, migração inicial e credencial do serviço. | Um banco limpo recebe a migração, nova execução não duplica estruturas e a credencial não permite acesso aos dados privados de outros contextos. |
| T01.04 — [x] Implementar o caso controlado de perfil | T01.03 | Caso de uso escolhido em P00 com validação e persistência real. | Teste de integração cria e consulta o perfil e rejeita dados inválidos. Antes de P02, o teste pode usar hospedeiro controlado, sem endpoint privado anônimo. |
| T01.05 — [x] Implementar erros e sinais operacionais | T01.04 | Tratamento de erros, saúde, prontidão, logs estruturados e correlação. | Erros respeitam T00.06 sem stack trace ou segredos; sinais distinguem processo ativo e dependência indisponível; uma requisição é rastreável. |
| T01.06 — [x] Configurar testes e restrições arquiteturais | T01.05 | Suítes unitária, integração e verificação da direção de dependências. | A execução é repetível; um cenário controlado comprova que referência proibida entre camadas é detectada. |
| T01.07 — [x] Automatizar build e validar execução limpa | T01.06 | Pipeline inicial e instruções de restauração, migração, execução e testes. | Um ambiente limpo executa a sequência documentada e falhas de teste impedem aprovação do build. |

**Evidência:** [verificação por tarefa, comandos e resultados](verification/p01.md); [execução local](development/identity.md). 29 testes aprovados, build Release sem avisos/erros e validação em cópia limpa. Workflow preparado; execução remota após envio ao GitHub. M1 ainda depende de P02.

**Conclusão de P01:** primeiro serviço executável e verificável, com persistência e responsabilidades reais.

**Revisão dos contratos:** os desvios de Problem Details por Accept e de schemas/respostas OpenAPI foram corrigidos. A suíte atual passou com 38 testes; detalhes na [verificação P01](verification/p01.md#correção-dos-contratos-após-revisão--27102026).

### P02 — Identidade, funções e entrada das APIs

**Referências:** RF01 e RF21; RNF04, RNF05, RNF07 e RNF08. **Marco:** M1. **Situação:** concluída; [verificação P02](verification/p02.md).

| ID / tarefa | Dependências | Entregável | Aceite e verificação |
| --- | --- | --- | --- |
| T02.01 — [x] Integrar validação da autenticação | T01.07 | Middleware/adaptador da solução escolhida e identificação do solicitante. | Credencial válida identifica o usuário; credenciais ausentes, inválidas ou expiradas não autorizam ações privadas. |
| T02.02 — [x] Vincular conta interna e funções | T02.01 | Associação estável de identidade externa, usuário interno e funções autorizadas. | Reidentificação não duplica conta; alterar corpo da requisição não concede função ou acesso a outra identidade. Política de cadastro e vínculo de artista está definida. |
| T02.03 — [x] Expor o próprio perfil com autorização | T02.02 | Consulta e atualização dos campos de perfil aprovados para a entrega. | Usuário não altera identidade ou permissões pelo formulário nem acessa perfil privado de terceiro. Validação e erros são testados. |
| T02.04 — [x] Configurar Gateway e a base do BFF web | T02.01, T00.06 | Decisão de Gateway, rota de Identity e BFF .NET com login, sessão protegida, tokens no servidor e defesa CSRF apropriada. | APIs validam identidade; login/saída/expiração e requisições de sessão são testáveis sem frontend React. BFF não concentra regras de negócio. |
| T02.05 — [x] Definir identidade técnica entre serviços | T02.02, T02.04 | Contrato de autenticação e autorização para chamadas técnicas das primeiras integrações. | Chamador técnico só executa operações previstas; identidade de usuário não concede automaticamente capacidade de atuar como serviço. |
| T02.06 — [x] Verificar isolamento no Gateway e serviço | T02.03, T02.04, T02.05 | Testes com duas contas e funções distintas, incluindo acesso direto ao serviço. | Mudar identificador, sessão ou rota não expõe outra conta. A autorização não depende somente da passagem pelo Gateway. |

**Conclusão de P02:** operações privadas protegidas e identidade adequada às integrações.

**Evidência:** [verificação por tarefa](verification/p02.md), [decisão de identidade e sessão](decisions/0007-p02-identity-and-sessions.md) e [execução local](development/authentication.md). Suíte completa com 71 testes aprovados; build Release sem avisos/erros. M1 concluído no escopo P01/P02.

**Revisão de conformidade (28/10/2026):** corrigidas resolução por endpoint, coordenação em Application, respostas 500 no OpenAPI e logs correlacionados nos três componentes. [Evidências](verification/p02.md).

### P03 — Catálogo, pesquisa e favoritos

**Referências:** RF02–RF08 e RF21; RNF04–RNF08. **Marco:** M2. **Situação:** concluída; [verificação P03](verification/p03.md).

| ID / tarefa | Dependências | Entregável | Aceite e verificação |
| --- | --- | --- | --- |
| T03.01 — [x] Criar Catálogo e sua persistência | T02.06 | Serviço independente, modelo público inicial, migrações e rota no Gateway. | Build e migração passam sem referência à implementação ou banco de Identidade; vínculos de usuário usam identificadores. |
| T03.02 — [x] Definir alimentação e mídia do catálogo | T03.01 | Contrato mínimo autorizado de perfil, trabalhos e flashes e tratamento das referências de mídia. | Define obrigatoriedade e quem publica, sem presumir painel administrativo completo. Dados sintéticos permanecem separados de produção. |
| T03.03 — [x] Implementar dados públicos e consultas de perfil | T03.02 | Operações mínimas de gravação aprovadas e consultas de artista, tatuagens e flashes. | Outro artista não altera a publicação; identificador inexistente não retorna outro perfil; dados privados não aparecem nas consultas públicas. |
| T03.04 — [x] Implementar listagem de descoberta | T03.03, T00.06 | Consulta paginada de artistas, com ordenação estável. | Limites e páginas são respeitados; catálogo vazio retorna situação explícita sem conteúdo fictício automático. |
| T03.05 — [x] Escolher pesquisa e implementar filtros | T03.04 | Decisão do mecanismo e consulta por termo, estilo, cidade e preço inicial. | Testes combinam critérios e verificam limite de preço e ausência de resultados; índice, se adotado, tem fonte oficial e reconstrução definidas. |
| T03.06 — [x] Implementar sugestões aproximadas | T03.05 | Consulta de autocompletar por nome, estúdio, estilo e cidade com categoria e relevância. | Testes cobrem prefixos, acentos, pequenas diferenças de escrita, ausência de resultado e duplicação. Não há sugestões privadas ou automáticas com termo vazio. |
| T03.07 — [x] Implementar favoritos persistentes | T03.03, T02.06 | Inclusão, remoção e listagem de favoritos por cliente. | Repetir inclusão não duplica; limpar pesquisa não remove; duas contas comprovam isolamento e persistência após novo acesso. |

**Conclusão de P03:** catálogo e favoritos utilizáveis por API sem interface gráfica.

**Evidência:** [verificação por tarefa](verification/p03.md), [decisão 0008](decisions/0008-p03-catalog-and-search.md) e [execução e contratos](development/catalog.md). Catalog: 39 cenários aprovados; suíte atual: 110 cenários aprovados. Build Release sem avisos/erros, migração e conferência HTTP local concluídas. Na conclusão de P03, M2 ainda dependia de P04; o marco foi concluído posteriormente conforme as evidências de P04.

### P04 — Solicitações, propostas e aceite

**Referências:** RF07, RF09, RF10 e RF21; RNF04–RNF06. **Marco:** M2. **Situação:** concluída; [evidências por tarefa](verification/p04.md) e [decisão aprovada](decisions/0009-p04-engagements.md).

| ID / tarefa | Dependências | Entregável | Aceite e verificação |
| --- | --- | --- | --- |
| T04.01 — [x] Especificar estados e habilitação inicial de chat | T03.07 | Transições de pedido/proposta, participantes e momento de criação e escrita da conversa. | O fluxo permite negociar sem exigir um aceite que dependa da própria conversa; as permissões ainda não decididas são registradas antes do código dependente. |
| T04.02 — [x] Criar Atendimentos e a solicitação | T04.01 | Persistência privada e comando de pedido com ideia, região, tamanho e referência ao flash. | Dados inválidos não criam pedidos; artista e flash escolhidos são preservados, sem consultar bancos alheios. A política de snapshot do contexto é explícita. |
| T04.03 — [x] Implementar apresentação de proposta | T04.02 | Operação do artista para registrar descrição, valor e vínculo ao atendimento. | Outro artista não apresenta proposta nesse atendimento; valores inválidos são rejeitados e alterações concorrentes têm tratamento definido. |
| T04.04 — [x] Implementar aceite específico e idempotente | T04.03 | Confirmação pelo cliente correto, vinculada à proposta e protegida contra repetição. | Repetir aceite não duplica efeitos; aceitar uma proposta não altera outra e não registra receita nem reserva horário. |
| T04.05 — [x] Implementar consultas das negociações | T04.02, T04.04 | Listagem e detalhe de pedidos e propostas por participante. | Cliente e artista consultam o mesmo contexto; terceiro não tem acesso e novo acesso preserva o aceite. |
| T04.06 — [x] Definir contratos com Conversas e Agenda | T04.01, T04.05, T02.05 | Contratos mínimos de integração, identificadores, validação, erros e idempotência. | Contratos são verificáveis sem entidades internas compartilhadas. Não se publica evento sem o mecanismo confiável a implementar em P05. |

**Correções da revisão:** [x] invariantes de propostas; [x] histórico e consultas limitados; [x] validações no OpenAPI. A mudança incompatível usa a API v2; detalhes e testes em [verificação P04](verification/p04.md).
**Conclusão de P04:** negociação executável e persistida por API, isolada por proposta e atendimento.

**Evidência:** [verificação P04](verification/p04.md), [execução e API](development/engagements.md) e [contratos com Conversas/Agenda](contracts/p04-integrations.md). M2 concluído no escopo backend, sem antecipar P05/P06.

### P05 — Conversas e primeira integração confiável

**Referências:** RF11–RF14 e RF21; RNF04–RNF06. **Marco:** M3. **Situação:** concluída; [evidências por tarefa](verification/p05.md).

| ID / tarefa | Dependências | Entregável | Aceite e verificação |
| --- | --- | --- | --- |
| T05.01 — [x] Escolher mensageria e contrato de eventos | T04.06 | Decisão de broker e ferramentas, envelope com versão e contexto, correlação e política de repetição/ordenação. | Um exemplo válido, duplicado e incompatível tem tratamento definido; não se pressupõe entrega exatamente uma vez ou ordenação global. |
| T05.02 — [x] Implementar Outbox no produtor inicial | T05.01 | Evento e dados de atendimento na mesma transação e publicador recuperável. | Rollback não deixa evento de fato inexistente; falha de publicação mantém registro recuperável e repetição não perde o fato original. |
| T05.03 — [x] Criar Conversas com consumo idempotente | T05.01, T02.06 | Persistência privada de conversa/participantes e deduplicação coordenada à gravação local. | Falha antes da confirmação e repetição do evento não duplicam conversa nem registram consumo sem o efeito correspondente. |
| T05.04 — [x] Integrar criação e habilitação da conversa | T05.02, T05.03 | Processo que aplica T04.01 e vincula participantes, conversa e atendimento. | Repetição não cria contexto duplicado; falha temporária permite retomada; chamador técnico indevido não habilita escrita. |
| T05.05 — [x] Implementar listagem e leitura individual | T05.04 | APIs de lista com interlocutor/última mensagem e detalhe paginado autorizado. | Detalhe não mistura atendimentos; um terceiro não acessa o histórico alterando identificadores. Lista vazia é explícita. |
| T05.06 — [x] Implementar envio com autoria e atualização | T05.05 | Comando de mensagem, política de repetição e decisão de transporte para atualização do histórico. | Autor deriva da identidade autenticada; branco é rejeitado; os dois participantes recuperam o mesmo registro após interrupção sem duplicação indevida. |
| T05.07 — [x] Implementar bloqueio local da escrita | T05.06, T04.06 | Operação técnica idempotente de bloqueio por atendimento, atômica em relação à aceitação de mensagens. | Corrida entre mensagem e bloqueio tem ordem consistente; depois da confirmação de bloqueio não há nova gravação e repetir comando não reabre escrita. |
| T05.08 — [x] Verificar falhas, repetição e acesso | T05.07 | Suíte de broker indisponível, publicação/consumo repetidos, interrupção e tentativa por terceiros. | Histórico não se perde ou duplica nos cenários; falhas são diagnosticáveis e recuperáveis. O encerramento distribuído ainda depende de P07. |

**Evidência:** suíte completa com 171 aprovados (22 de Messaging), sem falhas/ignorados, build Release sem avisos/erros, RabbitMQ/Keycloak/PostgreSQL reais e Compose local verificados. Nomes e situação oficial integrados; bloqueio é barreira local. M3 foi concluído com P06; encerramento distribuído permanece em P07.

**Revisão de conformidade P05 (03/11/2026):** abertura em Application; orçamento durável de dez tentativas no consumidor e diagnóstico/reprocessamento; rastreamento W3C e métricas de eventos. Contratos e operação atualizados na decisão 0010 e na verificação P05. A verificação operacional mais ampla foi consolidada em T09.03.

**Conclusão de P05:** conversas autorizadas, autoria preservada e integração recuperável com bloqueio local verificado.

### P06 — Agenda e concorrência

**Referências:** RF15, RF18, RF19 e RF21; RNF04–RNF06. **Marco:** M3. **Situação:** concluída no recorte backend.

| ID / tarefa | Dependências | Entregável | Aceite e verificação |
| --- | --- | --- | --- |
| T06.01 — [x] Definir disponibilidade e horários | T04.06, T00.03 | Regras iniciais de dias, intervalos, fuso, precisão e autorização das reservas. | Exemplos válidos, inválidos e adjacentes são inequívocos; não se herda a janela fixa de horários do protótipo. |
| T06.02 — [x] Criar Agenda e consultar calendário | T06.01, T02.06 | Persistência privada, migrações, disponibilidade e consultas de reservas por artista/data/período. | Há vínculo ao atendimento e consultas autorizadas ordenadas; uma consulta livre não é apresentada como garantia de reserva. |
| T06.03 — [x] Confirmar reservas com proteção transacional | T06.02 | Comando com validação, idempotência e proteção de sobreposição adequada ao banco. | Reserva válida é persistida uma vez; intervalo inválido ou fora da disponibilidade é rejeitado e timeout permite consultar o resultado anterior. |
| T06.04 — [x] Testar intervalos e requisições concorrentes | T06.03 | Testes contra o banco real escolhido, inclusive solicitações simultâneas. | Adjacência é aceita; sobreposições parciais, contidas e envolventes são rejeitadas. Duas reservas conflitantes não são confirmadas simultaneamente. |
| T06.05 — [x] Publicar confirmação com Outbox | T06.03, T05.02, T05.03 | Publicação recuperável e contrato da confirmação para Atendimentos. | Rollback não publica sucesso; entrega duplicada não duplica efeitos. Contrato diferencia resultado da reserva e coordenação posterior. |
| T06.06 — [x] Verificar reserva nas duas perspectivas | T06.02, T06.04, T06.05 | Testes de cliente e artista consultando a mesma reserva e rejeição de terceiro. | Os intervalos são os mesmos após novo acesso; autorização existe no serviço e não somente no Gateway. |

**Política inicial:** [decisão 0011](decisions/0011-p06-scheduling.md), aprovada pelo responsável. 192 casos com resultado final aprovado; [evidências](verification/p06.md) detalham a reexecução direcionada da expectativa de esquema. Não antecipa P07.

**Correções da revisão P06:** validação JSON de datas, falhas de telemetria sob orçamento da Outbox e invariantes/fuso em Domain. 29 casos de Scheduling com resultado final aprovado; [evidências](verification/p06.md) detalham o recorte e a reexecução da expectativa de jsonb.

**Conclusão de P06:** reserva consistente sob concorrência e visível às partes autorizadas.

### Incremento GW — Documentação interativa antecipada

Após P06 e antes de P07, conforme decisão 0012. Referências RNF06–RNF08 e contratos públicos já entregues. Situação: concluído; [evidências](verification/gateway-documentation.md). A consolidação T09.01 foi entregue na P09; consultar as evidências correspondentes.

| ID / tarefa | Dependências | Entregável | Aceite e verificação |
| --- | --- | --- | --- |
| TGW.01 — [x] Registrar antecipação e escopo | T06.06 | Decisão 0012 e atualização do SDD. | Autonomia dos contratos por serviço, acesso interativo pelo Gateway e limites de ambiente explícitos. |
| TGW.02 — [x] Disponibilizar catálogo Swagger no Gateway | TGW.01 | UI embarcada e documentos selecionáveis dos serviços. | Try it out aponta para o Gateway; contratos internos são filtrados; falha de um serviço é explícita e isolada; produção não publica documentação. |
| TGW.03 — [x] Integrar login PKCE para testes | TGW.02 | Cliente público inklink-swagger e configuração local. | Code+PKCE real emite token aceito no Gateway/serviço; nenhum segredo/password grant; papéis e autorização por recurso preservados. |
| TGW.04 — [x] Validar e documentar execução local | TGW.03 | Testes, guia Visual Studio e evidências. | Conta autenticada consulta/altera dados permitidos por rotas reais; UI não ignora 401/403; passos reproduzíveis sem protótipo. |

### P07 — Ciclo integrado e recuperação

**Referências:** RF09–RF15, RF18, RF19 e RF21; RNF04–RNF06. **Marco:** M4. **Situação:** concluída no recorte backend; [evidências P07](verification/p07.md).

| ID / tarefa | Dependências | Entregável | Aceite e verificação |
| --- | --- | --- | --- |
| T07.01 — [x] Especificar encerramento e suas permissões | T05.08, T06.06 | Decisão de quem encerra, protocolo de bloqueio, estados técnicos e confirmação final. | Timeout ou pendência não equivalem a encerramento concluído; confirmação depende do bloqueio durável em Conversas. |
| T07.02 — [x] Implementar coordenação durável de encerramento | T07.01 | Processo em Atendimentos com solicitação autorizada e comando idempotente de bloqueio. | Repetir pedido não cria processos incompatíveis. O estado final só é alcançado após a confirmação de Conversas. |
| T07.03 — [x] Implementar retomada e reconciliação | T07.02 | Detecção e recuperação de processos pendentes com diagnóstico de etapas. | Falha entre bloqueio e conclusão não libera escrita; reiniciar o processo permite concluir sem duplicar efeitos ou apagar histórico. |
| T07.04 — [x] Definir e integrar novo atendimento | T07.03, T06.05 | Protocolo e implementação da reserva confirmada, novo contexto e habilitação de conversa; decisão de compensação quando necessária. | Consultar perfil ou pedir orçamento não reabre sozinho o chat; contexto antigo permanece rastreável e falha posterior à reserva tem tratamento explícito. |
| T07.05 — [x] Testar corridas e eventos atrasados | T07.04 | Cenários de envio simultâneo, confirmação perdida, processo reiniciado e eventos fora de ordem. | Mensagem não é gravada após encerramento confirmado; evento antigo não habilita nem bloqueia outro atendimento; repetição não duplica reserva. |
| T07.06 — [x] Demonstrar o fluxo completo via API | T07.05 | Roteiro de solicitação, proposta, conversa, reserva, encerramento e novo atendimento com duas identidades. | As partes autorizadas completam o roteiro; terceiros e transições inválidas são rejeitados; pendências podem ser identificadas e retomadas. |

**Política aprovada:** [decisão 0013](decisions/0013-p07-lifecycle.md). 215 casos com resultado final aprovado; evidências detalham as duas reexecuções direcionadas e os sete cenários novos.

**Conclusão de P07:** ciclo integrado com bloqueio seguro e comportamento definido diante de falhas parciais.

**Revisão de conformidade P07:** ativação aguarda encerramento provisório; coordenação em Application; correlação persistida até o worker. 59 testes do recorte aprovados; [evidências](verification/p07.md) e decisão 0013 atualizadas. Migração aditiva LifecycleCorrelationAndRecovery.

### P08 — Gestão financeira e dashboard

**Referências:** RF16, RF17, RF20 e RF21; RNF04–RNF06. **Marco:** M5. **Situação:** concluída no recorte backend; [evidências](verification/p08.md).

| ID / tarefa | Dependências | Entregável | Aceite e verificação |
| --- | --- | --- | --- |
| T08.01 — [x] Especificar lançamentos e sessões | T07.06 | Contrato mínimo de receitas, custos, datas, moeda e registro de sessões concluídas. | Recebimento, conclusão de sessão e encerramento do chat são distintos; lançamentos gerenciais são distintos da cobrança da plataforma. |
| T08.02 — [x] Criar Gestão financeira e receitas | T08.01, T02.06 | Serviço, migrações privadas e registro gerencial autorizado de recebimento. | Registro persiste com data e origem; repetir operação não duplica receita e reserva ou aceite não criam lançamento automaticamente. |
| T08.03 — [x] Registrar custos e consultar lançamentos | T08.02 | Operações validadas e listagem por artista/período com paginação. | Entrada inválida não é gravada e outro artista não lê ou altera o lançamento. |
| T08.04 — [x] Implementar indicadores financeiros | T08.03 | Consultas de receita, custos, lucro e margem com referência temporal explícita. | Base de R$ 4.000,00 e R$ 940,00 retorna R$ 3.060,00 e 76,5%; período vazio não divide por zero e recebimento respeita sua data. |
| T08.05 — [x] Integrar dados operacionais do dashboard | T08.01, T08.04, T06.05, T05.05 | Composição contratada ou projeções de sessões, clientes distintos, ticket, reservas e conversas ativas. | Não há leitura de tabelas alheias; atraso ou falha de uma origem não se apresenta como zero real sem indicação. Valor agendado não compõe receita recebida. |
| T08.06 — [x] Verificar reconstrução e isolamento | T08.05 | Testes de reprocessamento, períodos distintos e dois artistas. | Projeções reconstruídas mantêm totais sem duplicar lançamentos; clientes são distintos, datas corretas e nenhum indicador vaza entre artistas. |

**Conclusão de P08:** resultados gerenciais verificáveis por artista e período sem confundir previsão e recebimento.

**Entrega:** decisão [0014](decisions/0014-p08-finance.md), serviço Finance, conclusão de sessões em Scheduling e resumo atual em Messaging. Composição síncrona, sem projeção operacional nova; recompor não grava lançamentos. 66 testes aprovados no recorte histórico; M5 foi concluído na P09. [Execução](development/finance.md).

### P09 — Validação e disponibilização do backend

**Referências:** RF01–RF21 nas operações de backend; RNF01 e RNF04–RNF08. **Marco:** M5. **Situação:** concluída no recorte backend local; [evidências](verification/p09.md).

| ID / tarefa | Dependências | Entregável | Aceite e verificação |
| --- | --- | --- | --- |
| T09.01 — [x] Consolidar os contratos dos consumidores | T08.06 | Documentação e exemplos de APIs, eventos, paginação, limites, erros e operações em processamento; revisar e ampliar o catálogo interativo antecipado em TGW.01–TGW.04. | Exemplos de sucesso e falha são verificáveis sem o protótipo; a política de compatibilidade está registrada. |
| T09.02 — [x] Executar regressão integrada e revisão de acesso | T09.01 | Suíte e relatório dos fluxos das duas funções, incluindo autorização nos serviços. | Roteiro de P07 e indicadores de P08 passam em ambiente integrado; critérios não atendidos são identificados em vez de omitidos. |
| T09.03 — [x] Verificar observabilidade e recuperação | T09.02 | Cenários de interrupção com correlação, Outbox pendente e processos incompletos visíveis. | Uma operação pode ser rastreada entre serviços sem expor conteúdo privado; retomada não duplica escrita ou perde fatos. |
| T09.04 — [x] Preparar ambiente de integração reproduzível | T09.03 | Ambiente com HTTPS, configurações, migrações e dados sintéticos separados; instruções de execução. | Ambiente limpo inicia os componentes necessários, sem credenciais versionadas ou dependência de armazenamento do navegador. |
| T09.05 — [x] Demonstrar implantação independente | T09.04 | Publicação de um serviço com contrato compatível e verificação pós-publicação. | O serviço pode ser atualizado sem republicar todos os demais e mantendo os fluxos existentes; instruções registram o procedimento. |
| T09.06 — [x] Registrar aceite do marco backend | T09.05 | Checklist dos requisitos demonstrados, evidências e limitações da entrega. | Falhas críticas de acesso, conflito de reserva ou bloqueio de chat impedem M5. Só após esse aceite P10 pode começar. |

**Conclusão de P09:** backend integrado pronto para consumo real pelos frontends; não exige antecipar toda a infraestrutura de escala futura.

**Aceite M5:** critérios técnicos atendidos em ambiente isolado aprovado na [decisão 0015](decisions/0015-p09-backend-validation.md). 249 casos únicos com resultado final aprovado, roteiro HTTPS real e publicação independente verificados. [Contratos](development/consumer-contracts.md) e [execução](development/integration.md). Próximo passo: T10.01.

## 3. Etapas de frontend após o backend

### P10 — Website React

**Referências:** RF01–RF23; RNF01–RNF08, especialmente RNF02 e RNF03. **Marco:** M6. **Situação:** M6 atingido em 05/11/2026 no recorte local; T10.22–T10.25 (cadastro, confirmação de contato e textos de cobrança) concluídas em 06/11/2026. T10.01–T10.09 e T10.10 concluídas; T10.12–T10.14 concluídas ([decisão 0017](decisions/0017-p10-web-login.md)), com login real por redirecionamento verificado no roteiro `e2e-real`. T10.15 decidida ([decisão 0018](decisions/0018-p10-images.md)) e T10.16 concluída ([armazenamento de objetos](development/object-storage.md)); T10.17–T10.21 concluídas: imagens do portfólio e foto de perfil por upload, renovação de sessão no BFF ([decisão 0019](decisions/0019-p10-session-renewal.md)) e tema InkLink no Keycloak. [Evidências](verification/p10.md) e [decisão 0016](decisions/0016-p10-website.md). T10.26 (decisão sobre Estúdios) foi aprovada em 17/11/2026 ([decisão 0021](decisions/0021-studios.md)); sua implementação foi concluída na P14 em 10/12/2026, sem alterar o aceite M6.

| ID / tarefa | Dependências | Entregável | Aceite e verificação |
| --- | --- | --- | --- |
| T10.01 — [x] Definir e inicializar o website | T09.06 | Escolhas de build, rotas, transporte e cache e aplicação React nova por funcionalidades. | Executa e compila com backend configurado por ambiente, sem importar componentes ou dados de demonstração do protótipo. |
| T10.02 — [x] Implementar sessão e áreas por função | T10.01, T02.06 | Autenticação, navegação e encerramento/expiração de sessão em cliente e artista. | Identidade permanece coerente; sessão expirada é tratada sem exposição de dados e não existe troca fictícia de personagens como autorização. |
| T10.03 — [x] Construir Descobrir e perfil público | T10.02, T03.04 | Cards e apresentação, tatuagens e flashes via Catálogo, preservando contexto ao abrir e fechar perfil. | Artista escolhido é o exibido; loading, erro e vazio são distintos e não geram catálogo fictício. |
| T10.04 — [x] Construir Explorar e favoritos | T10.03, T03.06, T03.07 | Autocompletar no campo livre, filtros, busca explícita, resultados e favorito persistente. | Inicialmente não há cards; teclado opera sugestões; resposta antiga não substitui busca recente e limpar critérios não remove favoritos. |
| T10.05 — [x] Construir Meu espaço e negociação | T10.04, T04.05 | Pedidos do usuário, formulário com flash, apresentação de proposta e aceite explícito. | Cada pedido abre o contexto correto; validação é informada e falha não vira sucesso. Aceite não efetua reserva. |
| T10.06 — [x] Construir lista e leitura de conversas | T10.05, T05.06 | Páginas distintas, histórico com autoria, envio e retorno à listagem para cliente/artista. | Recarregar endereço válido mantém a seleção; terceiro não acessa dados e mensagens persistem no backend. |
| T10.07 — [x] Construir calendário e confirmação de reserva | T10.06, T06.06 | Calendário mensal, horários do dia e formulário de reserva nas duas áreas. | Selecionar dia preserva contexto; conflito ou horário inválido é informado sem ocupar o intervalo e sucesso reflete o estado persistido de Agenda. |
| T10.08 — [x] Construir encerramento e novo atendimento | T10.07, T07.06 | Confirmação de encerramento, histórico bloqueado e novo agendamento vinculado ao serviço. | A interface distingue processo pendente de encerramento definitivo; chat encerrado não envia e novo atendimento preserva o histórico anterior. |
| T10.09 — [x] Construir dashboard e acesso aos clientes | T10.08, T08.05 | Indicadores por período e atalhos aos atendimentos do artista. | Valores vêm do backend; loading, falha e defasagem diferem de período vazio; cliente aberto corresponde ao item selecionado. |
| T10.10 — [x] Validar experiência e publicação web | T10.09, T10.12, T10.14, T10.17, T10.18, T10.20, T10.21 | Roteiros automatizados/manuais, evidências em 360/768/1280 px e instruções de publicação. | Fluxos passam por HTTPS; recarga de conversa funciona; teclado, foco de diálogo e sugestões são utilizáveis. Não há dados locais como fonte oficial. |
| T10.11 — [x] Incluir telas mínimas de gestão do artista | T10.09 | Perfil público e obras (tatuagens e flashes), disponibilidade, lançamentos com estorno e conclusão de sessão no Estúdio. | Incluída por escolha do responsável em 04/11/2026. Usa somente contratos existentes; sem GET /artists/me, o identificador de catálogo é lembrado localmente apenas como conveniência. |
| T10.12 — [x] Corrigir o menu do usuário no cabeçalho | T10.02 | O botão de três linhas no canto superior direito abre, em todas as larguras, um painel do usuário. Autenticado: iniciais, nome do perfil, função (Cliente/Artista), atalho para Meu espaço ou Estúdio do artista (somente com a função Artist confirmada) e Sair. Visitante: Entrar, levando à página de T10.14 quando disponível. Até 860 px o painel também reúne os links da área atual, hoje servidos por esse botão; o ícone isolado de saída deixa o cabeçalho. | Abre e fecha por clique, Enter/Espaço e Escape; o foco vai ao primeiro item e volta ao botão; clique fora fecha; `aria-expanded`, `aria-controls` e nome acessível presentes. Sair usa o fluxo existente de POST /bff/logout com CSRF e limpa o cache; nenhum dado além de /bff/session e /profiles/me é exibido. Carregamento e sessão expirada não mostram dados de uma sessão anterior. Sem sobreposição em 360/768/1280 px; testes de componente cobrem visitante, cliente, artista e saída. |
| T10.13 — [x] Definir o modelo da página de login web | T10.02 | [Decisão 0017](decisions/0017-p10-web-login.md): opção (a) aprovada pelo responsável. Registro com as alternativas: (a) página React `/entrar` que inicia o fluxo atual do BFF, com credenciais digitadas no Keycloak; (b) a opção (a) mais tema de login do Keycloak com a identidade InkLink, versionado em `src/backend/identity-provider`; (c) formulário de usuário e senha no React enviado ao BFF. Define também destino após o login, comportamento com pop-up bloqueado e o que acontece com a sessão expirada. | Respeita as decisões 0003 e 0007: Code + PKCE, tokens somente no BFF e nenhum password grant em cliente do produto; a opção (c) só é aceitável com revisão explícita dessas decisões. Cadastro e recuperação de senha permanecem fora do recorte, salvo aprovação própria. Se a escolha incluir tema do provedor, ele recebe tarefa própria antes da implementação. |
| T10.14 — [x] Implementar a página de login dividida 50/50 | T10.13, T10.12 | Rota pública `/entrar`, sem a navegação principal: metade esquerda como painel de marca (fundo `--ink-strong`, logo INK LINK com o ponto vermelho, slogan "Conectando histórias. Marcando a pele." e composição gráfica sem dados reais), metade direita em superfície clara com título, orientação e ação "Entrar" em `--red`, que redireciona para `/bff/login?returnUrl=<destino>` (decisão 0017 revisada), sem campos de credenciais; estados de redirecionamento e falha devolvida pelo provedor; retorno a Descobrir. Até 860 px os painéis são empilhados, com a marca reduzida no topo. O convite de RequireSession e o menu de T10.12 levam a `/entrar` com o destino preservado. | Após o login, o usuário volta ao destino de origem ou a Descobrir; o destino só aceita caminhos internos da aplicação. Usuário autenticado que abre `/entrar` é redirecionado. Cancelamento, bloqueio e falha são informados sem simular sessão. O aviso de sessão expirada continua no próprio contexto, preservando formulários (decisão 0016). Nenhuma credencial é digitada, guardada ou enviada pelo React fora do modelo aprovado. Cores, Manrope/DM Sans e logo seguem RNF02, sem importar imagens ou componentes do protótipo; 50/50 verificado em 1280 px e empilhamento em 360/768 px; foco visível e contraste adequados. Testes de componente e um cenário em `e2e-real` com Keycloak real. |
| T10.15 — [x] Definir armazenamento e política de imagens | T10.11, T09.06 | [Decisão 0018](decisions/0018-p10-images.md), aprovada pelo responsável em 04/11/2026, com as escolhas: API S3 isolada na infraestrutura, Cloudflare R2 em produção e SeaweedFS no ambiente local/integração (MinIO em modo de manutenção desde 12/2025); portfólio somente por upload, sem campo de URL; uma foto de perfil por conta, para cliente e artista. Definidos na decisão: Catálogo dono das obras e Identity dono da foto de perfil (sem serviço de mídia); JPEG/PNG/WebP até 10 MB (obras) e 5 MB (fotos); regravação em WebP sem metadados, com variantes; remoção após confirmação com nova tentativa e limpeza de órfãos; obras antigas por URL mantidas até a troca. | Visibilidade registrada: portfólio e foto do artista são públicos; foto do cliente é privada no armazenamento e entregue somente a artistas com atendimento com ele, por endereço assinado de curta duração ou endpoint autorizado. Sem credenciais do armazenamento no frontend, sem armazenamento local no navegador como fonte oficial e sem dependência de fornecedor fora do adaptador. Mudança incompatível da API de obras tem versão ou plano de compatibilidade. architecture.md atualizado. |
| T10.16 — [x] Preparar armazenamento de objetos local e de integração | T10.15 | SeaweedFS no Compose de desenvolvimento e da P09, buckets/prefixos públicos e privados, credenciais geradas em arquivos ignorados e adaptador S3 com configuração por ambiente. | Ambiente limpo sobe o armazenamento sem passos manuais; credenciais não são versionadas; objeto privado não é lido sem autorização; o mesmo adaptador aponta para R2 apenas por configuração. Instruções de execução atualizadas. |
| T10.17 — [x] Implementar upload de imagens do portfólio | T10.16 | Envio de arquivo de tatuagens e flashes pelo artista (BFF → Gateway → serviço dono), substituindo o campo de URL no Estúdio; exibição nas páginas públicas. | Só o artista dono envia, troca ou remove imagens; tipo real, tamanho e dimensões são validados no backend; arquivo inválido não cria obra; falha de armazenamento não deixa obra sem imagem nem imagem órfã sem tratamento definido. CSRF e idempotência preservados; testes de serviço e de componente; responsividade em 360/768/1280 px. |
| T10.18 — [x] Implementar foto de perfil de cliente e artista | T10.16 | Upload, troca e remoção de uma foto por conta; exibição no menu da conta, conversas, atendimentos, cards e perfil público do artista, com iniciais quando não houver foto. | Foto do artista é pública; foto do cliente só é entregue a artistas com atendimento com ele e nunca a terceiros, inclusive alterando identificadores; a autorização é verificada no backend. Validação de tipo e tamanho; testes com duas contas e um terceiro. |
| T10.19 — [x] Definir renovação de sessão web | T10.14, T02.04 | Revisão da decisão 0007 com os limites aprovados pelo responsável em 04/11/2026: sessão expira após 30 minutos sem uso e, no máximo, 8 horas após o login. Define rotação e uso único do refresh token, configuração de sessão do Keycloak compatível, comportamento quando a renovação falha ou o acesso é revogado e efeito sobre a saída. | Tokens permanecem somente no BFF; Code + PKCE e cookie `__Host-` inalterados; o navegador não recebe refresh token. Os aplicativos móveis não são afetados por esta decisão. |
| T10.20 — [x] Implementar renovação de sessão no BFF | T10.19 | Renovação do access token no servidor antes do vencimento, expiração por inatividade de 30 min e limite absoluto de 8 h, configuração do realm e ajuste do aviso de sessão expirada no website. | Uso contínuo não pede login antes de 8 h; 30 min sem requisições expiram a sessão; refresh token revogado ou expirado encerra a sessão sem expor dados; renovações concorrentes não geram sessões duplicadas; saída revoga a sessão no provedor. Testes de integração com Keycloak real e relógio controlado. |
| T10.21 — [x] Aplicar tema InkLink na tela de login do Keycloak | T10.14 | Tema de login versionado em `src/backend/identity-provider/themes/inklink/`, montado no Compose de desenvolvimento e da P09 e ativado por `loginTheme` no realm; layout 50/50 coerente com `/entrar` (decisão 0017, opção b). | Campos, erros e mensagens do Keycloak continuam funcionando em pt-BR; teclado, foco e contraste verificados; sem sobreposição em 360/768/1280 px; nenhum script ou recurso externo não versionado; fluxo Code + PKCE, BFF e APIs inalterados. Roteiro `e2e-real` aprovado com o tema ativo. |
| T10.22 — [x] Definir o modelo de cadastro e de confirmação de contato | T10.13, T10.20 | Decisão 0020 com: tela de cadastro (página de cadastro do Keycloak com o tema InkLink ou formulário próprio que cria a conta no provedor pelo backend), dados coletados e aceite de termos, estados da conta (pendente e ativa), canais e provedores de e-mail e SMS (local e produção), política dos códigos de 8 dígitos (validade, tentativas, reenvio, bloqueio e armazenamento por hash), troca de e-mail ou celular e solicitação de Artist com aprovação administrativa. Revisa as decisões 0003, 0007 e 0017 no que mudar. | Respeita Code + PKCE, tokens só no BFF e nenhum password grant em cliente do produto. Códigos gerados por fonte criptograficamente segura e nunca registrados em logs; mensagens sem enumeração de contas; dados pessoais mínimos e finalidade registrada. Considera os aplicativos iOS e Android (P11–P13). Aprovada pelo responsável antes da implementação. |
| T10.23 — [x] Implementar cadastro e confirmação de contato no backend | T10.22 | Identity: criação da conta pendente com Client, emissão e validação dos códigos de 8 dígitos por canal, reenvio, troca de e-mail ou celular, bloqueio das áreas privadas até a confirmação e solicitação de Artist com aprovação pela ferramenta administrativa. Configuração do Keycloak conforme a decisão; adaptadores de e-mail e SMS com simuladores no Compose de desenvolvimento e da P09; contratos e OpenAPI. | Testes de integração com Keycloak real: conta não confirmada não acessa APIs privadas; código expirado, reutilizado, de outro canal ou de outra conta é recusado; limites de tentativa e reenvio verificados; e-mail e celular únicos; nenhum código em logs ou respostas. Credenciais de provedores só em arquivos ignorados ou segredos do ambiente. |
| T10.24 — [x] Implementar cadastro e confirmação de contato no website | T10.23, T10.14 | Página de cadastro coerente com /entrar (layout 50/50), etapa de confirmação com campos de 8 dígitos para e-mail e celular (entrada numérica, colar e preenchimento automático), reenvio com contagem regressiva, estado de conta pendente ao entrar, solicitação de Artist e sua situação, atalhos a partir de /entrar e do menu da conta. | Teclado, foco e leitores de tela verificados; sem sobreposição em 360/768/1280 px; erros de código inválido, expirado e limite de tentativas são distintos; nenhuma credencial fora do modelo aprovado. Testes de componente, suíte visual e cenário em `e2e-real` com os simuladores de e-mail e SMS. |
| T10.25 — [x] Retirar das telas as afirmações de que não haverá cobrança | T10.14, T10.21 | Remove "Nenhuma cobrança é feita pela plataforma" do rodapé do website, de /entrar e do tema do Keycloak, e torna neutras as frases sobre etapas no pedido, na proposta e no Financeiro, sem prometer ausência de cobrança. | Nenhum texto afirma que a plataforma não cobra; as frases de etapa continuam corretas para o comportamento atual (por exemplo, o aceite não ocupa horário e os lançamentos do artista são gerenciais). Testes de componente e suíte visual atualizados. |
| T10.26 — [x] Definir entidade Studio e vínculo N:N com artistas | T03.03, T10.02 | [Decisão 0021](decisions/0021-studios.md): Catalog é dono de Studio e dos vínculos; perfil público lista estúdios; Admin gere a associação pelo website; Identity é dona de Admin, concedida pela ferramenta operacional. | Entidade, visibilidade, permissões, APIs versionadas, migração, snapshot de atendimento e limite de não escolher local foram aprovados pelo responsável em 17/11/2026. Issue [#7](https://github.com/vitorvianna05/InkLink-Platform/issues/7). Implementação de T14.01–T14.04 concluída em 10/12/2026. |

**Levantamento de autenticação para T10.12–T10.14:** o backend já oferece o login web completo pelo BFF, sem tela própria de credenciais. `GET /bff/login` inicia Authorization Code + PKCE no Keycloak e termina em `/bff/session` (JSON, sem `returnUrl`); `GET /bff/session` informa a sessão; `GET /bff/antiforgery` emite o token CSRF; `POST /bff/logout` encerra o ticket e a sessão do provedor. O cookie `__Host-inklink-session` é HttpOnly, dura até cinco minutos e não é renovado. O realm `inklink` tem cadastro e recuperação de senha desativados e usa o tema padrão do Keycloak. Não existe endpoint que receba usuário e senha, por decisão (0003/0007). O website abre `/bff/login` em pop-up e consulta `/bff/session` (decisão 0016). Portanto, T10.12 e a opção (a) de T10.13 não exigem mudança de backend; a opção (b) altera apenas configuração do provedor; a opção (c) altera a arquitetura de autenticação. A opção (a) foi aprovada na [decisão 0017](decisions/0017-p10-web-login.md); a (b) pode virar tarefa própria e a (c) foi rejeitada. Na revisão de 04/11/2026, o BFF passou a aceitar `returnUrl` local em `/bff/login` e a devolver o navegador ao website (`Bff:WebOrigin`), substituindo o pop-up no login comum.

**Conclusão de P10:** website novo sobre os serviços reais, com fluxos de cliente e artista verificados.

**Fechamento de T10.10 (05/11/2026):** suíte visual e de teclado com respostas simuladas em 360, 768 e 1280 px (51 verificações e capturas de página inteira), roteiro `e2e-real` com o ciclo completo pelo website e a sessão perdida durante formulário, e publicação homologada pelo Caddy na mesma origem, com as regras do servidor verificadas por `Test-WebPublication.ps1` e o roteiro real repetido contra o build publicado (9 de 9 cenários). Domínio, nuvem e operação de produção continuam fora do recorte, conforme RNF07. Detalhes na [verificação P10](verification/p10.md).

### P11 — Base móvel React Native

**Referências:** capacidades do primeiro incremento móvel; RNF01–RNF08. **Marco:** M7. **Situação inicial:** pendente.

| ID / tarefa | Dependências | Entregável | Aceite e verificação |
| --- | --- | --- | --- |
| T11.01 — [ ] Definir ferramentas e compartilhamento móvel | T10.10 | Decisão Expo/configuração nativa, organização compartilhada ou separada e limites de reutilização da web. | Compilação e distribuição em ambas as plataformas são consideradas sem presumir reaproveitamento direto de DOM/CSS ou incluir offline/push. |
| T11.02 — [ ] Inicializar iOS e Android | T11.01 | Estrutura React Native, entradas e configurações de ambiente com instruções de pré-requisitos. | As duas plataformas executam uma base nova apontando para o backend apropriado, sem ferramentas de publicação presumidas. |
| T11.03 — [ ] Implementar sessão móvel segura | T11.02, T02.06, T10.22, T10.31 | Autenticação, cadastro e confirmação de e-mail e celular conforme a decisão de T10.22, login federado pelo broker do Keycloak no navegador do sistema (decisão 0023), armazenamento de sessão adequado a cada plataforma, expiração e saída. | Credenciais administrativas não vão nos aplicativos; retomar sessão não mistura contas e o backend continua verificando autorização. |
| T11.04 — [ ] Validar contratos e primeiro catálogo nas duas plataformas | T11.03, T09.01, T03.03 | Consulta real e perfil de artista, com decisão de compatibilidade entre versões móveis. | iOS e Android recuperam dados reais; falhas de rede e vazio são explícitos. Teste de cliente anterior verifica política de compatibilidade. |
| T11.05 — [ ] Preparar testes e recorte das entregas móveis | T11.04 | Dispositivos de referência, ferramentas de teste e escopo de funcionalidades por plataforma. | Primeiro fluxo está demonstrado nos dois sistemas. P12 e P13 possuem critérios específicos, sem confundir compilação com publicação pública. |

**Conclusão de P11:** base móvel apta a evoluir em iOS e Android usando os mesmos contratos. P12 e P13 não dependem uma da outra.

### P12 — Entrega iOS

**Referências:** RF01–RF23 conforme recorte aprovado; RNF01–RNF08. **Marco:** M7. **Situação inicial:** pendente.

| ID / tarefa | Dependências | Entregável | Aceite e verificação |
| --- | --- | --- | --- |
| T12.01 — [ ] Implementar catálogo e conta no iOS | T11.05, T10.23, T10.33 | Entrada por Sign in with Apple, Google e Facebook (decisão 0023, regra 4.8 da App Store), cadastro com confirmação de e-mail e celular por código de 8 dígitos, solicitação de Artist, descoberta, pesquisa, sugestões, filtros, perfil e favoritos do recorte iOS. | Toque e acessibilidade são verificados nos dispositivos definidos; o código pode ser colado ou preenchido pelo sistema; conta pendente não acessa áreas privadas; favoritos permanecem no backend após novo acesso. |
| T12.02 — [ ] Implementar atendimento e conversas no iOS | T12.01 | Pedidos, propostas, lista e histórico individual com autorização e autoria. | As partes acessam o contexto correto; chat encerrado bloqueia escrita e retomada recupera histórico persistido sem duplicar envio. |
| T12.03 — [ ] Implementar agenda e gestão no iOS | T12.02 | Reservas, novo atendimento e indicadores incluídos no recorte aprovado. | Conflitos e pendências são explícitos; valores financeiros mantêm significado e período corretos. Verificação de sessão expirada e falha de rede cobre esses fluxos. |
| T12.04 — [ ] Validar e distribuir a versão iOS | T12.03 | Regressão em dispositivos, build assinado e instruções de distribuição no ambiente aprovado. | Versão instalada executa os fluxos com backend real. Publicação pública só é marcada quando seu processo próprio for aprovado e realizado. |

**Conclusão de P12:** entrega iOS verificável e distribuída no ambiente acordado.

### P13 — Entrega Android

**Referências:** RF01–RF23 conforme recorte aprovado; RNF01–RNF08. **Marco:** M7. **Situação inicial:** pendente.

| ID / tarefa | Dependências | Entregável | Aceite e verificação |
| --- | --- | --- | --- |
| T13.01 — [ ] Implementar catálogo e conta no Android | T11.05, T10.23, T10.31 | Entrada por Google, Facebook e Apple (decisão 0023), cadastro com confirmação de e-mail e celular por código de 8 dígitos, solicitação de Artist, descoberta, pesquisa, sugestões, filtros, perfil e favoritos do recorte Android. | Toque e acessibilidade são verificados nos dispositivos definidos; o código pode ser colado ou preenchido pelo sistema; conta pendente não acessa áreas privadas; favoritos permanecem no backend após novo acesso. |
| T13.02 — [ ] Implementar atendimento e conversas no Android | T13.01 | Pedidos, propostas, lista e histórico individual com autorização e autoria. | As partes acessam o contexto correto; chat encerrado bloqueia escrita e retomada recupera histórico persistido sem duplicar envio. |
| T13.03 — [ ] Implementar agenda e gestão no Android | T13.02 | Reservas, novo atendimento e indicadores incluídos no recorte aprovado. | Conflitos e pendências são explícitos; valores financeiros mantêm significado e período corretos. Verificação de sessão expirada e falha de rede cobre esses fluxos. |
| T13.04 — [ ] Validar e distribuir a versão Android | T13.03 | Regressão em dispositivos, build assinado e instruções de distribuição no ambiente aprovado. | Versão instalada executa os fluxos com backend real. Publicação pública exige a execução do processo próprio de distribuição. |

**Conclusão de P13:** entrega Android verificável e distribuída no ambiente acordado.

### Decisões e planejamento adicionais após M6

Os itens abaixo não alteram o aceite M6 nem autorizam implementação antes das decisões documentadas.

| ID / tarefa | Dependências | Entregável | Aceite e acompanhamento |
| --- | --- | --- | --- |
| T10.27 — [x] Definir monetização e avaliar Stripe | T08.06 | [decisão 0022](decisions/0022-monetization-pagarme.md): taxa de 10% sobre o valor da tatuagem, paga pelo cliente no aceite por Pix ou cartão à vista; Pagar.me com split; tarifas com a InkLink; serviço Payments; provedor isolado para migração futura ao Stripe. Escolhas aprovadas pelo responsável em 09/12/2026. | Modelo, eventos, responsabilidades e contratos são aprovados antes de implementar pagamento. Pontos 10–14, exigidos pela issue, detalhados em 09/12/2026: avaliação do Stripe na decisão, reconciliação, estados e falhas, [contratos da P15](contracts/p15-payments.md) e papel da InkLink como intermediária. Propostas técnicas e pontos 10–14 aprovados pelo responsável em 09/12/2026, com as propostas iniciais dos pontos 2, 15 e 16 e as decisões dos pontos 17, 20 e 22. Os pontos em aberto restantes seguem para as tarefas que dependem deles (T15.05, T15.06, P12–P13 e T10.29). [Issue #5](https://github.com/vitorvianna05/InkLink-Platform/issues/5). |
| T10.28 — [x] Definir login federado Google/Meta via Keycloak e BFF | T02.04, T10.14, T10.22 | [Decisão 0023](decisions/0023-federated-login.md): Google e Facebook na primeira entrega e Apple antes da P12, todos pelo broker do Keycloak; vínculo com conta existente só por reautenticação; conta nova segue a confirmação da decisão 0020; configuração por ambiente e cenários de teste. Escolhas de produto e propostas técnicas aprovadas pelo responsável em 10/12/2026. | Preserva PKCE, BFF e Identity como origem de roles; implementação nas tarefas T10.30–T10.33. [Issue #8](https://github.com/vitorvianna05/InkLink-Platform/issues/8). |
| T10.29 — [ ] Planejar publicação de produção de banco, backend/BFF e website | T09.06, T10.10 | Plano de ambientes, implantação, migrações, segurança, observabilidade e recuperação em produção. | Plano aprovado antes de qualquer publicação pública. [Issue #6](https://github.com/vitorvianna05/InkLink-Platform/issues/6). |

### Login federado — implementação da decisão 0023

Implementa a [decisão 0023](decisions/0023-federated-login.md), aprovada em 10/12/2026. Prioridade em relação às demais etapas a definir pelo responsável.

| ID / tarefa | Dependências | Entregável | Aceite e verificação |
| --- | --- | --- | --- |
| T10.30 — [ ] Preparar o Keycloak para login federado | T10.28 | Keycloak 26.8.2 ou posterior; fluxo `inklink first broker login` com vínculo só por reautenticação; padrões dos provedores (`trustEmail` desligado, `syncMode` IMPORT, sem guardar tokens, escopos mínimos, sem mapeadores de função); `manage-account-links` fora das funções padrão; provedor OIDC simulado no desenvolvimento local, na P09 e nos testes; scripts que registram um provedor só quando o segredo existe. | Testes com Keycloak real e provedor simulado: conta nova pendente até termos, e-mail e celular; vínculo só após reautenticação; senha errada não vincula; nenhum vínculo só pelo e-mail; funções da Identity preservadas. Nenhum segredo versionado. |
| T10.31 — [ ] Implementar a entrada por provedor no BFF e no website | T10.30, T10.14, T10.24 | Parâmetro `provider` com lista permitida em `/bff/login` e `/bff/register`, enviado como `kc_idp_hint`; lista de provedores habilitados para o website; botões em `/entrar` e no cadastro; telas do primeiro login no tema InkLink. | 400 `login.provider_invalid` fora da lista; cancelamento e erro voltam a `/entrar`; tokens nunca chegam ao navegador; teclado, foco e 360/768/1280 px; Vitest, Playwright e `e2e-real` com o provedor simulado. |
| T10.32 — [ ] Habilitar Google e Facebook por ambiente | T10.31; para produção, T10.29 e o ponto 6 da decisão 0022 | Apps de homologação e de produção nas contas da InkLink, callbacks, segredos no cofre do ambiente, instruções de exclusão de dados exigidas pela Meta e guia de operação. | Verificação manual em homologação com contas reais, inclusive Facebook sem e-mail; verificação de marca no Google e da empresa na Meta concluídas antes de abrir ao público. |
| T10.33 — [ ] Implementar Sign in with Apple | T10.31; concluída antes de T12.01 | Escolha entre extensão da comunidade e SPI próprio (ponto em aberto 1 da decisão 0023), configuração, chave com rotação documentada, domínio de envio de e-mail registrado na retransmissão privada da Apple e exibição em todos os clientes. | Conta com "Ocultar meu e-mail" recebe o código e conclui o cadastro; vínculo só por reautenticação; chave fora do repositório; nenhuma extensão sem versão fixada e código revisado. |

### P14 — Gestão de estúdios

**Situação:** concluída em 10/12/2026, com aceite do responsável. Priorizada em 17/11/2026 e implementada na branch `dev`; testes automatizados executados em 03/12/2026; roteiro `e2e-real` com Admin pelo BFF real e melhorias do painel concluídos em 10/12/2026. Ver [verificação P14](verification/p14.md). Critérios seguem a decisão 0021 e as regras de `requirements.md` e `architecture.md`.

| ID / tarefa | Dependências | Entregável | Aceite e acompanhamento |
| --- | --- | --- | --- |
| T14.01 — [x] Adicionar role interno Admin e concessão operacional pela Identity | T02.06, T10.26 | Admin adicional a Client/Artist, exposto por profiles/me e concedido apenas por ferramenta Identity.Admin. | Implementado; testes unitários e de integração de concessão e acúmulo de roles aprovados em 03/12/2026. Sem concessão pública ou via Keycloak. [Issue #9](https://github.com/vitorvianna05/InkLink-Platform/issues/9). |
| T14.02 — [x] Implementar entidade Studio e associação N:N no Catalog | T03.03, T14.01, T10.26 | Persistência, APIs administrativas, contratos Catalog v2, perfil com lista de estúdios, busca e migração. | Implementado; testes de autorização, contratos v2/v1 e backfill com nomes repetidos aprovados em 03/12/2026. Sem merge automático de nomes legados. [Issue #10](https://github.com/vitorvianna05/InkLink-Platform/issues/10). |
| T14.03 — [x] Atualizar snapshots de Atendimentos para múltiplos estúdios | T04.02, T14.02 | Snapshot imutável de associações nos pedidos novos e versão compatível da representação. | Implementado; testes de persistência do snapshot v3 e compatibilidade v2/legado aprovados em 03/12/2026. Sem seleção de local ou mudança em Agenda. [Issue #12](https://github.com/vitorvianna05/InkLink-Platform/issues/12). |
| T14.04 — [x] Criar painel Admin e exibir vínculos no website | T10.02, T14.01, T14.02, T14.03 | Painel para gestão de estúdios e associações, lista pública nos cards/perfil e perfil do artista somente leitura para vínculos. | Implementado; testes Vitest e Playwright (roles, CSRF, teclado e larguras) aprovados em 03/12/2026; roteiro `e2e-real` com Admin pelo BFF real aprovado em 10/12/2026, com vínculos por nome, busca por cartão e nomes acessíveis distintos. API via BFF/CSRF e autorização no serviço. [Issue #11](https://github.com/vitorvianna05/InkLink-Platform/issues/11). |

### P15 — Cobrança da plataforma

**Referências:** RF10, RF25 e RF26; RNF04, RNF05 e RNF08. **Situação:** em implementação desde 09/12/2026, após a aprovação das propostas da [decisão 0022](decisions/0022-monetization-pagarme.md) (T10.27). Prioridade em relação a P11–P13 a definir pelo responsável.

| ID / tarefa | Dependências | Entregável | Aceite e verificação |
| --- | --- | --- | --- |
| T15.01 — [ ] Criar o serviço Payments e a porta de provedor | T10.27 | Contratos do ponto 13 da decisão 0022 registrados em `docs/contracts/`; serviço com quatro camadas, banco e migrações próprios, Outbox e Inbox, rotas no Gateway e no BFF, portas neutras de recebedor, cobrança e notificação, adaptador simulado e adaptador Pagar.me (sandbox), configuração por ambiente e inclusão no Compose e no ambiente P09. | Testes de arquitetura confirmam que Domain e Application não referenciam o provedor; a mesma suíte de contrato passa no adaptador simulado e no sandbox; chaves só em arquivos ignorados ou segredos do ambiente; nenhuma chave de produção fora de produção. |
| T15.02 — [ ] Cadastrar o artista como recebedor | T15.01 | Cadastro e verificação do recebedor pelo fluxo do provedor, situação no Estúdio do website, contrato interno de situação consumido por Engagements e recusa de proposta sem recebedor ativo. | Só o artista dono cadastra e consulta; dados bancários completos não são guardados nem registrados em logs; recebedor pendente ou recusado impede proposta com erro explícito; indisponibilidade de Payments retorna 503 sem criar proposta. |
| T15.03 — [ ] Cobrar no aceite com split de 10% | T15.02, T04.05; pontos 15–17 da decisão 0022 (decididos em 09/12/2026; o 17 fica fora da primeira entrega) | Reserva da proposta para pagamento em Engagements (`PaymentPending`), cobrança Pix e cartão à vista com divisão calculada, notificações do provedor, eventos `payments.charge-paid.v1` e `payments.charge-failed.v1`, conclusão ou liberação do aceite e retirada do aceite direto com 410. | O valor vem só de Engagements; taxa e parte do artista somam o total (testes de arredondamento); notificação repetida, fora de ordem ou forjada não altera o estado; uma cobrança ativa por proposta; proposta em pagamento não é substituída; pagamento confirmado para proposta inválida é reembolsado; falha definitiva ou resultado desconhecido na criação da cobrança libera a proposta sem cobrança duplicada; a reconciliação recupera notificação perdida e proposta presa em `PaymentPending`; Agenda não confirma reserva com proposta em pagamento; o aceite continua sem reservar horário. |
| T15.04 — [ ] Implementar o pagamento no website | T15.03, T10.05; ponto 20 da decisão 0022 (decidido em 09/12/2026: `tokenizecard.js` com CSP) | "Aceitar e pagar" com Pix (QR Code, copia e cola e validade) e cartão tokenizado pelo componente do provedor; situações aguardando, pago, recusado e expirado; valor total, taxa e parte do artista na visão do artista. | Dados de cartão não passam pelo BFF; a publicação do website tem CSP compatível com o provedor; recarregar mantém a situação consultada no backend; falha não vira sucesso; teclado, foco e leitores de tela verificados; sem sobreposição em 360/768/1280 px; testes de componente, suíte visual e `e2e-real` com o adaptador simulado. |
| T15.05 — [ ] Implementar reembolso, contestação e repasse | T15.03; pontos em aberto 1–4 e 19 da decisão 0022 decididos | Políticas aprovadas de reembolso, contestação, repasse e eventual lançamento automático no Finance. | Critérios detalhados após a decisão dos pontos em aberto; reembolso idempotente, divisão revertida conforme a política e nenhum lançamento duplicado no Finance. |
| T15.06 — [ ] Validar a cobrança integrada | T15.04, T15.05 | Roteiro com o sandbox do Pagar.me e `e2e-real`, evidências em `docs/verification/p15.md` e instruções de operação. | Ciclo pedido, proposta, pagamento, conversa e agenda verificado com o sandbox; como o simulador de Pix do Pagar.me não suporta split, Pix com split é validado da forma acordada com o Pagar.me na contratação; nenhuma chave de produção usada; publicação em produção continua dependente de T10.29. |

## 4. Próximo lote e acompanhamento

P00 foi concluída no nível de decisões e revisão. P01–P10 foram implementadas conforme evidências ligadas em cada etapa. P14 — Gestão de estúdios foi concluída em 10/12/2026 com aceite do responsável; evidências na [verificação P14](verification/p14.md). P11–P13, aplicativos móveis, continuam pendentes. A monetização foi definida na [decisão 0022](decisions/0022-monetization-pagarme.md); P15 (cobrança da plataforma) aguarda a aprovação das propostas técnicas e dos pontos em aberto dessa decisão.

O broker e a primeira integração confiável foram definidos/verificados em P05; stack móvel mantém tarefas próprias. A pesquisa inicial foi definida em P03, conforme decisão 0008. Essas escolhas não eram pré-requisitos do primeiro incremento de Identity.

Ao concluir uma tarefa, manter referência à evidência e atualizar o marco do plano apenas quando seus critérios estiverem demonstrados. Bloqueios devem identificar a dependência concreta e a ação necessária, sem marcar tarefas incompletas como concluídas.

Os itens de backend detalham operações e cenários críticos. Os itens de web e mobile são um refinamento inicial por fluxo e deverão ser decompostos novamente em histórias pequenas antes da respectiva etapa. Nenhuma tarefa futura autoriza adicionar funcionalidades que não façam parte do recorte aprovado.

Este arquivo é mutável. A ordem e o detalhamento devem acompanhar as decisões e entregas, mantendo a prioridade do backend, a autonomia dos serviços e os critérios de segurança e consistência dos documentos de referência.

## Revisão de conformidade P08

T08.05/T08.06: o adaptador de Finance exige os campos obrigatórios dos contratos operacionais e rejeita ausência/null com 503, preservando zero explícito como resultado válido. Scheduling resolve limites de datas civis com meia-noite inexistente/repetida sem rejeitar o período. A regra de validação dos horários de reserva permanece independente. Cenários e resultados da revisão estão em [evidências P08](verification/p08.md).
