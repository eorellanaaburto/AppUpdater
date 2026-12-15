using System.ComponentModel;
using System.Runtime.CompilerServices;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Media;
using Windows.Foundation;
using Windows.UI;

namespace AppUpdater.Models;

/// <summary>Una app instalada, tal como la ve winget.</summary>
public sealed class AppItem : INotifyPropertyChanged
{
    public event PropertyChangedEventHandler? PropertyChanged;

    public string Name { get; set; } = "";
    /// <summary>Id de winget (completo) o id local (ARP\...).</summary>
    public string Id { get; set; } = "";
    /// <summary>"winget", "msstore" o vacío si no viene de un catálogo.</summary>
    public string Source { get; set; } = "";
    /// <summary>True si winget puede actualizarla (tiene catálogo e id completo).</summary>
    public bool CanUpdate { get; set; }

    private string _installed = "";
    public string InstalledVersion
    {
        get => _installed;
        set { if (Set(ref _installed, value)) Raise(nameof(AvailableDisplay)); }
    }

    private string? _available;
    public string? AvailableVersion
    {
        get => _available;
        set
        {
            if (Set(ref _available, value))
                Raise(nameof(HasUpdate), nameof(AvailableDisplay), nameof(CanUpgradeNow));
        }
    }

    public bool HasUpdate => !string.IsNullOrWhiteSpace(AvailableVersion);
    public string AvailableDisplay => HasUpdate ? AvailableVersion! : "Al día";
    public bool CanUpgradeNow => CanUpdate && HasUpdate && !IsBusy;

    // ---- Estado de actualización ----
    private bool _busy;
    public bool IsBusy
    {
        get => _busy;
        set { if (Set(ref _busy, value)) Raise(nameof(CanUpgradeNow), nameof(ShowFinalStatus)); }
    }

    private double _progress;
    public double Progress
    {
        get => _progress;
        set { if (Set(ref _progress, value)) Raise(nameof(ProgressText)); }
    }

    private bool _indeterminate = true;
    public bool IsIndeterminate
    {
        get => _indeterminate;
        set { if (Set(ref _indeterminate, value)) Raise(nameof(ProgressText)); }
    }

    public string ProgressText => IsIndeterminate ? "" : $"{Progress:0}%";

    private string _status = "";
    public string Status
    {
        get => _status;
        set { if (Set(ref _status, value)) Raise(nameof(ShowFinalStatus)); }
    }

    public bool ShowFinalStatus => !IsBusy && !string.IsNullOrEmpty(Status);

    // ---- Detalles (winget show), se cargan al abrir la ficha ----
    private string _description = "Cargando descripción…";
    public string Description { get => _description; set => Set(ref _description, value); }

    private string? _publisher;
    public string? Publisher
    {
        get => _publisher;
        set { if (Set(ref _publisher, value)) Raise(nameof(HeaderLine)); }
    }

    private string? _releaseNotes;
    public string? ReleaseNotes
    {
        get => _releaseNotes;
        set { if (Set(ref _releaseNotes, value)) Raise(nameof(HasReleaseNotes)); }
    }

    public bool HasReleaseNotes => !string.IsNullOrWhiteSpace(ReleaseNotes);
    public bool DetailsLoaded { get; set; }

    // ---- Presentación ----
    public string SourceLabel => Source switch
    {
        "winget" => "vía winget",
        "msstore" => "Microsoft Store",
        "" => "Instalada localmente",
        _ => Source
    };

    public string HeaderLine => string.IsNullOrWhiteSpace(Publisher)
        ? SourceLabel.ToUpperInvariant()
        : $"{Publisher} · {SourceLabel}".ToUpperInvariant();

    public string Letter
    {
        get
        {
            foreach (var c in Name)
                if (char.IsLetterOrDigit(c)) return char.ToUpperInvariant(c).ToString();
            return "?";
        }
    }

    // ---- Icono real (se carga en segundo plano; si no hay, se muestra la inicial) ----
    private ImageSource? _icon;
    public ImageSource? Icon
    {
        get => _icon;
        set { if (Set(ref _icon, value)) Raise(nameof(IconVisibility), nameof(LetterVisibility)); }
    }

    public Visibility IconVisibility => Icon is null ? Visibility.Collapsed : Visibility.Visible;
    public Visibility LetterVisibility => Icon is null ? Visibility.Visible : Visibility.Collapsed;

    private static readonly (uint a, uint b)[] Palette =
    {
        (0x2563EB, 0x16A34A), (0x0EA5E9, 0x1E40AF), (0x6366F1, 0x4338CA),
        (0xF97316, 0xDC2626), (0x14B8A6, 0x0F766E), (0xA855F7, 0x6D28D9),
        (0xEC4899, 0xBE185D), (0x64748B, 0x1E293B), (0xEAB308, 0xB45309),
        (0x22C55E, 0x15803D)
    };

    private Brush? _tile;
    /// <summary>Degradado estable según el nombre (se crea en el hilo de UI al enlazar).</summary>
    public Brush TileBrush
    {
        get
        {
            if (_tile is not null) return _tile;
            int hash = 0;
            foreach (var c in Name) hash = unchecked(hash * 31 + c);
            var (a, b) = Palette[(int)((uint)hash % (uint)Palette.Length)];
            var brush = new LinearGradientBrush { StartPoint = new Point(0, 0), EndPoint = new Point(1, 1) };
            brush.GradientStops.Add(new GradientStop { Color = C(a), Offset = 0 });
            brush.GradientStops.Add(new GradientStop { Color = C(b), Offset = 1 });
            return _tile = brush;
        }
    }

    private static Color C(uint rgb) =>
        Color.FromArgb(255, (byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb);

    private bool Set<T>(ref T field, T value, [CallerMemberName] string? name = null)
    {
        if (EqualityComparer<T>.Default.Equals(field, value)) return false;
        field = value;
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
        return true;
    }

    private void Raise(params string[] names)
    {
        foreach (var n in names) PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(n));
    }
}
