using System.Windows;
using System.Windows.Media;

using DiskDoctor.Domain.Rules;
using DiskDoctor.Domain.Scanning;

namespace DiskDoctor.App.ViewModels;

/// <summary>Maps domain categories to the design tokens in Theme/Tokens.xaml (ui-design.md §2).</summary>
public static class Palette
{
    public static Brush Group(UsageGroup group) => Brush(group switch
    {
        UsageGroup.System => "GroupSystemColor",
        UsageGroup.Apps => "GroupAppsColor",
        UsageGroup.Personal => "GroupPersonalColor",
        UsageGroup.DevCache => "GroupDevCacheColor",
        UsageGroup.Temp => "GroupTempColor",
        UsageGroup.VirtualMachines => "GroupVmColor",
        UsageGroup.Unaccounted => "GroupUnaccountedColor",
        UsageGroup.Free => "GroupFreeColor",
        _ => "GroupOtherColor",
    });

    public static Brush Classification(Classification c) => Brush(c switch
    {
        Domain.Rules.Classification.Safe => "SafeColor",
        Domain.Rules.Classification.Review => "ReviewColor",
        _ => "ProtectedColor",
    });

    public static Brush Kind(ContentKind kind) => Fixed(kind switch
    {
        ContentKind.Video => 0x3D8BFF,
        ContentKind.Image => 0xA26BFF,
        ContentKind.Audio => 0x34D399,
        ContentKind.Archive => 0xFF9F1C,
        ContentKind.Programs => 0xFF4D6D,
        ContentKind.Games => 0xFFD23F,
        ContentKind.Code => 0x00C2A8,
        ContentKind.Documents => 0xC9D2E3,
        ContentKind.VirtualDisks => 0xFF7AC8,
        _ => 0x5B6478,
    });

    public static string KindLabel(ContentKind kind) => kind switch
    {
        ContentKind.Video => "Vídeo",
        ContentKind.Image => "Imagens",
        ContentKind.Audio => "Áudio",
        ContentKind.Archive => "Arquivos",
        ContentKind.Programs => "Programas e instaladores",
        ContentKind.Games => "Jogos e assets 3D",
        ContentKind.Code => "Código, pacotes e modelos",
        ContentKind.Documents => "Documentos",
        ContentKind.VirtualDisks => "Discos virtuais",
        _ => "Outros",
    };

    /// <summary>Age buckets of the last change, warm (recent) to cool (old).</summary>
    public static IReadOnlyList<(TimeSpan MaxAge, string Label, Brush Brush)> AgeBuckets { get; } =
    [
        (TimeSpan.FromDays(30), "Últimos 30 dias", Fixed(0xFF6A2B)),
        (TimeSpan.FromDays(182), "Até 6 meses", Fixed(0xFFB020)),
        (TimeSpan.FromDays(365), "Até 1 ano", Fixed(0xD6E05A)),
        (TimeSpan.FromDays(730), "Até 2 anos", Fixed(0x5EA8FF)),
        (TimeSpan.MaxValue, "Mais de 2 anos", Fixed(0x4A5F9E)),
    ];

    public static (string Label, Brush Brush) Age(DateTime lastWriteUtc, DateTime nowUtc)
    {
        var age = nowUtc - lastWriteUtc;
        foreach (var bucket in AgeBuckets)
        {
            if (age <= bucket.MaxAge)
            {
                return (bucket.Label, bucket.Brush);
            }
        }

        return (AgeBuckets[^1].Label, AgeBuckets[^1].Brush);
    }

    public static Brush Accent => Brush("AccentColor");

    public static Brush Danger => Brush("DangerColor");

    public static Brush Neutral => Brush("GroupOtherColor");

    public static string GroupLabel(UsageGroup group) => group switch
    {
        UsageGroup.System => "Sistema",
        UsageGroup.Apps => "Aplicações",
        UsageGroup.Personal => "Ficheiros pessoais",
        UsageGroup.DevCache => "Caches de desenvolvimento",
        UsageGroup.Temp => "Temporários e dumps",
        UsageGroup.VirtualMachines => "Máquinas virtuais",
        UsageGroup.Unaccounted => "Não contabilizado",
        UsageGroup.Free => "Livre",
        _ => "Outros",
    };

    public static string ClassificationLabel(Classification c) => c switch
    {
        Domain.Rules.Classification.Safe => "SEGURO",
        Domain.Rules.Classification.Review => "REVER",
        _ => "PROTEGIDO",
    };

    private static SolidColorBrush Fixed(int rgb)
    {
        var brush = new SolidColorBrush(Color.FromRgb((byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb));
        brush.Freeze();
        return brush;
    }

    private static SolidColorBrush Brush(string colorKey)
    {
        var color = Application.Current?.TryFindResource(colorKey) is Color c ? c : Fallback(colorKey);
        var brush = new SolidColorBrush(color);
        brush.Freeze();
        return brush;
    }

    private static Color Fallback(string key) => key switch
    {
        "AccentColor" => Color.FromRgb(0xFF, 0x6A, 0x2B),
        "DangerColor" => Color.FromRgb(0xFF, 0x6B, 0x85),
        "SafeColor" => Color.FromRgb(0x5E, 0xEA, 0xD4),
        "ReviewColor" => Color.FromRgb(0xFF, 0xC8, 0x57),
        _ => Color.FromRgb(0x8A, 0x86, 0x80),
    };
}
