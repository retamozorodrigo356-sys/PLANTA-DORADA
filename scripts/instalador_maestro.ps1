param(
    [string]$InstallDir = "C:\PlantaMineraDorado",
    [switch]$ResumeDocker,
    [switch]$Unattended,
    [switch]$SkipSSMS,
    [switch]$CheckOnly,
    [switch]$Uninstall,
    [switch]$DropDatabase
)

$ErrorActionPreference = "Stop"
[Net.ServicePointManager]::SecurityProtocol = [Net.SecurityProtocolType]::Tls12

# ── RUTAS Y CONSTANTES ──────────────────────────────────────────────────────
$ScriptDir = Split-Path -Parent $MyInvocation.MyCommand.Path
$SourceRoot = (Resolve-Path (Join-Path $ScriptDir "..")).Path
$LocalInstallersDir = Join-Path $SourceRoot "Instaladores"

$UrlDotNet8 = "https://download.microsoft.com/download/f5126c7f-c450-4883-a6ac-db5a8625bd16/3a6bc153-80ae-4859-80d1-3f251d2485e0/windowsdesktop-runtime-8.0.34-win-x64.exe"
$UrlSqlExpress = "https://download.microsoft.com/download/29654887-7cde-4397-bba3-d7f087970845/SQL2022-SSEI-Expr.exe"
$UrlSsmsEsn = "https://download.microsoft.com/download/7519f0ff-997c-4f36-b5aa-9a51d47dd34c/SSMS-Setup-ESN.exe"
$UrlDockerDesktop = "https://desktop.docker.com/win/main/amd64/Docker%20Desktop%20Installer.exe"

$DbName = "InventarioMineroDoradoSA"
$DockerSqlUser = "dorado_web"
$DockerSqlPass = "DoradoWeb2026!Sql"
$RunOnceKey = "HKLM:\SOFTWARE\Microsoft\Windows\CurrentVersion\RunOnce"
$RunOnceName = "DoradoMineroResumeDocker"

# Iconos seguros para Windows PowerShell 5.1 (sin riesgo de mojibake)
$IconPlay = [string][char]0x25B6
$IconCheck = [string][char]0x2713
$IconDot = [string][char]0x2022

# ── FUNCIONES DE DETECCION ──────────────────────────────────────────────────
function Resolve-WingetExe {
    $cmd = Get-Command winget.exe -ErrorAction SilentlyContinue
    if ($cmd -and $cmd.Source -and (Test-Path $cmd.Source)) {
        return $cmd.Source
    }
    $winApps = Get-ChildItem -Path "$env:ProgramFiles\WindowsApps" -Filter "Microsoft.DesktopAppInstaller_*_x64__8wekyb3d8bbwe" -Directory -ErrorAction SilentlyContinue |
        Sort-Object Name -Descending | Select-Object -First 1
    if ($winApps) {
        $candidate = Join-Path $winApps.FullName "winget.exe"
        if (Test-Path $candidate) { return $candidate }
    }
    return $null
}

function Test-DotNet8Desktop {
    $dotnetExe = Join-Path $env:ProgramFiles "dotnet\dotnet.exe"
    if (-not (Test-Path $dotnetExe)) {
        $cmd = Get-Command dotnet.exe -ErrorAction SilentlyContinue
        if ($cmd) { $dotnetExe = $cmd.Source } else { return $false }
    }
    try {
        $output = & $dotnetExe --list-runtimes 2>$null | Out-String
        return ($output -match "Microsoft\.WindowsDesktop\.App\s+8\.0\.")
    } catch {
        return $false
    }
}

function Get-LocalSqlInstance {
    $instancesKey = "HKLM:\SOFTWARE\Microsoft\Microsoft SQL Server\Instance Names\SQL"
    if (-not (Test-Path $instancesKey)) { return $null }

    $props = Get-ItemProperty -Path $instancesKey -ErrorAction SilentlyContinue
    if (-not $props) { return $null }

    $entries = $props.PSObject.Properties |
        Where-Object { $_.Name -notmatch '^PS(Path|ParentPath|ChildName|Drive|Provider)$' }
    if (-not $entries -or $entries.Count -eq 0) { return $null }

    $selected = $entries | Where-Object { $_.Name -eq "MSSQLSERVER" } | Select-Object -First 1
    if (-not $selected) { $selected = $entries | Where-Object { $_.Name -eq "SQLEXPRESS" } | Select-Object -First 1 }
    if (-not $selected) { $selected = $entries | Select-Object -First 1 }

    $instName = [string]$selected.Name
    $instId = [string]$selected.Value
    $isDefault = ($instName -eq "MSSQLSERVER")
    return [PSCustomObject]@{
        Name        = $instName
        InstanceId  = $instId
        ServiceName = if ($isDefault) { "MSSQLSERVER" } else { "MSSQL`$$instName" }
        SqlTarget   = if ($isDefault) { "." } else { ".\$instName" }
    }
}

function Get-SsmsPath {
    $roots = @(
        "${env:ProgramFiles(x86)}",
        "$env:ProgramFiles"
    )
    foreach ($r in $roots) {
        if (-not $r -or -not (Test-Path $r)) { continue }
        $hits = Get-ChildItem -Path $r -Filter "Microsoft SQL Server Management Studio*" -Directory -ErrorAction SilentlyContinue
        foreach ($h in $hits) {
            $exe = Join-Path $h.FullName "Common7\IDE\Ssms.exe"
            if (Test-Path $exe) { return $exe }
        }
    }
    return $null
}

function Refresh-ProcessPath {
    $machinePath = [Environment]::GetEnvironmentVariable("Path", "Machine")
    $userPath = [Environment]::GetEnvironmentVariable("Path", "User")
    $combined = @($machinePath, $userPath) | Where-Object { -not [string]::IsNullOrWhiteSpace($_) }
    $env:PATH = ($combined -join ";")
}

function Resolve-DockerCliExe {
    $std = Join-Path $env:ProgramFiles "Docker\Docker\resources\bin\docker.exe"
    if (Test-Path $std) { return $std }
    $cmd = Get-Command docker.exe -ErrorAction SilentlyContinue
    if ($cmd -and $cmd.Source -and (Test-Path $cmd.Source)) { return $cmd.Source }
    return "docker"
}

function Get-DockerDesktopPath {
    $exe = Join-Path $env:ProgramFiles "Docker\Docker\Docker Desktop.exe"
    if (Test-Path $exe) { return $exe }
    return $null
}

function Get-WslFeatureStatus {
    try {
        $wsl = Get-WindowsOptionalFeature -Online -FeatureName "Microsoft-Windows-Subsystem-Linux" -ErrorAction Stop
        $vmp = Get-WindowsOptionalFeature -Online -FeatureName "VirtualMachinePlatform" -ErrorAction Stop
        return [PSCustomObject]@{
            Checked    = $true
            WslEnabled = ($wsl.State -eq "Enabled")
            VmpEnabled = ($vmp.State -eq "Enabled")
        }
    } catch {
        return [PSCustomObject]@{
            Checked    = $false
            WslEnabled = $false
            VmpEnabled = $false
        }
    }
}

function Get-DatabaseSummary([string]$sqlTarget) {
    try {
        Add-Type -AssemblyName "System.Data"
        $connStr = "Server=$sqlTarget;Database=$DbName;Integrated Security=True;Encrypt=False;TrustServerCertificate=True;Connect Timeout=4;"
        $conn = New-Object System.Data.SqlClient.SqlConnection($connStr)
        $conn.Open()
        try {
            $cmd = $conn.CreateCommand()
            $cmd.CommandText = "SELECT COUNT(*) FROM INFORMATION_SCHEMA.TABLES WHERE TABLE_TYPE = 'BASE TABLE' AND TABLE_NAME <> '__EFMigrationsHistory';"
            $tables = [int]$cmd.ExecuteScalar()
            $cmd.CommandText = "SELECT COUNT(*) FROM [Usuario];"
            $users = [int]$cmd.ExecuteScalar()
            return [PSCustomObject]@{ Ok = $true; Tables = $tables; Users = $users }
        } finally {
            $conn.Close()
            $conn.Dispose()
        }
    } catch {
        return [PSCustomObject]@{ Ok = $false; Tables = 0; Users = 0 }
    }
}

function Find-LocalInstaller([string[]]$patterns) {
    if (-not (Test-Path $LocalInstallersDir)) { return $null }
    foreach ($p in $patterns) {
        $f = Get-ChildItem -Path $LocalInstallersDir -Filter $p -File -ErrorAction SilentlyContinue | Select-Object -First 1
        if ($f) { return $f.FullName }
    }
    return $null
}

