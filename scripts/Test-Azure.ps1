param([int]$TimeoutSeconds = 600)
$ErrorActionPreference = 'Stop'
$url = azd env get-value SERVICE_WEB_ENDPOINT_URL
if ($LASTEXITCODE -ne 0) { throw 'Deploy the companion first.' }
$token = azd env get-value ADMIN_TOKEN
if ($LASTEXITCODE -ne 0) { throw 'Presenter token is missing.' }
$headers = @{ 'X-Presenter-Token' = $token }
$readyDeadline = (Get-Date).AddMinutes(2)
do {
    $ready = Invoke-WebRequest "$url/ready" -SkipHttpErrorCheck
    if ([int]$ready.StatusCode -eq 200) { break }
    if ([int]$ready.StatusCode -notin 502, 503, 504) { throw "Unexpected readiness status: $($ready.StatusCode)" }
    Write-Warning "Readiness returned $($ready.StatusCode); retrying the newly deployed ingress."
    if ((Get-Date) -gt $readyDeadline) { throw 'Workers are not ready; inspect Azure logs and dependencies.' }
    Start-Sleep -Seconds 3
} while ($true)

function Invoke-Api([string]$Path, $Body = $null) {
    if ($null -eq $Body) {
        return Invoke-RestMethod "$url/api/$Path" -Headers $headers
    }
    return Invoke-RestMethod "$url/api/$Path" -Method Post -Headers $headers `
        -ContentType 'application/json' -Body ($Body | ConvertTo-Json -Depth 10)
}
function Wait-Orders([string[]]$Ids, [string]$Status) {
    $deadline = (Get-Date).AddSeconds($TimeoutSeconds)
    $peak = 0
    do {
        $state = Invoke-Api 'status'
        $orders = @($state.orders | Where-Object { $_.id -in $Ids })
        $running = @($orders | Where-Object status -eq 'Running').Count
        $peak = [Math]::Max($peak, $running)
        if ($orders.Count -eq $Ids.Count -and @($orders | Where-Object status -ne $Status).Count -eq 0) {
            Write-Host "Verified $($Ids.Count) order(s): $Status; peak observed simultaneous running orders: $peak"
            return $orders
        }
        if ($Status -eq 'Delivered' -and @($orders | Where-Object status -eq 'DeadLetter').Count -gt 0) {
            throw "Unexpected dead letter: $($orders | Where-Object status -eq 'DeadLetter' | Select-Object -ExpandProperty error)"
        }
        Start-Sleep -Seconds 3
    } while ((Get-Date) -lt $deadline)
    throw "Timed out waiting for $Status on: $($Ids -join ', ')"
}
function Assert-Delivered($Orders) {
    foreach ($order in $Orders) {
        $weight = ($order.gifts | Measure-Object weightKg -Sum).Sum
        if ($order.nextStage -ne 5 -or $order.gifts.Count -ne 2 -or [Math]::Abs($weight - 1.6) -gt 0.0001 `
            -or $order.deliveredHouseId -ne $order.letter.houseId) {
            throw "Delivery invariant failed for $($order.id)"
        }
    }
}

$unauthorized = Invoke-WebRequest "$url/api/status" -SkipHttpErrorCheck
if ([int]$unauthorized.StatusCode -ne 401) { throw 'API did not reject an unauthenticated request.' }
Invoke-Api 'control' @{ concurrency = 1; paused = $true } | Out-Null
Start-Sleep -Seconds 6
$batch = Invoke-Api 'batches' @{ count = 10 }
Start-Sleep -Seconds 6
$queued = Invoke-Api 'status'
if ($queued.queue.active -lt 1) { throw 'Paused bulk intake did not produce a broker backlog.' }
Invoke-Api 'control' @{ concurrency = 10; paused = $false } | Out-Null
$bulk = @(Wait-Orders $batch.orderIds 'Delivered')
Assert-Delivered $bulk

$poison = Invoke-Api 'batches' @{ count = 1; poisonWarehouse = $true }
$failed = @(Wait-Orders $poison.orderIds 'DeadLetter')
if ($failed[0].nextStage -ne 1 -or -not $failed[0].accepted -or $failed[0].reserved) {
    throw 'Warehouse failure did not preserve the exact Mailroom checkpoint.'
}
Start-Sleep -Seconds 3
if ((Invoke-Api 'status').queue.deadLetter -lt 1) { throw 'Terminal order was not placed in the actual broker DLQ.' }
$recovery = Invoke-Api 'recover' @{}
if ($poison.orderIds[0] -notin $recovery.recovered) { throw 'DLQ recovery did not select the failed order.' }
$recovered = @(Wait-Orders $poison.orderIds 'Delivered')
Assert-Delivered $recovered
if ($recovered[0].generation -ne 1) { throw 'Recovery did not advance the work generation.' }

$transient = Invoke-Api 'batches' @{ count = 1; transientWarehouse = $true }
$retried = @(Wait-Orders $transient.orderIds 'Delivered')
Assert-Delivered $retried
if (@($retried[0].events | Where-Object kind -eq 'retry').Count -lt 1) { throw 'Transient retry was not recorded.' }

$id = $batch.orderIds[0]
Invoke-Api "orders/$id/duplicate" @{} | Out-Null
Start-Sleep -Seconds 8
$after = (Invoke-Api 'status').orders | Where-Object id -eq $id
if (@($after.events | Where-Object kind -eq 'commit').Count -ne 5) { throw 'Duplicate work repeated a committed domain stage.' }
$safety = Invoke-Api 'guardrail-probe' @{}
if ($safety.verdict.allowed -or -not $safety.verdict.promptAttack) {
    throw 'Prompt Shields did not block the known probe; investigate classifier behavior.'
}
Write-Output 'Azure checks passed: authorization, queue backlog, ten deliveries, poison/DLQ recovery, transient retry, duplicate checkpoint and Prompt Shields.'
