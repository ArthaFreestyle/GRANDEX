<#
.SYNOPSIS
    Membuat installer GRANDEX di artifacts\GRANDEX-<versi>-setup.exe.
.DESCRIPTION
    Nomor versinya diambil dari <Version> di GRANDEX.csproj.
    Perlu .NET SDK 11 dan Inno Setup 6 (winget install JRSoftware.InnoSetup).
.PARAMETER Iscc
    Letak ISCC.exe, kalau Inno Setup tidak dipasang di tempat biasanya.
#>
param([string]$Iscc)

$ErrorActionPreference = 'Stop'
$akar = Split-Path $PSScriptRoot
$proyek = Join-Path $akar 'GRANDEX.csproj'
$isi = Join-Path $akar 'publish'
$keluaran = Join-Path $akar 'artifacts'

if (-not $Iscc) {
    $Iscc = @("${env:ProgramFiles(x86)}\Inno Setup 6\ISCC.exe", "$env:ProgramFiles\Inno Setup 6\ISCC.exe",
        "$env:LOCALAPPDATA\Programs\Inno Setup 6\ISCC.exe") | Where-Object { Test-Path $_ } | Select-Object -First 1
}
if (-not $Iscc -or -not (Test-Path $Iscc)) {
    throw 'Inno Setup 6 tidak ditemukan. Pasang dengan: winget install JRSoftware.InnoSetup'
}

$versi = (dotnet msbuild $proyek -getProperty:Version | Out-String).Trim()
if ($LASTEXITCODE -ne 0 -or $versi -notmatch '^\d+\.\d+\.\d+$') { throw "Versi di GRANDEX.csproj tidak terbaca: '$versi'" }

# Self-contained: komputer kasir tidak perlu memasang .NET.
# Hanya 64-bit, karena Windows 11 tidak punya versi 32-bit.
$tujuan = Join-Path $isi 'win-x64'
if (Test-Path $tujuan) { Remove-Item $tujuan -Recurse -Force }
dotnet publish $proyek --configuration Release --runtime win-x64 --self-contained true --output $tujuan
if ($LASTEXITCODE -ne 0) { throw 'Publish gagal' }

& $Iscc /Qp "/DVersi=$versi" "/DIsi=$isi" "/DKeluaran=$keluaran" (Join-Path $PSScriptRoot 'grandex.iss')
if ($LASTEXITCODE -ne 0) { throw 'Installer gagal dibuat' }

Get-Item (Join-Path $keluaran "GRANDEX-$versi-setup.exe")