# ── MODO DIAGNOSTICO (-CheckOnly) ───────────────────────────────────────────
if ($CheckOnly) {
    $dn8 = Test-DotNet8Desktop
    $sql = Get-LocalSqlInstance
    $ssms = Get-SsmsPath
    $dockerExe = Get-DockerDesktopPath
    $winget = Resolve-WingetExe
    $wsl = Get-WslFeatureStatus

    Write-Host "=== DIAGNOSTICO PLANTA MINERA DORADO S.A. ===" -ForegroundColor Yellow
    Write-Host ("Origen:             " + $SourceRoot)
    Write-Host ("Destino sugerido:   " + $InstallDir)
    Write-Host (".NET 8 Desktop:     " + $(if ($dn8) { "INSTALADO" } else { "NO INSTALADO" }))
    Write-Host ("SQL Server Local:   " + $(if ($sql) { "INSTALADO ($($sql.Name) -> $($sql.SqlTarget))" } else { "NO INSTALADO" }))
    Write-Host ("SSMS (Visor BD):    " + $(if ($ssms) { "INSTALADO ($ssms)" } else { "NO INSTALADO" }))
    Write-Host ("Docker Desktop:     " + $(if ($dockerExe) { "INSTALADO ($dockerExe)" } else { "NO INSTALADO" }))
    Write-Host ("WinGet:             " + $(if ($winget) { "DISPONIBLE ($winget)" } else { "NO DISPONIBLE" }))
    if ($wsl.Checked) {
        Write-Host ("WSL / VMP:          WSL=$($wsl.WslEnabled), VirtualMachinePlatform=$($wsl.VmpEnabled)")
    } else {
        Write-Host ("WSL / VMP:          Requiere permisos de Administrador para consultar")
    }
    if ($sql) {
        $dbInfo = Get-DatabaseSummary $sql.SqlTarget
        if ($dbInfo.Ok) {
            Write-Host ("Base de datos:      LISTA ($DbName - $($dbInfo.Tables) tablas, $($dbInfo.Users) usuarios)")
        } else {
            Write-Host ("Base de datos:      NO CREADA O SIN ACCESO ($DbName)")
        }
    }
    exit 0
}

