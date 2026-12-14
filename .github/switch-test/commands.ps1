# Runs the command-line features that the switch test doesn't, on a throwaway CI machine.
if ($env:GITHUB_ACTIONS -ne 'true') { throw 'CI only.' }
$ErrorActionPreference = 'Continue'
$potu = Join-Path $PWD 'out\potu.exe'
$failed = @()
foreach ($c in @(
        @('help'), @('inventory', '--out', 'inventory.json'), @('health'), @('health', '--json', '--out', 'health.json'),
        @('report', '--out', 'report.md'), @('report', '--format', 'html', '--out', 'report.html'), @('report', '--json', '--out', 'report.json'),
        @('changes'), @('undo', 'all'))) {
    $text = & $potu @c 2>&1 | Out-String
    $code = $LASTEXITCODE
    # 3 = "fix stability first", a normal answer. "undo all" may report a change that couldn't be undone.
    $ok = ($code -eq 0 -or $code -eq 3) -and $text -notmatch 'Unhandled exception'
    if ($c[-1] -match '\.(json|md|html)$') { $ok = $ok -and (Test-Path $c[-1]) -and (Get-Item $c[-1]).Length -gt 100 }
    if ($c[-1] -match '\.json$' -and $ok) { try { $null = Get-Content $c[-1] -Raw | ConvertFrom-Json } catch { $ok = $false } }
    Write-Host "$(if ($ok) { 'ok    ' } else { 'FAILED' })  potu $($c -join ' ')  (exit $code)"
    if (-not $ok) { $failed += $c -join ' '; Write-Host $text }
}
if ($failed.Count) { Write-Host "FAILED COMMANDS: $($failed -join '; ')"; exit 1 }
