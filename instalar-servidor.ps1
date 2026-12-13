#Requires -RunAsAdministrator
# Primera instalacion en Windows Server x64. No reemplaza instalaciones existentes.
$ErrorActionPreference = "Stop"
$root = Join-Path $env:ProgramFiles "Synapz"
if ((Test-Path -LiteralPath $root) -or (Get-ScheduledTask -TaskName Synapz -ErrorAction SilentlyContinue)) {
    throw "Ya existe una instalacion o tarea Synapz. Revisala antes de instalar."
}
Get-Command java,dotnet -CommandType Application | Out-Null
$stage = Join-Path $env:TEMP ("Synapz-" + [Guid]::NewGuid().ToString("N"))
dotnet publish "$PSScriptRoot\Synapz.csproj" -c Release -r win-x64 --self-contained true -o $stage
if ($LASTEXITCODE -ne 0) { throw "No se pudo publicar Synapz." }

Add-Type -AssemblyName System.Security
$token = Read-Host "Token de Discord (oculto)" -AsSecureString
if (!$token.Length) { throw "Falta el token." }
$encrypted = [Security.Cryptography.ProtectedData]::Protect(
    [Text.Encoding]::UTF8.GetBytes([Net.NetworkCredential]::new("", $token).Password),
    $null, [Security.Cryptography.DataProtectionScope]::LocalMachine)
$token.Dispose()

New-Item -ItemType Directory -Path $root | Out-Null
# Administradores, SYSTEM y Servicio local. Solo los dos primeros pueden cambiar el ejecutable.
icacls.exe $root /inheritance:r /grant:r '*S-1-5-32-544:(OI)(CI)F' '*S-1-5-18:(OI)(CI)F' '*S-1-5-19:(OI)(CI)RX' | Out-Null
if ($LASTEXITCODE -ne 0) { throw "No se pudo proteger la carpeta." }
Copy-Item "$stage\*" -Destination $root -Recurse
Copy-Item "$PSScriptRoot\iniciar.ps1" -Destination $root
foreach ($sub in @("Lavalink","logs")) {
    $folder = Join-Path $root $sub
    New-Item -ItemType Directory -Path $folder -Force | Out-Null
    icacls.exe $folder /grant '*S-1-5-19:(OI)(CI)M' | Out-Null
    if ($LASTEXITCODE -ne 0) { throw "No se pudo configurar $folder." }
}
Copy-Item "$PSScriptRoot\Lavalink\application.yml" -Destination "$root\Lavalink"
[IO.File]::WriteAllBytes("$root\discord.bin", $encrypted)

$arguments = '-NoProfile -NonInteractive -File "' + $root + '\iniciar.ps1" -Servidor'
$action = New-ScheduledTaskAction -Execute "$env:SystemRoot\System32\WindowsPowerShell\v1.0\powershell.exe" -Argument $arguments -WorkingDirectory $root
$trigger = New-ScheduledTaskTrigger -AtStartup
$principal = New-ScheduledTaskPrincipal -UserId 'S-1-5-19' -LogonType ServiceAccount
$settings = New-ScheduledTaskSettingsSet -RestartCount 5 -RestartInterval (New-TimeSpan -Minutes 1) -ExecutionTimeLimit ([TimeSpan]::Zero) -MultipleInstances IgnoreNew
Register-ScheduledTask -TaskName Synapz -Action $action -Trigger $trigger -Principal $principal -Settings $settings | Out-Null
Start-ScheduledTask -TaskName Synapz
for ($i = 0; $i -lt 120; $i++) {
    Start-Sleep -Seconds 2
    if ((Test-Path "$root\logs\bot.log") -and (Select-String -LiteralPath "$root\logs\bot.log" -Pattern "Invitar Synapz" -Quiet)) {
        Write-Host "Synapz conectado a Discord."
        Get-Content "$root\logs\bot.log" | Select-String "Invitar Synapz|Comandos registrados"
        return
    }
}
throw "No se confirmo la conexion. Revisa la tarea Synapz y los logs en $root."