# ── AUTO-ELEVACION UAC (1 SOLA VEZ) ─────────────────────────────────────────
$principal = New-Object Security.Principal.WindowsPrincipal([Security.Principal.WindowsIdentity]::GetCurrent())
if (-not $principal.IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)) {
    $argParts = @("-NoProfile", "-ExecutionPolicy", "Bypass", "-File", "`"$PSCommandPath`"")
    if ($InstallDir) { $argParts += @("-InstallDir", "`"$InstallDir`"") }
    if ($ResumeDocker) { $argParts += "-ResumeDocker" }
    if ($Unattended) { $argParts += "-Unattended" }
    if ($SkipSSMS) { $argParts += "-SkipSSMS" }
    if ($Uninstall) { $argParts += "-Uninstall" }
    if ($DropDatabase) { $argParts += "-DropDatabase" }
    $proc = Start-Process powershell.exe -Verb RunAs -ArgumentList ($argParts -join " ") -Wait -PassThru
    exit $proc.ExitCode
}

# ── UTILIDADES DE INTERFAZ Y PROCESOS RESPONSIVOS ───────────────────────────
$script:LogBox = $null
$script:ProgressBar = $null
$script:StatusLabel = $null
$script:UseGui = (-not $Unattended)

if ($script:UseGui) {
    Add-Type -AssemblyName System.Windows.Forms
    Add-Type -AssemblyName System.Drawing
    [System.Windows.Forms.Application]::EnableVisualStyles()
}

function Pump-Events {
    if ($script:UseGui) {
        [System.Windows.Forms.Application]::DoEvents()
    }
}

function Write-Log([string]$msg, [string]$color = "White") {
    $ts = Get-Date -Format "HH:mm:ss"
    $line = "[$ts] $msg"
    if ($script:LogBox -ne $null) {
        $script:LogBox.AppendText($line + [Environment]::NewLine)
        $script:LogBox.SelectionStart = $script:LogBox.TextLength
        $script:LogBox.ScrollToCaret()
        Pump-Events
    } else {
        Write-Host $line -ForegroundColor $color
    }
}

function Set-Progress([int]$percent, [string]$statusText) {
    if ($percent -lt 0) { $percent = 0 }
    if ($percent -gt 100) { $percent = 100 }
    if ($script:ProgressBar -ne $null) {
        $script:ProgressBar.Value = $percent
    }
    if ($script:StatusLabel -ne $null -and $statusText) {
        $script:StatusLabel.Text = $statusText
    }
    Pump-Events
}

function Invoke-ProcessResponsive {
    param(
        [string]$FileName,
        [string]$Arguments,
        [string]$WorkingDirectory = "",
        [int]$TimeoutSeconds = 1800
    )

    $psi = New-Object System.Diagnostics.ProcessStartInfo
    $psi.FileName = $FileName
    $psi.Arguments = $Arguments
    $psi.UseShellExecute = $false
    $psi.RedirectStandardOutput = $true
    $psi.RedirectStandardError = $true
    $psi.CreateNoWindow = $true
    if ($WorkingDirectory) { $psi.WorkingDirectory = $WorkingDirectory }

    $proc = New-Object System.Diagnostics.Process
    $proc.StartInfo = $psi

    try {
        [void]$proc.Start()
        $outTask = $proc.StandardOutput.ReadToEndAsync()
        $errTask = $proc.StandardError.ReadToEndAsync()

        $sw = [System.Diagnostics.Stopwatch]::StartNew()
        while (-not $proc.HasExited) {
            Start-Sleep -Milliseconds 150
            Pump-Events
            if ($sw.Elapsed.TotalSeconds -gt $TimeoutSeconds) {
                try { $proc.Kill() } catch {}
                throw "El proceso excedio el tiempo limite ($TimeoutSeconds s): $FileName $Arguments"
            }
        }
        $proc.WaitForExit()
        $stdOut = if ($outTask.Wait(5000)) { $outTask.Result } else { "" }
        $stdErr = if ($errTask.Wait(5000)) { $errTask.Result } else { "" }
        return [PSCustomObject]@{
            ExitCode = $proc.ExitCode
            StdOut   = $stdOut
            StdErr   = $stdErr
        }
    } finally {
        $proc.Dispose()
    }
}

function Invoke-DownloadResponsive([string]$url, [string]$destPath, [string]$label) {
    Write-Log "Descargando $label desde servidor oficial..." "Cyan"
    $destDir = Split-Path -Parent $destPath
    if ($destDir -and -not (Test-Path $destDir)) {
        New-Item -ItemType Directory -Path $destDir -Force | Out-Null
    }

    $req = [System.Net.HttpWebRequest]::Create($url)
    $req.Method = "GET"
    $req.AllowAutoRedirect = $true
    $req.Timeout = 30000
    $req.ReadWriteTimeout = 60000
    $req.UserAgent = "PlantaMineraDorado-Installer/1.0"

    $resp = $null
    $inStream = $null
    $outStream = $null
    try {
        $respTask = $req.GetResponseAsync()
        while (-not $respTask.IsCompleted) {
            Start-Sleep -Milliseconds 100
            Pump-Events
        }
        $resp = $respTask.GetAwaiter().GetResult()
        $totalBytes = [int64]$resp.ContentLength
        $inStream = $resp.GetResponseStream()
        $outStream = [System.IO.File]::Create($destPath)

        $buffer = New-Object byte[] 65536
        $received = [int64]0
        $lastPct = -1
        $lastMb = -1

        while ($true) {
            $readTask = $inStream.ReadAsync($buffer, 0, $buffer.Length)
            while (-not $readTask.IsCompleted) {
                Start-Sleep -Milliseconds 50
                Pump-Events
            }
            $read = $readTask.GetAwaiter().GetResult()
            if ($read -le 0) { break }

            $outStream.Write($buffer, 0, $read)
            $received += $read

            if ($totalBytes -gt 0) {
                $pct = [int][math]::Floor(($received * 100.0) / $totalBytes)
                if ($pct -ne $lastPct -and ($pct % 5 -eq 0 -or $pct -eq 100)) {
                    $lastPct = $pct
                    $mb = [math]::Round($received / 1MB, 1)
                    $tot = [math]::Round($totalBytes / 1MB, 1)
                    if ($script:StatusLabel -ne $null) {
                        $script:StatusLabel.Text = "Descargando $label... $pct% ($mb / $tot MB)"
                    }
                    Pump-Events
                }
            } else {
                $mbInt = [int][math]::Floor($received / 1MB)
                if ($mbInt -ne $lastMb) {
                    $lastMb = $mbInt
                    if ($script:StatusLabel -ne $null) {
                        $script:StatusLabel.Text = "Descargando $label... $mbInt MB"
                    }
                    Pump-Events
                }
            }
        }

        $outStream.Flush()
        if ($received -lt 1024) {
            throw "El archivo descargado para $label esta incompleto ($received bytes)."
        }
        Write-Log "Descarga completada: $label ($([math]::Round($received / 1MB, 2)) MB)" "Green"
    } catch {
        if ($outStream -ne $null) {
            try { $outStream.Dispose() } catch {}
            $outStream = $null
        }
        if (Test-Path $destPath) { Remove-Item -LiteralPath $destPath -Force -ErrorAction SilentlyContinue }
        throw "Error al descargar $label : $($_.Exception.Message)"
    } finally {
        if ($outStream -ne $null) { $outStream.Dispose() }
        if ($inStream -ne $null) { $inStream.Dispose() }
        if ($resp -ne $null) { $resp.Dispose() }
    }
}

# ── PASOS DE INSTALACION ────────────────────────────────────────────────────
function Install-DotNet8Step {
    Set-Progress 10 "Paso 1/5: Verificando .NET 8 Windows Desktop Runtime..."
    if (Test-DotNet8Desktop) {
        Write-Log "$IconCheck .NET 8 Desktop Runtime ya esta instalado." "Green"
        return
    }

    $localExe = Find-LocalInstaller @("windowsdesktop-runtime-8*.exe", "dotnet-desktop-8*.exe")
    if ($localExe) {
        Write-Log "Instalando .NET 8 Desktop desde carpeta local: $(Split-Path -Leaf $localExe)" "Cyan"
        $r = Invoke-ProcessResponsive -FileName $localExe -Arguments "/install /quiet /norestart"
        if (Test-DotNet8Desktop) {
            Write-Log "$IconCheck .NET 8 Desktop Runtime instalado correctamente." "Green"
            return
        }
    }

    $winget = Resolve-WingetExe
    if ($winget) {
        Write-Log "Instalando .NET 8 Desktop via WinGet..." "Cyan"
        $r = Invoke-ProcessResponsive -FileName $winget -Arguments "install --id Microsoft.DotNet.DesktopRuntime.8 --exact --silent --accept-package-agreements --accept-source-agreements"
        if (Test-DotNet8Desktop) {
            Write-Log "$IconCheck .NET 8 Desktop Runtime instalado via WinGet." "Green"
            return
        }
    }

    $tempFile = Join-Path $env:TEMP "windowsdesktop-runtime-8-win-x64.exe"
    Invoke-DownloadResponsive -url $UrlDotNet8 -destPath $tempFile -label ".NET 8 Desktop Runtime"
    Write-Log "Instalando .NET 8 Desktop Runtime..." "Cyan"
    $r = Invoke-ProcessResponsive -FileName $tempFile -Arguments "/install /quiet /norestart"
    if (-not (Test-DotNet8Desktop)) {
        throw "No se pudo verificar la instalacion de .NET 8 Desktop Runtime (codigo $($r.ExitCode))."
    }
    Refresh-ProcessPath
    Write-Log "$IconCheck .NET 8 Desktop Runtime instalado correctamente." "Green"
}

function Install-SqlServerStep {
    Set-Progress 25 "Paso 2/5: Verificando Microsoft SQL Server Express..."
    $existing = Get-LocalSqlInstance
    if ($existing) {
        Write-Log "$IconCheck SQL Server ya instalado: instancia $($existing.Name) ($($existing.SqlTarget))." "Green"
        return $existing
    }

    $localExe = Find-LocalInstaller @("*SQL*Expr*.exe", "SQLEXPR*.exe")
    if ($localExe) {
        $sizeMb = [math]::Round((Get-Item $localExe).Length / 1MB, 1)
        Write-Log "Instalando SQL Server desde archivo local: $(Split-Path -Leaf $localExe) ($sizeMb MB)" "Cyan"
        if ($sizeMb -lt 40) {
            $null = Invoke-ProcessResponsive -FileName $localExe -Arguments "/ACTION=Install /ENU /IACCEPTSQLSERVERLICENSETERMS /QUIET" -TimeoutSeconds 2400
        } else {
            $extractDir = Join-Path $env:TEMP "SQLExtract_Dorado"
            if (Test-Path $extractDir) { Remove-Item $extractDir -Recurse -Force -ErrorAction SilentlyContinue }
            New-Item -ItemType Directory -Path $extractDir -Force | Out-Null
            $null = Invoke-ProcessResponsive -FileName $localExe -Arguments "/Q /X:`"$extractDir`"" -TimeoutSeconds 600
            $setupExe = Join-Path $extractDir "SETUP.EXE"
            if (-not (Test-Path $setupExe)) { throw "No se encontro SETUP.EXE tras extraer $localExe" }
            $sqlArgs = '/Q /ACTION=Install /FEATURES=SQLENGINE /INSTANCENAME=SQLEXPRESS /SQLSYSADMINACCOUNTS="BUILTIN\Administrators" /SECURITYMODE=SQL /SAPWD="DoradoMinero2026!Sql" /TCPENABLED=1 /IACCEPTSQLSERVERLICENSETERMS'
            $null = Invoke-ProcessResponsive -FileName $setupExe -Arguments $sqlArgs -TimeoutSeconds 2400
        }
        $existing = Get-LocalSqlInstance
        if ($existing) {
            Write-Log "$IconCheck SQL Server Express instalado ($($existing.SqlTarget))." "Green"
            return $existing
        }
    }

    $winget = Resolve-WingetExe
    if ($winget) {
        Write-Log "Instalando SQL Server 2022 Express via WinGet (puede tardar 5-10 min)..." "Cyan"
        $null = Invoke-ProcessResponsive -FileName $winget -Arguments 'install --id Microsoft.SQLServer.2022.Express --exact --silent --accept-package-agreements --accept-source-agreements --override "/ACTION=Install /ENU /IACCEPTSQLSERVERLICENSETERMS /QUIET"' -TimeoutSeconds 2400
        $existing = Get-LocalSqlInstance
        if ($existing) {
            Write-Log "$IconCheck SQL Server 2022 Express instalado via WinGet ($($existing.SqlTarget))." "Green"
            return $existing
        }
    }

    $tempFile = Join-Path $env:TEMP "SQL2022-SSEI-Expr.exe"
    Invoke-DownloadResponsive -url $UrlSqlExpress -destPath $tempFile -label "SQL Server 2022 Express"
    Write-Log "Ejecutando instalador oficial de SQL Server 2022 Express (puede tardar 5-10 min)..." "Cyan"
    $r = Invoke-ProcessResponsive -FileName $tempFile -Arguments "/ACTION=Install /ENU /IACCEPTSQLSERVERLICENSETERMS /QUIET" -TimeoutSeconds 2400

    $existing = Get-LocalSqlInstance
    if (-not $existing) {
        throw "No se detecto SQL Server tras la instalacion (codigo $($r.ExitCode)). Revise que haya espacio libre y conexion a internet."
    }
    Refresh-ProcessPath
    Write-Log "$IconCheck SQL Server Express instalado correctamente ($($existing.SqlTarget))." "Green"
    return $existing
}

function Install-SsmsStep([bool]$skip) {
    Set-Progress 45 "Paso 3/5: Verificando SQL Server Management Studio (SSMS)..."
    if ($skip) {
        Write-Log "$IconDot Instalacion de SSMS omitida por el usuario." "Gray"
        return
    }
    $existing = Get-SsmsPath
    if ($existing) {
        Write-Log "$IconCheck SSMS ya esta instalado." "Green"
        return
    }

    $localExe = Find-LocalInstaller @("SSMS-Setup*.exe")
    if ($localExe) {
        Write-Log "Instalando SSMS desde carpeta local: $(Split-Path -Leaf $localExe) (puede tardar 5-10 min)..." "Cyan"
        $null = Invoke-ProcessResponsive -FileName $localExe -Arguments "/install /quiet /norestart" -TimeoutSeconds 2400
        if (Get-SsmsPath) {
            Write-Log "$IconCheck SSMS instalado correctamente." "Green"
            return
        }
    }

    $winget = Resolve-WingetExe
    if ($winget) {
        Write-Log "Instalando SSMS (Espanol) via WinGet (puede tardar 5-10 min)..." "Cyan"
        $null = Invoke-ProcessResponsive -FileName $winget -Arguments "install --id Microsoft.SQLServerManagementStudio --exact --silent --accept-package-agreements --accept-source-agreements" -TimeoutSeconds 2400
        if (Get-SsmsPath) {
            Write-Log "$IconCheck SSMS instalado via WinGet." "Green"
            return
        }
    }

    $tempFile = Join-Path $env:TEMP "SSMS-Setup-ESN.exe"
    Invoke-DownloadResponsive -url $UrlSsmsEsn -destPath $tempFile -label "SSMS 20 (Espanol)"
    Write-Log "Instalando SQL Server Management Studio (puede tardar 5-10 min)..." "Cyan"
    $null = Invoke-ProcessResponsive -FileName $tempFile -Arguments "/install /quiet /norestart" -TimeoutSeconds 2400

    if (Get-SsmsPath) {
        Refresh-ProcessPath
        Write-Log "$IconCheck SSMS instalado correctamente." "Green"
    } else {
        Write-Log "AVISO: SSMS no pudo verificarse automaticamente. Puede instalarlo despues si lo desea." "Yellow"
    }
}

function Deploy-SystemAndDatabaseStep([string]$targetDir, $sqlInfo) {
    Set-Progress 60 "Paso 4/5: Copiando sistema, creando BD y enlazando conexion..."

    # 1. Copiar proyecto limpio a $targetDir si es distinto al origen
    $normSrc = $SourceRoot.TrimEnd('\')
    $normDst = $targetDir.TrimEnd('\')
    if (-not $normSrc.Equals($normDst, [StringComparison]::OrdinalIgnoreCase)) {
        Write-Log "Copiando archivos del sistema a $targetDir ..." "Cyan"
        New-Item -ItemType Directory -Path $targetDir -Force | Out-Null
        $roboArgs = "`"$normSrc`" `"$normDst`" /E /XD .git bin obj .vs Instaladores Backups /XF *.log *.bak theme.cfg /NFL /NDL /NJH /NJS /NC /NS"
        $robo = Invoke-ProcessResponsive -FileName "robocopy.exe" -Arguments $roboArgs -TimeoutSeconds 600
        if ($robo.ExitCode -ge 8) {
            throw "Robocopy fallo al copiar el sistema (codigo $($robo.ExitCode))."
        }
        Write-Log "$IconCheck Sistema copiado a $targetDir" "Green"
    } else {
        Write-Log "$IconDot El sistema ya se encuentra en $targetDir" "Gray"
    }

    # 2. Configurar SQL Server para acceso local + Docker (Modo Mixto, TCP 1433, Firewall, login dorado_web)
    $cfgScript = Join-Path $targetDir "scripts\configurar_sql_docker.ps1"
    if (Test-Path $cfgScript) {
        Write-Log "Configurando SQL Server (Modo Mixto, TCP 1433, Firewall, usuario dorado_web)..." "Cyan"
        $cfgRes = Invoke-ProcessResponsive -FileName "powershell.exe" -Arguments "-NoProfile -ExecutionPolicy Bypass -File `"$cfgScript`" -NoPause" -TimeoutSeconds 180
        if ($cfgRes.ExitCode -ne 0) {
            throw "Fallo configuracion SQL/Docker: $($cfgRes.StdOut) $($cfgRes.StdErr)"
        }
        Write-Log "$IconCheck SQL Server habilitado para el ejecutable y Docker." "Green"
    }

    # 3. Ejecutar database_init.sql completo (crea BD, 17 tablas y datos semilla de forma idempotente)
    $sqlScriptPath = Join-Path $targetDir "database_init.sql"
    if (-not (Test-Path $sqlScriptPath)) {
        throw "No se encontro database_init.sql en $targetDir"
    }

    Write-Log "Ejecutando database_init.sql en $($sqlInfo.SqlTarget) ..." "Cyan"
    Add-Type -AssemblyName "System.Data"
    $scriptText = [System.IO.File]::ReadAllText($sqlScriptPath, [System.Text.Encoding]::UTF8)
    $batches = [regex]::Split($scriptText, '(?im)^\s*GO\s*;?\s*$')

    $masterConnStr = "Server=$($sqlInfo.SqlTarget);Database=master;Integrated Security=True;Encrypt=False;TrustServerCertificate=True;Connect Timeout=15;"
    $conn = New-Object System.Data.SqlClient.SqlConnection($masterConnStr)
    $conn.Open()
    try {
        foreach ($batch in $batches) {
            $trimmed = $batch.Trim()
            if ([string]::IsNullOrWhiteSpace($trimmed)) { continue }
            $cmd = $conn.CreateCommand()
            $cmd.CommandText = $trimmed
            $cmd.CommandTimeout = 60
            [void]$cmd.ExecuteNonQuery()
        }

        # Asegurar usuario db_owner dorado_web sobre la BD recien creada
        $grantSql = @"
IF DB_ID(N'$DbName') IS NOT NULL
BEGIN
    USE [$DbName];
    IF NOT EXISTS (SELECT 1 FROM sys.database_principals WHERE name = N'$DockerSqlUser')
        CREATE USER [$DockerSqlUser] FOR LOGIN [$DockerSqlUser];
    ELSE
        ALTER USER [$DockerSqlUser] WITH LOGIN = [$DockerSqlUser];
    IF NOT EXISTS (
        SELECT 1 FROM sys.database_role_members drm
        INNER JOIN sys.database_principals dr ON drm.role_principal_id = dr.principal_id
        INNER JOIN sys.database_principals dm ON drm.member_principal_id = dm.principal_id
        WHERE dr.name = N'db_owner' AND dm.name = N'$DockerSqlUser'
    )
        ALTER ROLE [db_owner] ADD MEMBER [$DockerSqlUser];
END;
"@
        $gcmd = $conn.CreateCommand()
        $gcmd.CommandText = $grantSql
        [void]$gcmd.ExecuteNonQuery()
    } finally {
        $conn.Close()
        $conn.Dispose()
    }
    Write-Log "$IconCheck Base de datos $DbName creada/verificada con tablas y datos base." "Green"

    # 4. Escribir cadena de conexion automatica exacta en todos los appsettings.json (UTF-8 sin BOM)
    $utf8NoBom = New-Object System.Text.UTF8Encoding($false)
    $autoConnStr = "Server=$($sqlInfo.SqlTarget);Database=$DbName;Integrated Security=True;Encrypt=False;TrustServerCertificate=True;MultipleActiveResultSets=True;"
    $appSettingsFiles = @(
        (Join-Path $targetDir "Ejecutable\appsettings.json"),
        (Join-Path $targetDir "src\InventarioMinero.WPF\appsettings.json"),
        (Join-Path $targetDir "src\InventarioMinero.Web\appsettings.json")
    )
    foreach ($file in $appSettingsFiles) {
        if (-not (Test-Path $file)) { continue }
        $raw = [System.IO.File]::ReadAllText($file, [System.Text.Encoding]::UTF8)
        $json = $raw | ConvertFrom-Json
        $json.ConnectionStrings.InventarioDB = $autoConnStr
        $outJson = $json | ConvertTo-Json -Depth 10
        [System.IO.File]::WriteAllText($file, $outJson, $utf8NoBom)
    }
    Write-Log "$IconCheck Cadena de conexion configurada automaticamente: Server=$($sqlInfo.SqlTarget)" "Green"

    # 5. Doble prueba real de conexion (Local + TCP Docker)
    $dbCheck = Get-DatabaseSummary $sqlInfo.SqlTarget
    if (-not $dbCheck.Ok -or $dbCheck.Tables -lt 17) {
        throw "Verificacion local fallida: se esperaban >=17 tablas en $DbName (detectadas: $($dbCheck.Tables))."
    }
    Write-Log "$IconCheck Prueba local OK: $($dbCheck.Tables) tablas y $($dbCheck.Users) usuarios listos." "Green"

    $tcpConnStr = "Server=tcp:127.0.0.1,1433;Database=$DbName;User Id=$DockerSqlUser;Password=$DockerSqlPass;Encrypt=False;TrustServerCertificate=True;Connect Timeout=8;"
    $tconn = New-Object System.Data.SqlClient.SqlConnection($tcpConnStr)
    $tconn.Open()
    try {
        $tcmd = $tconn.CreateCommand()
        $tcmd.CommandText = "SELECT COUNT(*) FROM [Usuario];"
        $uCount = [int]$tcmd.ExecuteScalar()
        Write-Log "$IconCheck Prueba TCP Docker OK (127.0.0.1:1433 -> $uCount usuarios)." "Green"
    } finally {
        $tconn.Close()
        $tconn.Dispose()
    }

    # 6. Crear accesos directos en Escritorio y Menu Inicio
    $exePath = Join-Path $targetDir "Ejecutable\InventarioMinero.WPF.exe"
    $workDir = Join-Path $targetDir "Ejecutable"
    $wsh = New-Object -ComObject WScript.Shell
    $shortcutPaths = @(
        (Join-Path ([Environment]::GetFolderPath("Desktop")) "Planta Minera Dorado S.A..lnk"),
        (Join-Path ([Environment]::GetFolderPath("Programs")) "Planta Minera Dorado S.A..lnk")
    )
    foreach ($lnkPath in $shortcutPaths) {
        try {
            $sc = $wsh.CreateShortcut($lnkPath)
            $sc.TargetPath = $exePath
            $sc.WorkingDirectory = $workDir
            $sc.Description = "Sistema de Control de Inventario y Despacho - Planta Minera Dorado S.A."
            $sc.IconLocation = "$exePath,0"
            $sc.Save()
        } catch {}
    }
    Write-Log "$IconCheck Accesos directos creados en Escritorio y Menu Inicio." "Green"
}

function Install-And-PreloadDockerStep([string]$targetDir) {
    Set-Progress 75 "Paso 5/5: Verificando WSL 2, Docker Desktop y precargando imagen..."
    $needsReboot = $false

    # 1. Habilitar WSL 2 y VirtualMachinePlatform si faltan
    $wsl = Get-WslFeatureStatus
    if ($wsl.Checked) {
        if (-not $wsl.WslEnabled) {
            Write-Log "Habilitando caracteristica Windows: Microsoft-Windows-Subsystem-Linux..." "Cyan"
            $res = Enable-WindowsOptionalFeature -Online -FeatureName "Microsoft-Windows-Subsystem-Linux" -All -NoRestart
            if ($res.RestartNeeded) { $needsReboot = $true }
            $needsReboot = $true
        }
        if (-not $wsl.VmpEnabled) {
            Write-Log "Habilitando caracteristica Windows: VirtualMachinePlatform..." "Cyan"
            $res = Enable-WindowsOptionalFeature -Online -FeatureName "VirtualMachinePlatform" -All -NoRestart
            if ($res.RestartNeeded) { $needsReboot = $true }
            $needsReboot = $true
        }
    }

    # 2. Instalar Docker Desktop si falta
    $dockerExe = Get-DockerDesktopPath
    if (-not $dockerExe) {
        $localExe = Find-LocalInstaller @("Docker*Installer*.exe")
        if ($localExe) {
            Write-Log "Instalando Docker Desktop desde carpeta local: $(Split-Path -Leaf $localExe)..." "Cyan"
            $null = Invoke-ProcessResponsive -FileName $localExe -Arguments "install --quiet --accept-license" -TimeoutSeconds 1800
        } else {
            $winget = Resolve-WingetExe
            if ($winget) {
                Write-Log "Instalando Docker Desktop via WinGet (puede tardar 5-10 min)..." "Cyan"
                $null = Invoke-ProcessResponsive -FileName $winget -Arguments "install --id Docker.DockerDesktop --exact --silent --accept-package-agreements --accept-source-agreements" -TimeoutSeconds 1800
            }
            if (-not (Get-DockerDesktopPath)) {
                $tempFile = Join-Path $env:TEMP "DockerDesktopInstaller.exe"
                Invoke-DownloadResponsive -url $UrlDockerDesktop -destPath $tempFile -label "Docker Desktop"
                Write-Log "Instalando Docker Desktop (puede tardar 5-10 min)..." "Cyan"
                $null = Invoke-ProcessResponsive -FileName $tempFile -Arguments "install --quiet --accept-license" -TimeoutSeconds 1800
            }
        }
        $dockerExe = Get-DockerDesktopPath
        if (-not $dockerExe) {
            throw "No se detecto Docker Desktop tras la instalacion."
        }
        Write-Log "$IconCheck Docker Desktop instalado correctamente." "Green"
    } else {
        Write-Log "$IconCheck Docker Desktop ya esta instalado." "Green"
    }

    # 3. Agregar usuario al grupo docker-users si existe
    $dockerGroup = Get-LocalGroup -Name "docker-users" -ErrorAction SilentlyContinue
    if ($dockerGroup) {
        $currentUser = [System.Security.Principal.WindowsIdentity]::GetCurrent().Name
        try {
            $members = Get-LocalGroupMember -Group "docker-users" -ErrorAction SilentlyContinue | Select-Object -ExpandProperty Name
            if ($members -notcontains $currentUser) {
                Add-LocalGroupMember -Group "docker-users" -Member $currentUser -ErrorAction SilentlyContinue
            }
        } catch {}
    }

    # 4. Si se habilitaron caracteristicas de virtualizacion, programar continuacion post-reinicio (HKLM multi-cuenta)
    if ($needsReboot -and -not $ResumeDocker) {
        $exeInstaller = Join-Path $targetDir "INSTALADOR_COMPLETO_DORADO.exe"
        $batInstaller = Join-Path $targetDir "INSTALADOR_COMPLETO_DORADO.bat"
        $targetCmd = if (Test-Path $exeInstaller) { "`"$exeInstaller`" -ResumeDocker" } else { "`"$batInstaller`" -ResumeDocker" }
        $resumeValue = "cmd.exe /c start `"`" $targetCmd"
        Set-ItemProperty -Path $RunOnceKey -Name $RunOnceName -Value $resumeValue -Type String
        Write-Log "Se requiere 1 reinicio de Windows para activar WSL 2 y Docker Desktop." "Yellow"
        Write-Log "Al encender la PC se terminara automaticamente de cargar la imagen en Docker." "Yellow"
        return [PSCustomObject]@{ NeedsReboot = $true; Preloaded = $false }
    }

    # Limpiar clave RunOnce si ya volvimos del reinicio
    if (Get-ItemProperty -Path $RunOnceKey -Name $RunOnceName -ErrorAction SilentlyContinue) {
        Remove-ItemProperty -Path $RunOnceKey -Name $RunOnceName -ErrorAction SilentlyContinue
    }

    # 5. Actualizar PATH, WSL 2, servicio Docker y arrancar Docker Desktop
    Refresh-ProcessPath
    $dockerCli = Resolve-DockerCliExe

    try {
        $wslStatus = Invoke-ProcessResponsive -FileName "wsl.exe" -Arguments "--status" -TimeoutSeconds 30
        if ($wslStatus.ExitCode -ne 0) {
            Write-Log "Actualizando kernel de WSL 2 (primer uso)..." "Cyan"
            $null = Invoke-ProcessResponsive -FileName "wsl.exe" -Arguments "--update" -TimeoutSeconds 300
        }
        $null = Invoke-ProcessResponsive -FileName "wsl.exe" -Arguments "--set-default-version 2" -TimeoutSeconds 30
    } catch {}

    $dkSvc = Get-Service -Name "com.docker.service" -ErrorAction SilentlyContinue
    if ($dkSvc -and $dkSvc.Status -ne "Running") {
        try { Start-Service -Name "com.docker.service" -ErrorAction SilentlyContinue } catch {}
    }

    $info = Invoke-ProcessResponsive -FileName $dockerCli -Arguments "info" -TimeoutSeconds 20
    if ($info.ExitCode -ne 0) {
        Write-Log "Iniciando Docker Desktop para precargar la imagen del sistema..." "Cyan"
        Start-Process -FilePath $dockerExe | Out-Null
        $ready = $false
        for ($i = 1; $i -le 60; $i++) {
            Start-Sleep -Seconds 3
            Pump-Events
            Set-Progress 82 "Esperando motor de Docker Desktop... ($($i * 3)s)"
            $check = Invoke-ProcessResponsive -FileName $dockerCli -Arguments "info" -TimeoutSeconds 15
            if ($check.ExitCode -eq 0) {
                $ready = $true
                break
            }
        }
        if (-not $ready) {
            throw "Docker Desktop no respondio en 180s. Abra Docker Desktop manualmente (acepte licencia/reinicie) y vuelva a ejecutar INSTALADOR_COMPLETO_DORADO.exe -ResumeDocker."
        }
    }

    # 6. Construir imagen del sistema Web y descargar cloudflared dentro de Docker
    Set-Progress 88 "Construyendo imagen Web dentro de Docker (puede tardar 2-5 min)..."
    Write-Log "Construyendo imagen dorado-minero-web:latest dentro de Docker (docker compose build)..." "Cyan"
    $bld = Invoke-ProcessResponsive -FileName $dockerCli -Arguments "compose build" -WorkingDirectory $targetDir -TimeoutSeconds 1200
    if ($bld.ExitCode -ne 0) {
        throw "Error en docker compose build: $($bld.StdErr)"
    }
    Write-Log "$IconCheck Imagen Web de Planta Minera Dorado S.A. cargada dentro de Docker." "Green"

    Set-Progress 95 "Descargando imagen cloudflared para enlaces publicos HTTPS..."
    Write-Log "Descargando cloudflare/cloudflared:latest ..." "Cyan"
    $pull = Invoke-ProcessResponsive -FileName $dockerCli -Arguments "pull cloudflare/cloudflared:latest" -TimeoutSeconds 600
    if ($pull.ExitCode -ne 0) {
        Write-Log "AVISO: No se pudo descargar cloudflared ahora (se descargara al encender el link): $($pull.StdErr)" "Yellow"
    } else {
        Write-Log "$IconCheck Imagen cloudflared lista dentro de Docker." "Green"
    }

    # Crear los contenedores sin encenderlos para que ya aparezcan visibles en Docker Desktop
    Write-Log "Registrando contenedores dorado-web y dorado-tunnel en Docker Desktop..." "Cyan"
    $crt = Invoke-ProcessResponsive -FileName $dockerCli -Arguments "compose create --no-build" -WorkingDirectory $targetDir -TimeoutSeconds 120
    if ($crt.ExitCode -eq 0) {
        Write-Log "$IconCheck Contenedores creados y listos en Docker Desktop." "Green"
    } else {
        Write-Log "AVISO: No se pudo pre-crear los contenedores (se crearan al encender): $($crt.StdErr)" "Yellow"
    }

    return [PSCustomObject]@{ NeedsReboot = $false; Preloaded = $true }
}

function Run-FullInstallation([string]$targetDir, [bool]$skipSsmsFlag, [bool]$onlyResumeDocker) {
    if ($onlyResumeDocker) {
        $resDocker = Install-And-PreloadDockerStep $targetDir
        Set-Progress 100 "Instalacion completa: sistema, SQL Server, SSMS y Docker listos!"
        Write-Log "======================================================================" "Green"
        Write-Log "  INSTALACION COMPLETADA CON EXITO!" "Green"
        Write-Log "  Ya puedes abrir el sistema desde el Escritorio y usar Acceso Web." "Green"
        Write-Log "======================================================================" "Green"
        return $resDocker
    }

    Install-DotNet8Step
    $sqlInfo = Install-SqlServerStep
    Install-SsmsStep -skip $skipSsmsFlag
    Deploy-SystemAndDatabaseStep -targetDir $targetDir -sqlInfo $sqlInfo
    $resDocker = Install-And-PreloadDockerStep -targetDir $targetDir

    if ($resDocker.NeedsReboot) {
        Set-Progress 90 "Casi listo: reinicie Windows 1 vez para terminar la carga en Docker."
        Write-Log "======================================================================" "Yellow"
        Write-Log "  SISTEMA + SQL SERVER + SSMS + BASE DE DATOS INSTALADOS." "Yellow"
        Write-Log "  Para ver la BD en SSMS: Nombre del servidor = $($sqlInfo.SqlTarget) | Autenticacion de Windows | Marcar 'Confiar en el certificado de servidor'." "Yellow"
        Write-Log "  Falta 1 reinicio para activar WSL 2 y precargar la imagen en Docker." "Yellow"
        Write-Log "======================================================================" "Yellow"
    } else {
        Set-Progress 100 "Instalacion completa: todo quedo listo para trabajar!"
        Write-Log "======================================================================" "Green"
        Write-Log "  TODO INSTALADO Y ENLAZADO AUTOMATICAMENTE!" "Green"
        Write-Log "  Ruta del sistema: $targetDir" "Green"
        Write-Log "  Para ver la BD en SSMS: Nombre del servidor = $($sqlInfo.SqlTarget) | Autenticacion de Windows | Marcar 'Confiar en el certificado de servidor'." "Green"
        Write-Log "  Usuarios por defecto: admin / admin123  |  almacen / almacen123" "Green"
        Write-Log "======================================================================" "Green"
    }
    return $resDocker
}

function Uninstall-SystemStep([string]$targetDir, [bool]$dropDb) {
    $deferredSelfDelete = $false
    Set-Progress 10 "Desinstalando sistema Planta Minera Dorado S.A. ..."
    Write-Log "======================================================================" "Yellow"
    Write-Log "  INICIANDO DESINSTALACION DEL SISTEMA" "Yellow"
    Write-Log "======================================================================" "Yellow"

    # 1. Cerrar ejecutable si esta abierto
    $procs = Get-Process -Name "InventarioMinero.WPF" -ErrorAction SilentlyContinue
    if ($procs) {
        Write-Log "Cerrando ejecutable InventarioMinero.WPF ..." "Cyan"
        $procs | Stop-Process -Force -ErrorAction SilentlyContinue
        Start-Sleep -Seconds 1
    }

    # 2. Limpiar contenedores, redes e imagenes Docker del sistema
    Set-Progress 30 "Eliminando contenedores e imagen web de Docker..."
    $dockerCli = Resolve-DockerCliExe
    $dkInfo = Invoke-ProcessResponsive -FileName $dockerCli -Arguments "info" -TimeoutSeconds 15
    if ($dkInfo.ExitCode -eq 0) {
        foreach ($c in @("dorado-web", "dorado-tunnel", "dorado-sqlserver")) {
            $null = Invoke-ProcessResponsive -FileName $dockerCli -Arguments "rm -f $c" -TimeoutSeconds 30
        }
        foreach ($n in @("dorado-minero_default", "plantamineradorado_default", "inventario_dorado-main_default")) {
            $null = Invoke-ProcessResponsive -FileName $dockerCli -Arguments "network rm $n" -TimeoutSeconds 20
        }
        foreach ($img in @("dorado-minero-web:latest", "plantamineradorado-inventario-web:latest", "inventario_dorado-main-inventario-web:latest")) {
            $null = Invoke-ProcessResponsive -FileName $dockerCli -Arguments "rmi -f $img" -TimeoutSeconds 30
        }
        Write-Log "$IconCheck Contenedores, redes e imagen de Docker eliminados." "Green"
    } else {
        Write-Log "$IconDot Docker Desktop no esta iniciado (se omitio limpieza de contenedores)." "Gray"
    }

    # 3. Eliminar regla de Firewall y clave RunOnce
    Set-Progress 50 "Eliminando regla de firewall y tarea de reanudacion..."
    $ruleName = "DoradoMinero_SQL_Docker_1433"
    if (Get-NetFirewallRule -Name $ruleName -ErrorAction SilentlyContinue) {
        Remove-NetFirewallRule -Name $ruleName -ErrorAction SilentlyContinue
        Write-Log "$IconCheck Regla de Firewall $ruleName eliminada." "Green"
    }
    if (Get-ItemProperty -Path $RunOnceKey -Name $RunOnceName -ErrorAction SilentlyContinue) {
        Remove-ItemProperty -Path $RunOnceKey -Name $RunOnceName -ErrorAction SilentlyContinue
    }

    # 4. Eliminar accesos directos
    Set-Progress 65 "Eliminando accesos directos..."
    $shortcutPaths = @(
        (Join-Path ([Environment]::GetFolderPath("Desktop")) "Planta Minera Dorado S.A..lnk"),
        (Join-Path ([Environment]::GetFolderPath("Programs")) "Planta Minera Dorado S.A..lnk")
    )
    foreach ($lnk in $shortcutPaths) {
        if (Test-Path $lnk) {
            Remove-Item -LiteralPath $lnk -Force -ErrorAction SilentlyContinue
        }
    }
    Write-Log "$IconCheck Accesos directos eliminados." "Green"

    # 5. Eliminar BD y login dorado_web SOLO si el usuario lo confirmo
    if ($dropDb) {
        Set-Progress 78 "Eliminando base de datos $DbName y usuario $DockerSqlUser ..."
        $sqlInfo = Get-LocalSqlInstance
        if ($sqlInfo) {
            Add-Type -AssemblyName "System.Data"
            $adminConnStr = "Server=$($sqlInfo.SqlTarget);Database=master;Integrated Security=True;Encrypt=False;TrustServerCertificate=True;Connect Timeout=10;"
            $conn = New-Object System.Data.SqlClient.SqlConnection($adminConnStr)
            $conn.Open()
            try {
                $sqlDrop = @"
IF DB_ID(N'$DbName') IS NOT NULL
BEGIN
    ALTER DATABASE [$DbName] SET SINGLE_USER WITH ROLLBACK IMMEDIATE;
    DROP DATABASE [$DbName];
END;
IF EXISTS (SELECT 1 FROM sys.server_principals WHERE name = N'$DockerSqlUser')
    DROP LOGIN [$DockerSqlUser];
"@
                $cmd = $conn.CreateCommand()
                $cmd.CommandText = $sqlDrop
                $cmd.CommandTimeout = 60
                [void]$cmd.ExecuteNonQuery()
                Write-Log "$IconCheck Base de datos $DbName y usuario $DockerSqlUser eliminados." "Green"
            } finally {
                $conn.Close()
                $conn.Dispose()
            }
        } else {
            Write-Log "AVISO: No se detecto instancia SQL Server local para eliminar la BD." "Yellow"
        }
    } else {
        Write-Log "$IconDot Base de datos $DbName conservada intacta." "Gray"
    }

    # 6. Eliminacion segura de la carpeta instalada
    Set-Progress 90 "Eliminando archivos instalados del sistema..."
    $normTarget = $targetDir.Trim().TrimEnd('\')
    $sysDirs = @(
        "C:",
        "$env:SystemRoot",
        "$env:ProgramFiles",
        "${env:ProgramFiles(x86)}",
        "$env:USERPROFILE"
    ) | ForEach-Object { $_.TrimEnd('\') }

    if (-not [string]::IsNullOrWhiteSpace($normTarget) -and (Test-Path -LiteralPath $normTarget)) {
        $isSystemDir = ($sysDirs -contains $normTarget) -or ($normTarget.Length -le 4)
        $hasGitRepo = Test-Path -LiteralPath (Join-Path $normTarget ".git")
        $looksLikeSystem = (Test-Path -LiteralPath (Join-Path $normTarget "Ejecutable\InventarioMinero.WPF.exe")) -or
                           (Test-Path -LiteralPath (Join-Path $normTarget "docker-compose.yml"))

        if ($isSystemDir) {
            Write-Log "SEGURIDAD: Se omitio eliminar ruta de sistema protegida: $normTarget" "Yellow"
        } elseif ($hasGitRepo) {
            Write-Log "SEGURIDAD: La carpeta contiene un repositorio Git (.git). No se borraron los archivos fuente: $normTarget" "Yellow"
        } elseif (-not $looksLikeSystem) {
            Write-Log "SEGURIDAD: La carpeta no parece ser una instalacion del sistema. Se omitio su borrado: $normTarget" "Yellow"
        } else {
            $normSrc = $SourceRoot.TrimEnd('\')
            if ($normSrc.Equals($normTarget, [StringComparison]::OrdinalIgnoreCase)) {
                $deferredSelfDelete = $true
                Write-Log "$IconCheck La carpeta $normTarget se eliminara automaticamente al cerrar este instalador." "Green"
            } else {
                Remove-Item -LiteralPath $normTarget -Recurse -Force
                Write-Log "$IconCheck Carpeta eliminada: $normTarget" "Green"
            }
        }
    } else {
        Write-Log "$IconDot No se encontro carpeta instalada en: $normTarget" "Gray"
    }

    Set-Progress 100 "Desinstalacion completada."
    Write-Log "======================================================================" "Green"
    Write-Log "  DESINSTALACION FINALIZADA." "Green"
    Write-Log "  SQL Server, SSMS, .NET 8 y Docker Desktop NO fueron desinstalados." "Green"
    Write-Log "======================================================================" "Green"

    return [PSCustomObject]@{ DeferredSelfDelete = $deferredSelfDelete; TargetDir = $normTarget }
}

# ── MODO SIN INTERFAZ (-Unattended) ─────────────────────────────────────────
if ($Unattended) {
    try {
        if ($Uninstall) {
            $unRes = Uninstall-SystemStep -targetDir $InstallDir -dropDb $DropDatabase.IsPresent
            if ($unRes.DeferredSelfDelete) {
                Start-Process -FilePath "cmd.exe" -ArgumentList "/c ping 127.0.0.1 -n 3 >nul & rmdir /s /q `"$($unRes.TargetDir)`"" -WindowStyle Hidden
            }
            exit 0
        }
        $res = Run-FullInstallation -targetDir $InstallDir -skipSsmsFlag $SkipSSMS.IsPresent -onlyResumeDocker $ResumeDocker.IsPresent
        exit 0
    } catch {
        Write-Host "[ERROR] $($_.Exception.Message)" -ForegroundColor Red
        exit 1
    }
}

