using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Net.Http;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using BedrockLauncher.Classes;
using BedrockLauncher.Downloaders;
using BedrockLauncher.Exceptions;
using BedrockLauncher.Localization.Language;
using BedrockLauncher.UI.Pages.Common;
using BedrockLauncher.ViewModels;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using Microsoft.Win32;
using Windows.Security.Authentication.Web.Core;
using Windows.Security.Credentials;

namespace BedrockLauncher.Handlers
{
    /// <summary>
    /// Signs Microsoft accounts in through the Windows account broker. The password is only ever typed into the
    /// Microsoft window and Windows keeps the session; the launcher stores the account id, the XUID and the gamertag.
    /// </summary>
    public static class AccountHandler
    {
        public const string SelectArgument = "--gdkSelectAccount";

        private const string ProviderId = "https://login.microsoft.com";
        private const string ProviderAuthority = "consumers";
        private const string XboxLiveScope = "service::user.auth.xboxlive.com::MBI_SSL";
        private const string ClientId = "none";

        private const string XboxProviderId = "https://xsts.auth.xboxlive.com";
        private const string XboxCurrentAccountKey = @"Software\Microsoft\XboxLive";
        private const string WindowsPoliciesKey = @"SOFTWARE\Microsoft\Windows\CurrentVersion\Policies\System";

        private const int UserInfoInternetIdentity = 24;
        private static readonly TimeSpan RemoveTimeout = TimeSpan.FromSeconds(30);

        private const int ErrorCancelled = 1223;
        private const int ErrorWrongAccount = 1326;
        private const uint ErrorFailed = 0x80004005;

        private const string UserAuthenticateUrl = "https://user.auth.xboxlive.com/user/authenticate";
        private const string XstsAuthorizeUrl = "https://xsts.auth.xboxlive.com/xsts/authorize";

        /// <summary>Explains what playing with several accounts at once changes on the PC and turns it on if the user agrees.</summary>
        public static async Task<bool> EnableMultiAccount()
        {
            string title = LanguageManager.GetResource("Dialog_MultiAccount_Title") as string;
            string content = LanguageManager.GetResource("Dialog_MultiAccount_Text") as string;
            var result = await DialogPrompt.ShowDialog_YesNo(title, content);

            if (result == System.Windows.Forms.DialogResult.Yes) await RuntimeHandler.SetMultiAccount(true);
            return RuntimeHandler.IsMultiAccountEnabled();
        }

        /// <summary>
        /// At the end Windows offers to use the account on the whole PC, which replaces the one shown in its settings, and
        /// there is no way to skip that question, so the user is told what to answer first.
        /// </summary>
        /// <returns>The account that signed in, or null when the user declined or closed the Microsoft window.</returns>
        public static async Task<BLAccount> SignIn(IntPtr ownerWindow)
        {
            if (!IsWindowsSignInBlocked() && GetWindowsUserName() == null)
            {
                string title = LanguageManager.GetResource("Dialog_AddAccount_Title") as string;
                string content = LanguageManager.GetResource("Dialog_AddAccount_Text") as string;
                if (await DialogPrompt.ShowDialog_YesNo(title, content) != System.Windows.Forms.DialogResult.Yes) return null;
            }

            try
            {
                WebAccountProvider provider = await WebAuthenticationCoreManager.FindAccountProviderAsync(ProviderId, ProviderAuthority);
                WebTokenRequest request = new WebTokenRequest(provider, XboxLiveScope, ClientId, WebTokenRequestPromptType.ForceAuthentication);
                request.Properties.Add("Client_uiflow", "new_account");
                WebTokenRequestResult result = await WebAuthenticationCoreManagerInterop.RequestTokenForWindowAsync(ownerWindow, request);

                if (result.ResponseStatus == WebTokenRequestStatus.UserCancel) return null;
                if (result.ResponseStatus != WebTokenRequestStatus.Success)
                    throw new COMException(result.ResponseError?.ErrorMessage, unchecked((int)(result.ResponseError?.ErrorCode ?? 0)));

                WebTokenResponse response = result.ResponseData[0];
                return await GetXboxAccount(response.WebAccount.Id, response.Token);
            }
            catch (Exception e)
            {
                throw new AccountSignInFailedException(e);
            }
        }

