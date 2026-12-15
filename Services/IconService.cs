using System.Drawing;
using System.Drawing.Imaging;
using System.Xml.Linq;
using AppUpdater.Models;
using Microsoft.Win32;

namespace AppUpdater.Services;

/// <summary>
/// Busca el icono de cada app. Winget no entrega iconos, así que se prueba en orden:
///   1. Logo de la app MSIX (AppxManifest.xml), si el id de winget es "MSIX\...".
///   2. DisplayIcon del registro de desinstalación.
///   3. El .exe principal dentro de InstallLocation (registro de desinstalación).
/// Devuelve PNG, o null si no hay icono localizable.
/// </summary>
public static class IconService
{
    private const string UninstallPath = @"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall";
    private const string UninstallPath32 = @"SOFTWARE\WOW6432Node\Microsoft\Windows\CurrentVersion\Uninstall";
    private const string WindowsAppsDir = @"C:\Program Files\WindowsApps";

    private sealed record Entry(string? Icon, string? Location);

    private static readonly object Lock = new();
    private static Dictionary<string, Entry>? _index;

    /// <summary>Nombre visible → DisplayIcon / InstallLocation.</summary>
    private static Dictionary<string, Entry> Index()
    {
        lock (Lock)
        {
            if (_index is not null) return _index;

            var map = new Dictionary<string, Entry>(StringComparer.OrdinalIgnoreCase);
            var roots = new[]
            {
                (Registry.LocalMachine, UninstallPath),
                (Registry.LocalMachine, UninstallPath32),
                (Registry.CurrentUser, UninstallPath),
            };

            foreach (var (hive, path) in roots)
            {
                try
                {
                    using var root = hive.OpenSubKey(path);
                    if (root is null) continue;

                    foreach (var sub in root.GetSubKeyNames())
                    {
                        try
                        {
                            using var key = root.OpenSubKey(sub);
                            var name = (key?.GetValue("DisplayName") as string)?.Trim();
                            if (string.IsNullOrEmpty(name)) continue;

                            var icon = (key!.GetValue("DisplayIcon") as string)?.Trim();
                            var loc = (key.GetValue("InstallLocation") as string)?.Trim().Trim('"');

                            // Si el nombre se repite, conservamos lo que ya había y completamos lo que falte
                            map.TryGetValue(name, out var prev);
                            map[name] = new Entry(
                                string.IsNullOrEmpty(icon) ? prev?.Icon : icon,
                                string.IsNullOrEmpty(loc) ? prev?.Location : loc);
                        }
                        catch { /* una entrada rota no debe impedir las demás */ }
                    }
                }
                catch { /* la clave puede no existir o no tener permiso */ }
            }

            return _index = map;
        }
    }

    /// <summary>Devuelve el icono de la app como PNG, o null si no tiene uno localizable.</summary>
    public static byte[]? GetPng(AppItem app)
    {
        if (app.Id.StartsWith(@"MSIX\", StringComparison.OrdinalIgnoreCase))
        {
            var logo = MsixLogo(app.Id);
            if (logo is not null) return logo;
        }

        if (!Index().TryGetValue(app.Name, out var entry)) return null;

        if (!string.IsNullOrEmpty(entry.Icon))
        {
            var path = ParsePath(entry.Icon);
            if (path is not null && File.Exists(path))
            {
                var png = ExtractIcon(path);
                if (png is not null) return png;
            }
        }

        if (!string.IsNullOrEmpty(entry.Location))
        {
            var exe = FindMainExe(entry.Location, app.Name);
            if (exe is not null) return ExtractIcon(exe);
        }

        return null;
    }

    // ------------------------------------------------------------------
    // MSIX: logo declarado en AppxManifest.xml (archivo PNG dentro del paquete)
    // ------------------------------------------------------------------

    private static byte[]? MsixLogo(string id)
    {
        try
        {
            // "MSIX\Nombre_versión_arq__editor" → carpeta del paquete en WindowsApps
            var dir = Path.Combine(WindowsAppsDir, id[5..]);
            var manifest = Path.Combine(dir, "AppxManifest.xml");
            if (!File.Exists(manifest)) return null;

            var doc = XDocument.Load(manifest);
            var visual = doc.Descendants().FirstOrDefault(e => e.Name.LocalName == "VisualElements");
            var rel = visual?.Attribute("Square44x44Logo")?.Value
                      ?? doc.Descendants().FirstOrDefault(e => e.Name.LocalName == "Logo")?.Value;
            if (string.IsNullOrWhiteSpace(rel)) return null;

            // La imagen puede venir en varias escalas: "Logo.scale-100.png", "Logo.scale-200.png"...
            // Usamos la más grande que exista.
            var full = Path.Combine(dir, rel.Replace('/', '\\'));
            var folder = Path.GetDirectoryName(full);
            var stem = Path.GetFileNameWithoutExtension(full);
            if (folder is null || !Directory.Exists(folder)) return null;

            var best = Directory.GetFiles(folder, stem + "*.png")
                .Where(f => Path.GetFileNameWithoutExtension(f).StartsWith(stem, StringComparison.OrdinalIgnoreCase))
                .OrderByDescending(f => new FileInfo(f).Length)
                .FirstOrDefault();
            if (best is null && File.Exists(full)) best = full;

            return best is null ? null : File.ReadAllBytes(best);
        }
        catch
        {
            return null;
        }
    }

    // ------------------------------------------------------------------
    // Ejecutables y iconos
    // ------------------------------------------------------------------

    /// <summary>Busca el .exe principal en la carpeta de instalación: el que se parezca al nombre, o el más grande.</summary>
    private static string? FindMainExe(string location, string appName)
    {
        try
        {
            if (!Directory.Exists(location)) return null;

            var exes = Directory.GetFiles(location, "*.exe", SearchOption.TopDirectoryOnly)
                .Where(f => !Path.GetFileName(f).Contains("unins", StringComparison.OrdinalIgnoreCase))
                .ToList();
            if (exes.Count == 0) return null;

            var name = Normalize(appName);
            var byName = exes.FirstOrDefault(f =>
            {
                var n = Normalize(Path.GetFileNameWithoutExtension(f));
                return n.Length >= 3 && (name.Contains(n) || n.Contains(name));
            });

            return byName ?? exes.OrderByDescending(f => new FileInfo(f).Length).First();
        }
        catch
        {
            return null;
        }
    }

    private static string Normalize(string s) =>
        new string(s.Where(char.IsLetterOrDigit).ToArray()).ToLowerInvariant();

    /// <summary>Extrae el icono de un .exe/.dll/.ico y lo devuelve como PNG.</summary>
    private static byte[]? ExtractIcon(string path)
    {
        try
        {
            using var icon = path.EndsWith(".ico", StringComparison.OrdinalIgnoreCase)
                ? new Icon(path, 64, 64)
                : Icon.ExtractAssociatedIcon(path);
            if (icon is null) return null;

            using var bitmap = icon.ToBitmap();
            using var ms = new MemoryStream();
            bitmap.Save(ms, ImageFormat.Png);
            return ms.ToArray();
        }
        catch
        {
            return null;
        }
    }

    /// <summary>Quita comillas, variables de entorno y el sufijo ",N" (índice del icono).</summary>
    private static string? ParsePath(string raw)
    {
        var s = raw.Trim().Trim('"');
        int comma = s.LastIndexOf(',');
        if (comma > 1 && int.TryParse(s[(comma + 1)..], out _))
            s = s[..comma].Trim().Trim('"');
        if (string.IsNullOrWhiteSpace(s)) return null;
        return Environment.ExpandEnvironmentVariables(s);
    }
}
