$ErrorActionPreference = 'Stop'
$repoRoot = (Resolve-Path "$PSScriptRoot/../../..").Path
$envFile = Join-Path $repoRoot '.env.local'
if (-not (Test-Path -LiteralPath $envFile)) {
    $entries = foreach ($name in 'POSTGRES_PASSWORD', 'IDENTITY_OWNER_PASSWORD', 'IDENTITY_APP_PASSWORD') {
        $secretValue = [Convert]::ToHexString([Security.Cryptography.RandomNumberGenerator]::GetBytes(32))
        "$name=$secretValue"
    }
    [IO.File]::WriteAllLines($envFile, $entries)
}
$requiredKeys = 'FINANCE_POSTGRES_PASSWORD', 'FINANCE_OWNER_PASSWORD', 'FINANCE_APP_PASSWORD', 'INKLINK_SCHEDULING_SECRET', 'SCHEDULING_POSTGRES_PASSWORD', 'SCHEDULING_OWNER_PASSWORD', 'SCHEDULING_APP_PASSWORD', 'INKLINK_SCHEDULING_PUBLISHER_PASSWORD', 'INKLINK_RESERVATION_CONSUMER_PASSWORD', 'INKLINK_MESSAGING_SECRET', 'BFF_POSTGRES_PASSWORD', 'BFF_OWNER_PASSWORD', 'BFF_APP_PASSWORD', 'KEYCLOAK_DB_PASSWORD', 'KEYCLOAK_ADMIN_PASSWORD', 'INKLINK_BFF_SECRET', 'INKLINK_CATALOG_SECRET', 'INKLINK_ENGAGEMENTS_SECRET', 'BFF_CERT_PASSWORD', 'CATALOG_POSTGRES_PASSWORD', 'CATALOG_OWNER_PASSWORD', 'CATALOG_APP_PASSWORD', 'ENGAGEMENTS_POSTGRES_PASSWORD', 'ENGAGEMENTS_OWNER_PASSWORD', 'ENGAGEMENTS_APP_PASSWORD', 'MESSAGING_POSTGRES_PASSWORD', 'MESSAGING_OWNER_PASSWORD', 'MESSAGING_APP_PASSWORD', 'INKLINK_BROKER_PASSWORD', 'INKLINK_BROKER_PUBLISHER_PASSWORD', 'INKLINK_BROKER_CONSUMER_PASSWORD', 'OBJECT_STORAGE_CATALOG_SECRET', 'OBJECT_STORAGE_IDENTITY_SECRET', 'INKLINK_IDENTITY_PUBLISHER_PASSWORD', 'INKLINK_CATALOG_CONSUMER_PASSWORD', 'REGISTRATION_CODE_SECRET', 'PAYMENTS_POSTGRES_PASSWORD', 'PAYMENTS_OWNER_PASSWORD', 'PAYMENTS_APP_PASSWORD', 'INKLINK_PAYMENTS_SECRET', 'INKLINK_PAYMENTS_PUBLISHER_PASSWORD', 'INKLINK_PAYMENT_CONSUMER_PASSWORD'
$existing = Get-Content -LiteralPath $envFile
foreach ($name in $requiredKeys) {
    if (-not ($existing -match "^$name=")) {
        $secretValue = [Convert]::ToHexString([Security.Cryptography.RandomNumberGenerator]::GetBytes(32))
        Add-Content -LiteralPath $envFile -Value "$name=$secretValue"
    }
}
$settings = @{}
foreach ($line in Get-Content -LiteralPath $envFile) {
    if ($line -match '^([A-Z_]+)=(.+)$') { $settings[$matches[1]] = $matches[2] }
}
$apiProject = Join-Path $repoRoot 'src/backend/services/Identity/src/InkLink.Identity.Api'
$runtimeConnection = 'Host=127.0.0.1;Port=54329;Database=inklink_identity;Username=inklink_identity_app;Password=' + $settings.IDENTITY_APP_PASSWORD
# JSON on standard input keeps the connection string out of command arguments.
@{ IdentityDatabase = @{ ConnectionString = $runtimeConnection } } | ConvertTo-Json | dotnet user-secrets set --project $apiProject
if ($LASTEXITCODE -ne 0) { throw 'Unable to configure local user secrets.' }
Write-Host 'Local secrets configured. Existing credentials were preserved.'

