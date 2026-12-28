param(
    [switch]$NoPause
)

$ErrorActionPreference = "Stop"

# Auto-elevación como Administrador si no lo es
$principal = New-Object Security.Principal.WindowsPrincipal([Security.Principal.WindowsIdentity]::GetCurrent())
if (-not $principal.IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)) {
    Write-Host "Solicitando permisos de Administrador para configurar SQL Server..." -ForegroundColor Yellow
    $argList = "-NoProfile -ExecutionPolicy Bypass -File `"$PSCommandPath`""
    if ($NoPause) { $argList += " -NoPause" }
    $proc = Start-Process powershell.exe -Verb RunAs -ArgumentList $argList -Wait -PassThru
    exit $proc.ExitCode
}

$exitCode = 0
try {
    Write-Host "======================================================================" -ForegroundColor Yellow
    Write-Host "  PLANTA MINERA DORADO S.A. - CONFIGURACION UNICA SQL SERVER + DOCKER" -ForegroundColor Yellow
    Write-Host "======================================================================" -ForegroundColor Yellow
    Write-Host ""

    # 1. Detectar instancia local de SQL Server
    $instancesKey = "HKLM:\SOFTWARE\Microsoft\Microsoft SQL Server\Instance Names\SQL"
    if (-not (Test-Path $instancesKey)) {
        throw "No se detectó ninguna instancia de SQL Server instalada en esta PC."
    }

    $props = Get-ItemProperty -Path $instancesKey
    $names = $props.PSObject.Properties |
        Where-Object { $_.Name -notmatch '^PS(Path|ParentPath|ChildName|Drive|Provider)$' }

    if (-not $names -or $names.Count -eq 0) {
        throw "No se encontraron instancias registradas de SQL Server."
    }

    $selected = $names | Where-Object { $_.Name -eq "MSSQLSERVER" } | Select-Object -First 1
    if (-not $selected) {
        $selected = $names | Where-Object { $_.Name -eq "SQLEXPRESS" } | Select-Object -First 1
    }
    if (-not $selected) {
        $selected = $names | Select-Object -First 1
    }

    $instName = $selected.Name
    $instId = [string]$selected.Value

    if ($instName -eq "MSSQLSERVER") {
        $serviceName = "MSSQLSERVER"
        $sqlTarget = "."
    } else {
        $serviceName = "MSSQL`$$instName"
        $sqlTarget = ".\$instName"
    }

    Write-Host "[1/5] Instancia detectada: $instName (Servicio: $serviceName, ID: $instId)" -ForegroundColor Cyan

    # 2. Habilitar Autenticación Mixta (LoginMode = 2) y TCP/IP en puerto 1433
    $sqlBaseKey = "HKLM:\SOFTWARE\Microsoft\Microsoft SQL Server\$instId\MSSQLServer"
    $tcpKey = "$sqlBaseKey\SuperSocketNetLib\Tcp"
    $ipAllKey = "$tcpKey\IPAll"

    if (-not (Test-Path $sqlBaseKey)) {
        throw "No se encontró la clave de registro de SQL Server: $sqlBaseKey"
    }

    Set-ItemProperty -Path $sqlBaseKey -Name "LoginMode" -Value 2 -Type DWord
    if (Test-Path $tcpKey) {
        Set-ItemProperty -Path $tcpKey -Name "Enabled" -Value 1 -Type DWord
        Set-ItemProperty -Path $tcpKey -Name "ListenOnAllIPs" -Value 1 -Type DWord
    }
    if (Test-Path $ipAllKey) {
        Set-ItemProperty -Path $ipAllKey -Name "TcpPort" -Value "1433" -Type String
        Set-ItemProperty -Path $ipAllKey -Name "TcpDynamicPorts" -Value "" -Type String
    }
    Write-Host "[2/5] Autenticación Mixta (Windows + SQL) y TCP/IP puerto 1433 (ListenOnAllIPs=1) habilitados." -ForegroundColor Green

    # 3. Crear regla de Firewall entrante si no existe
    $ruleName = "DoradoMinero_SQL_Docker_1433"
    $existingRule = Get-NetFirewallRule -Name $ruleName -ErrorAction SilentlyContinue
    if (-not $existingRule) {
        New-NetFirewallRule -Name $ruleName `
            -DisplayName "Dorado Minero - SQL Server para Docker (TCP 1433)" `
            -Direction Inbound `
            -Protocol TCP `
            -LocalPort 1433 `
            -Action Allow `
            -Profile Any | Out-Null
        Write-Host "[3/5] Regla de Firewall creada para TCP 1433." -ForegroundColor Green
    } else {
        Enable-NetFirewallRule -Name $ruleName | Out-Null
        Write-Host "[3/5] Regla de Firewall existente verificada y activa." -ForegroundColor Green
    }

    # 4. Asegurar inicio automático y reiniciar servicio SQL Server para aplicar cambios
    Write-Host "[4/5] Reiniciando servicio $serviceName..." -ForegroundColor Cyan
    $svcCfg = Get-Service -Name $serviceName
    if ($svcCfg.StartType -ne "Automatic") {
        Set-Service -Name $serviceName -StartupType Automatic
    }
    Restart-Service -Name $serviceName -Force
    $svc = Get-Service -Name $serviceName
    $svc.WaitForStatus("Running", [TimeSpan]::FromSeconds(45))

    if ($instName -ne "MSSQLSERVER") {
        $browserSvc = Get-Service -Name "SQLBrowser" -ErrorAction SilentlyContinue
        if ($browserSvc -and $browserSvc.StartType -ne "Disabled" -and $browserSvc.Status -ne "Running") {
            Start-Service -Name "SQLBrowser" -ErrorAction SilentlyContinue
        }
    }
    Write-Host "      Servicio $serviceName activo." -ForegroundColor Green

    # 5. Crear/actualizar login dorado_web con System.Data.SqlClient (sin depender de sqlcmd)
    Write-Host "[5/5] Configurando usuario SQL [dorado_web] y verificando conexión TCP..." -ForegroundColor Cyan
    Add-Type -AssemblyName "System.Data"

    # Detectar usuario interactivo de Windows para permitir acceso sin elevar UAC
    $interactiveUser = $null
    try {
        $explorer = Get-CimInstance Win32_Process -Filter "Name='explorer.exe'" -ErrorAction SilentlyContinue | Select-Object -First 1
        if ($explorer) {
            $owner = Invoke-CimMethod -InputObject $explorer -MethodName GetOwner -ErrorAction SilentlyContinue
            if ($owner -and $owner.Domain -and $owner.User) {
                $interactiveUser = "$($owner.Domain)\$($owner.User)"
            }
        }
        if (-not $interactiveUser) {
            $csUser = (Get-CimInstance Win32_ComputerSystem -ErrorAction SilentlyContinue).UserName
            if ($csUser) { $interactiveUser = $csUser }
        }
    } catch {}

    $interactiveLoginSql = ""
    if ($interactiveUser) {
        $escapedUser = $interactiveUser.Replace("]", "]]")
        $userLiteral = $interactiveUser.Replace("'", "''")
        $interactiveLoginSql = @"
IF NOT EXISTS (SELECT 1 FROM sys.server_principals WHERE name = N'$userLiteral')
BEGIN
    CREATE LOGIN [$escapedUser] FROM WINDOWS WITH DEFAULT_DATABASE = [master];
END;
IF NOT EXISTS (
    SELECT 1 FROM sys.server_role_members rm
    INNER JOIN sys.server_principals r ON rm.role_principal_id = r.principal_id
    INNER JOIN sys.server_principals m ON rm.member_principal_id = m.principal_id
    WHERE r.name = N'sysadmin' AND m.name = N'$userLiteral'
)
BEGIN
    ALTER SERVER ROLE [sysadmin] ADD MEMBER [$escapedUser];
END;
"@
        Write-Host "      Asegurando acceso Windows Auth para: $interactiveUser" -ForegroundColor Gray
    }

    $adminConnStr = "Server=$sqlTarget;Database=master;Integrated Security=True;TrustServerCertificate=True;Connect Timeout=10;"
    $sqlSetup = @"
