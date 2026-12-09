$ErrorActionPreference = 'Stop'
$repoRoot = (Resolve-Path "$PSScriptRoot/../../..").Path
$envFile = Join-Path $repoRoot '.env.local'
if (-not (Test-Path -LiteralPath $envFile)) { throw 'Run Initialize-Local.ps1 first.' }
$settings = @{}
foreach ($line in Get-Content -LiteralPath $envFile) {
    if ($line -match '^([A-Z_]+)=(.+)$') { $settings[$matches[1]] = $matches[2] }
}
$previousConnection = $env:IdentityDatabase__ConnectionString
try {
    $env:IdentityDatabase__ConnectionString = 'Host=127.0.0.1;Port=54329;Database=inklink_identity;Username=inklink_identity_owner;Password=' + $settings.IDENTITY_OWNER_PASSWORD
    Push-Location $repoRoot
    try {
        dotnet ef database update --project src/backend/services/Identity/src/InkLink.Identity.Infrastructure --startup-project src/backend/services/Identity/src/InkLink.Identity.Infrastructure
        if ($LASTEXITCODE -ne 0) { throw 'Migration failed.' }
    } finally { Pop-Location }
} finally { $env:IdentityDatabase__ConnectionString = $previousConnection }

$previousBffConnection = $env:Bff__ConnectionString
try {
    $env:Bff__ConnectionString = 'Host=127.0.0.1;Port=54330;Database=inklink_bff;Username=inklink_bff_owner;Password=' + $settings.BFF_OWNER_PASSWORD
    Push-Location $repoRoot
    try {
        dotnet ef database update --project src/backend/bff/InkLink.Bff --startup-project src/backend/bff/InkLink.Bff
        if ($LASTEXITCODE -ne 0) { throw 'BFF migration failed.' }
    } finally { Pop-Location }
} finally { $env:Bff__ConnectionString = $previousBffConnection }

$previousCatalogConnection = $env:CatalogDatabase__ConnectionString
try {
    $env:CatalogDatabase__ConnectionString = 'Host=127.0.0.1;Port=54331;Database=inklink_catalog;Username=inklink_catalog_owner;Password=' + $settings.CATALOG_OWNER_PASSWORD
    Push-Location $repoRoot
    try {
        dotnet ef database update --project src/backend/services/Catalog/src/InkLink.Catalog.Infrastructure --startup-project src/backend/services/Catalog/src/InkLink.Catalog.Infrastructure
        if ($LASTEXITCODE -ne 0) { throw 'Catalog migration failed.' }
    } finally { Pop-Location }
} finally { $env:CatalogDatabase__ConnectionString = $previousCatalogConnection }

$previousEngagementsConnection = $env:EngagementsDatabase__ConnectionString
try {
    $env:EngagementsDatabase__ConnectionString = 'Host=127.0.0.1;Port=54332;Database=inklink_engagements;Username=inklink_engagements_owner;Password=' + $settings.ENGAGEMENTS_OWNER_PASSWORD
    Push-Location $repoRoot
    try {
        dotnet ef database update --project src/backend/services/Engagements/src/InkLink.Engagements.Infrastructure --startup-project src/backend/services/Engagements/src/InkLink.Engagements.Infrastructure
        if ($LASTEXITCODE -ne 0) { throw 'Engagements migration failed.' }
    } finally { Pop-Location }
} finally { $env:EngagementsDatabase__ConnectionString = $previousEngagementsConnection }

$previousMessagingConnection = $env:MessagingDatabase__ConnectionString
try {
    $env:MessagingDatabase__ConnectionString = 'Host=127.0.0.1;Port=54333;Database=inklink_messaging;Username=inklink_messaging_owner;Password=' + $settings.MESSAGING_OWNER_PASSWORD
    Push-Location $repoRoot
    try {
        dotnet ef database update --project src/backend/services/Messaging/src/InkLink.Messaging.Infrastructure --startup-project src/backend/services/Messaging/src/InkLink.Messaging.Infrastructure
        if ($LASTEXITCODE -ne 0) { throw 'Messaging migration failed.' }
    } finally { Pop-Location }
} finally { $env:MessagingDatabase__ConnectionString = $previousMessagingConnection }

$previousSchedulingConnection = $env:SchedulingDatabase__ConnectionString
try {
    $env:SchedulingDatabase__ConnectionString = 'Host=127.0.0.1;Port=54334;Database=inklink_scheduling;Username=inklink_scheduling_owner;Password=' + $settings.SCHEDULING_OWNER_PASSWORD
    Push-Location $repoRoot
    try {
        dotnet ef database update --project src/backend/services/Scheduling/src/InkLink.Scheduling.Infrastructure --startup-project src/backend/services/Scheduling/src/InkLink.Scheduling.Infrastructure
        if ($LASTEXITCODE -ne 0) { throw 'Scheduling migration failed.' }
    } finally { Pop-Location }
} finally { $env:SchedulingDatabase__ConnectionString = $previousSchedulingConnection }

$previousFinanceConnection = $env:FinanceDatabase__ConnectionString
try {
    $env:FinanceDatabase__ConnectionString = 'Host=127.0.0.1;Port=54335;Database=inklink_finance;Username=inklink_finance_owner;Password=' + $settings.FINANCE_OWNER_PASSWORD
    Push-Location $repoRoot
    try {
        dotnet ef database update --project src/backend/services/Finance/src/InkLink.Finance.Infrastructure --startup-project src/backend/services/Finance/src/InkLink.Finance.Infrastructure
        if ($LASTEXITCODE -ne 0) { throw 'Finance migration failed.' }
    } finally { Pop-Location }
} finally { $env:FinanceDatabase__ConnectionString = $previousFinanceConnection }

$previousPaymentsConnection = $env:PaymentsDatabase__ConnectionString
try {
    $env:PaymentsDatabase__ConnectionString = 'Host=127.0.0.1;Port=54336;Database=inklink_payments;Username=inklink_payments_owner;Password=' + $settings.PAYMENTS_OWNER_PASSWORD
    Push-Location $repoRoot
    try {
        dotnet ef database update --project src/backend/services/Payments/src/InkLink.Payments.Infrastructure --startup-project src/backend/services/Payments/src/InkLink.Payments.Infrastructure
        if ($LASTEXITCODE -ne 0) { throw 'Payments migration failed.' }
    } finally { Pop-Location }
} finally { $env:PaymentsDatabase__ConnectionString = $previousPaymentsConnection }
