using System.Text.Json;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Filee.App.Services;
using Filee.Core.Localization;

namespace Filee.App.Views.Pages;

public partial class EncodingPage : UserControl
{
    private ILocalizer Loc => AppHost.Get<ILocalizer>();

    public EncodingPage()
    {
        InitializeComponent();
        var labels = new[]
        {
            Loc["tools.utf8"], Loc["tools.binary"], Loc["tools.octal"], Loc["tools.decimal"], Loc["tools.hex"],
            "Base32", "Base64", "Base64URL", "URL", "HTML", "JSON"
        };
        SourceFormat.ItemsSource = TargetFormat.ItemsSource = labels;
        SourceFormat.SelectedIndex = 0;
        TargetFormat.SelectedIndex = 1;
        Input.PropertyChanged += (_, change) =>
        {
            if (change.Property == TextBox.TextProperty)
                ClearResult();
        };
        SourceFormat.SelectionChanged += (_, _) => ClearResult();
        TargetFormat.SelectionChanged += (_, _) => ClearResult();
    }

    private void ClearResult()
    {
        Output.Text = "";
        EncodingStatus.Text = "";
    }

    private void Reverse(object? sender, RoutedEventArgs e)
    {
        var (input, output) = (Input.Text, Output.Text);
        (SourceFormat.SelectedIndex, TargetFormat.SelectedIndex) = (TargetFormat.SelectedIndex, SourceFormat.SelectedIndex);
        if (!string.IsNullOrEmpty(output))
        {
            Input.Text = output;
            Output.Text = input;
        }
    }

    private void ConvertText(object? sender, RoutedEventArgs e)
    {
        EncodingStatus.Text = "";
        try
        {
            Output.Text = TextEncodingTool.ConvertText(Input.Text ?? "", (TextFormat)SourceFormat.SelectedIndex,
                (TextFormat)TargetFormat.SelectedIndex);
        }
        catch (Exception ex) when (ex is ArgumentException or FormatException or OverflowException or JsonException)
        {
            Output.Text = "";
            EncodingStatus.Text = Loc["tools.invalid_encoding"];
        }
    }

}
