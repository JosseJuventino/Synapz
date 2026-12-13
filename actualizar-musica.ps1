$ErrorActionPreference = "Stop"
$tools = @(
    "$env:WINDIR\Sysnative\OpenSSH"
    "$env:WINDIR\System32\OpenSSH"
    "$env:ProgramW6432\Git\usr\bin"
    "$env:ProgramFiles\Git\usr\bin"
) | Where-Object {
    (Test-Path -LiteralPath "$_\scp.exe") -and (Test-Path -LiteralPath "$_\ssh.exe")
} | Select-Object -First 1
if (!$tools) { throw "No se encontro OpenSSH ni el cliente SSH de Git para Windows." }
$scp = Join-Path $tools "scp.exe"
$ssh = Join-Path $tools "ssh.exe"
$server = "administrator@155.117.44.108"
$binary = Join-Path $PSScriptRoot "bin\vps\Synapz"
$hash = (Get-FileHash -LiteralPath $binary -Algorithm SHA256).Hash
& $scp -S $ssh $binary ($server + ":Synapz-musica")
if ($LASTEXITCODE -ne 0) { throw "No se pudo subir el ejecutable." }
& $scp -S $ssh "$PSScriptRoot\actualizar-musica.py" ($server + ":actualizar-musica.py")
if ($LASTEXITCODE -ne 0) { throw "No se pudo subir el actualizador." }
& $ssh -t $server "sudo python3 ~/actualizar-musica.py $hash"
if ($LASTEXITCODE -ne 0) { throw "Revisa la salida de la actualizacion." }
