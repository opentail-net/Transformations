param([string]$DotNet = 'dotnet', [string]$Tool = 'Transformations.Diff.Tool/bin/Release/net10.0/Transformations.Diff.Tool.dll')
$ErrorActionPreference = 'Stop'
function Invoke-DiffRequest {
    param([hashtable]$Request, [int]$ExpectedExit = 0)
    $inputJson = $Request | ConvertTo-Json -Depth 30 -Compress
    $raw = $inputJson | & $DotNet $Tool
    if ($LASTEXITCODE -ne $ExpectedExit) { throw "Unexpected exit code $LASTEXITCODE for $($Request.operation)." }
    return ($raw | ConvertFrom-Json -Depth 100)
}
function Assert-Condition {
    param([bool]$Condition, [string]$Message)
    if (-not $Condition) { throw $Message }
}

$r = Invoke-DiffRequest @{ operation = 'compare_json_payloads'; before = '{"items":[{"id":"1","x":1},{"id":"2","x":2}]}'; after = '{"items":[{"id":"2","x":3},{"id":"1","x":1}]}'; arrayKeys = @(@{path='/items';property='id'}) }
Assert-Condition ($r.ok -and $r.isComplete -and @($r.changes).Count -eq 1) 'Payload identity comparison failed.'
Assert-Condition ($null -eq $r.changes[0].before -and $null -eq $r.changes[0].after) 'Payload values were exposed.'
$r = Invoke-DiffRequest @{ operation = 'compare_json_payloads'; before = '{"stamp":1}'; after = '{"stamp":2}'; ignorePaths = @('/stamp') }
Assert-Condition ($r.ok -and @($r.changes).Count -eq 0) 'Payload exclusion failed.'
$r = Invoke-DiffRequest @{ operation = 'compare_markdown'; before = "# One`nold"; after = "# One`nnew" }
Assert-Condition ($r.ok -and $r.isComplete -and @($r.changes).Count -gt 0) 'Markdown comparison failed.'
$api = '{"openapi":"3.1.0","info":{"title":"Test","version":"1"},"paths":{}}'
$r = Invoke-DiffRequest @{ operation = 'compare_openapi'; before = $api; after = $api }
Assert-Condition ($r.ok -and $r.compatibility -eq 'compatible') 'OpenAPI comparison failed.'
$sqlA = '{"dialect":"sqlserver","tables":[{"name":{"schema":"dbo","name":"Customer"},"columns":[{"name":"Email","type":{"name":"varchar","length":200},"nullable":true}]}]}'
$sqlB = $sqlA.Replace('"nullable":true', '"nullable":false')
$r = Invoke-DiffRequest @{ operation = 'compare_sql_schemas'; before = $sqlA; after = $sqlB }
Assert-Condition ($r.ok -and $r.isComplete -and $r.changes[0].impact -eq 'breaking') 'SQL comparison failed.'
$r = Invoke-DiffRequest @{ operation = 'create_json_patch'; before = '{"a":1}'; after = '{"a":2,"b":3}' }
Assert-Condition ($r.ok -and @($r.forward).Count -eq 2 -and @($r.reverse).Count -eq 2) 'Patch creation failed.'
$patch = ConvertTo-Json -InputObject @($r.forward) -Depth 20 -Compress
$reverse = ConvertTo-Json -InputObject @($r.reverse) -Depth 20 -Compress
$applied = Invoke-DiffRequest @{ operation = 'apply_json_patch'; after = '{"a":1}'; patch = $patch }
Assert-Condition ($applied.ok -and $applied.document.a -eq 2 -and $applied.document.b -eq 3) 'Forward patch failed.'
$appliedJson = ConvertTo-Json -InputObject $applied.document -Depth 20 -Compress
$restored = Invoke-DiffRequest @{ operation = 'apply_json_patch'; after = $appliedJson; patch = $reverse }
Assert-Condition ($restored.ok -and $restored.document.a -eq 1 -and $null -eq $restored.document.b) 'Reverse patch failed.'
$hash = 'a' * 64
$snapshot = @{ documentId='doc'; revision='2'; pipelineVersion='v1'; isComplete=$true; chunks=@(@{id='c1';contentHash=$hash}) } | ConvertTo-Json -Depth 10 -Compress
$r = Invoke-DiffRequest @{ operation = 'plan_incremental_index'; after = $snapshot }
Assert-Condition ($r.ok -and $r.plan.canApply -and $r.plan.actions[0].kind -eq 'add') 'Index planning failed.'
$r = Invoke-DiffRequest @{ operation = 'compare_json_payloads'; before = '{'; after = '{}' } 2
Assert-Condition (-not $r.ok) 'Invalid JSON was accepted.'
$r = Invoke-DiffRequest @{ operation = 'unknown' } 2
Assert-Condition (-not $r.ok) 'Unknown operation was accepted.'
Write-Output 'Diff tool smoke tests passed.'

exit 0