        /// <summary>
        /// Makes an account the one the next game signs in with. Windows keeps one current Xbox account and only its own
        /// window can change it; the games that are already open keep theirs.
        /// </summary>
        /// <returns>False when the user closed the Xbox window.</returns>
        public static async Task<bool> SelectAccount(string packageFamilyName, string applicationId, IntPtr ownerWindow, BLAccount account)
        {
            try
            {
                int exitCode = await GdkInstance.RunInPackageAsync(packageFamilyName, applicationId, $"{SelectArgument} {ownerWindow} {account.Id}", Timeout.InfiniteTimeSpan);
                if (exitCode == ErrorCancelled) return false;
                if (exitCode == ErrorWrongAccount)
                    throw new InvalidOperationException($"This profile plays as {account.Gamertag}, but another account was chosen in the Xbox window.");
                if (exitCode != 0)
                    throw new Win32Exception(exitCode);

                return true;
            }
            catch (Exception e)
            {
                throw new AccountSignInFailedException(e);
            }
        }

        /// <summary>
        /// Runs inside the package, which Xbox Live needs to know the game: changes the account in the Xbox window unless
        /// it is already the current one. Returns 0 or the error.
        /// </summary>
        public static async Task<int> ShowAccountPicker(string[] args)
        {
            IntPtr ownerWindow = new IntPtr(long.Parse(args[1]));
            string accountId = args[2];

            try
            {
                WebAccountProvider provider = await WebAuthenticationCoreManager.FindAccountProviderAsync(XboxProviderId);
                WebTokenRequest request = CreateXboxRequest(provider);
                WebTokenRequestResult result = await WebAuthenticationCoreManager.GetTokenSilentlyAsync(request);
                if (IsSignedIn(result, accountId)) return 0;

                request = CreateXboxRequest(provider);
                request.Properties.Add("AllUsers", "true");
                request.Properties.Add("SwitchAccount", "true");
                WebAccount account = await FindWindowsAccount(accountId);

                using var pickerClosed = new CancellationTokenSource();
                if (account != null) _ = Task.Run(() => AccountPickerAutomation.Answer(account.UserName, pickerClosed.Token));
                result = await WebAuthenticationCoreManagerInterop.RequestTokenForWindowAsync(ownerWindow, request);
                pickerClosed.Cancel();

                if (result.ResponseStatus == WebTokenRequestStatus.Success) return IsSignedIn(result, accountId) ? 0 : ErrorWrongAccount;
                if (result.ResponseStatus == WebTokenRequestStatus.UserCancel) return ErrorCancelled;
                return unchecked((int)(result.ResponseError?.ErrorCode ?? ErrorFailed));
            }
            catch (Exception e)
            {
                return e.HResult;
            }
        }

        /// <summary>With the "Block Microsoft accounts" policy Windows cannot use an account on the whole PC and does not ask.</summary>
        private static bool IsWindowsSignInBlocked()
        {
            using RegistryKey key = Registry.LocalMachine.OpenSubKey(WindowsPoliciesKey);
            return key?.GetValue("NoConnectedUser") is int value && value != 0;
        }

        /// <summary>The accounts added from the launcher, without the one the user signs in to Windows with.</summary>
        public static async Task<List<BLAccount>> GetAddedAccounts()
        {
            string windowsUserName = GetWindowsUserName();
            List<BLAccount> accounts = new List<BLAccount>();

            foreach (BLAccount account in MainDataModel.Default.Config.accounts.Values)
            {
                account.UserName = (await FindWindowsAccount(account.Id))?.UserName;
                if (account.UserName == null || !string.Equals(account.UserName, windowsUserName, StringComparison.OrdinalIgnoreCase)) accounts.Add(account);
            }

            return accounts;
        }

        /// <summary>Removes the account from Windows, unless it is already gone.</summary>
        public static async Task Remove(BLAccount account)
        {
            try
            {
                WebAccount windowsAccount = await FindWindowsAccount(account.Id);
                if (windowsAccount == null) return;

                if (string.Equals(windowsAccount.UserName, GetWindowsUserName(), StringComparison.OrdinalIgnoreCase))
                    throw new InvalidOperationException("This is the account you sign in to Windows with.");

                using var timeout = new CancellationTokenSource(RemoveTimeout);
                var removal = Task.Run(() => AccountRemovalAutomation.Remove(windowsAccount.UserName, timeout.Token));
                await Task.WhenAny(removal, Task.Delay(RemoveTimeout));
                var window = removal.IsCompleted ? await removal : null;
                while (window != null && await FindWindowsAccount(account.Id) != null && !timeout.IsCancellationRequested) await Task.Delay(500);

                if (await FindWindowsAccount(account.Id) != null)
                    throw new TimeoutException("Windows still has this account. Remove it in Windows Settings, in Accounts, and try again.");
                if (window != null) AccountRemovalAutomation.Close(window);
            }
            catch (Exception e)
            {
                throw new AccountRemoveFailedException(e);
            }
        }

