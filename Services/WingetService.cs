using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using AppUpdater.Models;

namespace AppUpdater.Services;

public sealed record WingetProgress(double? Percent, string? Status, bool Indeterminate = false);
public sealed record UpgradeResult(bool Success, string Message);

/// <summary>Habla con winget (App Installer) por línea de comandos.</summary>
public static class WingetService
{
    private const string Common = "--accept-source-agreements --disable-interactivity";

    // ------------------------------------------------------------------
    // Apps instaladas
    // ------------------------------------------------------------------

    /// <summary>
    /// Combina "winget export" (ids completos y fuente exacta) con "winget list"
    /// (nombre, versión instalada y versión disponible).
    /// </summary>
    public static async Task<List<AppItem>> GetInstalledAsync()
    {
        var exported = await ExportIdsAsync().ConfigureAwait(false);

        var (_, output) = await RunAsync($"list {Common}").ConfigureAwait(false);
        var (header, rows) = ParseTable(output);
        if (header.Length < 3)
            throw new InvalidOperationException("winget no devolvió la lista de apps. Prueba \"winget list\" en una terminal.");

        // Columnas: Nombre, Id, Versión, [Disponible], [Origen]
        int availCol = -1, sourceCol = -1;
        if (header.Length >= 5) { availCol = 3; sourceCol = 4; }
        else if (header.Length == 4)
        {
            var h = header[3].ToLowerInvariant();
            if (h is "source" or "origen" or "fuente") sourceCol = 3; else availCol = 3;
        }

        var result = new Dictionary<string, AppItem>(StringComparer.OrdinalIgnoreCase);
        foreach (var r in rows)
        {
            string name = r[0], id = r[1], version = r[2];
            if (string.IsNullOrWhiteSpace(id) || string.IsNullOrWhiteSpace(name)) continue;

            string source = sourceCol >= 0 ? r[sourceCol] : "";
            string avail = availCol >= 0 ? r[availCol] : "";

            // winget recorta ids largos con "…": se completan con los del export
            bool truncated = id.EndsWith('…');
            if (truncated)
            {
                var prefix = id.TrimEnd('…');
                var match = exported.Keys.Where(k => k.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)).ToList();
                if (match.Count == 1) { id = match[0]; truncated = false; }
            }
            if (string.IsNullOrEmpty(source) && exported.TryGetValue(id, out var s)) source = s;

            var item = new AppItem
            {
                Name = name.TrimEnd('…'),
                Id = id,
                Source = source.ToLowerInvariant(),
                CanUpdate = !truncated && !string.IsNullOrEmpty(source),
                InstalledVersion = version,
                AvailableVersion = string.IsNullOrWhiteSpace(avail) ? null : avail
            };
            result.TryAdd(id, item);
        }

        return result.Values.OrderBy(a => a.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
    }

    private static async Task<Dictionary<string, string>> ExportIdsAsync()
    {
        var ids = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var path = Path.Combine(Path.GetTempPath(), "appupdater_export.json");
        try
        {
            if (File.Exists(path)) File.Delete(path);
            await RunAsync($"export -o \"{path}\" --include-versions {Common}").ConfigureAwait(false);
            if (!File.Exists(path)) return ids;

            using var doc = JsonDocument.Parse(await File.ReadAllTextAsync(path).ConfigureAwait(false));
            foreach (var src in doc.RootElement.GetProperty("Sources").EnumerateArray())
            {
                var srcName = src.TryGetProperty("SourceDetails", out var d) && d.TryGetProperty("Name", out var n)
                    ? n.GetString() ?? "" : "";
                foreach (var pkg in src.GetProperty("Packages").EnumerateArray())
                    if (pkg.TryGetProperty("PackageIdentifier", out var pid) && pid.GetString() is { } id)
                        ids.TryAdd(id, srcName);
            }
        }
        catch { /* el export es opcional: si falla seguimos solo con "list" */ }
        return ids;
    }

    // ------------------------------------------------------------------
    // Detalles de una app
    // ------------------------------------------------------------------

