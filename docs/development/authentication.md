# Execução de P02 — Identidade, Gateway e BFF

Este guia complementa [Identity/P01](identity.md) e a [decisão 0007](../decisions/0007-p02-identity-and-sessions.md). A política inicial foi aprovada: contas administrativas no Keycloak, Client no primeiro acesso e Artist adicional por operação administrativa. Não há frontend nesta etapa.

## Componentes e isolamento

| Componente | Caminho | Responsabilidade |
| --- | --- | --- |
| Identity | src/backend/services/Identity/src | Perfil privado, vínculo issuer/subject e funções locais. |
| Gateway | src/backend/gateway/InkLink.Gateway | Validar access tokens e encaminhar chamadas a Identity via YARP. |
| BFF | src/backend/bff/InkLink.Bff | Login OIDC/PKCE, sessão por cookie e encaminhamento com token do servidor. |
| Authentication | src/backend/building-blocks/InkLink.Authentication | Validação técnica de tokens e políticas de chamador; sem domínio compartilhado. |
| Admin | src/backend/services/Identity/tools/InkLink.Identity.Admin | Conceder Artist ou Admin em conta já vinculada, fora da superfície HTTP pública. |

Identity, BFF e Keycloak usam bancos privados. BFF não lê o banco de Identity. Keycloak não recebe migrações do produto. Tickets e chaves do BFF são dados operacionais, não entidades compartilhadas entre serviços.

## Preparação local no Windows

Requer PowerShell 7, Docker Linux, SDK de global.json e certificado localhost de desenvolvimento já confiável e exportável. O script não instala certificados nem altera a confiança do sistema. Ele seleciona um certificado existente em CurrentUser/My e CurrentUser/Root e exporta arquivos privados somente para artifacts/local, ignorado pelo Git. O Kestrel do BFF recebe o PFX correspondente explicitamente.

Na raiz:

~~~powershell
dotnet tool restore
dotnet restore InkLink.Platform.slnx --locked-mode
./src/backend/scripts/Initialize-Local.ps1
./src/backend/scripts/Start-Database.ps1
./src/backend/scripts/Configure-Keycloak.ps1
./src/backend/scripts/Apply-Migrations.ps1
dotnet build InkLink.Platform.slnx --configuration Release --no-restore --warnaserror
~~~

O Compose é exclusivamente de desenvolvimento e executa Keycloak em start-dev, mesmo com TLS habilitado. Não é um manifesto de produção. Initialize-Local preserva senhas existentes em .env.local, gera apenas as ausentes e configura User Secrets sem imprimir os valores. O realm resolvido com os segredos e os certificados ficam em artifacts/local. Não compartilhe esses arquivos.

O primeiro import do Keycloak só ocorre se o realm não existir. Configure-Keycloak sincroniza os clientes e scopes conhecidos em um realm local existente, preservando usuários. Ele só se conecta ao endereço HTTPS localhost documentado, usa a credencial bootstrap local e aguarda a disponibilidade do emissor por tempo limitado. O realm versionado exige TLS, contém basic/profile e o scope técnico, não contém contas de demonstração e não habilita password grant nos clientes do produto.

Para Linux ou outro ambiente, configure as variáveis correspondentes diretamente e forneça um certificado PFX compartilhado com chave privada. A seleção automática pelo provider Cert: do PowerShell é específica do Windows. Não use os certificados de desenvolvimento em produção.

## Inicialização dos processos

Em três terminais na raiz, mantendo o ambiente Development explícito:

~~~powershell
dotnet run --project src/backend/services/Identity/src/InkLink.Identity.Api --configuration Release --no-build -- --environment Development --urls http://127.0.0.1:5180
dotnet run --project src/backend/gateway/InkLink.Gateway --configuration Release --no-build -- --environment Development --urls http://127.0.0.1:5191
dotnet run --project src/backend/bff/InkLink.Bff --configuration Release --no-build -- --environment Development --urls https://localhost:5192
~~~

As linhas representam processos separados. Keycloak: https://localhost:5189. BFF: https://localhost:5192/bff/login. Os endereços HTTP dos dois serviços são apenas loopback de desenvolvimento. Publicação exige HTTPS e configuração própria.