        private static async Task<WebAccount> FindWindowsAccount(string accountId)
        {
            WebAccountProvider provider = await WebAuthenticationCoreManager.FindAccountProviderAsync(ProviderId, ProviderAuthority);
            return await WebAuthenticationCoreManager.FindAccountAsync(provider, accountId);
        }

        /// <returns>The Microsoft account the user signs in to Windows with, or null when it is a local one.</returns>
        private static string GetWindowsUserName()
        {
            if (NetUserGetInfo(null, Environment.UserName, UserInfoInternetIdentity, out IntPtr buffer) != 0) return null;

            try
            {
                UserInfo24 info = Marshal.PtrToStructure<UserInfo24>(buffer);
                return info.InternetIdentity ? info.InternetPrincipalName : null;
            }
            finally
            {
                NetApiBufferFree(buffer);
            }
        }

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        private struct UserInfo24
        {
            public bool InternetIdentity;
            public uint Flags;
            public string InternetProviderName;
            public string InternetPrincipalName;
            public IntPtr UserSid;
        }

        [DllImport("netapi32.dll", CharSet = CharSet.Unicode)]
        private static extern int NetUserGetInfo(string serverName, string userName, int level, out IntPtr buffer);

        [DllImport("netapi32.dll")]
        private static extern int NetApiBufferFree(IntPtr buffer);

        /// <returns>The account Windows signs Xbox games in with, or null when there is none.</returns>
        public static BLAccount GetCurrentAccount()
        {
            using RegistryKey key = Registry.CurrentUser.OpenSubKey(XboxCurrentAccountKey);
            if (key?.GetValue("AccountId") is not string id || key.GetValue("Gamertag") is not string gamertag) return null;
            return new BLAccount(id, key.GetValue("Xuid")?.ToString(), gamertag);
        }

        private static WebTokenRequest CreateXboxRequest(WebAccountProvider provider)
        {
            WebTokenRequest request = new WebTokenRequest(provider);
            request.Properties.Add("Url", "https://xboxlive.com");
            request.Properties.Add("Target", "user.auth.xboxlive.com");
            request.Properties.Add("Policy", "MBI_SSL");
            return request;
        }

        private static bool IsSignedIn(WebTokenRequestResult result, string accountId) =>
            result.ResponseStatus == WebTokenRequestStatus.Success &&
            string.Equals(result.ResponseData[0].WebAccount?.Id, accountId, StringComparison.OrdinalIgnoreCase);

        private static async Task<BLAccount> GetXboxAccount(
string accountId, string token)
        {
            string ticket = token.StartsWith("t=") ? token : "t=" + token;

            JObject user = await PostXboxRequest(UserAuthenticateUrl, new
            {
                RelyingParty = "http://auth.xboxlive.com",
                TokenType = "JWT",
                Properties = new { AuthMethod = "RPS", SiteName = "user.auth.xboxlive.com", RpsTicket = ticket }
            });

            JObject xsts = await PostXboxRequest(XstsAuthorizeUrl, new
            {
                RelyingParty = "http://xboxlive.com",
                TokenType = "JWT",
                Properties = new { UserTokens = new[] { user.Value<string>("Token") }, SandboxId = "RETAIL" }
            });

            JToken claims = xsts["DisplayClaims"]["xui"][0];
            return new BLAccount(accountId, claims.Value<string>("xid"), claims.Value<string>("gtg"));
        }

        private static async Task<JObject> PostXboxRequest(string url, object body)
        {
            using var request = new HttpRequestMessage(HttpMethod.Post, url);
            request.Headers.Add("x-xbl-contract-version", "1");
            request.Content = new StringContent(JsonConvert.SerializeObject(body), Encoding.UTF8, "application/json");

            using var response = await SharedHttpClient.Instance.SendAsync(request);
            response.EnsureSuccessStatusCode();
            return JObject.Parse(await response.Content.ReadAsStringAsync());
        }
    }
}
