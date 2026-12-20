using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using GRANDEX.ViewModels;

namespace GRANDEX.Views;

public partial class MasukView : UserControl
{
    public MasukView() => InitializeComponent();

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        if (DataContext is not MasukViewModel vm) return;
        PropertyChangedEventManager.AddHandler(vm, OnPasswordDihapus, nameof(MasukViewModel.Password));
        if (vm.Username.Length == 0) KotakUsername.Focus();
        else KotakSandi.Focus();
    }

    // PasswordBox sengaja tidak mendukung binding, jadi isinya disalin manual ke dua arah.
    private void OnSandiBerubah(object sender, RoutedEventArgs e)
    {
        if (DataContext is MasukViewModel vm) vm.Password = KotakSandi.Password;
    }

    private void OnPasswordDihapus(object? sender, PropertyChangedEventArgs e)
    {
        if (sender is MasukViewModel { Password: "" } && KotakSandi.Password.Length > 0) KotakSandi.Clear();
    }
}
