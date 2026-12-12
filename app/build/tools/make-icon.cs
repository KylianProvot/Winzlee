// Rebuild Winzlee's Windows icon from its original vector artwork.
// Run from app/: dotnet run build/tools/make-icon.cs
#:package Magick.NET-Q8-AnyCPU@15.0.0
using ImageMagick;

var output = Path.Combine("src", "Filee.App", "Assets", "Icons");
var source = Path.Combine(output, "winzlee.svg");
var settings = new MagickReadSettings
{
    BackgroundColor = MagickColors.Transparent,
    Format = MagickFormat.Svg,
    Width = 512,
    Height = 512,
};
using var master = new MagickImage(File.ReadAllBytes(source), settings);
master.Write(Path.Combine(output, "winzlee.png"), MagickFormat.Png);
master.Settings.SetDefine(MagickFormat.Icon, "auto-resize", "256,128,64,48,32,24,16");
master.Write(Path.Combine(output, "winzlee.ico"), MagickFormat.Icon);
// Historical resource names used by inherited views show the same Winzlee artwork.
foreach (var extension in new[] { "png", "ico", "svg" })
    File.Copy(Path.Combine(output, "winzlee." + extension), Path.Combine(output, "filee." + extension), overwrite: true);
Console.WriteLine("Winzlee: 512 px PNG and 16/24/32/48/64/128/256 px ICO.");
