# Aplica a um realm existente as configurações versionadas de sessão, tokens, tema, idioma e cadastro
# (decisões 0019, 0020 e T10.21). O Keycloak só importa o realm na primeira inicialização.
param(
    [Parameter(Mandatory)][string]$BaseUri,
    [Parameter(Mandatory)][string]$AdminPassword,
    [string]$RealmFile = (Join-Path $PSScriptRoot '../identity-provider/inklink-realm.json')
)
$ErrorActionPreference = 'Stop'
$realm = Get-Content -LiteralPath $RealmFile -Raw | ConvertFrom-Json -AsHashtable
$keys = 'accessTokenLifespan','ssoSessionIdleTimeout','ssoSessionMaxLifespan','revokeRefreshToken','refreshTokenMaxReuse','loginTheme','internationalizationEnabled','supportedLocales','defaultLocale','registrationAllowed','registrationEmailAsUsername','duplicateEmailsAllowed','verifyEmail','bruteForceProtected'
$update = @{}
foreach ($key in $keys) { if ($realm.ContainsKey($key)) { $update[$key] = $realm[$key] } }
# O token administrativo do realm master dura 60 s por padrão; etapas longas pedem um novo.
function New-AdminHeaders {
    $token = Invoke-RestMethod "$BaseUri/realms/master/protocol/openid-connect/token" -Method Post -TimeoutSec 30 -ContentType 'application/x-www-form-urlencoded' -Body @{ grant_type = 'password'; client_id = 'admin-cli'; username = 'admin'; password = $AdminPassword }
    return @{ Authorization = 'Bearer ' + $token.access_token }
}
$headers = New-AdminHeaders
$null = Invoke-WebRequest "$BaseUri/admin/realms/inklink" -Method Put -Headers $headers -ContentType 'application/json' -Body ($update | ConvertTo-Json -Depth 5) -TimeoutSec 30
$current = Invoke-RestMethod "$BaseUri/admin/realms/inklink" -Headers $headers -TimeoutSec 30
foreach ($key in $keys) {
    if ($update.ContainsKey($key) -and (($current.$key | ConvertTo-Json -Compress) -ne ($update[$key] | ConvertTo-Json -Compress))) { throw "Realm setting $key was not applied." }
}
# Escopo inklink.contact (decisão 0020): email e email_verified no access token dos clientes de usuário.
$scope = $realm.clientScopes | Where-Object { $_.name -eq 'inklink.contact' } | Select-Object -First 1
if (-not $scope) { throw 'Realm file has no inklink.contact client scope.' }
$existing = @(Invoke-RestMethod "$BaseUri/admin/realms/inklink/client-scopes" -Headers $headers -TimeoutSec 30 | ForEach-Object { $_ }) | Where-Object { $_.name -eq 'inklink.contact' } | Select-Object -First 1
if (-not $existing) {
    $null = Invoke-WebRequest "$BaseUri/admin/realms/inklink/client-scopes" -Method Post -Headers $headers -ContentType 'application/json' -Body ($scope | ConvertTo-Json -Depth 10) -TimeoutSec 30
    $existing = @(Invoke-RestMethod "$BaseUri/admin/realms/inklink/client-scopes" -Headers $headers -TimeoutSec 30 | ForEach-Object { $_ }) | Where-Object { $_.name -eq 'inklink.contact' } | Select-Object -First 1
}
foreach ($client in $realm.clients | Where-Object { $_.defaultClientScopes -contains 'inklink.contact' }) {
    $found = @(Invoke-RestMethod "$BaseUri/admin/realms/inklink/clients?clientId=$($client.clientId)" -Headers $headers -TimeoutSec 30 | ForEach-Object { $_ }) | Select-Object -First 1
    if (-not $found) { continue }
    $assigned = @(Invoke-RestMethod "$BaseUri/admin/realms/inklink/clients/$($found.id)/default-client-scopes" -Headers $headers -TimeoutSec 30 | ForEach-Object { $_ })
    if (-not ($assigned | Where-Object { $_.name -eq 'inklink.contact' })) {
        $null = Invoke-WebRequest "$BaseUri/admin/realms/inklink/clients/$($found.id)/default-client-scopes/$($existing.id)" -Method Put -Headers $headers -TimeoutSec 30
    }
}
# Escopos e clientes técnicos acrescentados depois da criação do realm (P15: inklink-payments). Sincronização aditiva:
# cria o que falta e acrescenta escopos opcionais, sem alterar nem remover configurações existentes.
$headers = New-AdminHeaders
$scopes = @(Invoke-RestMethod "$BaseUri/admin/realms/inklink/client-scopes" -Headers $headers -TimeoutSec 30 | ForEach-Object { $_ })
foreach ($definition in @($realm.clientScopes | Where-Object { $_.name -notin $scopes.name })) {
    $null = Invoke-WebRequest "$BaseUri/admin/realms/inklink/client-scopes" -Method Post -Headers $headers -ContentType 'application/json' -Body ($definition | ConvertTo-Json -Depth 10) -TimeoutSec 30
}
$scopes = @(Invoke-RestMethod "$BaseUri/admin/realms/inklink/client-scopes" -Headers $headers -TimeoutSec 30 | ForEach-Object { $_ })
foreach ($client in $realm.clients) {
    $headers = New-AdminHeaders
    $found = @(Invoke-RestMethod "$BaseUri/admin/realms/inklink/clients?clientId=$($client.clientId)" -Headers $headers -TimeoutSec 30 | ForEach-Object { $_ }) | Where-Object { $_.clientId -eq $client.clientId } | Select-Object -First 1
    if (-not $found) {
        # O modelo versionado não tem segredos; o cliente é criado com o arquivo do ambiente (Configure-Keycloak.ps1 ou Initialize-Integration.ps1).
        if ([string]$client.secret -like '*${*') { Write-Warning "Client $($client.clientId) is missing and the realm file has no secret for it."; continue }
        $null = Invoke-WebRequest "$BaseUri/admin/realms/inklink/clients" -Method Post -Headers $headers -ContentType 'application/json' -Body ($client | ConvertTo-Json -Depth 20) -TimeoutSec 30
        $found = @(Invoke-RestMethod "$BaseUri/admin/realms/inklink/clients?clientId=$($client.clientId)" -Headers $headers -TimeoutSec 30 | ForEach-Object { $_ }) | Where-Object { $_.clientId -eq $client.clientId } | Select-Object -First 1
        if (-not $found) { throw "Unable to create client $($client.clientId)." }
    }
    $assigned = @(Invoke-RestMethod "$BaseUri/admin/realms/inklink/clients/$($found.id)/optional-client-scopes" -Headers $headers -TimeoutSec 30 | ForEach-Object { $_ })
    foreach ($name in @($client.optionalClientScopes | Where-Object { $_ -and $_ -notin $assigned.name })) {
        $scope = $scopes | Where-Object { $_.name -eq $name } | Select-Object -First 1
        if (-not $scope) { throw "Client scope $name is missing." }
        $null = Invoke-WebRequest "$BaseUri/admin/realms/inklink/clients/$($found.id)/optional-client-scopes/$($scope.id)" -Method Put -Headers $headers -TimeoutSec 30
    }
}
Write-Host 'Keycloak realm session, token, theme, locale, registration, client scope and service client settings are in sync.'
