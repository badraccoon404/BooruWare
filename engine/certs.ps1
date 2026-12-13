# BooruWare - makes the security certificates for phone access.
# Copyright (c) 2026 Badraccoon404 (badraccoon404@gmail.com). All rights reserved.
#
#  - "BooruWare Local CA": BooruWare's own certificate authority. Phones can install
#    BooruWare-CA.cer once to stop the "connection is not private" warning.
#  - server.pfx: the certificate the server uses, made for this PC's network addresses.
# Nothing here needs administrator rights. The CA stays in your user certificate store
# ("Personal") so new server certificates can be made when the PC's address changes.
param(
    [Parameter(Mandatory = $true)][string]$OutDir,
    [Parameter(Mandatory = $true)][string]$IPs
)
$ErrorActionPreference = 'Stop'
[void][IO.Directory]::CreateDirectory($OutDir)
$prov = 'Microsoft Enhanced RSA and AES Cryptographic Provider'
$caThumbFile = Join-Path $OutDir 'ca.thumbprint'

$ca = $null
if (Test-Path -LiteralPath $caThumbFile) {
    $tp = ([IO.File]::ReadAllText($caThumbFile)).Trim()
    $ca = Get-ChildItem -Path 'Cert:\CurrentUser\My' | Where-Object { $_.Thumbprint -eq $tp -and $_.HasPrivateKey -and $_.NotAfter -gt (Get-Date).AddDays(30) } | Select-Object -First 1
}
if (-not $ca) {
    $ca = New-SelfSignedCertificate -Type Custom -Subject 'CN=BooruWare Local CA, O=BooruWare' -FriendlyName 'BooruWare Local CA' `
        -CertStoreLocation 'Cert:\CurrentUser\My' -KeySpec Signature -KeyUsage CertSign, CRLSign, DigitalSignature -KeyUsageProperty Sign `
        -TextExtension @('2.5.29.19={critical}{text}ca=1&pathlength=0') -KeyExportPolicy Exportable -Provider $prov `
        -KeyLength 2048 -HashAlgorithm SHA256 -NotAfter (Get-Date).AddYears(10)
    [IO.File]::WriteAllText($caThumbFile, $ca.Thumbprint)
}
Export-Certificate -Cert $ca -FilePath (Join-Path $OutDir 'BooruWare-CA.cer') -Type CERT -Force | Out-Null

$san = '2.5.29.17={text}DNS=localhost'
foreach ($ip in ($IPs -split ',')) { if ($ip.Trim()) { $san += '&IPAddress=' + $ip.Trim() } }

$srv = New-SelfSignedCertificate -Type Custom -Subject 'CN=BooruWare' -FriendlyName 'BooruWare server' `
    -CertStoreLocation 'Cert:\CurrentUser\My' -Signer $ca -KeySpec KeyExchange -KeyUsage DigitalSignature, KeyEncipherment `
    -TextExtension @($san, '2.5.29.37={text}1.3.6.1.5.5.7.3.1') -KeyExportPolicy Exportable -Provider $prov `
    -KeyLength 2048 -HashAlgorithm SHA256 -NotAfter (Get-Date).AddDays(800)

$plain = [Guid]::NewGuid().ToString('N')
$pw = ConvertTo-SecureString -String $plain -AsPlainText -Force
Export-PfxCertificate -Cert $srv -FilePath (Join-Path $OutDir 'server.pfx') -Password $pw -Force | Out-Null
[IO.File]::WriteAllText((Join-Path $OutDir 'server.pwd'), $plain)
# the server certificate lives in server.pfx; remove the copy from the store again
try { Remove-Item -LiteralPath ('Cert:\CurrentUser\My\' + $srv.Thumbprint) -DeleteKey -ErrorAction SilentlyContinue } catch {}
[IO.File]::WriteAllText((Join-Path $OutDir 'server.ips'), $IPs)
Write-Output 'ok'
exit 0
