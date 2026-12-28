using Microsoft.Data.SqlClient;
using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Text;
using System.Text.RegularExpressions;

namespace InventarioMinero.WPF.Helpers;

public sealed class DockerWebService
{
    public const string DockerWebUser = "dorado_web";
    public const string DockerWebPass = "DoradoWeb2026!Sql";
    public const string LocalWebUrl = "http://localhost:8080";
    public const string LocalHealthUrl = "http://localhost:8080/health";

    private static readonly Regex CloudflareUrlRegex =
        new(@"https://[a-zA-Z0-9-]+\.trycloudflare\.com", RegexOptions.Compiled);

    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(4) };

    public static string? EncontrarRaizProyecto()
    {
        var dir = new DirectoryInfo(AppDomain.CurrentDomain.BaseDirectory);
        for (int i = 0; i < 7 && dir != null; i++)
        {
            if (File.Exists(Path.Combine(dir.FullName, "docker-compose.yml")))
                return dir.FullName;
            dir = dir.Parent;
        }
        return null;
    }

    public static async Task<bool> ProbarSqlTcpDockerAsync()
    {
        if (await IntentarLoginTcpAsync())
            return true;

        // Si SQL Server ya está en Modo Mixto (0), intentar crear/reparar [dorado_web] con Windows Auth
        try
        {
            if (!string.IsNullOrWhiteSpace(App.ConnectionStringActiva))
            {
                await using var adminConn = new SqlConnection(App.ConnectionStringActiva);
                await adminConn.OpenAsync();

                await using var checkCmd = new SqlCommand(
                    "SELECT CAST(SERVERPROPERTY('IsIntegratedSecurityOnly') AS INT);", adminConn);
                var integratedOnly = Convert.ToInt32(await checkCmd.ExecuteScalarAsync());

                if (integratedOnly == 0)
                {
                    var sqlFix = @"
IF NOT EXISTS (SELECT 1 FROM sys.server_principals WHERE name = N'dorado_web')
    CREATE LOGIN [dorado_web] WITH PASSWORD = N'DoradoWeb2026!Sql', DEFAULT_DATABASE = [master], CHECK_EXPIRATION = OFF, CHECK_POLICY = OFF;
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
    ALTER SERVER ROLE [dbcreator] ADD MEMBER [dorado_web];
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
END;";
                    await using var fixCmd = new SqlCommand(sqlFix, adminConn);
                    await fixCmd.ExecuteNonQueryAsync();
                    return await IntentarLoginTcpAsync();
                }
            }
        }
        catch
        {
            // Se delegará al script elevado con UAC
        }

        return false;
    }

    private static async Task<bool> IntentarLoginTcpAsync()
    {
        try
        {
            var tcpConnStr = $"Server=tcp:127.0.0.1,1433;Database=InventarioMineroDoradoSA;User Id={DockerWebUser};Password={DockerWebPass};Encrypt=False;TrustServerCertificate=True;Connect Timeout=3;";
            await using var conn = new SqlConnection(tcpConnStr);
            await conn.OpenAsync();
            await using var cmd = new SqlCommand("SELECT 1;", conn);
            await cmd.ExecuteScalarAsync();
            return true;
        }
        catch
        {
            return false;
        }
    }

    public static async Task<(bool Ok, string Mensaje)> ConfigurarSqlConUacAsync(string raizProyecto)
    {
        var scriptPath = Path.Combine(raizProyecto, "scripts", "configurar_sql_docker.ps1");
        if (!File.Exists(scriptPath))
        {
            return (false, $"No se encontró el script de configuración: {scriptPath}");
        }

        try
        {
            var psi = new ProcessStartInfo
            {
                FileName = "powershell.exe",
                Arguments = $"-NoProfile -ExecutionPolicy Bypass -File \"{scriptPath}\" -NoPause",
                UseShellExecute = true,
                Verb = "runas",
                WorkingDirectory = raizProyecto
            };

            using var proc = Process.Start(psi);
            if (proc == null)
                return (false, "No se pudo iniciar el configurador de SQL Server.");

            await proc.WaitForExitAsync();

            var tcpOk = await IntentarLoginTcpAsync();
            if (proc.ExitCode == 0 && tcpOk)
            {
                return (true, "SQL Server configurado correctamente para Docker (TCP 1433 + Autenticación Mixta).");
            }

            return (false, $"La configuración no se completó (código {proc.ExitCode}). Ejecute CONFIGURAR_SQL_DOCKER.bat como Administrador para ver el detalle.");
        }
        catch (System.ComponentModel.Win32Exception ex) when (ex.NativeErrorCode == 1223)
        {
            return (false, "Operación cancelada: debe aceptar el permiso de Administrador para habilitar SQL Server.");
        }
        catch (Exception ex)
        {
            return (false, $"Error al configurar SQL Server: {ex.Message}");
        }
    }

    public static async Task<(bool Activo, string? UrlPublica, string Detalle)> ObtenerEstadoAsync()
    {
        var ps = await EjecutarProcesoAsync("docker", "ps --filter \"name=dorado-web\" --format \"{{.Status}}\"");
        if (ps.ExitCode != 0)
        {
            return (false, null, "Docker Desktop no está iniciado o no está instalado en esta PC.");
        }

        var status = ps.StdOut.Trim();
        if (string.IsNullOrWhiteSpace(status) || !status.StartsWith("Up", StringComparison.OrdinalIgnoreCase))
        {
            return (false, null, "Servidor web apagado. El sistema funciona localmente en esta PC.");
        }

        var url = await ObtenerUrlTunnelAsync();
        if (!string.IsNullOrWhiteSpace(url))
        {
            return (true, url, "Sistema Web en línea y sincronizado en tiempo real con la BD de esta PC.");
        }

        return (true, null, "Contenedor web encendido, esperando enlace HTTPS de Cloudflare...");
    }

    public static async Task<(bool Ok, string? UrlPublica, string Mensaje)> EncenderAsync(IProgress<string> progreso)
    {
        var raiz = EncontrarRaizProyecto();
        if (string.IsNullOrWhiteSpace(raiz))
        {
            return (false, null, "No se encontró docker-compose.yml cerca del ejecutable.");
        }

        // 1. Verificar/habilitar acceso TCP 1433 + Autenticación Mixta en SQL Server local
        progreso.Report("Verificando acceso de SQL Server local para Docker...");
        if (!await ProbarSqlTcpDockerAsync())
        {
            progreso.Report("Habilitando acceso SQL Server local para Docker (acepte el permiso de Administrador)...");
            var cfg = await ConfigurarSqlConUacAsync(raiz);
            if (!cfg.Ok)
            {
                return (false, null, cfg.Mensaje);
            }
        }

        // 2. Verificar que Docker Desktop esté iniciado
        var info = await EjecutarProcesoAsync("docker", "info");
        if (info.ExitCode != 0)
        {
            var dockerExe = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),
                "Docker", "Docker", "Docker Desktop.exe");

            if (!File.Exists(dockerExe))
            {
                return (false, null, "No se encontró Docker Desktop instalado en esta computadora.");
            }

            progreso.Report("Iniciando Docker Desktop...");
            Process.Start(new ProcessStartInfo
            {
                FileName = dockerExe,
                UseShellExecute = true
            });

            bool listo = false;
            for (int i = 0; i < 30; i++)
            {
                await Task.Delay(3000);
                var check = await EjecutarProcesoAsync("docker", "info");
                if (check.ExitCode == 0)
                {
                    listo = true;
                    break;
                }
                progreso.Report($"Iniciando motor de Docker... ({(i + 1) * 3}s)");
            }

            if (!listo)
            {
                return (false, null, "Docker Desktop tardó demasiado en iniciar. Verifique que WSL 2 esté activo e intente nuevamente.");
            }
        }

        // 3. Levantar sistema Web + túnel Cloudflare conectado al SQL Server local
        //    Si la imagen ya fue precargada por el instalador, arranca directo sin recompilar.
        var imgCheck = await EjecutarProcesoAsync("docker", "compose images -q inventario-web", raiz);
        var imagenPrecargada = imgCheck.ExitCode == 0 && !string.IsNullOrWhiteSpace(imgCheck.StdOut.Trim());
        if (!imagenPrecargada)
        {
            var rawImg = await EjecutarProcesoAsync("docker", "images -q \"*inventario-web*\"", raiz);
            imagenPrecargada = rawImg.ExitCode == 0 && !string.IsNullOrWhiteSpace(rawImg.StdOut.Trim());
        }

        string composeArgs = imagenPrecargada
            ? "compose up -d --remove-orphans"
            : "compose up -d --build --remove-orphans";

        progreso.Report(imagenPrecargada
            ? "Arrancando sistema Web precargado y túnel HTTPS conectado a tu SQL Server local..."
            : "Construyendo y levantando sistema Web y túnel HTTPS (primera vez)...");

        var up = await EjecutarProcesoAsync("docker", composeArgs, raiz);
        if (up.ExitCode != 0)
        {
            var err = string.IsNullOrWhiteSpace(up.StdErr) ? up.StdOut : up.StdErr;
            if (err.Length > 350) err = err.Substring(0, 350) + "...";
            return (false, null, $"Error al levantar Docker Compose: {err.Trim()}");
        }

        // 4. Esperar respuesta /health local
        progreso.Report("Esperando a que el servidor Web se conecte a tu base de datos...");
        for (int i = 0; i < 25; i++)
        {
            try
            {
                using var resp = await Http.GetAsync(LocalHealthUrl);
                if (resp.IsSuccessStatusCode)
                    break;
            }
            catch { }
            await Task.Delay(1000);
        }

        // 5. Obtener URL pública de Cloudflare
        progreso.Report("Generando enlace público seguro HTTPS...");
        string? urlPublica = null;
        for (int i = 0; i < 24; i++)
        {
            urlPublica = await ObtenerUrlTunnelAsync();
            if (!string.IsNullOrWhiteSpace(urlPublica))
                break;
            await Task.Delay(1500);
        }

        if (!string.IsNullOrWhiteSpace(urlPublica))
        {
            return (true, urlPublica, "Sistema Web en línea y sincronizado en tiempo real con la BD de esta PC.");
        }

        return (true, null, "Sistema Web activo en http://localhost:8080, pero el túnel HTTPS aún está conectando. Pulse 'Actualizar Estado'.");
    }

    public static async Task<(bool Ok, string Mensaje)> ApagarAsync(IProgress<string> progreso)
    {
        var raiz = EncontrarRaizProyecto();
        if (string.IsNullOrWhiteSpace(raiz))
        {
            return (false, "No se encontró docker-compose.yml cerca del ejecutable.");
        }

        progreso.Report("Apagando acceso Web y túnel Docker...");
        var down = await EjecutarProcesoAsync("docker", "compose down --remove-orphans", raiz);
        if (down.ExitCode != 0)
        {
            var err = string.IsNullOrWhiteSpace(down.StdErr) ? down.StdOut : down.StdErr;
            return (false, $"Error al apagar Docker: {err.Trim()}");
        }

        return (true, "Acceso web apagado correctamente. El sistema sigue funcionando localmente en esta PC.");
    }

    private static async Task<string?> ObtenerUrlTunnelAsync()
    {
        var logs = await EjecutarProcesoAsync("docker", "logs dorado-tunnel");
        var combined = $"{logs.StdOut}\n{logs.StdErr}";
        var matches = CloudflareUrlRegex.Matches(combined);
        return matches.Count > 0 ? matches[^1].Value : null;
    }

    private static async Task<(int ExitCode, string StdOut, string StdErr)> EjecutarProcesoAsync(
        string fileName,
        string arguments,
        string? workingDirectory = null)
    {
        try
        {
            var psi = new ProcessStartInfo
            {
                FileName = fileName,
                Arguments = arguments,
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                CreateNoWindow = true,
                StandardOutputEncoding = Encoding.UTF8,
                StandardErrorEncoding = Encoding.UTF8
            };

            if (!string.IsNullOrWhiteSpace(workingDirectory))
                psi.WorkingDirectory = workingDirectory;

            using var proc = new Process { StartInfo = psi };
            proc.Start();

            var stdOutTask = proc.StandardOutput.ReadToEndAsync();
            var stdErrTask = proc.StandardError.ReadToEndAsync();

            await Task.WhenAll(stdOutTask, stdErrTask, proc.WaitForExitAsync());
            return (proc.ExitCode, stdOutTask.Result, stdErrTask.Result);
        }
        catch (Exception ex)
        {
            return (-1, string.Empty, ex.Message);
        }
    }
}
