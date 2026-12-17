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

function Get-ChangeIds {
    @((Invoke-Potu @('changes')).Text -split "`r?`n" | ForEach-Object { if ($_ -match '^([0-9a-f]{8})\s') { $Matches[1] } })
}
$seen = [Collections.Generic.HashSet[string]]::new()

# "[rest]" in the commit message: only the last group, which a slow machine doesn't reach within the time limit.
if ($env:ONLY_LAST_GROUP -eq 'true') { $rows = @($rows | Where-Object { $_.Id -match '^(network|net|device|devices|service|services|security|update)\.' }) }

# "[browser]" in the commit message: only the browser switches, for a quick check of new ones.
if ($env:ONLY_BROWSER -eq 'true') { $rows = @($rows | Where-Object { $_.Id -match '^(browser|debloat\.edge|debloat\.chrome)' }) }

foreach ($row in $rows) {
    if ($row.State -notin 'Optional', 'Recommended') { Add-Result $row "not-flipped-$($row.State)" $row.Now; continue }
    $arguments = @('apply', $row.Id)
    if ($row.Target) { $arguments += '--target', $row.Target }
    $a = Invoke-Potu $arguments
    $problem = ($a.Text -split "`r?`n" | Where-Object { $_ -match '✗|Unhandled|Exception' }) -join ' '
    # Undo only what this switch recorded, so one switch that can't be undone doesn't fail all the ones after it.
    $new = @(Get-ChangeIds | Where-Object { $seen.Add($_) })
    if ($a.Code -ne 0) { Add-Result $row 'APPLY-FAILED' "$problem $($a.Text)"; foreach ($id in $new) { $null = Invoke-Potu @('undo', $id) }; continue }
    if ($a.Text -match 'already set') { Add-Result $row 'already-set' ''; continue }
    if ($new.Count -eq 0) { Add-Result $row 'ran' 'nothing recorded to undo'; continue }
    $result = 'ok'; $detail = ''
    foreach ($id in $new) {
        $u = Invoke-Potu @('undo', $id)
        if ($u.Code -ne 0) { $result = 'UNDO-FAILED'; $detail = ($u.Text -split "`r?`n" | Where-Object { $_ -match '✗' }) -join ' ' }
        elseif ($u.Text -match 'one-off') { $result = 'ran' }
    }
    Add-Result $row $result $detail
}

Write-Host "`n===== SUMMARY ====="
Import-Csv $results | Group-Object result | Sort-Object Name | ForEach-Object { Write-Host "$($_.Count)  $($_.Name)" }
Write-Host "`n===== FAILURES ====="
Import-Csv $results | Where-Object { $_.result -cmatch 'FAILED' } | ForEach-Object { Write-Host "$($_.result) | $($_.id) | $($_.target) | $($_.detail)" }