    public static async Task<(string? Description, string? Publisher, string? ReleaseNotes)> GetDetailsAsync(AppItem app)
    {
        var src = string.IsNullOrEmpty(app.Source) ? "" : $" --source {app.Source}";
        var (code, output) = await RunAsync($"show --id \"{app.Id}\" --exact{src} {Common}").ConfigureAwait(false);
        if (code != 0) return (null, null, null);

        var fields = new Dictionary<string, StringBuilder>();
        string? current = null;
        var keyRx = new Regex(@"^([^\s:][^:]{0,40}):\s?(.*)$");

        foreach (var line in CleanLines(output))
        {
            if (line.Length == 0) continue;
            var m = keyRx.Match(line);
            if (!char.IsWhiteSpace(line[0]) && m.Success)
            {
                current = m.Groups[1].Value.Trim().ToLowerInvariant();
                fields[current] = new StringBuilder(m.Groups[2].Value.Trim());
            }
            else if (current is not null && char.IsWhiteSpace(line[0]))
            {
                var sb = fields[current];
                if (sb.Length > 0) sb.Append('\n');
                sb.Append(line.Trim());
            }
        }

        string? Get(params string[] keys)
        {
            foreach (var k in keys)
                if (fields.TryGetValue(k, out var v) && v.Length > 0) return v.ToString().Trim();
            return null;
        }

        var description = Get("description", "descripción", "descripcion", "short description", "descripción breve");
        if (description is not null) description = Regex.Replace(description, @"\s*\n\s*", " ");

        return (
            description,
            Get("publisher", "editor", "publicador", "fabricante"),
            Get("release notes", "notas de la versión", "notas de versión", "notas de la version"));
    }

    // ------------------------------------------------------------------
    // Actualizar
    // ------------------------------------------------------------------

    private static readonly Regex SizeRx =
        new(@"([\d.,]+)\s*(B|KB|MB|GB)\s*/\s*([\d.,]+)\s*(B|KB|MB|GB)", RegexOptions.IgnoreCase);
    private static readonly Regex PctRx = new(@"(\d{1,3})\s*%");

    public static async Task<UpgradeResult> UpgradeAsync(AppItem app, IProgress<WingetProgress> progress)
    {
        string? lastLine = null;
        var src = string.IsNullOrEmpty(app.Source) ? "" : $" --source {app.Source}";
        var args = $"upgrade --id \"{app.Id}\" --exact{src} --silent --include-unknown " +
                   $"--accept-package-agreements {Common}";

        var (code, output) = await RunAsync(args, line =>
        {
            var m = SizeRx.Match(line);
            if (m.Success)
            {
                double done = ToBytes(m.Groups[1].Value, m.Groups[2].Value);
                double total = ToBytes(m.Groups[3].Value, m.Groups[4].Value);
                if (total > 0) progress.Report(new(Math.Clamp(done / total * 100, 0, 100), "Descargando…"));
                return;
            }
            m = PctRx.Match(line);
            if (m.Success)
            {
                progress.Report(new(Math.Clamp(double.Parse(m.Groups[1].Value), 0, 100), null));
                return;
            }

            var l = line.ToLowerInvariant();
            if (l.Contains("descarg") || l.Contains("download"))
                progress.Report(new(null, "Descargando…"));
            else if (l.Contains("instal"))
                progress.Report(new(null, "Instalando…", Indeterminate: true));

            var t = line.Trim();
            if (t.Length > 3 && t.Any(char.IsLetter)) lastLine = t;
        }).ConfigureAwait(false);

        if (code == 0) return new UpgradeResult(true, "");

        // winget no puede actualizar apps que el editor actualiza por su cuenta
        if (output.Contains("cannot be upgraded using WinGet", StringComparison.OrdinalIgnoreCase) ||
            output.Contains("método proporcionado por el editor", StringComparison.OrdinalIgnoreCase))
            return new UpgradeResult(false,
                "Esta app no se puede actualizar desde aquí: su editor la actualiza por su cuenta. Ábrela y busca actualizaciones desde ella o desde el sitio del editor.");

        return new UpgradeResult(false, lastLine ?? $"winget terminó con el código 0x{code:X8}");
    }