$interactiveLoginSql
IF NOT EXISTS (SELECT 1 FROM sys.server_principals WHERE name = N'dorado_web')
BEGIN
    CREATE LOGIN [dorado_web] WITH PASSWORD = N'DoradoWeb2026!Sql', DEFAULT_DATABASE = [master], CHECK_EXPIRATION = OFF, CHECK_POLICY = OFF;
END
ELSE
BEGIN
    ALTER LOGIN [dorado_web] WITH PASSWORD = N'DoradoWeb2026!Sql', CHECK_EXPIRATION = OFF, CHECK_POLICY = OFF;
    ALTER LOGIN [dorado_web] ENABLE;
END;

IF NOT EXISTS (
    SELECT 1 FROM sys.server_role_members rm
    INNER JOIN sys.server_principals r ON rm.role_principal_id = r.principal_id
    INNER JOIN sys.server_principals m ON rm.member_principal_id = m.principal_id
    WHERE r.name = N'dbcreator' AND m.name = N'dorado_web'
)
BEGIN
    ALTER SERVER ROLE [dbcreator] ADD MEMBER [dorado_web];
END;

IF DB_ID(N'InventarioMineroDoradoSA') IS NOT NULL
BEGIN
    USE [InventarioMineroDoradoSA];
    IF NOT EXISTS (SELECT 1 FROM sys.database_principals WHERE name = N'dorado_web')
        CREATE USER [dorado_web] FOR LOGIN [dorado_web];
    ELSE
        ALTER USER [dorado_web] WITH LOGIN = [dorado_web];

    IF NOT EXISTS (
        SELECT 1 FROM sys.database_role_members drm
        INNER JOIN sys.database_principals dr ON drm.role_principal_id = dr.principal_id
        INNER JOIN sys.database_principals dm ON drm.member_principal_id = dm.principal_id
        WHERE dr.name = N'db_owner' AND dm.name = N'dorado_web'
    )
        ALTER ROLE [db_owner] ADD MEMBER [dorado_web];
