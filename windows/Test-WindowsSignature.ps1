param(
    [Parameter(Mandatory)][string]$SetupPath,
    [string]$InstalledFolder,
    [string]$PortableFolder
)

$ErrorActionPreference = 'Stop'
function Test-Publisher([string]$Path) {
    $signature = Get-AuthenticodeSignature -LiteralPath $Path
    if ($signature.Status -ne 'Valid') { throw "$Path failed verification. $($signature.StatusMessage)" }
    $publisher = $signature.SignerCertificate.GetNameInfo('SimpleName', $false)
    if ($publisher -cne 'Futuristica d.o.o.') { throw "Unexpected publisher for $Path. Found $publisher." }
    if (!$signature.TimeStamperCertificate) { throw "Missing timestamp for $Path." }
    Write-Output "Verified $(Split-Path -Leaf $Path) signed by $publisher with a trusted timestamp."
}

Test-Publisher $SetupPath
if ($PortableFolder) { Test-Publisher (Join-Path $PortableFolder 'Snapario.exe') }
foreach ($folder in $InstalledFolder, $PortableFolder) {
    if (!$folder) { continue }
    Test-Publisher (Join-Path $folder 'Update.exe')
    foreach ($file in 'Snapario.exe', 'Snapario.dll', 'Snapario.Core.dll', 'snapario-mcp.exe', 'snapario-mcp.dll') {
        Test-Publisher (Join-Path $folder "current\$file")
    }
}
