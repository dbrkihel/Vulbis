using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Path = Avalonia.Controls.Shapes.Path;

namespace Vulbis.Launcher;

/// <summary>The identity of the project, as in brand/: its colours, its type and its drawings.</summary>
internal static class Brand
{
    public static readonly Color Ruby = Color.Parse("#CF302C"), Graphite = Color.Parse("#171719");
    public static readonly IBrush Background = new SolidColorBrush(Graphite), Surface = new SolidColorBrush(Color.Parse("#1F1F22")),
        Ivory = new SolidColorBrush(Color.Parse("#F6F3EF")), Quiet = new SolidColorBrush(Color.Parse("#A8A4A0")),
        Warning = new SolidColorBrush(Color.Parse("#F2C46D")), Bad = new SolidColorBrush(Color.Parse("#FF8A70")), Good = new SolidColorBrush(Color.Parse("#7BC48A"));
    public static readonly FontFamily Heading = new("avares://VulbisLauncher/Fonts#Space Grotesk");

    public static Control Logo(double width) => new StackPanel
    {
        Spacing = width * 0.09, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, Margin = new(0, 0, 0, 60),
        Children =
        {
            new Path { Data = Geometry.Parse(Symbol), Fill = Gradient(), Stretch = Stretch.Uniform, Width = width * 0.62 },
            new Path { Data = Geometry.Parse("F1 " + Wordmark), Fill = Ivory, Stretch = Stretch.Uniform, Width = width },
        },
    };

    /// <summary>The leaves in the corner of the banners.</summary>
    public static Control Leaves(double width) => new Path
    {
        Data = Geometry.Parse("M0 254 Q307 187 595 149 Q691 48 749 0 L749 110 Q634 178 346 254 Z M480 254 Q672 163 749 110 L749 254 Z"),
        Fill = new SolidColorBrush(Color.Parse("#7D1E28"), 0.8), Stretch = Stretch.Uniform, Width = width,
        HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Bottom,
    };

    public static TextBlock Title(string text, double size = 26) => new() { Text = text, FontFamily = Heading, FontWeight = FontWeight.Bold, FontSize = size, Foreground = Ivory };

    private static LinearGradientBrush Gradient() => new()
    {
        StartPoint = new RelativePoint(0, 0, RelativeUnit.Relative), EndPoint = new RelativePoint(0, 1, RelativeUnit.Relative),
        GradientStops = { new(Ruby, 0), new(Color.Parse("#BD2728"), 0.62), new(Color.Parse("#7D1E28"), 1) },
    };

    private const string Symbol = """
        M351 187 C377 136 419 88 450 88 C482 88 523 135 545 187 L450 290 Z M344 202 L450 363 L552 202 C571 239 583 275 569 302
        C550 332 506 346 483 371 C472 383 467 398 466 414 C503 371 558 368 578 314 C575 353 549 381 514 398 L550 393 C521 419 486
        434 450 435 C414 434 380 420 348 393 L384 398 C347 380 322 354 317 314 C337 368 395 371 432 414 C426 394 420 381 408 369
        C385 346 342 333 326 304 C311 276 324 238 344 202 Z
        """;

    private const string Wordmark = """
        M325.29 217.66 262.0 81.34H298.68L354 202.08H332.42L388.58 81.34H422.32L358.82 217.66Z M507.83 220.0Q476.6 220.0 459
        203.84Q441.39 187.67 441.39 157.68V81.34H475.34V156.51Q475.34 175.99 483.94 184.56Q492.53 193.12 508.04 193.12Q523.55
        193.12 532.14 184.56Q540.73 175.99 540.73 156.51V81.34H574.26V157.68Q574.26 187.67 556.66 203.84Q539.05 220.0 507.83
        220.0Z M612.82 217.66V81.34H646.77V191.96H720.33V217.66Z M744.43 217.66V81.34H816.11Q843.77 81.34 857.71 91.07Q871.64
        100.81 871.64 116.78Q871.64 127.49 865.99 135.38Q860.33 143.27 850.48 147.55Q840.63 151.84 827.84 151.84L831.83
        143.85Q845.66 143.85 856.35 148.04Q867.03 152.23 873.01 160.41Q878.98 168.59 878.98 180.47Q878.98 197.99 864.1
        207.83Q849.22 217.66 820.3 217.66ZM778.18 193.9H817.78Q830.99 193.9 837.8 189.91Q844.61 185.92 844.61 177.15Q844.61
        168.59 837.8 164.4Q830.99 160.21 817.78 160.21H775.66V137.23H811.92Q824.28 137.23 830.88 133.24Q837.48 129.25 837.48
        121.07Q837.48 113.08 830.88 109.09Q824.28 105.1 811.92 105.1H778.18Z M909.79 217.66V81.34H943.74V217.66Z M1031.76
        220.0Q1014.15 220.0 998.02 215.62Q981.88 211.24 972.03 204.23L983.56 180.47Q992.99 186.7 1005.88 190.69Q1018.76 194.68
        1031.97 194.68Q1042.03 194.68 1048.21 192.83Q1054.39 190.98 1057.32 187.67Q1060.26 184.36 1060.26 180.08Q1060.26 174.62
        1055.65 171.41Q1051.04 168.2 1043.49 166.15Q1035.95 164.11 1026.83 162.26Q1017.72 160.41 1008.6 157.68Q999.48 154.95
        991.94 150.67Q984.39 146.38 979.68 139.37Q974.96 132.36 974.96 121.46Q974.96 109.77 981.77 100.13Q988.59 90.49 1002.31
        84.75Q1016.04 79.0 1036.79 79.0Q1050.62 79.0 1064.03 82.02Q1077.44 85.04 1087.71 91.07L1077.23 115.03Q1066.97 109.58
        1056.7 106.95Q1046.43 104.32 1036.58 104.32Q1026.73 104.32 1020.44 106.46Q1014.15 108.6 1011.43 112.01Q1008.7 115.42
        1008.7 119.9Q1008.7 125.16 1013.31 128.37Q1017.93 131.58 1025.47 133.53Q1033.01 135.48 1042.13 137.43Q1051.25 139.37
        1060.36 141.9Q1069.48 144.44 1077.02 148.72Q1084.57 153.01 1089.28 160.02Q1094.0 167.03 1094.0 177.74Q1094.0 189.23
        1087.08 198.77Q1080.17 208.31 1066.44 214.16Q1052.71 220.0 1031.76 220.0Z
        """;
}
