# HaishinConfigSnapshotKoubou publish手順
$ErrorActionPreference = "Stop"
$root = Split-Path -Parent $PSScriptRoot
Push-Location $root
try {
    dotnet publish HaishinConfigSnapshotKoubou.vbproj -c Release -r win-x64 --self-contained false `
        -p:PublishSingleFile=false -p:DebugType=None -p:DebugSymbols=false -o publish
    if ($LASTEXITCODE -ne 0) { throw "dotnet publish failed" }
    $proc = Start-Process -FilePath ".\publish\HaishinConfigSnapshotKoubou.exe" -ArgumentList "--selftest", "selftest-output" -Wait -PassThru -WorkingDirectory $root
    if ($proc.ExitCode -ne 0) { throw "selftest failed (exit=$($proc.ExitCode))" }
    Write-Host "publish完了: $root\publish"
}
finally { Pop-Location }