Crie uma conta no console administrativo do realm inklink, com senha definida pelo operador. A senha bootstrap local está em .env.local; não é uma senha de produção. O login usa a tela do Keycloak e retorna para /bff/session. Consulte /api/v1/profiles/me pelo mesmo BFF para criar/recuperar o perfil interno. Repetir o acesso preserva o ID.

## Contratos

| Rota | Acesso e resultados principais |
| --- | --- |
| GET /api/v1/profiles/me | Access token de usuário aprovado: 200 com id, displayName e roles. 401 sem token válido; 403 para chamador técnico/não autorizado; 403 `account.confirmation_required` enquanto o cadastro próprio está pendente. |
| PUT /api/v1/profiles/me | Apenas displayName. 204 ao atualizar; 400 para nome vazio, JSON inválido ou campos extras; 401/403 conforme autenticação. |
| GET /api/v1/internal/profiles/{id} | Somente cliente técnico autorizado com identity.profile.read. 200 com id/displayName, 404 se inexistente, 401/403 se não autorizado. Com `include=photo`, inclui `photoUrl`/`photoThumbnailUrl` (assinados e de curta duração quando a foto é privada); hoje só Messaging pede a foto, depois de validar a participação. |
| GET /bff/login | Inicia OIDC por código, PKCE S256, state/nonce e PAR quando anunciado pelo provedor. Sem `returnUrl`, retorna para /bff/session. Com `returnUrl` (caminho local), retorna ao website nesse caminho, prefixado por `Bff:WebOrigin` quando configurado; valor inválido responde 400 `login.return_url_invalid`. Falha do provedor nesse fluxo volta a `/entrar?erro=login`. |
| GET /api/v1/registration | Situação do cadastro da conta: termos, e-mail, celular, pedido de Artist e horários de reenvio. Disponível também para a conta pendente. |
| PUT /api/v1/registration/terms | `{ version }` igual à versão vigente; 200 com a situação, 409 `registration.terms_outdated` se divergente. |
| PUT /api/v1/registration/phone | `{ phoneNumber }` normalizado para E.164 (+55 por padrão); trocar o número exige nova confirmação. 400 `registration.phone_invalid`. |
| POST /api/v1/registration/codes | `{ channel: email\|phone }`: 202 e código de 8 dígitos enviado ao contato. 429 com Retry-After para reenvio antes de 60 s ou mais de 5 envios por hora; 503 `registration.channel_unavailable` se o canal falhar. |
| POST /api/v1/registration/codes/verify | `{ channel, code }`: 200 confirma o contato; 400 `code_invalid`/`code_expired`/`code_attempts_exceeded`. Conclui o cadastro quando termos, e-mail e celular estão confirmados. |
| POST /api/v1/registration/artist-request | Conta ativa solicita a função Artist; 200 com `artistRequest=Pending`. A concessão é administrativa. |
| GET /bff/register | Igual a /bff/login, com `prompt=create` (na requisição PAR) para abrir o cadastro do Keycloak; `returnUrl` local obrigatório. |
| GET /bff/session | 200 com authenticated e name da identidade federada; 401 sem sessão válida. Perfil e funções atuais são consultados em Identity. Não devolve tokens. |
| GET /bff/antiforgery | Sessão válida: devolve requestToken e cookie antiforgery. |
| POST /bff/logout | Sessão e X-CSRF-TOKEN válidos: remove ticket durável e redireciona ao logout OIDC. Sem CSRF: 400. |

As variantes /api/v1/profiles/me e /api/v1/profiles/me/ usam a mesma identidade para GET e PUT. Apenas endpoints suportados e autorizados disparam o comando de bootstrap; um método não mapeado não cria conta.

O OpenAPI de Identity, em /openapi/v1.json durante Development/Testing, declara Bearer nas operações privadas e schemas de erros, incluindo erros por campo e resposta 500. Erros não dependem de preferência de mídia para usar application/problem+json.

