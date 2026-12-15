using System.Collections.ObjectModel;
using System.Runtime.InteropServices.WindowsRuntime;
using System.Text.Json;
using AppUpdater.Models;
using Microsoft.UI.Xaml.Media.Imaging;
using Windows.Storage.Streams;

namespace AppUpdater.Services;

/// <summary>Estado compartido entre pantallas: lista de apps, actualizaciones y versiones omitidas.</summary>
public static class AppStore
{
    public static ObservableCollection<AppItem> All { get; } = new();
    public static ObservableCollection<AppItem> Updates { get; } = new();
    public static ObservableCollection<AppItem> UpToDate { get; } = new();

    public static DateTime? LastScan { get; private set; }
    public static bool IsLoaded { get; private set; }
    public static bool IsLoading { get; private set; }

    /// <summary>Se dispara (en el hilo de UI) cuando cambian las listas.</summary>
    public static event Action? Changed;

    private static readonly string SkipFile = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "AppUpdater", "omitidas.json");

    private static Dictionary<string, string> _skipped = LoadSkipped();

    public static async Task RefreshAsync()
    {
        if (IsLoading) return;
        IsLoading = true;
        try
        {
            var apps = await WingetService.GetInstalledAsync();
            All.Clear();
            foreach (var a in apps) All.Add(a);            LastScan = DateTime.Now;
            IsLoaded = true;
            Repartition();
            _ = LoadIconsAsync(apps); // no bloquea: los iconos aparecen cuando estén listos
        }
        finally
        {
            IsLoading = false;
        }
        Changed?.Invoke();
    }

    /// <summary>
    /// Extrae cada icono en un hilo de fondo y lo asigna en el hilo de UI
    /// (esta continuación vuelve al hilo de UI porque RefreshAsync no usa ConfigureAwait(false)).
    /// </summary>
    private static async Task LoadIconsAsync(IReadOnlyList<AppItem> apps)
    {
        foreach (var a in apps)
        {
            try
            {
                var png = await Task.Run(() => IconService.GetPng(a));
                if (png is null) continue;

                using var stream = new InMemoryRandomAccessStream();
                await stream.WriteAsync(png.AsBuffer());
                stream.Seek(0);

                var bmp = new BitmapImage();
                await bmp.SetSourceAsync(stream);
                a.Icon = bmp;
            }
            catch { /* sin icono: se queda la inicial */ }
        }
    }

    public static void Repartition()
    {
        Updates.Clear();
        UpToDate.Clear();
        foreach (var a in All)
        {
            if (!a.CanUpdate) continue;
            bool skipped = a.HasUpdate && _skipped.TryGetValue(a.Id, out var v) && v == a.AvailableVersion;
            if (a.HasUpdate && !skipped) Updates.Add(a);
            else UpToDate.Add(a);
        }
    }

    public static async Task LoadDetailsAsync(AppItem a)
    {
        if (a.DetailsLoaded) return;
        a.DetailsLoaded = true;
        try
        {
            var (desc, pub, notes) = await WingetService.GetDetailsAsync(a);
            a.Description = desc ?? (a.CanUpdate
                ? "winget no tiene una descripción para esta app."
                : "Esta app no está en el catálogo de winget, así que no se puede actualizar desde aquí.");
            a.Publisher = pub;
            a.ReleaseNotes = notes;
        }
        catch (Exception ex)
        {
            a.Description = "No se pudo cargar la descripción: " + ex.Message;
        }
    }

    public static async Task<bool> UpgradeAsync(AppItem a)
    {
        if (!a.CanUpgradeNow) return false;

        a.IsBusy = true;
        a.IsIndeterminate = true;
        a.Progress = 0;
        a.Status = "Preparando…";

        // Progress<T> se crea en el hilo de UI, así que los reportes vuelven a él
        var progress = new Progress<WingetProgress>(p =>
        {
            if (!a.IsBusy) return;
            if (p.Percent is double d) { a.IsIndeterminate = false; a.Progress = d; }
            else if (p.Indeterminate) a.IsIndeterminate = true;
            if (p.Status is not null) a.Status = p.Status;
        });

        UpgradeResult result;
        try
        {
            result = await WingetService.UpgradeAsync(a, progress);
        }
        catch (Exception ex)
        {
            result = new UpgradeResult(false, ex.Message);
        }

        a.IsBusy = false;
        if (result.Success)
        {
            var v = a.AvailableVersion;
            if (v is not null) a.InstalledVersion = v;
            a.AvailableVersion = null;
            a.Status = $"Actualizada a {v}";
            Repartition();
            Changed?.Invoke();
            return true;
        }

        a.Status = "No se pudo actualizar: " + result.Message;
        return false;
    }

    /// <summary>Oculta esta versión concreta; si sale una más nueva vuelve a aparecer.</summary>
    public static void Skip(AppItem a)
    {
        if (a.AvailableVersion is null) return;
        _skipped[a.Id] = a.AvailableVersion;
        SaveSkipped();
        Repartition();
        Changed?.Invoke();
    }

    private static Dictionary<string, string> LoadSkipped()
    {
        try
        {
            if (File.Exists(SkipFile))
                return JsonSerializer.Deserialize<Dictionary<string, string>>(File.ReadAllText(SkipFile))
                       ?? new();
        }
        catch { }
        return new();
    }

    private static void SaveSkipped()
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(SkipFile)!);
            File.WriteAllText(SkipFile, JsonSerializer.Serialize(_skipped));
        }
        catch { }
    }
}
