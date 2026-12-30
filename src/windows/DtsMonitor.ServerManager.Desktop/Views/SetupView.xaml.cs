using System.Windows;
using DtsMonitor.ServerManager.Desktop.ViewModels;

namespace DtsMonitor.ServerManager.Desktop.Views;

/// <summary>Vue de l'assistant de configuration ; le mot de passe passe du champ masqué au modèle de vue sans liaison.</summary>
internal sealed partial class SetupView
{
    public SetupView()
    {
        InitializeComponent();
        DataContextChanged += (_, e) =>
        {
            if (e.OldValue is SetupViewModel previous)
            {
                previous.PasswordCleared -= OnPasswordCleared;
            }

            if (e.NewValue is SetupViewModel current)
            {
                current.PasswordCleared += OnPasswordCleared;
            }
        };
    }

    private void OnPasswordChanged(object sender, RoutedEventArgs e)
    {
        if (DataContext is SetupViewModel viewModel)
        {
            viewModel.AdminPassword = AdminPasswordBox.Password;
        }
    }

    private void OnPasswordCleared(object? sender, EventArgs e) => Dispatcher.Invoke(AdminPasswordBox.Clear);
}