O navegador envia cookies ao BFF. Para PUT e POST, primeiro obtenha requestToken e envie-o em X-CSRF-TOKEN, preservando o cookie antiforgery. O BFF troca qualquer Authorization recebido pelo access token do ticket armazenado no servidor; Gateway remove cookies e headers de identidade não confiáveis antes de encaminhar.

A sessão termina após 30 minutos sem uso ou 8 horas depois do login ([decisão 0019](../decisions/0019-p10-session-renewal.md)). O BFF renova o access token no servidor quando faltam 60 segundos para vencer, com refresh token de uso único, e serializa a renovação por sessão com bloqueio consultivo do PostgreSQL. Refresh token revogado ou expirado encerra a sessão com 401; a expiração exige novo login. Tickets e material de Data Protection são compartilhados no banco privado e protegidos pelo certificado configurado. Logout invalida o ticket em todas as instâncias do BFF; não depende apenas de apagar o cookie.

## Cadastro pelo próprio usuário

Modelo aprovado na [decisão 0020](../decisions/0020-p10-registration.md). O website chama /bff/register, que abre a página de cadastro do Keycloak com o tema InkLink (e-mail como usuário, senha, nome e sobrenome); nenhuma senha passa pelo website. No retorno, o token traz `email_verified=false` pelo scope `inklink.contact` e Identity cria o perfil **pendente** com a função Client. Enquanto pendente, /api/v1/profiles/me responde 403 `account.confirmation_required` e, como todos os serviços resolvem a conta por essa rota, as APIs privadas ficam bloqueadas; só /api/v1/registration fica disponível. Contas criadas pelo console administrativo, sem a reivindicação, seguem ativas.

O cadastro conclui quando a versão vigente dos termos (`Registration:TermsVersion`) é aceita e e-mail e celular são confirmados por código, em qualquer ordem. Códigos: 8 dígitos aleatórios, guardados como HMAC-SHA256 com `Registration:CodeSecret`, uso único, válidos por 10 minutos, 5 tentativas, 60 s entre envios e 5 envios por hora por canal. Um celular confirmado não pode ser confirmado por outra conta. Logs não registram código nem destino.

Em desenvolvimento, o Compose sobe o Mailpit: SMTP em 127.0.0.1:5185 e caixa de entrada em http://127.0.0.1:5184. Com `Contact:SmsProvider=Simulator` (só Development/Testing), o SMS é entregue ao Mailpit como mensagem para `<dígitos E.164>@sms.inklink.test`. Na P09, as portas são 5285 (SMTP) e 5284 (caixa). Initialize-Local grava o segredo dos códigos e o endereço SMTP nos User Secrets de Identity.

A função Artist continua administrativa: a conta ativa pede a função em Meu espaço, e o operador lista os pedidos e concede com o mesmo utilitário da seção seguinte:

~~~powershell
dotnet run --project src/backend/services/Identity/tools/InkLink.Identity.Admin --configuration Release --no-build -- list-artist-requests
~~~

A listagem traz perfil, nome, data do pedido, issuer e subject, que são os argumentos de `grant-artist`.

O role interno Admin também só pode ser concedido por operação confiável. Use o mesmo executável, com `IdentityDatabase__ConnectionString` configurada com a credencial operacional da Identity:

~~~powershell
dotnet run --project src/backend/services/Identity/tools/InkLink.Identity.Admin --configuration Release --no-build -- grant-admin https://localhost:5189/realms/inklink SUBJECT_DO_KEYCLOAK
~~~

O painel web não concede roles. `GET /api/v1/profiles/me` inclui `Admin` no array `roles` quando Identity confirma a atribuição; nenhuma função é derivada de formulário, claim do Keycloak, header ou BFF.

## Ativação administrativa de Artist

Após o primeiro acesso da conta, o operador identifica issuer e subject no provedor. Injete IdentityDatabase__ConnectionString com a credencial administrativa por mecanismo seguro e execute:

~~~powershell
dotnet run --project src/backend/services/Identity/tools/InkLink.Identity.Admin --configuration Release --no-build -- grant-artist https://localhost:5189/realms/inklink SUBJECT_DO_KEYCLOAK
~~~

