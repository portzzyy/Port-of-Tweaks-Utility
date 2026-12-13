# Flips every switch with the real program on a throwaway CI machine, then undoes it. Never run this on a PC you use.
if ($env:GITHUB_ACTIONS -ne 'true') { throw 'This changes Windows settings. It only runs on a GitHub Actions machine.' }
$ErrorActionPreference = 'Continue'
$potu = Join-Path $PWD 'out\potu.exe'
$results = Join-Path $PWD 'results.csv'
[Console]::OutputEncoding = [Text.Encoding]::UTF8

function Invoke-Potu([string[]]$arguments) {
    $psi = [Diagnostics.ProcessStartInfo]::new($potu)
    foreach ($a in $arguments) { $psi.ArgumentList.Add($a) }
    $psi.UseShellExecute = $false
    $psi.RedirectStandardOutput = $true
    $psi.RedirectStandardError = $true
    $psi.RedirectStandardInput = $true
    $psi.StandardOutputEncoding = [Text.Encoding]::UTF8
    $p = [Diagnostics.Process]::Start($psi)
    $p.StandardInput.Close()
    $out = $p.StandardOutput.ReadToEndAsync()
    $err = $p.StandardError.ReadToEndAsync()
    if (-not $p.WaitForExit(150000)) { $p.Kill($true); return @{ Code = -1; Text = 'timed out after 150 s' } }
    return @{ Code = $p.ExitCode; Text = ($out.Result + $err.Result) }
}

$list = (Invoke-Potu @('tweaks')).Text -split "`r?`n"
$rows = for ($i = 0; $i -lt $list.Count; $i++) {
    if ($list[$i] -match '^(Recommended|Optional|Applied|AlreadyGood|NotApplicable|Unreadable)\s+(\S+)(?: \[--target (.*)\])?$') {
        [pscustomobject]@{ State = $Matches[1]; Id = $Matches[2]; Target = $Matches[3]; Now = $list[$i + 2].Trim() }
    }
}
if ($rows.Count -lt 100) { throw "Only $($rows.Count) rows listed:`n$($list -join "`n")" }

# Anything that could cut the machine off or stop the job goes last.
$rows = @($rows | Sort-Object @{ e = { if ($_.Id -match '^(network|net|device|devices|service|services|security|update|debloat)\.') { 1 } else { 0 } } }, Id)

'id,target,result,detail' | Set-Content $results -Encoding utf8
function Add-Result($row, $result, $detail) {
    $d = ($detail -replace '\s+', ' ' -replace '"', "'").Trim()
    if ($d.Length -gt 300) { $d = $d.Substring(0, 300) }
    "`"$($row.Id)`",`"$($row.Target)`",`"$result`",`"$d`"" | Add-Content $results -Encoding utf8
    Write-Host "$result  $($row.Id) $($row.Target)  $d"
}

foreach ($row in $rows) {
    if ($row.State -notin 'Optional', 'Recommended') { Add-Result $row "not-flipped-$($row.State)" $row.Now; continue }
    $arguments = @('apply', $row.Id)
    if ($row.Target) { $arguments += '--target', $row.Target }
    $a = Invoke-Potu $arguments
    $problem = ($a.Text -split "`r?`n" | Where-Object { $_ -match '✗|Unhandled|Exception' }) -join ' '
    if ($a.Code -ne 0) { Add-Result $row 'APPLY-FAILED' "$problem $($a.Text)"; $null = Invoke-Potu @('undo', 'all'); continue }
    if ($a.Text -match 'already set') { Add-Result $row 'already-set' ''; continue }
    $u = Invoke-Potu @('undo', 'all')
    if ($u.Code -ne 0) { Add-Result $row 'UNDO-FAILED' (($u.Text -split "`r?`n" | Where-Object { $_ -match '✗' }) -join ' '); continue }
    if ($u.Text -match 'one-off') { Add-Result $row 'ran' ''; continue }
    if ($u.Text -match 'Nothing to undo') { Add-Result $row 'ran' 'nothing recorded to undo'; continue }
    Add-Result $row 'ok' ''
}

Write-Host "`n===== SUMMARY ====="
Import-Csv $results | Group-Object result | Sort-Object Name | ForEach-Object { Write-Host "$($_.Count)  $($_.Name)" }
Write-Host "`n===== FAILURES ====="
Import-Csv $results | Where-Object { $_.result -cmatch 'FAILED' } | ForEach-Object { Write-Host "$($_.result) | $($_.id) | $($_.target) | $($_.detail)" }
