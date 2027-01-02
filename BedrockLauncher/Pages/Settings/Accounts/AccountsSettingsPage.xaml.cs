using BedrockLauncher.Classes;
using BedrockLauncher.Exceptions;
using BedrockLauncher.Handlers;
using BedrockLauncher.UI.Pages.Common;
using BedrockLauncher.ViewModels;
using System;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;

namespace BedrockLauncher.Pages.Settings.Accounts
{
    public partial class AccountsSettingsPage : Page
    {
        public AccountsSettingsPage()
        {
            InitializeComponent();
        }

        private async void Page_Loaded(object sender, RoutedEventArgs e) => await RefreshAccounts();

        private async Task RefreshAccounts() => AccountsList.ItemsSource = await AccountHandler.GetAddedAccounts();

        private async void AddButton_Click(object sender, RoutedEventArgs e) => await ManageAccounts(async () =>
        {
            var account = await AccountHandler.SignIn(new WindowInteropHelper(Window.GetWindow(this)).Handle);
            if (account != null) MainDataModel.Default.Config.Account_Add(account);
        });

        private async void RemoveButton_Click(object sender, RoutedEventArgs e)
        {
            var account = (sender as Button).DataContext as BLAccount;

            var title = this.FindResource("Dialog_RemoveAccount_Title") as string;
            var content = this.FindResource("Dialog_RemoveAccount_Text") as string;
            if (await DialogPrompt.ShowDialog_YesNo(title, content, account.Gamertag) != System.Windows.Forms.DialogResult.Yes) return;

            await ManageAccounts(async () =>
            {
                await AccountHandler.Remove(account);
                MainDataModel.Default.Config.Account_Remove(account);
            });
        }

        private async Task ManageAccounts(Func<Task> action)
        {
            AddButton.IsEnabled = AccountsList.IsEnabled = false;
            try
            {
                await action();
            }
            catch (PackageManagerException ex)
            {
                _ = MainDataModel.BackwardsCommunicationHost.exceptionmsg(ex);
            }
            finally
            {
                await RefreshAccounts();
                AddButton.IsEnabled = AccountsList.IsEnabled = true;
            }
        }
    }
}