# ── INTERFAZ GRAFICA CORPORATIVA DARK-GOLD (WINDOWS FORMS) ──────────────────
$bgMain = [System.Drawing.Color]::FromArgb(18, 22, 30)
$bgCard = [System.Drawing.Color]::FromArgb(26, 33, 43)
$bgInput = [System.Drawing.Color]::FromArgb(22, 28, 36)
$gold = [System.Drawing.Color]::FromArgb(245, 185, 66)
$textPrimary = [System.Drawing.Color]::FromArgb(240, 246, 252)
$textSec = [System.Drawing.Color]::FromArgb(155, 163, 175)
$btnDark = [System.Drawing.Color]::FromArgb(42, 52, 66)

$form = New-Object System.Windows.Forms.Form
$form.Text = "Instalador Maestro - Cia. Minera Plata Dorada S.A."
$form.Size = New-Object System.Drawing.Size(780, 670)
$form.StartPosition = "CenterScreen"
$form.FormBorderStyle = "FixedDialog"
$form.MaximizeBox = $false
$form.BackColor = $bgMain
$form.ForeColor = $textPrimary

# Icono corporativo de la ventana y barra de tareas
$icoAssetPath = Join-Path $ScriptDir "assets\instalador_dorado.ico"
if (Test-Path $icoAssetPath) {
    try {
        $form.Icon = New-Object System.Drawing.Icon($icoAssetPath)
    } catch {}
}

