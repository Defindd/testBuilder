param(
    [Parameter(Mandatory = $true)]
    [string] $OutputDirectory
)

$ErrorActionPreference = 'Stop'

$csc = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
if (-not (Test-Path $csc)) {
    throw "Не найден компилятор .NET Framework: $csc"
}

New-Item -ItemType Directory -Force -Path $OutputDirectory | Out-Null
$output = Join-Path $OutputDirectory 'TestBuilder.exe'
$source = Join-Path $PSScriptRoot 'launcher\Program.cs'

& $csc /nologo /target:winexe /optimize+ /r:System.Windows.Forms.dll /out:$output $source
if ($LASTEXITCODE -ne 0) {
    throw "Не удалось собрать launcher (код $LASTEXITCODE)."
}

Get-Item $output | Select-Object FullName, Length, LastWriteTime
