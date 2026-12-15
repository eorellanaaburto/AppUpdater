using System.Diagnostics;
using System.Text;
using System.Text.Json;

namespace AppUpdater.Services;

public sealed record WinUpdate(string Title, double SizeMB, string Kb);
public sealed record WinUpdateResult(bool Success, bool RebootRequired, int Count, string Message);

/// <summary>
/// Actualizaciones de Windows mediante la API Windows Update Agent (COM),
/// ejecutada con PowerShell. Requiere ejecutar la app como administrador.
/// </summary>
public static class WindowsUpdateService
{
    private const string Criteria = "IsInstalled=0 and IsHidden=0";

    private const string SearchScript = @"
$ErrorActionPreference = 'Stop'
$s = New-Object -ComObject Microsoft.Update.Session
$r = $s.CreateUpdateSearcher().Search('" + Criteria + @"')
$list = @()
foreach ($u in $r.Updates) {
  $list += [pscustomobject]@{
    Title  = [string]$u.Title
    SizeMB = [math]::Round($u.MaxDownloadSize / 1MB, 1)
    Kb     = (@($u.KBArticleIDs) -join ',')
  }
}
ConvertTo-Json -InputObject @($list) -Compress";

    private const string InstallScript = @"
$ErrorActionPreference = 'Stop'
$s = New-Object -ComObject Microsoft.Update.Session
$r = $s.CreateUpdateSearcher().Search('" + Criteria + @"')
if ($r.Updates.Count -eq 0) { '{""Result"":0,""Reboot"":false,""Count"":0}'; exit 0 }
$coll = New-Object -ComObject Microsoft.Update.UpdateColl
foreach ($u in $r.Updates) { if (-not $u.EulaAccepted) { $u.AcceptEula() }; [void]$coll.Add($u) }
$d = $s.CreateUpdateDownloader(); $d.Updates = $coll; [void]$d.Download()
$i = $s.CreateUpdateInstaller(); $i.Updates = $coll; $res = $i.Install()
[pscustomobject]@{ Result = [int]$res.ResultCode; Reboot = [bool]$res.RebootRequired; Count = [int]$coll.Count } | ConvertTo-Json -Compress";

    /// <summary>Busca las actualizaciones pendientes de Windows.</summary>
    public static async Task<List<WinUpdate>> SearchAsync()
    {
        var json = await RunPowerShellAsync(SearchScript).ConfigureAwait(false);
        var list = new List<WinUpdate>();
        if (string.IsNullOrWhiteSpace(json)) return list;

        using var doc = JsonDocument.Parse(json);
        foreach (var e in doc.RootElement.EnumerateArray())
        {
            list.Add(new WinUpdate(
                e.GetProperty("Title").GetString() ?? "",
                e.GetProperty("SizeMB").GetDouble(),
                e.GetProperty("Kb").GetString() ?? ""));
        }
        return list;
    }

    /// <summary>Descarga e instala todas las actualizaciones pendientes de Windows.</summary>
    public static async Task<WinUpdateResult> InstallAllAsync()
    {
        var json = await RunPowerShellAsync(InstallScript).ConfigureAwait(false);
        using var doc = JsonDocument.Parse(json);
        var root = doc.RootElement;

        int count = root.GetProperty("Count").GetInt32();
        if (count == 0)
            return new WinUpdateResult(true, false, 0, "Windows ya está al día.");

        // ResultCode de WUA: 2 = correcto, 3 = correcto con errores, 4 = fallido
        int code = root.GetProperty("Result").GetInt32();
        bool reboot = root.GetProperty("Reboot").GetBoolean();
        bool ok = code == 2 || code == 3;
        string msg = code switch
        {
            2 => $"Se instalaron {count} actualizaciones.",
            3 => $"Se instalaron con algunos errores ({count} actualizaciones).",
            _ => "La instalación de Windows Update falló."
        };
        return new WinUpdateResult(ok, reboot, count, msg);
    }

    private static async Task<string> RunPowerShellAsync(string script)
    {
        var encoded = Convert.ToBase64String(Encoding.Unicode.GetBytes(script));
        var psi = new ProcessStartInfo("powershell.exe",
            $"-NoProfile -NonInteractive -ExecutionPolicy Bypass -EncodedCommand {encoded}")
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8
        };

        using var p = Process.Start(psi) ?? throw new InvalidOperationException("No se pudo iniciar PowerShell.");
        var stdoutTask = p.StandardOutput.ReadToEndAsync();
        var stderr = await p.StandardError.ReadToEndAsync().ConfigureAwait(false);
        await p.WaitForExitAsync().ConfigureAwait(false);
        var stdout = (await stdoutTask.ConfigureAwait(false)).Trim();

        if (p.ExitCode != 0)
            throw new InvalidOperationException(string.IsNullOrWhiteSpace(stderr) ? "PowerShell terminó con error." : stderr.Trim());
        return stdout;
    }
}