    private static double ToBytes(string num, string unit)
    {
        var v = double.Parse(num.Replace(',', '.'), CultureInfo.InvariantCulture);
        return unit.ToUpperInvariant() switch
        {
            "KB" => v * 1024,
            "MB" => v * 1024 * 1024,
            "GB" => v * 1024 * 1024 * 1024,
            _ => v
        };
    }

    // ------------------------------------------------------------------
    // Utilidades
    // ------------------------------------------------------------------

    /// <summary>Ejecuta winget; onLine recibe cada línea (también las de progreso con \r).</summary>
    private static async Task<(int Code, string Output)> RunAsync(string args, Action<string>? onLine = null)
    {
        var psi = new ProcessStartInfo("winget", args)
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8
        };

        using var p = new Process { StartInfo = psi };
        try
        {
            p.Start();
        }
        catch (Win32Exception)
        {
            throw new InvalidOperationException(
                "No se encontró winget. Instala o actualiza \"Instalador de aplicación\" (App Installer) desde Microsoft Store.");
        }

        var errTask = p.StandardError.ReadToEndAsync();
        var all = new StringBuilder();
        var line = new StringBuilder();
        var buf = new char[2048];
        int n;
        while ((n = await p.StandardOutput.ReadAsync(buf, 0, buf.Length).ConfigureAwait(false)) > 0)
        {
            all.Append(buf, 0, n);
            if (onLine is null) continue;
            for (int i = 0; i < n; i++)
            {
                char c = buf[i];
                if (c is '\r' or '\n')
                {
                    if (line.Length > 0) onLine(line.ToString());
                    line.Clear();
                }
                else line.Append(c);
            }
        }
        if (onLine is not null && line.Length > 0) onLine(line.ToString());

        await p.WaitForExitAsync().ConfigureAwait(false);
        all.Append(await errTask.ConfigureAwait(false));
        return (p.ExitCode, all.ToString());
    }

    /// <summary>Quita los restos de las animaciones de progreso (texto antes del último \r).</summary>
    private static IEnumerable<string> CleanLines(string output) =>
        output.Split('\n').Select(l =>
        {
            // Quita el \r del final de línea (CRLF) antes de buscar los restos del spinner
            l = l.TrimEnd('\r');
            int i = l.LastIndexOf('\r');
            return (i >= 0 ? l[(i + 1)..] : l).TrimEnd();
        });

    /// <summary>
    /// Lee una tabla de winget usando la línea de guiones y el encabezado para
    /// saber dónde empieza cada columna.
    /// </summary>
    private static (string[] Header, List<string[]> Rows) ParseTable(string output)
    {
        var lines = CleanLines(output).ToList();
        int sep = lines.FindIndex(l => l.Length > 10 && l.All(c => c == '-'));
        if (sep < 1) return (Array.Empty<string>(), new());

        string header = lines[sep - 1];
        var starts = new List<int> { 0 };
        for (int j = 1; j < header.Length; j++)
            if (header[j - 1] == ' ' && header[j] != ' ') starts.Add(j);
        if (starts.Count < 3) return (Array.Empty<string>(), new());

        var headerCols = Slice(header, starts);
        var rows = new List<string[]>();
        for (int k = sep + 1; k < lines.Count; k++)
        {
            var l = lines[k];
            if (string.IsNullOrWhiteSpace(l) || l.All(c => c == '-')) continue;
            if (l.Length <= starts[1]) continue; // líneas de pie ("3 actualizaciones disponibles.")
            rows.Add(Slice(l, starts));
        }
        return (headerCols, rows);
    }

    private static string[] Slice(string line, List<int> starts)
    {
        var cols = new string[starts.Count];
        for (int c = 0; c < starts.Count; c++)
        {
            int s = starts[c];
            if (s >= line.Length) { cols[c] = ""; continue; }
            int e = c + 1 < starts.Count ? Math.Min(starts[c + 1], line.Length) : line.Length;
            cols[c] = line[s..e].Trim();
        }
        return cols;
    }
}
