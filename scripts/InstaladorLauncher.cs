using System;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Windows.Forms;

namespace PlantaMineraDorado.Instalador
{
    static class Program
    {
        [STAThread]
        static int Main(string[] args)
        {
            try
            {
                string baseDir = AppDomain.CurrentDomain.BaseDirectory;
                string scriptPath = Path.Combine(baseDir, "scripts", "instalador_maestro.ps1");

                if (!File.Exists(scriptPath))
                {
                    MessageBox.Show(
                        "No se encontró el script del instalador:\n\n" + scriptPath +
                        "\n\nAsegúrese de mantener la carpeta 'scripts' junto a INSTALADOR_COMPLETO_DORADO.exe.",
                        "Cia. Minera Plata Dorada S.A. - Instalador",
                        MessageBoxButtons.OK,
                        MessageBoxIcon.Error);
                    return 1;
                }

                var sb = new StringBuilder();
                sb.Append("-NoProfile -ExecutionPolicy Bypass -WindowStyle Hidden -File \"");
                sb.Append(scriptPath);
                sb.Append("\"");

                foreach (string arg in args)
                {
                    sb.Append(' ');
                    if (arg.IndexOf(' ') >= 0 && !(arg.StartsWith("\"") && arg.EndsWith("\"")))
                    {
                        sb.Append('"');
                        sb.Append(arg.Replace("\"", "\\\""));
                        sb.Append('"');
                    }
                    else
                    {
                        sb.Append(arg);
                    }
                }

                var psi = new ProcessStartInfo
                {
                    FileName = "powershell.exe",
                    Arguments = sb.ToString(),
                    WorkingDirectory = baseDir,
                    UseShellExecute = false,
                    CreateNoWindow = true,
                    WindowStyle = ProcessWindowStyle.Hidden
                };

                using (var proc = Process.Start(psi))
                {
                    if (proc == null)
                    {
                        MessageBox.Show(
                            "No se pudo iniciar PowerShell para ejecutar el instalador.",
                            "Cia. Minera Plata Dorada S.A. - Instalador",
                            MessageBoxButtons.OK,
                            MessageBoxIcon.Error);
                        return 1;
                    }

                    proc.WaitForExit();
                    return proc.ExitCode;
                }
            }
            catch (Exception ex)
            {
                MessageBox.Show(
                    "Error al iniciar el Instalador Maestro:\n\n" + ex.Message,
                    "Cia. Minera Plata Dorada S.A. - Instalador",
                    MessageBoxButtons.OK,
                    MessageBoxIcon.Error);
                return 1;
            }
        }
    }
}