$localDirectory = Join-Path $repoRoot 'artifacts/local'
New-Item -ItemType Directory -Path $localDirectory -Force | Out-Null
$certificatePath = Join-Path $localDirectory 'bff-protection.pfx'
if (-not (Test-Path -LiteralPath $certificatePath)) {
    $rsa = [Security.Cryptography.RSA]::Create(3072)
    try {
        $request = [Security.Cryptography.X509Certificates.CertificateRequest]::new('CN=InkLink Local Protection', $rsa, [Security.Cryptography.HashAlgorithmName]::SHA256, [Security.Cryptography.RSASignaturePadding]::Pkcs1)
        $certificate = $request.CreateSelfSigned([DateTimeOffset]::UtcNow.AddMinutes(-1), [DateTimeOffset]::UtcNow.AddYears(1))
        try { [IO.File]::WriteAllBytes($certificatePath, $certificate.Export([Security.Cryptography.X509Certificates.X509ContentType]::Pfx, $settings.BFF_CERT_PASSWORD)) }
        finally { $certificate.Dispose() }
    } finally { $rsa.Dispose() }
}
# Export only an existing trusted localhost certificate; never change certificate trust here.
$tlsCertificate = Get-ChildItem Cert:\CurrentUser\My | Where-Object { $_.Subject -eq 'CN=localhost' -and $_.HasPrivateKey -and $_.NotAfter -gt [DateTime]::Now -and (Test-Path "Cert:\CurrentUser\Root\$($_.Thumbprint)") } | Sort-Object NotAfter -Descending | Select-Object -First 1
if (-not $tlsCertificate) { throw 'Configure a trusted .NET HTTPS development certificate first.' }
[IO.File]::WriteAllText("$localDirectory/localhost.pem", $tlsCertificate.ExportCertificatePem())
[IO.File]::WriteAllBytes("$localDirectory/localhost-https.pfx", $tlsCertificate.Export([Security.Cryptography.X509Certificates.X509ContentType]::Pfx, $settings.BFF_CERT_PASSWORD))
$tlsPrivateKey = [Security.Cryptography.X509Certificates.RSACertificateExtensions]::GetRSAPrivateKey($tlsCertificate)
try { [IO.File]::WriteAllText("$localDirectory/localhost.key", $tlsPrivateKey.ExportPkcs8PrivateKeyPem()) }
finally { $tlsPrivateKey.Dispose() }
$realm = [IO.File]::ReadAllText((Join-Path $repoRoot 'src/backend/identity-provider/inklink-realm.json'))
$realm = $realm.Replace(([string][char]36 + '{INKLINK_BFF_SECRET}'), $settings.INKLINK_BFF_SECRET).Replace(([string][char]36 + '{INKLINK_CATALOG_SECRET}'), $settings.INKLINK_CATALOG_SECRET)
$realm = $realm.Replace(([string][char]36 + '{INKLINK_ENGAGEMENTS_SECRET}'), $settings.INKLINK_ENGAGEMENTS_SECRET)
$realm = $realm.Replace(([string][char]36 + '{INKLINK_MESSAGING_SECRET}'), $settings.INKLINK_MESSAGING_SECRET)
$realm = $realm.Replace(([string][char]36 + '{INKLINK_SCHEDULING_SECRET}'), $settings.INKLINK_SCHEDULING_SECRET)
$realm = $realm.Replace(([string][char]36 + '{INKLINK_PAYMENTS_SECRET}'), $settings.INKLINK_PAYMENTS_SECRET)
[IO.File]::WriteAllText((Join-Path $localDirectory 'inklink-realm.json'), $realm)
# Identidades do SeaweedFS local: template versionado com segredos gerados apenas no arquivo ignorado.
$objectStorage = [IO.File]::ReadAllText((Join-Path $repoRoot 'src/backend/scripts/object-storage-identities.json'))
foreach ($name in 'OBJECT_STORAGE_CATALOG_SECRET', 'OBJECT_STORAGE_IDENTITY_SECRET') { $objectStorage = $objectStorage.Replace(([string][char]36 + '{' + $name + '}'), $settings[$name]) }
[IO.File]::WriteAllText((Join-Path $localDirectory 'object-storage.json'), $objectStorage)
$authentication = @{ Authority = 'https://localhost:5189/realms/inklink'; Audience = 'inklink-api'; UserClients = @('inklink-bff', 'inklink-ios', 'inklink-android', 'inklink-swagger'); TechnicalClients = @('inklink-catalog', 'inklink-messaging', 'inklink-scheduling'); AllowHttpMetadata = $false }
@{ Authentication = $authentication } | ConvertTo-Json -Depth 5 | dotnet user-secrets set --project $apiProject
if ($LASTEXITCODE -ne 0) { throw 'Unable to configure Identity authentication.' }
@{ Authentication = $authentication; Gateway = @{ IdentityAddress = 'http://127.0.0.1:5180/'; CatalogAddress = 'http://127.0.0.1:5193/'; EngagementsAddress = 'http://127.0.0.1:5194/'; MessagingAddress = 'http://127.0.0.1:5195/'; SchedulingAddress = 'http://127.0.0.1:5196/'; FinanceAddress = 'http://127.0.0.1:5197/'; PaymentsAddress = 'http://127.0.0.1:5198/' } } | ConvertTo-Json -Depth 5 | dotnet user-secrets set --project "$repoRoot/src/backend/gateway/InkLink.Gateway"
if ($LASTEXITCODE -ne 0) { throw 'Unable to configure Gateway.' }
@{ Kestrel = @{ Certificates = @{ Default = @{ Path = "$localDirectory/localhost-https.pfx"; Password = $settings.BFF_CERT_PASSWORD } } }; Bff = @{ Authority = $authentication.Authority; ClientId = 'inklink-bff'; ClientSecret = $settings.INKLINK_BFF_SECRET; GatewayAddress = 'http://127.0.0.1:5191/'; WebOrigin = 'https://localhost:5173'; ConnectionString = ('Host=127.0.0.1;Port=54330;Database=inklink_bff;Username=inklink_bff_app;Password=' + $settings.BFF_APP_PASSWORD); CertificatePath = $certificatePath; CertificatePassword = $settings.BFF_CERT_PASSWORD; AllowHttpMetadata = $false } } | ConvertTo-Json -Depth 5 | dotnet user-secrets set --project "$repoRoot/src/backend/bff/InkLink.Bff"
if ($LASTEXITCODE -ne 0) { throw 'Unable to configure BFF.' }
Write-Host 'Identity, Gateway, BFF and local Keycloak import configured without printing credentials.'

