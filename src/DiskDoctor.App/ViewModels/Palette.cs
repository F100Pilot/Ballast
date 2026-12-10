using System.Windows;
using System.Windows.Media;

using DiskDoctor.Domain.Rules;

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
