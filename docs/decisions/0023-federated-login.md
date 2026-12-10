# Decisão 0023 — Login federado com Google, Facebook e Apple

**Tarefa:** T10.28 ([issue #8](https://github.com/vitorvianna05/InkLink-Platform/issues/8)); orienta T10.30–T10.33. **Situação:** aprovada pelo responsável em 10/12/2026 (escolhas de produto e propostas técnicas). A implementação segue nas tarefas T10.30–T10.33.

Complementa as decisões [0003](0003-authentication.md), [0007](0007-p02-identity-and-sessions.md), [0017](0017-p10-web-login.md) e [0020](0020-p10-registration.md) sem mudar o modelo de autenticação. Continuam valendo:
- Authorization Code com PKCE;
- tokens somente no BFF;
- Keycloak como único emissor dos tokens do InkLink;
- Identity como origem das funções Client, Artist e Admin.

## Contexto

Hoje a conta usa e-mail e senha no Keycloak, com o tema InkLink. O cadastro é feito pela página do próprio Keycloak e a conta fica pendente até o aceite dos termos e a confirmação do e-mail e do celular (decisão 0020). A Identity vincula a conta pelo par emissor e sujeito do token do Keycloak, sem usar o e-mail como chave. A issue #8 pede login com Google e Meta.

Fatos levantados em 10/12/2026 que orientam a decisão:

- **Meta:**
  - O login de consumidores pelo Instagram acabou em 04/12/2024; as APIs atuais do Instagram atendem só contas profissionais. Para o InkLink, "Meta" significa Facebook Login.
  - As permissões `email` e `public_profile` não passam por App Review em apps do tipo Consumer, mas o acesso para pessoas fora da equipe do app exige a verificação da empresa.
  - O Facebook pode não devolver e-mail (contas criadas por telefone) e não informa se o e-mail foi verificado.
  - A Meta exige uma URL de instruções ou de callback para exclusão de dados.
- **Google:**
  - Os escopos `openid`, `email` e `profile` não exigem verificação do app.
  - Exibir nome e logotipo na tela de consentimento exige a verificação de marca, com política de privacidade no mesmo domínio do site e domínios verificados.
- **Apple:**
  - A regra 4.8 da App Store exige que um app iOS com login social ofereça também uma opção equivalente que limite os dados a nome e e-mail e permita ocultar o e-mail. O Sign in with Apple atende a regra.
  - O Keycloak não tem provedor Apple nativo. A Apple exige client secret em JWT assinado, com validade máxima de seis meses, e `response_mode=form_post`; isso pede uma extensão ou um SPI próprio.
- **Keycloak:**
  - O provedor não vincula contas pelo e-mail automaticamente, nem com `trustEmail`. O vínculo automático é desaconselhado quando o cadastro é aberto, como no InkLink.
  - Houve falhas recentes na verificação por e-mail do primeiro login federado: CVE-2026-9087 e CVE-2026-92358. A segunda foi corrigida na 26.8.2, e o projeto usa a 26.8.1.
- **Identity:** a conta nasce pendente somente quando o token traz `email_verified=false` (`CallerContext`). Se o e-mail do provedor fosse aceito como verificado, a conta nasceria ativa, sem termos nem celular, contrariando a RF22 e a RF23.

## Escolhas aprovadas (10/12/2026)

1. **Provedores:** Google e Facebook na primeira entrega. A Apple também entra, com tarefa própria concluída antes da P12. Quando habilitada, ela aparece em todos os clientes (website, Android e iOS), porque a conta é a mesma em todos os canais: quem se cadastra pela Apple no iPhone precisa conseguir entrar no website.
2. **E-mail já cadastrado:** quando o e-mail do provedor já pertence a uma conta InkLink, o vínculo só acontece depois que a pessoa se autentica com um método que a conta já tem (senha ou provedor já vinculado). Não há vínculo automático nem vínculo por link enviado por e-mail.
3. **Confirmação:** a conta criada pelo login social segue a decisão 0020 sem exceções. O e-mail do provedor não é tratado como verificado; a conta nasce pendente e só fica ativa após os termos, o código de e-mail e a confirmação do celular.
4. **Aplicativos:** o iOS oferece Sign in with Apple, Google e Facebook. O Android oferece os mesmos três.

## Propostas técnicas

### Keycloak

- **Versão:** atualizar para a 26.8.2 ou posterior antes de habilitar qualquer provedor.
- **Provedores:** aliases `google` e `facebook`, com os provedores nativos do Keycloak, e `apple`, com extensão ou SPI (ponto em aberto 1).
- **Configuração comum dos provedores:**
  - `trustEmail` desligado, o que leva a conta nova a `email_verified=false` e, portanto, à pendência da decisão 0020.
  - `syncMode` IMPORT: nome e e-mail são importados só no primeiro login; depois o perfil pertence à Identity.
  - `storeToken` desligado: os tokens do provedor não são guardados.
  - Escopos mínimos: `openid email profile` (Google), `email public_profile` (Facebook) e `name email` (Apple).
  - Sem importar a foto, que pertence à Identity (decisão 0018).
  - Sem mapeadores de função ou grupo: nada que venha do provedor concede Client, Artist ou Admin.
- **Fluxo de primeiro login** `inklink first broker login`, cópia do fluxo padrão com uma diferença:
  - Revisão de perfil: pede o que faltar, como o e-mail de uma conta do Facebook sem e-mail ou o nome da Apple depois do primeiro consentimento.
  - Criação da conta quando não existe conta com o mesmo e-mail.
  - Conta existente: confirmação do vínculo seguida **somente** da reautenticação. "Verify Existing Account By Email" fica desabilitado e nenhum autenticador de vínculo automático é usado.
  - A proteção contra força bruta do realm vale para a reautenticação.
- **Gerência de vínculos:** na primeira entrega, os vínculos só são criados no primeiro login. `manage-account-links` sai das funções padrão do realm, para que o console de conta não permita vincular nem desvincular. Isso evita que alguém remova o único meio de acesso à própria conta.
- **Callback de cada provedor:** `https://<host do Keycloak>/realms/inklink/broker/<alias>/endpoint`.

### Identity

- **Sem mudança de código.** O vínculo continua pelo emissor e sujeito do token do Keycloak, que representam o mesmo usuário qualquer que seja o provedor usado. Vincular o Google a uma conta existente não cria outro perfil, e as funções existentes são preservadas.
- **Conta nova criada pelo provedor:** chega com `email_verified=false` e nasce pendente. As regras de termos, códigos e celular único da decisão 0020 valem integralmente.

### BFF

- **Escolha do provedor:** `/bff/login` e `/bff/register` aceitam o parâmetro opcional `provider`, conferido contra uma lista permitida configurada por ambiente (`Bff:IdentityProviders`).
  - Valor fora da lista responde 400 `login.provider_invalid`.
  - Valor válido é enviado ao Keycloak como `kc_idp_hint=<alias>`, o que leva direto ao provedor.
  - Sem o parâmetro, o comportamento atual é mantido.
- **Botões por ambiente:** o BFF informa ao website quais provedores estão habilitados, a partir da mesma configuração, para que um ambiente sem credenciais não mostre botões.
- **Cancelamento ou falha no provedor:** o Keycloak volta à própria página de login com a mensagem. Quando o erro chega ao BFF com state válido, o navegador volta a `/entrar?erro=login&destino=…` (decisão 0017).
- **Sessão:** sessão, renovação e saída ficam inalteradas (decisão 0019). Sair do InkLink não encerra a sessão da pessoa no Google, no Facebook ou na Apple.

### Website

- **`/entrar` e cadastro:** botões "Continuar com Google", "Continuar com Facebook" e, quando habilitado, "Continuar com Apple", acima da entrada por e-mail e senha. Eles levam a `/bff/login?returnUrl=…&provider=…`. Para o provedor, entrar e cadastrar são o mesmo fluxo, porque o primeiro login cria a conta.
- **Marca e scripts:** os botões seguem as diretrizes de marca de cada provedor. O website não carrega SDK nem script dos provedores: todo o fluxo é por redirecionamento, e a CSP não muda.
- **Conta pendente:** passa pela mesma etapa de confirmação do cadastro (T10.24).
- **Páginas do Keycloak:** com o tema InkLink, exibem os botões e as telas do primeiro login (revisão de dados, conta existente e reautenticação) em pt-BR, sem sobreposição em 360, 768 e 1280 px.

### Aplicativos

- **Fluxo:** os apps usam o mesmo broker pelo navegador do sistema (decisão 0003) e podem enviar `kc_idp_hint`. O Google bloqueia login em WebView embutida.
- **Provedores no Android:** o Android exibe também a Apple, porque a conta pode ter sido criada pela Apple em outro aparelho.

### Configuração por ambiente e responsáveis

| Ambiente | Provedores | Credenciais e callbacks | Responsável |
| --- | --- | --- | --- |
| Desenvolvimento local (Keycloak 5189) e P09 (Keycloak 5289) | Provedor OIDC simulado, em um realm próprio no mesmo Keycloak, sempre presente. Google, Facebook e Apple opcionais, com apps de teste de quem executa. | Segredos só em arquivos ignorados (User Secrets e `artifacts/integration/.env`). Callbacks em `https://localhost:5189` ou `https://localhost:5289`. Os scripts registram um provedor somente quando o segredo existe. | Quem executa o ambiente. |
| Testes automatizados (Testcontainers) | Apenas o provedor simulado. | Gerados a cada execução. | Projeto e CI. |
| Homologação | Google, Facebook e Apple, com apps próprios de homologação e identificadores diferentes dos de produção. | Cofre de segredos do ambiente, definido na T10.29. | O responsável do produto cria os apps nas contas da InkLink (Google Cloud, Meta for Developers e Apple Developer). A operação guarda e rotaciona os segredos. |
| Produção | Os mesmos, com apps de produção publicados. | Cofre de segredos. Exige a verificação de marca no Google, a verificação da empresa e o modo Live na Meta, e na Apple o Services ID, a chave e o domínio de e-mail registrado no serviço de retransmissão privada. | Os mesmos da homologação. |

Nenhum segredo de provedor vai para o website, para os aplicativos ou para o repositório. A chave da Apple tem rotação documentada; o client secret em JWT dura no máximo seis meses.

### Cenários de teste

Automatizados, com o provedor OIDC simulado e o Keycloak real:

- conta nova criada pelo provedor nasce pendente e só acessa APIs privadas depois de termos, e-mail e celular;
- e-mail coincidente vincula somente após reautenticação; senha errada não vincula;
- depois do vínculo, o login pelo provedor chega ao mesmo perfil da Identity, com as funções preservadas, inclusive Artist e Admin;
- nenhuma conta é vinculada só pelo e-mail, e atributos de função enviados pelo provedor são ignorados;
- o BFF responde 400 para provedor fora da lista, encaminha `kc_idp_hint` e nunca entrega token do provedor ou do Keycloak ao navegador;
- cancelamento ou erro no provedor volta a `/entrar` com aviso;
- o website mostra os botões conforme a configuração, com teclado, foco e larguras verificados, e o `e2e-real` cobre o fluxo com o provedor simulado.

Manuais em homologação, com contas reais de teste:
- tela de consentimento do Google;
- Facebook com e sem e-mail;
- Apple com "Ocultar meu e-mail", recebendo o código de confirmação pela retransmissão privada.

Logins em provedores reais não são automatizados: os provedores bloqueiam automação e seus termos a restringem.

## Alternativas consideradas

- **Vínculo automático pelo e-mail verificado pelo provedor:** rejeitado. Usa o e-mail como chave de identidade, exige autenticador próprio e abre caminho para tomada de conta com cadastro aberto.
- **Recusar o vínculo e exigir o método original:** preterido. Evita contas duplicadas, mas impede acrescentar o login social a uma conta existente.
- **Verificação do vínculo por link enviado por e-mail:** rejeitada. Exigiria SMTP no Keycloak e expõe a parte do fluxo afetada pelas falhas recentes.
- **Confiar no e-mail do Google e dispensar o código:** preterido. Exigiria mudar a regra de pendência da Identity, e termos e celular continuariam obrigatórios.
- **Login social só no website e no Android:** preterido. O responsável escolheu oferecer os três provedores também no iOS.
- **Instagram:** indisponível para contas pessoais desde 04/12/2024.
- **SDKs dos provedores no website (Google Identity Services, SDK JavaScript do Facebook) com o token enviado ao BFF:** rejeitado. Tokens de terceiros passariam pelo navegador fora do Code + PKCE do Keycloak, e o backend precisaria validá-los, o que contraria a decisão 0003.
- **Provedores ligados diretamente ao BFF, sem o Keycloak:** rejeitado. O Keycloak deixaria de ser o único emissor, e Gateway e serviços teriam de validar vários emissores.

## Pontos em aberto

1. **Apple no Keycloak:** extensão da comunidade, com versão fixada, código revisado e compatibilidade com a 26.8, ou SPI próprio. Decidido na T10.33.
2. **Recuperação de acesso:** a recuperação de senha está desativada no realm (`resetPasswordAllowed=false`). Quem esqueceu a senha, ou perdeu o acesso ao provedor vinculado, depende de suporte administrativo até uma decisão própria, necessária antes da publicação (T10.29).
3. **Exclusão de conta e dados:** URL de instruções de exclusão exigida pela Meta, exclusão de conta dentro do app exigida pela Apple, revogação dos tokens da Apple na exclusão e prazos de retenção (ponto 21 da decisão 0022). Necessário antes de abrir o Facebook ao público e antes da P12.
4. **Pré-requisitos de publicação nos provedores:** política de privacidade e termos definitivos (ponto 6 da decisão 0022) e domínio de produção (T10.29).
5. **Gerência de vínculos:** vincular outro provedor ou desvincular depois do primeiro login fica fora da primeira entrega.

## Consequências

- **Componentes afetados:** a implementação muda Keycloak (versão, provedores e fluxo), BFF (parâmetro `provider`), website (botões) e scripts. Identity, Gateway e serviços de negócio não mudam.
- **Dependência dos provedores:** o login federado depende da disponibilidade de cada provedor; e-mail e senha continuam disponíveis.
- **Segredos novos:** client secret do Google, app secret do Facebook e chave privada da Apple, guardados e rotacionados pela operação.
- **Retransmissão da Apple:** sem registrar o domínio de envio de e-mail da InkLink no serviço de retransmissão privada da Apple, o código de confirmação não chega a quem usa "Ocultar meu e-mail".
- **Tarefas:** a implementação segue em T10.30–T10.33 em `docs/tasks.md`.

## Referências

- [Requisitos](../requirements.md): RF01, RF22 e RF23.
- [Arquitetura](../architecture.md): seção 10.1.
- [Facebook Login — permissões e revisão](https://developers.facebook.com/documentation/facebook-login/guides/permissions/review) e [níveis de acesso](https://developers.facebook.com/docs/graph-api/overview/access-levels/).
- [Fim da Instagram Basic Display API](https://developers.facebook.com/blog/post/2024/09/04/update-on-instagram-basic-display-api).
- [Google — verificação de marca](https://developers.google.com/identity/protocols/oauth2/production-readiness/brand-verification).
- [App Store — regra 4.8 (fórum da Apple)](https://developer.apple.com/forums/thread/765145).
- [Keycloak — integração com provedores de identidade](https://docs.redhat.com/en/documentation/red_hat_build_of_keycloak/26.2/html/server_administration_guide/identity_broker) e [Keycloak 26.6.3 (CVE-2026-9087)](https://www.keycloak.org/2026/06/keycloak-2663-released).
- [Sign in with Apple no Keycloak (fórum)](https://forum.keycloak.org/t/sign-in-with-apple/119).