# Banner corporativo superior con borde dorado fino
$bannerBorder = New-Object System.Windows.Forms.Panel
$bannerBorder.BackColor = $gold
$bannerBorder.Location = New-Object System.Drawing.Point(24, 16)
$bannerBorder.Size = New-Object System.Drawing.Size(716, 98)
$form.Controls.Add($bannerBorder)

$bannerInner = New-Object System.Windows.Forms.Panel
$bannerInner.BackColor = [System.Drawing.Color]::White
$bannerInner.Location = New-Object System.Drawing.Point(1, 1)
$bannerInner.Size = New-Object System.Drawing.Size(714, 96)
$bannerBorder.Controls.Add($bannerInner)

$bannerAssetPath = Join-Path $ScriptDir "assets\logo_banner.png"
if (Test-Path $bannerAssetPath) {
    $picBanner = New-Object System.Windows.Forms.PictureBox
    $picBanner.Location = New-Object System.Drawing.Point(12, 6)
    $picBanner.Size = New-Object System.Drawing.Size(690, 84)
    $picBanner.SizeMode = [System.Windows.Forms.PictureBoxSizeMode]::Zoom
    $picBanner.BackColor = [System.Drawing.Color]::White
    $bannerBytes = [System.IO.File]::ReadAllBytes($bannerAssetPath)
    $bannerMs = New-Object System.IO.MemoryStream(,$bannerBytes)
    $picBanner.Image = [System.Drawing.Image]::FromStream($bannerMs)
    $bannerInner.Controls.Add($picBanner)
} else {
    $lblFallback = New-Object System.Windows.Forms.Label
    $lblFallback.Text = "CIA. MINERA PLATA DORADA S.A."
    $lblFallback.Font = New-Object System.Drawing.Font("Segoe UI", 18, [System.Drawing.FontStyle]::Bold)
    $lblFallback.ForeColor = [System.Drawing.Color]::FromArgb(184, 130, 32)
    $lblFallback.Dock = "Fill"
    $lblFallback.TextAlign = "MiddleCenter"
    $bannerInner.Controls.Add($lblFallback)
}