O processo retorna 0 em sucesso, 2 para argumentos inválidos, 3 se a conta ainda não foi vinculada e 1 para erro operacional sanitizado. Não informe connection strings nos argumentos nem compartilhe o ambiente administrativo com frontends. Não existe endpoint de concessão de Artist. O próximo GET do perfil retorna Client e Artist, sem depender de alterar ou emitir novamente o access token.

## Configuração em outros ambientes

- Identity e Gateway: Authentication__Authority, Authentication__Audience e arrays Authentication__UserClients__0... / Authentication__TechnicalClients__0... . AllowHttpMetadata deve permanecer false em produção.
- Identity: IdentityDatabase__ConnectionString com a credencial de execução; Registration__CodeSecret (32+ caracteres, do cofre) e Registration__TermsVersion; Contact__SmtpHost, SmtpPort, SmtpSsl, SmtpUsername, SmtpPassword e From do provedor de e-mail. Fora de Development/Testing não há simulador de SMS: o envio por celular responde 503 até haver provedor aprovado.
- Gateway: Gateway__IdentityAddress com URL HTTPS do serviço.
- BFF: Bff__Authority, ClientId, ClientSecret, GatewayAddress, ConnectionString, CertificatePath, CertificatePassword; no ambiente, use o separador duplo de .NET, como Bff__ClientId. Certificado deve estar válido e conter chave privada; a mesma aplicação, banco e material de proteção são compartilhados pelas instâncias.
- Kestrel do BFF e infraestrutura de entrada: configurar HTTPS com certificado apropriado ao ambiente. A chave de proteção de sessão não substitui o certificado TLS do servidor.

Os endpoints e clientes do realm devem ser ajustados para as origens publicadas. Segredos vêm do cofre/ambiente; não copie .env.local, User Secrets nem clientes de teste. Aplicar as migrações de Identity e BFF é uma etapa separada com as credenciais proprietárias, nunca no startup. Rotação de certificados precisa preservar o material necessário para ler tickets/chaves ainda válidos; a operação definitiva é refinada em P09.

## Testes

~~~powershell
dotnet test InkLink.Platform.slnx --configuration Release --no-build --logger "trx;LogFilePrefix=p02" --results-directory artifacts/test-results
~~~

A integração usa PostgreSQL real e Keycloak HTTPS descartável, com certificado temporário validado por correspondência exata apenas nos hosts de teste. Não instala raízes de confiança. Testes de API usam clientes descartáveis com password grant somente dentro da fixture; o BFF é testado pelo fluxo real de código com PKCE/PAR, formulário do provedor, cookies e troca de código.

Cenários incluem duas contas, funções, vínculo concorrente, emissor, ID token, assinatura adulterada, destinatário incorreto, expiração, acesso direto e pelo Gateway, sessão entre instâncias, CSRF e logout. Resultados consolidados ficam na verificação da P02; testes não substituem a autorização nos serviços.

## Logs e coordenação dos casos de uso

ProvisionAccount, ActivateArtist e UpdateMyProfile coordenam as alterações em Application; o repositório fica restrito às consultas, escrita atômica e tradução de conflito de chave. GetMyProfile permanece somente leitura, após o bootstrap explícito de primeiro acesso. Nenhum endpoint administrativo foi adicionado.

Os três processos .NET registram cada requisição com Method, Path (sem query), StatusCode e ElapsedMs. O escopo JSON inclui service e traceId. Use X-Trace-Id ou o traceId do Problem Details para localizar o evento, inclusive em rejeições de autenticação e erros tratados. Não habilite logs de URL completa, headers de credenciais ou conteúdo de tickets para obter correlação.

## Cliente da documentação interativa

A decisão 0012 acrescenta inklink-swagger à lista de chamadores humanos aprovados em desenvolvimento. Cliente público, Authorization Code/PKCE S256, escopos openid/profile, sem segredo, password grant ou Client Credentials. Initialize-Local e Configure-Keycloak configuram o ambiente local preservando contas. A ferramenta usa access token em memória; o fluxo do website via BFF continua com tokens no servidor. Guia: gateway-documentation.md.
