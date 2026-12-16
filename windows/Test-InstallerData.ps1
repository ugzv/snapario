param([Parameter(Mandatory)][string]$SetupPath)

$ErrorActionPreference = 'Stop'
if (!$IsWindows -or $env:GITHUB_ACTIONS -ne 'true' -or $env:RUNNER_ENVIRONMENT -ne 'github-hosted') {
    throw 'Run this test only on a disposable GitHub-hosted Windows runner.'
}
if ($env:SNAPARIO_DATA -or (Get-Process Snapario -ErrorAction SilentlyContinue)) {
    throw 'Run after silent installation, before starting Snapario or setting SNAPARIO_DATA.'
}

# Version 0.1.227 kept the shelf inside the install folder.
$data = "$env:LOCALAPPDATA\Snapario\Data"
$newData = "$env:LOCALAPPDATA\SnaparioData"
foreach ($folder in $data, $newData) {
    if ((Test-Path "$folder\settings.json") -or (Test-Path "$folder\items.json")) {
        throw "Expected a clean install. Found existing data in $folder."
    }
}
New-Item -ItemType Directory -Force "$data\Captures" | Out-Null
$id = [guid]::NewGuid()
$capture = "$data\Captures\$id.png"
$bytes = $id.ToByteArray()
Add-Type -AssemblyName System.Drawing
$image = [Drawing.Bitmap]::new(1, 1)
$image.SetPixel(0, 0, [Drawing.Color]::FromArgb($bytes[0], $bytes[1], $bytes[2]))
$image.Save($capture, [Drawing.Imaging.ImageFormat]::Png)
$image.Dispose()
$hash = (Get-FileHash -LiteralPath $capture).Hash
'{"setup":"done"}' | Set-Content "$data\settings.json"
$item = @{
    id = $id
    setID = [guid]::NewGuid()
    url = $capture
    ownsFile = $true
    kind = 'image'
    source = 'snapario'
    createdAt = [DateTimeOffset]::UtcNow.ToString('o')
    pixelWidth = 1
    pixelHeight = 1
}
ConvertTo-Json -InputObject @($item) | Set-Content "$data\items.json"

foreach ($pass in 1, 2) {
    $log = Join-Path $env:RUNNER_TEMP "snapario-reinstall-$pass.log"
    $setup = Start-Process $SetupPath -ArgumentList '--silent', '--log', ('"{0}"' -f $log) -Wait -PassThru
    if ($setup.ExitCode) { throw "Reinstall $pass exited with $($setup.ExitCode)" }
    # Setup can report success after killing the install hook and deleting the old data.
    if (!(Select-String -Path $log -SimpleMatch 'Hook executed successfully' -Quiet)) {
        Get-Content $log -Tail 15
        throw "Reinstall $pass did not finish its install hook"
    }
    if (Test-Path "$newData\items.json") { $data = $newData }
    $settings = Get-Content -Raw "$data\settings.json" | ConvertFrom-Json
    $items = Get-Content -Raw "$data\items.json" | ConvertFrom-Json -NoEnumerate
    if ($settings.setup -ne 'done') { throw "Reinstall $pass lost the saved settings" }
    if ($items -isnot [array] -or $items.Count -ne 1 -or $items[0].id -ne $id) {
        throw "Reinstall $pass lost the shelf item"
    }
    if ($items[0].url -ne "$data\Captures\$id.png") { throw "Reinstall $pass left a broken capture path" }
    if ((Get-FileHash -LiteralPath $items[0].url).Hash -ne $hash) { throw "Reinstall $pass changed the capture" }
    Write-Host "Reinstall $pass preserved the shelf and capture in $data"
}