$lblTitle = New-Object System.Windows.Forms.Label
$lblTitle.Text = "Instalador Maestro Automatizado (Sistema + SQL Server + SSMS + Docker)"
$lblTitle.Font = New-Object System.Drawing.Font("Segoe UI", 12.5, [System.Drawing.FontStyle]::Bold)
$lblTitle.ForeColor = $textPrimary
$lblTitle.Location = New-Object System.Drawing.Point(24, 124)
$lblTitle.AutoSize = $true
$form.Controls.Add($lblTitle)

# Tarjeta de opciones
$panelOpts = New-Object System.Windows.Forms.Panel
$panelOpts.BackColor = $bgCard
$panelOpts.Location = New-Object System.Drawing.Point(24, 156)
$panelOpts.Size = New-Object System.Drawing.Size(716, 132)
$form.Controls.Add($panelOpts)

$lblDir = New-Object System.Windows.Forms.Label
$lblDir.Text = "CARPETA DE INSTALACION DEL SISTEMA"
$lblDir.Font = New-Object System.Drawing.Font("Segoe UI", 8.5, [System.Drawing.FontStyle]::Bold)
$lblDir.ForeColor = $textSec
$lblDir.Location = New-Object System.Drawing.Point(16, 12)
$lblDir.AutoSize = $true
$panelOpts.Controls.Add($lblDir)

