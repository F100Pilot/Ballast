using System.Windows;

namespace DiskDoctor.App.Effects;

/// <summary>
/// Single switch for decorative motion and light effects. Off when Windows asks for less animation
/// ("Mostrar animações" off), in high-contrast mode, or when forced off (tests, DISKDOCTOR_NO_MOTION).
/// </summary>
public static class Motion
{
    internal static bool? ForcedOff { get; set; }

    public static bool Enabled =>
        ForcedOff != true
        && Environment.GetEnvironmentVariable("DISKDOCTOR_NO_MOTION") is null
        && SystemParameters.ClientAreaAnimation
        && !SystemParameters.HighContrast;

    public static bool Decorations => !SystemParameters.HighContrast;
}
