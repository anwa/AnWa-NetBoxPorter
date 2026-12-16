using System.Globalization;
using System.Windows;

using AnWa.NetBoxPorter.Core.Profiles;
using AnWa.NetBoxPorter.Core.Security;

using AnWaSoft.Design.Wpf.Controls;
using AnWaSoft.Design.Wpf.Status;

using Microsoft.Win32;

namespace AnWa.NetBoxPorter.Gui.Windows;

/// <summary>Creates or changes a connection profile. When editing, an empty token field keeps the stored token.</summary>
public partial class ProfileWindow : ChromeWindow
{
    private readonly ProfileStore _store;
    private readonly ConnectionProfile? _existing;

    public ProfileWindow(ProfileStore store, ConnectionProfile? existing)
    {
        _store = store;
        _existing = existing;
        InitializeComponent();

        Title = existing is null ? "Neues Profil" : $"Profil „{existing.Name}“ bearbeiten";
        SaveButton.Content = existing is null ? "Anlegen" : "Übernehmen";
        if (existing is not null)
        {
            NameBox.Text = existing.Name;
            UrlBox.Text = existing.BaseUrl.ToString();
            SkipTlsBox.IsChecked = existing.SkipCertificateValidation;
            CaBox.Text = existing.CaCertificatePath ?? string.Empty;
            TimeoutBox.Text = existing.TimeoutSeconds?.ToString(CultureInfo.CurrentCulture) ?? string.Empty;
            MaterialDesignThemes.Wpf.HintAssist.SetHelperText(TokenBox, "Leer lassen, um den gespeicherten Token zu behalten");
        }
        else
        {
            MaterialDesignThemes.Wpf.HintAssist.SetHelperText(TokenBox, "Alter Token (40 Zeichen) oder v2-Token (nbt_…); wird verschlüsselt gespeichert");
        }

        Loaded += (_, _) =>
        {
            NameBox.Focus();
            NameBox.SelectAll();
        };
    }

    /// <summary>The saved profile after the dialog was confirmed.</summary>
    public ConnectionProfile? Result { get; private set; }

    private void OnBrowseCaClick(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFileDialog
        {
            Title = "CA-Zertifikat auswählen",
            Filter = "Zertifikate (*.pem;*.crt;*.cer;*.der)|*.pem;*.crt;*.cer;*.der|Alle Dateien (*.*)|*.*",
        };
        if (dialog.ShowDialog(this) == true)
        {
            CaBox.Text = dialog.FileName;
        }
    }

    private void OnSaveClick(object sender, RoutedEventArgs e)
    {
        int? timeout = null;
        if (!string.IsNullOrWhiteSpace(TimeoutBox.Text))
        {
            if (!int.TryParse(TimeoutBox.Text.Trim(), NumberStyles.Integer, CultureInfo.CurrentCulture, out int seconds))
            {
                MessageDialog.Show(this, "Das Timeout muss eine ganze Zahl in Sekunden sein.", Title, StatusKind.Warning);
                TimeoutBox.Focus();
                return;
            }

            timeout = seconds;
        }

        var draft = new ProfileDraft(NameBox.Text, UrlBox.Text, SkipTlsBox.IsChecked == true, CaBox.Text, timeout);
        try
        {
            Result = _existing is null
                ? _store.Add(draft, TokenBox.Password)
                : _store.Update(_existing.Name, draft, TokenBox.Password);
        }
        catch (Exception ex) when (ex is ProfileException or SecretProtectionException)
        {
            MessageDialog.Show(this, ex.Message, Title, StatusKind.Warning);
            return;
        }

        TokenBox.Clear();
        DialogResult = true;
    }
}