$txtDir = New-Object System.Windows.Forms.TextBox
$txtDir.Text = $InstallDir
$txtDir.Location = New-Object System.Drawing.Point(16, 32)
$txtDir.Size = New-Object System.Drawing.Size(580, 26)
$txtDir.BackColor = $bgInput
$txtDir.ForeColor = $textPrimary
$txtDir.BorderStyle = "FixedSingle"
$txtDir.Font = New-Object System.Drawing.Font("Segoe UI", 10)
$panelOpts.Controls.Add($txtDir)

$btnBrowse = New-Object System.Windows.Forms.Button
$btnBrowse.Text = "Examinar..."
$btnBrowse.Location = New-Object System.Drawing.Point(604, 30)
$btnBrowse.Size = New-Object System.Drawing.Size(96, 28)
$btnBrowse.BackColor = $btnDark
$btnBrowse.ForeColor = $textPrimary
$btnBrowse.FlatStyle = "Flat"
$btnBrowse.FlatAppearance.BorderColor = $gold
$btnBrowse.Add_Click({
    $fbd = New-Object System.Windows.Forms.FolderBrowserDialog
    $fbd.SelectedPath = $txtDir.Text
    if ($fbd.ShowDialog() -eq "OK") { $txtDir.Text = $fbd.SelectedPath }
})
$panelOpts.Controls.Add($btnBrowse)

$chkSsms = New-Object System.Windows.Forms.CheckBox
$chkSsms.Text = "Instalar SQL Server Management Studio (SSMS - Visor visual de la base de datos)"
$chkSsms.Checked = (-not $SkipSSMS.IsPresent)
$chkSsms.Location = New-Object System.Drawing.Point(16, 68)
$chkSsms.Size = New-Object System.Drawing.Size(660, 24)
$chkSsms.ForeColor = $textPrimary
$chkSsms.Font = New-Object System.Drawing.Font("Segoe UI", 9.5)
$panelOpts.Controls.Add($chkSsms)