@{ CatalogDatabase = @{ ConnectionString = ('Host=127.0.0.1;Port=54331;Database=inklink_catalog;Username=inklink_catalog_app;Password=' + $settings.CATALOG_APP_PASSWORD) }; Authentication = $authentication; Catalog = @{ IdentityAddress = 'http://127.0.0.1:5180/' } } | ConvertTo-Json -Depth 5 | dotnet user-secrets set --project "$repoRoot/src/backend/services/Catalog/src/InkLink.Catalog.Api"
if ($LASTEXITCODE -ne 0) { throw 'Unable to configure Catalog.' }

@{ EngagementsDatabase = @{ ConnectionString = ('Host=127.0.0.1;Port=54332;Database=inklink_engagements;Username=inklink_engagements_app;Password=' + $settings.ENGAGEMENTS_APP_PASSWORD) }; Authentication = $authentication; Engagements = @{ IdentityAddress = 'http://127.0.0.1:5180/'; CatalogAddress = 'http://127.0.0.1:5193/'; SchedulingAddress = 'http://127.0.0.1:5196/'; MessagingAddress = 'http://127.0.0.1:5195/'; PaymentsAddress = 'http://127.0.0.1:5198/'; ClientSecret = $settings.INKLINK_ENGAGEMENTS_SECRET }; Broker = @{ ReservationConsumerUri = ('amqp://inklink_reservation_consumer:' + $settings.INKLINK_RESERVATION_CONSUMER_PASSWORD + '@127.0.0.1:5673/'); PaymentConsumerUri = ('amqp://inklink_payment_consumer:' + $settings.INKLINK_PAYMENT_CONSUMER_PASSWORD + '@127.0.0.1:5673/'); Uri = ('amqp://inklink_publisher:' + $settings.INKLINK_BROKER_PUBLISHER_PASSWORD + '@127.0.0.1:5673/') } } | ConvertTo-Json -Depth 5 | dotnet user-secrets set --project "$repoRoot/src/backend/services/Engagements/src/InkLink.Engagements.Api"
if ($LASTEXITCODE -ne 0) { throw 'Unable to configure Engagements.' }
@{ MessagingDatabase = @{ ConnectionString = ('Host=127.0.0.1;Port=54333;Database=inklink_messaging;Username=inklink_messaging_app;Password=' + $settings.MESSAGING_APP_PASSWORD) }; Authentication = $authentication; Messaging = @{ IdentityAddress = 'http://127.0.0.1:5180/'; EngagementsAddress = 'http://127.0.0.1:5194/'; ClientSecret = $settings.INKLINK_MESSAGING_SECRET }; Broker = @{ Uri = ('amqp://inklink_consumer:' + $settings.INKLINK_BROKER_CONSUMER_PASSWORD + '@127.0.0.1:5673/') } } | ConvertTo-Json -Depth 5 | dotnet user-secrets set --project "$repoRoot/src/backend/services/Messaging/src/InkLink.Messaging.Api"
if ($LASTEXITCODE -ne 0) { throw 'Unable to configure Messaging.' }

