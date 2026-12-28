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
    public const string WebImageName = "dorado-minero-web:latest";
    public const string LocalWebUrl = "http://localhost:8080";
    public const string LocalHealthUrl = "http://localhost:8080/health";

    private static readonly Regex CloudflareUrlRegex =
        new(@"https://[a-zA-Z0-9-]+\.trycloudflare\.com", RegexOptions.Compiled);

    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(4) };

    public static string ObtenerRutaDockerCli()
    {
        var std = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),
            "Docker", "Docker", "resources", "bin", "docker.exe");
        return File.Exists(std) ? std : "docker";
    }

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

        // Si SQL Server ya está en Modo Mixto (0), intentar crear/reparar [dorado_web] conectando a master
        try
        {
            if (!string.IsNullOrWhiteSpace(App.ConnectionStringActiva))
            {
                var masterBuilder = new SqlConnectionStringBuilder(App.ConnectionStringActiva)
                {
                    InitialCatalog = "master",
                    ConnectTimeout = 4
                };
                await using var adminConn = new SqlConnection(masterBuilder.ConnectionString);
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

    public static async Task<(bool Activo, string? UrlPublica, bool EnlaceVerificado, string Detalle)> ObtenerEstadoAsync()
    {
        var dockerCli = ObtenerRutaDockerCli();
        var ps = await EjecutarProcesoAsync(dockerCli, "ps --filter \"name=dorado-web\" --format \"{{.Status}}\"");
        if (ps.ExitCode != 0)
        {
            return (false, null, false, "Docker Desktop no está iniciado o no está instalado en esta PC.");
        }

        var status = ps.StdOut.Trim();
        if (string.IsNullOrWhiteSpace(status) || !status.StartsWith("Up", StringComparison.OrdinalIgnoreCase))
        {
            return (false, null, false, "Servidor web apagado. El sistema funciona localmente en esta PC.");
        }

        bool saludLocalOk = false;
        try
        {
            using var respLocal = await Http.GetAsync(LocalHealthUrl);
            saludLocalOk = respLocal.IsSuccessStatusCode;
        }
        catch { }

        if (!saludLocalOk)
        {
            return (false, null, false, "El contenedor web está encendido, pero no responde en http://localhost:8080/health.");
        }

        var url = await ObtenerUrlTunnelAsync();
        if (string.IsNullOrWhiteSpace(url))
        {
            return (true, null, false, "Sistema Web activo en http://localhost:8080. Esperando enlace HTTPS de Cloudflare...");
        }

        var host = new Uri(url).Host;
        var dnsPublicado = await ConsultarDnsCloudflareDoHAsync(host);
        if (!dnsPublicado)
        {
            return (true, url, false, "Sistema Web activo en http://localhost:8080. Cloudflare aún no termina de publicar el DNS del link público; pulse 'Actualizar Estado' en 1 minuto.");
        }

        // Solo consultar el DNS local después de confirmar en DoH (evita envenenar caché NXDOMAIN)
        await LimpiarCacheDnsWindowsAsync();
        try
        {
            using var respPub = await Http.GetAsync($"{url}/health");
            if (respPub.IsSuccessStatusCode)
            {
                return (true, url, true, "Sistema Web en línea y verificado (HTTP 200). Sincronizado en tiempo real con tu SQL Server local.");
            }
        }
        catch { }

        return (true, url, false, "Cloudflare ya publicó el link, pero el DNS de tu Wi-Fi/Windows aún se está actualizando. Ya puedes usar 'Abrir Local (:8080)' o pulsar 'Actualizar Estado' en unos segundos.");
    }

    public static async Task<(bool Ok, string? UrlPublica, bool EnlaceVerificado, string Mensaje)> EncenderAsync(IProgress<string> progreso)
    {
        var raiz = EncontrarRaizProyecto();
        if (string.IsNullOrWhiteSpace(raiz))
        {
            return (false, null, false, "No se encontró docker-compose.yml cerca del ejecutable.");
        }

        // 1. Verificar/habilitar acceso TCP 1433 + Autenticación Mixta en SQL Server local
        progreso.Report("Verificando acceso de SQL Server local para Docker...");
        if (!await ProbarSqlTcpDockerAsync())
        {
            progreso.Report("Habilitando acceso SQL Server local para Docker (acepte el permiso de Administrador)...");
            var cfg = await ConfigurarSqlConUacAsync(raiz);
            if (!cfg.Ok)
            {
                return (false, null, false, cfg.Mensaje);
            }
        }

        // 2. Verificar que Docker Desktop esté iniciado
        var dockerCli = ObtenerRutaDockerCli();
        var info = await EjecutarProcesoAsync(dockerCli, "info");
        if (info.ExitCode != 0)
        {
            var dockerExe = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),
                "Docker", "Docker", "Docker Desktop.exe");

            if (!File.Exists(dockerExe))
            {
                return (false, null, false, "No se encontró Docker Desktop instalado en esta computadora.");
            }

            progreso.Report("Iniciando Docker Desktop...");
            Process.Start(new ProcessStartInfo
            {
                FileName = dockerExe,
                UseShellExecute = true
            });

            bool listo = false;
            for (int i = 0; i < 40; i++)
            {
                await Task.Delay(3000);
                var check = await EjecutarProcesoAsync(dockerCli, "info");
                if (check.ExitCode == 0)
                {
                    listo = true;
                    break;
                }
                progreso.Report($"Iniciando motor de Docker... ({(i + 1) * 3}s)");
            }

            if (!listo)
            {
                return (false, null, false, "Docker Desktop tardó demasiado en iniciar. Verifique que WSL 2 esté activo e intente nuevamente.");
            }
        }

        // 3. Limpiar contenedores heredados de otro proyecto Compose con el mismo nombre (ej. Downloads vs C:\PlantaMineraDorado)
        foreach (var cName in new[] { "dorado-web", "dorado-tunnel" })
        {
            var proj = await EjecutarProcesoAsync(dockerCli, $"inspect --format \"{{{{index .Config.Labels \\\"com.docker.compose.project\\\"}}}}\" {cName}");
            if (proj.ExitCode == 0)
            {
                var projName = proj.StdOut.Trim();
                if (!projName.Equals("dorado-minero", StringComparison.OrdinalIgnoreCase))
                {
                    progreso.Report($"Reemplazando contenedor previo {cName} (proyecto '{projName}')...");
                    await EjecutarProcesoAsync(dockerCli, $"rm -f {cName}");
                }
            }
        }

        // 4. Verificar si la imagen dorado-minero-web:latest existe y está actualizada
        var inicioUtc = DateTime.UtcNow.AddSeconds(-2).ToString("yyyy-MM-ddTHH:mm:ssZ");
        var necesitaBuild = await NecesitaConstruirImagenAsync(raiz);

        string composeArgs = necesitaBuild
            ? "compose up -d --build --remove-orphans"
            : "compose up -d --remove-orphans";

        progreso.Report(necesitaBuild
            ? $"Construyendo imagen {WebImageName} y levantando contenedores..."
            : $"Arrancando {WebImageName} y túnel HTTPS conectado a tu SQL Server local...");

        var up = await EjecutarProcesoAsync(dockerCli, composeArgs, raiz);
        if (up.ExitCode != 0)
        {
            var err = string.IsNullOrWhiteSpace(up.StdErr) ? up.StdOut : up.StdErr;
            if (err.Length > 350) err = err.Substring(0, 350) + "...";
            return (false, null, false, $"Error al levantar Docker Compose: {err.Trim()}");
        }

        // 5. Validación estricta de salud local (nunca mostrar EN LÍNEA falso)
        progreso.Report("Esperando a que el servidor Web se conecte a tu base de datos...");
        bool saludLocalOk = false;
        for (int i = 0; i < 35; i++)
        {
            try
            {
                using var resp = await Http.GetAsync(LocalHealthUrl);
                if (resp.IsSuccessStatusCode)
                {
                    saludLocalOk = true;
                    break;
                }
            }
            catch { }
            await Task.Delay(1000);
        }

        if (!saludLocalOk)
        {
            var logsWeb = await EjecutarProcesoAsync(dockerCli, "logs dorado-web --tail 20");
            var detalleWeb = string.IsNullOrWhiteSpace(logsWeb.StdErr) ? logsWeb.StdOut : logsWeb.StdErr;
            if (detalleWeb.Length > 350) detalleWeb = detalleWeb.Substring(detalleWeb.Length - 350);
            return (false, null, false, $"El servidor Web en Docker no inició correctamente: {detalleWeb.Trim()}");
        }

        // 6. Obtener URL pública de Cloudflare (preferir logs recientes desde inicioUtc)
        progreso.Report("Generando enlace público seguro HTTPS...");
        string? urlPublica = null;
        for (int i = 0; i < 20; i++)
        {
            urlPublica = await ObtenerUrlTunnelAsync(inicioUtc);
            if (!string.IsNullOrWhiteSpace(urlPublica))
                break;
            if (i >= 4)
            {
                urlPublica = await ObtenerUrlTunnelAsync();
                if (!string.IsNullOrWhiteSpace(urlPublica))
                    break;
            }
            await Task.Delay(1500);
        }

        if (string.IsNullOrWhiteSpace(urlPublica))
        {
            return (true, null, false, "Sistema Web activo en http://localhost:8080, pero el túnel HTTPS aún está conectando. Pulse 'Actualizar Estado'.");
        }

        // 7. Verificar publicación DNS por DoH (1.1.1.1) ANTES de consultar DNS local (evita NXDOMAIN en caché)
        var verificado = await VerificarEnlacePublicoSeguroAsync(urlPublica, progreso, 90);
        if (verificado)
        {
            return (true, urlPublica, true, "Sistema Web en línea y verificado (HTTP 200). Sincronizado en tiempo real con tu SQL Server local.");
        }

        return (true, urlPublica, false, "Sistema Web activo en http://localhost:8080. El DNS de Cloudflare sigue propagándose (sin abrir aún en Edge para evitar error de caché). Espere ~1 min y pulse 'Actualizar Estado'.");
    }

    private static async Task<bool> VerificarEnlacePublicoSeguroAsync(string urlPublica, IProgress<string>? progreso, int maxSegundosDoh)
    {
        var host = new Uri(urlPublica).Host;
        bool dnsPublicado = false;
        var intentosDoh = Math.Max(1, maxSegundosDoh / 3);

        for (int i = 0; i < intentosDoh; i++)
        {
            progreso?.Report($"Esperando publicación DNS de Cloudflare... ({i * 3}s)");
            if (await ConsultarDnsCloudflareDoHAsync(host))
            {
                dnsPublicado = true;
                break;
            }
            await Task.Delay(3000);
        }

        if (!dnsPublicado)
            return false;

        // Esperar un breve margen, limpiar caché DNS local de Windows y recién entonces probar GET /health
        await Task.Delay(2000);
        progreso?.Report("DNS publicado en Cloudflare. Verificando acceso HTTPS desde esta PC...");
        for (int j = 0; j < 10; j++)
        {
            await LimpiarCacheDnsWindowsAsync();
            try
            {
                using var respPub = await Http.GetAsync($"{urlPublica}/health");
                if (respPub.IsSuccessStatusCode)
                    return true;
            }
            catch { }
            await Task.Delay(3000);
        }

        return false;
    }

    private static async Task<bool> ConsultarDnsCloudflareDoHAsync(string host)
    {
        try
        {
            using var req = new HttpRequestMessage(
                HttpMethod.Get,
                $"https://cloudflare-dns.com/dns-query?name={Uri.EscapeDataString(host)}&type=A");
            req.Headers.Add("Accept", "application/dns-json");

            using var resp = await Http.SendAsync(req);
            if (!resp.IsSuccessStatusCode)
                return false;

            var json = await resp.Content.ReadAsStringAsync();
            return json.Contains("\"Status\":0", StringComparison.Ordinal)
                && json.Contains("\"Answer\":[", StringComparison.Ordinal);
        }
        catch
        {
            return false;
        }
    }

    private static async Task LimpiarCacheDnsWindowsAsync()
    {
        try
        {
            await EjecutarProcesoAsync("ipconfig.exe", "/flushdns");
        }
        catch { }
    }

    public static async Task<(bool Ok, string Mensaje)> ApagarAsync(IProgress<string> progreso)
    {
        var raiz = EncontrarRaizProyecto();
        if (string.IsNullOrWhiteSpace(raiz))
        {
            return (false, "No se encontró docker-compose.yml cerca del ejecutable.");
        }

        progreso.Report("Apagando acceso Web y túnel Docker...");
        var stop = await EjecutarProcesoAsync(ObtenerRutaDockerCli(), "compose stop", raiz);
        if (stop.ExitCode != 0)
        {
            var err = string.IsNullOrWhiteSpace(stop.StdErr) ? stop.StdOut : stop.StdErr;
            return (false, $"Error al apagar Docker: {err.Trim()}");
        }

        return (true, "Acceso web detenido (sigue visible en Docker Desktop). El sistema local funciona normal.");
    }

    private static async Task<bool> NecesitaConstruirImagenAsync(string raiz)
    {
        var inspect = await EjecutarProcesoAsync(ObtenerRutaDockerCli(), $"inspect --format \"{{{{.Created}}}}\" {WebImageName}");
        if (inspect.ExitCode != 0 || string.IsNullOrWhiteSpace(inspect.StdOut))
            return true;

        if (!DateTimeOffset.TryParse(inspect.StdOut.Trim(), out var fechaImagenUtc))
            return true;

        var utcImagen = fechaImagenUtc.UtcDateTime;

        try
        {
            var dockerfile = Path.Combine(raiz, "Dockerfile");
            if (File.Exists(dockerfile) && File.GetLastWriteTimeUtc(dockerfile) > utcImagen)
                return true;

            var webDir = Path.Combine(raiz, "src", "InventarioMinero.Web");
            if (Directory.Exists(webDir))
            {
                var exts = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { ".razor", ".cs", ".css", ".csproj" };
                foreach (var f in Directory.EnumerateFiles(webDir, "*", SearchOption.AllDirectories))
                {
                    if (f.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}") ||
                        f.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}"))
                        continue;

                    if (exts.Contains(Path.GetExtension(f)) && File.GetLastWriteTimeUtc(f) > utcImagen)
                        return true;
                }
            }
        }
        catch { }

        return false;
    }

    private static async Task<string?> ObtenerUrlTunnelAsync(string? sinceUtc = null)
    {
        var args = string.IsNullOrWhiteSpace(sinceUtc)
            ? "logs dorado-tunnel"
            : $"logs --since {sinceUtc} dorado-tunnel";
        var logs = await EjecutarProcesoAsync(ObtenerRutaDockerCli(), args);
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