END;
"@

    $configured = $false
    $lastErr = $null
    for ($i = 1; $i -le 15; $i++) {
        try {
            $conn = New-Object System.Data.SqlClient.SqlConnection($adminConnStr)
            $conn.Open()
            try {
                $cmd = $conn.CreateCommand()
                $cmd.CommandText = $sqlSetup
                $cmd.CommandTimeout = 30
                [void]$cmd.ExecuteNonQuery()
                $configured = $true
                break
            } finally {
                $conn.Close()
                $conn.Dispose()
            }
        } catch {
            $lastErr = $_
            Start-Sleep -Seconds 1
        }
    }

    if (-not $configured) {
        throw "No se pudo crear el login [dorado_web] tras reiniciar SQL Server: $($lastErr.Exception.Message)"
    }

    # Verificación TCP real contra 127.0.0.1,1433
    $tcpConnStr = "Server=tcp:127.0.0.1,1433;Database=master;User Id=dorado_web;Password=DoradoWeb2026!Sql;TrustServerCertificate=True;Connect Timeout=8;"
    $verified = $false
    $verifyErr = $null
    for ($j = 1; $j -le 8; $j++) {
        try {
            $tconn = New-Object System.Data.SqlClient.SqlConnection($tcpConnStr)
            $tconn.Open()
            try {
                $tcmd = $tconn.CreateCommand()
                $tcmd.CommandText = "SELECT 1"
                $res = $tcmd.ExecuteScalar()
                if ($res -eq 1) {
                    $verified = $true
                    break
                }
            } finally {
                $tconn.Close()
                $tconn.Dispose()
            }
        } catch {
            $verifyErr = $_
            Start-Sleep -Seconds 1
        }
    }

    if (-not $verified) {
        throw "La verificación TCP 127.0.0.1:1433 falló: $($verifyErr.Exception.Message)"
    }

    Write-Host ""
    Write-Host "======================================================================" -ForegroundColor Green
    Write-Host "  LISTO! SQL Server quedó configurado para trabajar con Docker Web." -ForegroundColor Green
    Write-Host "  - Conexión verificada: tcp:127.0.0.1,1433 (usuario: dorado_web)" -ForegroundColor Gray
    Write-Host "  - El ejecutable WPF sigue funcionando normalmente en local." -ForegroundColor Gray
    Write-Host "======================================================================" -ForegroundColor Green
    $exitCode = 0
}
catch {
    Write-Host ""
    Write-Host "[ERROR] $($_.Exception.Message)" -ForegroundColor Red
    $exitCode = 1
}

if (-not $NoPause) {
    Write-Host ""
    pause
}
exit $exitCode