@{ SchedulingDatabase = @{ ConnectionString = ('Host=127.0.0.1;Port=54334;Database=inklink_scheduling;Username=inklink_scheduling_app;Password=' + $settings.SCHEDULING_APP_PASSWORD) }; Authentication = $authentication; Scheduling = @{ IdentityAddress = 'http://127.0.0.1:5180/'; EngagementsAddress = 'http://127.0.0.1:5194/'; ClientSecret = $settings.INKLINK_SCHEDULING_SECRET }; Broker = @{ PublisherUri = ('amqp://inklink_scheduling_publisher:' + $settings.INKLINK_SCHEDULING_PUBLISHER_PASSWORD + '@127.0.0.1:5673/') } } | ConvertTo-Json -Depth 5 | dotnet user-secrets set --project "$repoRoot/src/backend/services/Scheduling/src/InkLink.Scheduling.Api"
if ($LASTEXITCODE -ne 0) { throw 'Unable to configure Scheduling.' }

@{ FinanceDatabase = @{ ConnectionString = ('Host=127.0.0.1;Port=54335;Database=inklink_finance;Username=inklink_finance_app;Password=' + $settings.FINANCE_APP_PASSWORD) }; Authentication = $authentication; Finance = @{ IdentityAddress = 'http://127.0.0.1:5180/'; EngagementsAddress = 'http://127.0.0.1:5194/'; MessagingAddress = 'http://127.0.0.1:5195/'; SchedulingAddress = 'http://127.0.0.1:5196/' } } | ConvertTo-Json -Depth 5 | dotnet user-secrets set --project "$repoRoot/src/backend/services/Finance/src/InkLink.Finance.Api"
if ($LASTEXITCODE -ne 0) { throw 'Unable to configure Finance.' }

# Pagamentos (decisão 0022): localmente só o provedor simulado; chaves do Pagar.me ficam fora do repositório e deste script.
@{ PaymentsDatabase = @{ ConnectionString = ('Host=127.0.0.1;Port=54336;Database=inklink_payments;Username=inklink_payments_app;Password=' + $settings.PAYMENTS_APP_PASSWORD) }; Authentication = $authentication; Payments = @{ Provider = 'Simulated'; IdentityAddress = 'http://127.0.0.1:5180/'; EngagementsAddress = 'http://127.0.0.1:5194/'; ClientSecret = $settings.INKLINK_PAYMENTS_SECRET }; Broker = @{ Uri = ('amqp://inklink_payments_publisher:' + $settings.INKLINK_PAYMENTS_PUBLISHER_PASSWORD + '@127.0.0.1:5673/') } } | ConvertTo-Json -Depth 5 | dotnet user-secrets set --project "$repoRoot/src/backend/services/Payments/src/InkLink.Payments.Api"
if ($LASTEXITCODE -ne 0) { throw 'Unable to configure Payments.' }

# Armazenamento de objetos (decisão 0018): Catalog guarda obras; Identity guarda fotos de perfil.
$objectStorageCatalog = @{ ServiceUrl = 'http://127.0.0.1:5188'; Region = 'us-east-1'; AccessKeyId = 'inklink-catalog'; SecretAccessKey = $settings.OBJECT_STORAGE_CATALOG_SECRET; PublicBucket = 'inklink-catalog-media'; PublicBaseUrl = 'https://localhost:5173/media/inklink-catalog-media' }
@{ ObjectStorage = $objectStorageCatalog; Broker = @{ Uri = ('amqp://inklink_catalog_consumer:' + $settings.INKLINK_CATALOG_CONSUMER_PASSWORD + '@127.0.0.1:5673/') } } | ConvertTo-Json -Depth 5 | dotnet user-secrets set --project "$repoRoot/src/backend/services/Catalog/src/InkLink.Catalog.Api"
if ($LASTEXITCODE -ne 0) { throw 'Unable to configure Catalog object storage.' }
$objectStorageIdentity = @{ ServiceUrl = 'http://127.0.0.1:5188'; Region = 'us-east-1'; AccessKeyId = 'inklink-identity'; SecretAccessKey = $settings.OBJECT_STORAGE_IDENTITY_SECRET; PublicBucket = 'inklink-identity-media'; PublicBaseUrl = 'https://localhost:5173/media/inklink-identity-media'; PrivateBucket = 'inklink-identity-private'; SignedUrlBaseUrl = 'https://localhost:5173/media' }
@{ ObjectStorage = $objectStorageIdentity; Registration = @{ CodeSecret = $settings.REGISTRATION_CODE_SECRET }; Contact = @{ SmtpHost = '127.0.0.1'; SmtpPort = 5185; SmtpSsl = $false; SmsProvider = 'Simulator' }; Broker = @{ Uri = ('amqp://inklink_identity_publisher:' + $settings.INKLINK_IDENTITY_PUBLISHER_PASSWORD + '@127.0.0.1:5673/') } } | ConvertTo-Json -Depth 5 | dotnet user-secrets set --project $apiProject
if ($LASTEXITCODE -ne 0) { throw 'Unable to configure Identity object storage.' }
Write-Host 'Object storage credentials configured for Catalog and Identity.'