# Resumen de deteccion inicial
$dn8Ok = Test-DotNet8Desktop
$sqlDet = Get-LocalSqlInstance
$ssmsDet = Get-SsmsPath
$dkDet = Get-DockerDesktopPath
$lblSummary = New-Object System.Windows.Forms.Label
$lblSummary.Text = ("Detectado:  .NET 8 [{0}]  $IconDot  SQL Server [{1}]  $IconDot  SSMS [{2}]  $IconDot  Docker [{3}]" -f `
    $(if ($dn8Ok) { "OK" } else { "Se instalara" }),
    $(if ($sqlDet) { $sqlDet.Name } else { "Se instalara" }),
    $(if ($ssmsDet) { "OK" } else { "Se instalara" }),
    $(if ($dkDet) { "OK" } else { "Se instalara" }))
$lblSummary.Location = New-Object System.Drawing.Point(16, 98)
$lblSummary.Size = New-Object System.Drawing.Size(684, 22)
$lblSummary.ForeColor = $gold
$lblSummary.Font = New-Object System.Drawing.Font("Segoe UI", 9)
$panelOpts.Controls.Add($lblSummary)

# Estado y barra de progreso
$lblStatus = New-Object System.Windows.Forms.Label
$lblStatus.Text = if ($ResumeDocker) { "Reanudando configuracion y precarga de Docker tras el reinicio..." } else { "Listo para instalar y configurar todo automaticamente." }
$lblStatus.Location = New-Object System.Drawing.Point(24, 300)
$lblStatus.Size = New-Object System.Drawing.Size(716, 22)
$lblStatus.ForeColor = $textPrimary
$lblStatus.Font = New-Object System.Drawing.Font("Segoe UI", 9.5, [System.Drawing.FontStyle]::Bold)
$form.Controls.Add($lblStatus)
$script:StatusLabel = $lblStatus

$progress = New-Object System.Windows.Forms.ProgressBar
$progress.Location = New-Object System.Drawing.Point(24, 326)
$progress.Size = New-Object System.Drawing.Size(716, 20)
$progress.Style = "Continuous"
$form.Controls.Add($progress)
$script:ProgressBar = $progress

# Consola de registro
$txtLog = New-Object System.Windows.Forms.TextBox
$txtLog.Multiline = $true
$txtLog.ReadOnly = $true
$txtLog.ScrollBars = "Vertical"
$txtLog.Location = New-Object System.Drawing.Point(24, 356)
$txtLog.Size = New-Object System.Drawing.Size(716, 204)
$txtLog.BackColor = [System.Drawing.Color]::FromArgb(13, 17, 23)
$txtLog.ForeColor = [System.Drawing.Color]::FromArgb(210, 220, 230)
$txtLog.Font = New-Object System.Drawing.Font("Consolas", 9)
$txtLog.BorderStyle = "FixedSingle"
$form.Controls.Add($txtLog)
$script:LogBox = $txtLog

# Botones inferiores (fila de 4 botones alineados X=24..740)
$btnInstall = New-Object System.Windows.Forms.Button
$btnInstall.Text = "$IconPlay INSTALAR Y CONFIGURAR TODO"
$btnInstall.Location = New-Object System.Drawing.Point(24, 574)
$btnInstall.Size = New-Object System.Drawing.Size(260, 40)
$btnInstall.BackColor = $gold
$btnInstall.ForeColor = [System.Drawing.Color]::FromArgb(26, 19, 5)
$btnInstall.FlatStyle = "Flat"
$btnInstall.Font = New-Object System.Drawing.Font("Segoe UI", 9.5, [System.Drawing.FontStyle]::Bold)
$form.Controls.Add($btnInstall)

$btnUninstall = New-Object System.Windows.Forms.Button
$btnUninstall.Text = "Desinstalar Sistema"
$btnUninstall.Location = New-Object System.Drawing.Point(294, 574)
$btnUninstall.Size = New-Object System.Drawing.Size(165, 40)
$btnUninstall.BackColor = [System.Drawing.Color]::FromArgb(192, 57, 43)
$btnUninstall.ForeColor = [System.Drawing.Color]::White
$btnUninstall.FlatStyle = "Flat"
$btnUninstall.FlatAppearance.BorderSize = 0
$btnUninstall.Font = New-Object System.Drawing.Font("Segoe UI", 9.5, [System.Drawing.FontStyle]::Bold)
$form.Controls.Add($btnUninstall)

$btnOpenApp = New-Object System.Windows.Forms.Button
$btnOpenApp.Text = "Abrir Sistema"
$btnOpenApp.Location = New-Object System.Drawing.Point(469, 574)
$btnOpenApp.Size = New-Object System.Drawing.Size(145, 40)
$btnOpenApp.BackColor = $btnDark
$btnOpenApp.ForeColor = $textPrimary
$btnOpenApp.FlatStyle = "Flat"
$btnOpenApp.Enabled = (Test-Path (Join-Path $InstallDir "Ejecutable\InventarioMinero.WPF.exe"))
$btnOpenApp.Font = New-Object System.Drawing.Font("Segoe UI", 9.5, [System.Drawing.FontStyle]::Bold)
$btnOpenApp.Add_Click({
    $exe = Join-Path $txtDir.Text "Ejecutable\InventarioMinero.WPF.exe"
    if (Test-Path $exe) {
        Start-Process -FilePath $exe -WorkingDirectory (Split-Path -Parent $exe)
    }
})
$form.Controls.Add($btnOpenApp)

$btnClose = New-Object System.Windows.Forms.Button
$btnClose.Text = "Cerrar"
$btnClose.Location = New-Object System.Drawing.Point(624, 574)
$btnClose.Size = New-Object System.Drawing.Size(116, 40)
$btnClose.BackColor = $btnDark
$btnClose.ForeColor = $textPrimary
$btnClose.FlatStyle = "Flat"
$btnClose.Add_Click({ $form.Close() })
$form.Controls.Add($btnClose)

$runAction = {
    $btnInstall.Enabled = $false
    $btnUninstall.Enabled = $false
    $btnBrowse.Enabled = $false
    $txtDir.Enabled = $false
    $chkSsms.Enabled = $false
    $btnClose.Enabled = $false
    try {
        $result = Run-FullInstallation -targetDir $txtDir.Text.Trim() -skipSsmsFlag (-not $chkSsms.Checked) -onlyResumeDocker $ResumeDocker.IsPresent
        $btnOpenApp.Enabled = (Test-Path (Join-Path $txtDir.Text.Trim() "Ejecutable\InventarioMinero.WPF.exe"))

        if ($result.NeedsReboot) {
            $ans = [System.Windows.Forms.MessageBox]::Show(
                "El sistema, SQL Server, SSMS y la base de datos ya quedaron instalados.`n`nWindows necesita REINICIAR una sola vez para activar WSL 2 y terminar de cargar la imagen en Docker.`n(Al iniciar sesion continuara automaticamente).`n`nDeseas reiniciar ahora?",
                "Reinicio necesario - Planta Minera Dorado S.A.",
                [System.Windows.Forms.MessageBoxButtons]::YesNo,
                [System.Windows.Forms.MessageBoxIcon]::Information
            )
            if ($ans -eq [System.Windows.Forms.DialogResult]::Yes) {
                Restart-Computer -Force
            }
        } else {
            [System.Windows.Forms.MessageBox]::Show(
                "Instalacion completada con exito.`n`nTodo quedo instalado y enlazado automaticamente (SQL Server + SSMS + BD 17 tablas + Docker + acceso directo en Escritorio).`n`nCredenciales iniciales: admin / admin123",
                "Planta Minera Dorado S.A.",
                [System.Windows.Forms.MessageBoxButtons]::OK,
                [System.Windows.Forms.MessageBoxIcon]::Information
            )
        }
    } catch {
        Set-Progress 0 "Error durante la instalacion."
        Write-Log "ERROR: $($_.Exception.Message)" "Red"
        [System.Windows.Forms.MessageBox]::Show(
            "Ocurrio un error durante la instalacion:`n`n$($_.Exception.Message)",
            "Error - Instalador Maestro",
            [System.Windows.Forms.MessageBoxButtons]::OK,
            [System.Windows.Forms.MessageBoxIcon]::Error
        )
        $btnInstall.Enabled = $true
        $btnBrowse.Enabled = $true
        $txtDir.Enabled = $true
        $chkSsms.Enabled = $true
    } finally {
        $btnUninstall.Enabled = $true
        $btnClose.Enabled = $true
    }
}

$uninstallAction = {
    $target = $txtDir.Text.Trim()
    $confirm1 = [System.Windows.Forms.MessageBox]::Show(
        "Se desinstalara Planta Minera Dorado S.A. de:`n$target`n`nSe eliminaran:`n- Archivos instalados del sistema`n- Accesos directos del Escritorio y Menu Inicio`n- Contenedores e imagen web en Docker`n- Regla de Firewall (DoradoMinero_SQL_Docker_1433)`n`nNota: NO se desinstalan SQL Server, SSMS, .NET 8 ni Docker Desktop.`n`nDeseas continuar?",
        "Confirmar Desinstalacion",
        [System.Windows.Forms.MessageBoxButtons]::YesNo,
        [System.Windows.Forms.MessageBoxIcon]::Warning
    )
    if ($confirm1 -ne [System.Windows.Forms.DialogResult]::Yes) { return }

    $confirm2 = [System.Windows.Forms.MessageBox]::Show(
        "Deseas eliminar TAMBIEN la base de datos '$DbName' y el usuario '$DockerSqlUser' de SQL Server?`n`n- SI: Se borran TODOS los registros permanentemente.`n- NO (Recomendado): Se conservan tus datos y tablas.`n- CANCELAR: No desinstalar nada.",
        "Conservar o Eliminar Base de Datos",
        [System.Windows.Forms.MessageBoxButtons]::YesNoCancel,
        [System.Windows.Forms.MessageBoxIcon]::Question,
        [System.Windows.Forms.MessageBoxDefaultButton]::Button2
    )
    if ($confirm2 -eq [System.Windows.Forms.DialogResult]::Cancel) { return }
    $dropDb = ($confirm2 -eq [System.Windows.Forms.DialogResult]::Yes)

    $btnInstall.Enabled = $false
    $btnUninstall.Enabled = $false
    $btnOpenApp.Enabled = $false
    $btnBrowse.Enabled = $false
    $txtDir.Enabled = $false
    $chkSsms.Enabled = $false
    $btnClose.Enabled = $false

    try {
        $unRes = Uninstall-SystemStep -targetDir $target -dropDb $dropDb
        $msgFin = if ($dropDb) {
            "Desinstalacion completada (incluyendo la eliminacion de la base de datos $DbName)."
        } else {
            "Desinstalacion completada. Tu base de datos $DbName fue conservada intacta."
        }
        [System.Windows.Forms.MessageBox]::Show(
            $msgFin,
            "Planta Minera Dorado S.A.",
            [System.Windows.Forms.MessageBoxButtons]::OK,
            [System.Windows.Forms.MessageBoxIcon]::Information
        )
        if ($unRes.DeferredSelfDelete) {
            Start-Process -FilePath "cmd.exe" -ArgumentList "/c ping 127.0.0.1 -n 3 >nul & rmdir /s /q `"$($unRes.TargetDir)`"" -WindowStyle Hidden
            $form.Close()
            return
        }
    } catch {
        Set-Progress 0 "Error durante la desinstalacion."
        Write-Log "ERROR: $($_.Exception.Message)" "Red"
        [System.Windows.Forms.MessageBox]::Show(
            "Ocurrio un error durante la desinstalacion:`n`n$($_.Exception.Message)",
            "Error - Desinstalador",
            [System.Windows.Forms.MessageBoxButtons]::OK,
            [System.Windows.Forms.MessageBoxIcon]::Error
        )
    } finally {
        $btnInstall.Enabled = $true
        $btnUninstall.Enabled = $true
        $btnBrowse.Enabled = $true
        $txtDir.Enabled = $true
        $chkSsms.Enabled = $true
        $btnClose.Enabled = $true
        $btnOpenApp.Enabled = (Test-Path (Join-Path $txtDir.Text.Trim() "Ejecutable\InventarioMinero.WPF.exe"))
    }
}

$btnInstall.Add_Click($runAction)
$btnUninstall.Add_Click($uninstallAction)

if ($ResumeDocker) {
    $form.Add_Shown({ & $runAction })
} elseif ($Uninstall) {
    $form.Add_Shown({ & $uninstallAction })
} else {
    Write-Log "Bienvenido al Instalador Maestro de Planta Minera Dorado S.A."
    Write-Log "Origen del sistema: $SourceRoot"
    Write-Log "Pulse '$IconPlay INSTALAR Y CONFIGURAR TODO' para instalar, o 'Desinstalar Sistema' para quitarlo."
}

[void]$form.ShowDialog()
