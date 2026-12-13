# Ejecutar desde PowerShell en Windows con Java 17+ y .NET 10.
param([switch]$Servidor)
$ErrorActionPreference = "Stop"
$audioDir = Join-Path $PSScriptRoot "Lavalink"
$version = "4.2.2"
$jar = "Lavalink-$version.jar"
$jarPath = Join-Path $audioDir $jar
$node = $null
$oldToken = $env:DISCORD_TOKEN
$oldPassword = $env:Lavalink__Password
$oldAudioPassword = $env:SYNAPZ_AUDIO_PASSWORD
$oldEnvironment = $env:DOTNET_ENVIRONMENT

Push-Location $PSScriptRoot
try {
    $java = (Get-Command java -CommandType Application | Select-Object -First 1).Source
    if (!$Servidor) {
        dotnet build Synapz.csproj
        if ($LASTEXITCODE -ne 0) { throw "Fallo la compilacion de Synapz." }
    }

    if (!(Test-Path -LiteralPath $jarPath)) {
        $release = Invoke-RestMethod "https://api.github.com/repos/lavalink-devs/Lavalink/releases/tags/$version"
        $asset = $release.assets | Where-Object name -eq 'Lavalink.jar'
        if ($asset.digest -notmatch '^sha256:[0-9a-f]{64}$') { throw "No se pudo verificar la descarga de Lavalink." }
        Invoke-WebRequest $asset.browser_download_url -OutFile "$jarPath.part" -UseBasicParsing
        $hash = (Get-FileHash -LiteralPath "$jarPath.part" -Algorithm SHA256).Hash
        if ("sha256:$hash" -ne $asset.digest) { throw "El archivo descargado no coincide con la firma SHA256." }
        Move-Item -LiteralPath "$jarPath.part" -Destination $jarPath
    }

    $env:SYNAPZ_AUDIO_PASSWORD = [Guid]::NewGuid().ToString("N")
    $env:Lavalink__Password = $env:SYNAPZ_AUDIO_PASSWORD
    $env:DISCORD_TOKEN = $null
    $node = Start-Process -FilePath $java -WorkingDirectory $audioDir -ArgumentList "-jar", $jar -PassThru -WindowStyle Hidden -RedirectStandardOutput "$audioDir\stdout.log" -RedirectStandardError "$audioDir\stderr.log"
    $ready = $false
    for ($i = 0; $i -lt 60; $i++) {
        if ($node.HasExited) { break }
        try {
            $info = Invoke-RestMethod "http://127.0.0.1:2333/v4/info" -Headers @{Authorization=$env:Lavalink__Password} -TimeoutSec 2
            if ($info.sourceManagers -contains "soundcloud" -and $info.sourceManagers -contains "youtube") {
                $ready = $true
                break
            }
        } catch { }
        Start-Sleep -Seconds 1
    }
    if (!$ready) { throw "Lavalink no inicio con YouTube y SoundCloud. Revisa el puerto 2333 y los logs de Lavalink." }

    if ($Servidor) {
        Add-Type -AssemblyName System.Security
        $bytes = [IO.File]::ReadAllBytes((Join-Path $PSScriptRoot "discord.bin"))
        $env:DISCORD_TOKEN = [Text.Encoding]::UTF8.GetString([Security.Cryptography.ProtectedData]::Unprotect(
            $bytes, $null, [Security.Cryptography.DataProtectionScope]::LocalMachine))
        $env:DOTNET_ENVIRONMENT = "Production"
        & "$PSScriptRoot\Synapz.exe" *> "$PSScriptRoot\logs\bot.log"
        if ($LASTEXITCODE -ne 0) { throw "Synapz se detuvo con un error." }
        return
    }

    $env:DISCORD_TOKEN = $oldToken
    if (!$env:DISCORD_TOKEN) {
        $secret = Read-Host "Token del bot de Discord (oculto)" -AsSecureString
        $env:DISCORD_TOKEN = [System.Net.NetworkCredential]::new("", $secret).Password
    }
    if (!$env:DISCORD_TOKEN) { throw "Falta DISCORD_TOKEN." }
    if (!$env:DOTNET_ENVIRONMENT) { $env:DOTNET_ENVIRONMENT = "Development" }
    dotnet run --no-build --project Synapz.csproj
    if ($LASTEXITCODE -ne 0) { throw "Synapz se detuvo con un error." }
} finally {
    if ($node -and !$node.HasExited) { $node.Kill() }
    $env:DISCORD_TOKEN = $oldToken
    $env:Lavalink__Password = $oldPassword
    $env:SYNAPZ_AUDIO_PASSWORD = $oldAudioPassword
    $env:DOTNET_ENVIRONMENT = $oldEnvironment
    Pop-Location
}
