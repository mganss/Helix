# Checks that scripts/hidden.ps1 passes arguments, output and the exit code through unchanged.
$ErrorActionPreference = 'Stop'
$hidden = Join-Path $PSScriptRoot 'hidden.ps1'
$echo = Join-Path ([IO.Path]::GetTempPath()) "helix-echo-$PID.ps1"
# Each argument as base64, so line breaks and the console's code page cannot hide a difference.
Set-Content -LiteralPath $echo -Value 'foreach ($a in $args) { [Convert]::ToBase64String([Text.Encoding]::UTF8.GetBytes($a)) }; [string][char]0x2713; exit 3'
try {
    $sent = @("one`ntwo", "one`r`ntwo", '%OS%', 'a^b', 'a&b', 'a|b', '<in>', 'bang!', 'q"&ver&"q', 'back slash\', ('x' * 9000))
    [Console]::OutputEncoding = [Text.UTF8Encoding]::new($false)
    $received = @(& $hidden $echo @sent)
    $code = $LASTEXITCODE
    $expected = @($sent | ForEach-Object { [Convert]::ToBase64String([Text.Encoding]::UTF8.GetBytes($_)) }) + [string][char]0x2713
    if (($received -join '|') -cne ($expected -join '|')) { throw "Arguments or output changed:`n$($received -join "`n")" }
    if ($code -ne 3) { throw "Expected exit code 3, got $code." }
}
finally { Remove-Item -LiteralPath $echo }
'PASS: hidden.ps1 passes arguments, output and the exit code through'
