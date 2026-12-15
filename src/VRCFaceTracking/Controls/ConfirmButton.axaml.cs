using System.Windows.Input;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Interactivity;

namespace VRCFaceTracking.Controls;

internal sealed partial class ConfirmButton : Button
{
    public static readonly StyledProperty<string> PromptProperty =
        AvaloniaProperty.Register<ConfirmButton, string>(nameof(Prompt), string.Empty);

    public static readonly StyledProperty<ICommand?> ConfirmCommandProperty =
        AvaloniaProperty.Register<ConfirmButton, ICommand?>(nameof(ConfirmCommand));

    public ConfirmButton()
    {
        InitializeComponent();
        if (Flyout is Flyout { Content: Control content })
        {
            content.DataContext = this;
        }
    }

    protected override Type StyleKeyOverride => typeof(Button);

    public string Prompt
    {
        get => GetValue(PromptProperty);
        set => SetValue(PromptProperty, value);
    }

    public ICommand? ConfirmCommand
    {
        get => GetValue(ConfirmCommandProperty);
        set => SetValue(ConfirmCommandProperty, value);
    }

    private void Cancel_Click(object? sender, RoutedEventArgs e) => Flyout?.Hide();

    private void Confirm_Click(object? sender, RoutedEventArgs e)
    {
        if (Flyout is not { IsOpen: true } prompt)
        {
            return;
        }

        prompt.Hide();
        if (IsEffectivelyEnabled && IsEffectivelyVisible && ConfirmCommand is { } command && command.CanExecute(parameter: null))
        {
            command.Execute(parameter: null);
        }
    }
}
