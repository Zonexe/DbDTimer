using System.IO;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using DbDTimer.App.Common;
using DbDTimer.Core.Models;

namespace DbDTimer.App.ViewModels;

/// <summary>Карточка одного убийцы в визуальной сетке выбора.</summary>
public sealed class KillerCardViewModel : ViewModelBase
{
    private bool _isSelected;
    private ImageSource? _icon;

    public KillerCardViewModel(Killer model, Action<KillerCardViewModel> onSelected)
    {
        Model = model;
        SelectCommand = new RelayCommand(() => onSelected(this));
        Initials = BuildInitials(model.Name);
        _icon = LoadIcon(model.IconPath);
    }

    public Killer Model { get; }

    public int Id => Model.Id;

    public string Name => Model.Name;

    public string Initials { get; }

    public RelayCommand SelectCommand { get; }

    public ImageSource? Icon
    {
        get => _icon;
        private set
        {
            if (SetField(ref _icon, value))
            {
                OnPropertyChanged(nameof(HasIcon));
            }
        }
    }

    public bool HasIcon => _icon is not null;

    public bool IsSelected
    {
        get => _isSelected;
        set => SetField(ref _isSelected, value);
    }

    public void ReloadIcon() => Icon = LoadIcon(Model.IconPath);

    private static string BuildInitials(string name)
    {
        var trimmed = name.Trim();
        if (trimmed.Length == 0)
        {
            return "?";
        }

        var parts = trimmed.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length >= 2)
        {
            return $"{char.ToUpperInvariant(parts[0][0])}{char.ToUpperInvariant(parts[1][0])}";
        }

        return trimmed.Length >= 2
            ? trimmed[..2].ToUpperInvariant()
            : trimmed.ToUpperInvariant();
    }

    private static ImageSource? LoadIcon(string? path)
    {
        if (string.IsNullOrWhiteSpace(path) || !File.Exists(path))
        {
            return null;
        }

        try
        {
            var bitmap = new BitmapImage();
            bitmap.BeginInit();
            bitmap.CacheOption = BitmapCacheOption.OnLoad;
            bitmap.DecodePixelWidth = 128;
            bitmap.UriSource = new Uri(path, UriKind.Absolute);
            bitmap.EndInit();
            bitmap.Freeze();
            return bitmap;
        }
        catch (Exception)
        {
            return null;
        }
    }
}
