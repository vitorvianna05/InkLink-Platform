# Executar o backend no Visual Studio

Ambiente de desenvolvimento (portas 5180–5197, User Secrets e Compose em `src/backend/compose.yaml`). Não usa o ambiente isolado de integração P09.

## Pré-requisitos (uma vez, na raiz, PowerShell 7)

O Compose não fica na raiz: `docker compose up` sem `-f` falha com "no configuration file provided". Use os scripts:

~~~powershell
dotnet dev-certs https --trust
dotnet tool restore
dotnet restore InkLink.Platform.slnx --locked-mode
./src/backend/scripts/Initialize-Local.ps1
./src/backend/scripts/Start-Database.ps1
./src/backend/scripts/Configure-Keycloak.ps1
./src/backend/scripts/Apply-Migrations.ps1
~~~

Nas execuções seguintes basta `Start-Database.ps1` (e `Apply-Migrations.ps1` quando houver migração nova).

## Projeto de inicialização

A solução tem 59 projetos e apenas oito são executáveis. Bibliotecas, testes e pastas de solução não podem ser iniciados; o Visual Studio exibe "Não foi possível começar o projeto de inicialização" quando o selecionado não é executável ou quando um perfil de vários projetos não inicia nenhum.

O arquivo versionado `InkLink.Platform.slnLaunch` define dois perfis de inicialização múltipla:

| Perfil | Hosts |
| --- | --- |
| Backend completo | Identity, Catalog, Engagements, Messaging, Scheduling, Finance, Gateway e BFF |
| Backend sem BFF | os mesmos, exceto BFF |

Selecione o perfil na lista ao lado do botão Iniciar e pressione F5. Perfis criados localmente pelo diálogo "Configurar Projetos de Inicialização" ficam em `InkLink.Platform.slnLaunch.user`, ignorado pelo Git; um perfil vazio (por exemplo "Novo Perfil") causa o erro acima.

Para depurar um único host, clique com o botão direito no projeto `*.Api`, `InkLink.Gateway` ou `InkLink.Bff` e escolha "Definir como Projeto de Inicialização". Os demais hosts dos quais ele depende precisam estar em execução.

| Host | Endereço |
| --- | --- |
| Identity | http://127.0.0.1:5180 |
| Gateway / Swagger | http://127.0.0.1:5191/swagger |
| BFF | https://localhost:5192 |
| Catalog | http://127.0.0.1:5193 |
| Engagements | http://localhost:5194 |
| Messaging | http://localhost:5195 |
| Scheduling | http://127.0.0.1:5196 |
| Finance | http://127.0.0.1:5197 |
| Keycloak | https://localhost:5189 |
