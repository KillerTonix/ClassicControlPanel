using System;
using System.Collections.Generic;
using System.Linq;
using ClassicControlPanel.Models;
using ClassicControlPanel.Services;

namespace ClassicControlPanel.ViewModels
{
    /// <summary>
    /// The Windows 7 User Accounts tasks. Prepare runs on the UI thread: it reads the account, asks for input
    /// (UiServices.Prompt) and returns the work to run in the background, or null when cancelled.
    /// The work returns the status message shown next to the task.
    /// Only the user's own password changes without elevation; renaming, account type, creating and deleting
    /// accounts go through UacHelper (one UAC prompt). Another account's password is set only when this app
    /// already runs as administrator, so a password never travels on a command line.
    /// </summary>
    public static class AccountTasks
    {
        private const string StandardDescription =
            "Standard account users can use most software and change system settings that do not affect other users or the security of the computer.";
        private const string AdminDescription =
            "Administrators have complete access to the computer and can make any desired changes. Based on notification settings, administrators may be asked to provide their password or confirmation before making changes that affect other users.";

        public static Func<string> Prepare(string task, string user, MainViewModel main)
        {
            LocalAccount account;
            try
            {
                account = user == null ? UserAccountService.GetCurrent() : UserAccountService.GetAccounts().FirstOrDefault(a => a.Name == user);
            }
            catch (Exception ex)
            {
                UiServices.Error(SettingsBackend.Describe(ex), "User Accounts");
                return null;
            }

            if (task == "create") return CreateAccount();

            if (account == null)
            {
                UiServices.Info(user == null
                    ? "You are signed in with a domain account. Its name, password and type are managed by your network administrator."
                    : "The account " + user + " no longer exists.", "User Accounts");
                return null;
            }

            bool own = account.IsCurrent;
            switch (task)
            {
                case "password":
                    if (account.IsMicrosoftAccount)
                    {
                        UiServices.Info(account.DisplayName + " signs in with a Microsoft account. Its password belongs to the Microsoft account and is changed online.", "User Accounts");
                        return null;
                    }
                    return own ? ChangeOwnPassword() : SetOtherPassword(account, main);
                case "removepassword":
                    if (account.IsMicrosoftAccount)
                    {
                        UiServices.Info("An account that signs in with a Microsoft account always has a password.", "User Accounts");
                        return null;
                    }
                    return RemoveOwnPassword();
                case "rename": return Rename(account, own);
                case "type": return ChangeType(account, own);
                case "delete": return Delete(account);
                case "picture":
                    UiServices.Info("Account pictures can't be changed from Classic Control Panel yet.", "User Accounts");
                    return null;
                default:
                    return null;
            }
        }

        // ---- your own password (no elevation: NetUserChangePassword checks the current password) --------------

        private static Func<string> ChangeOwnPassword()
        {
            var request = new PromptRequest
            {
                Title = "Change your password",
                Heading = "Change your password",
                Text = "If your account doesn't have a password yet, leave Current password blank.",
                Warning = "If the password contains capital letters, they must be typed the same way every time you log on.",
                OkText = "Change password",
                Validate = v => v["new"] != v["confirm"] ? "The passwords you typed do not match. Type the new password again in both boxes." : null
            };
            request.Fields.Add(new PromptField { Key = "old", Label = "Current password", Kind = "password" });
            request.Fields.Add(new PromptField { Key = "new", Label = "New password", Kind = "password" });
            request.Fields.Add(new PromptField { Key = "confirm", Label = "Confirm new password", Kind = "password" });
            var values = UiServices.Prompt(request);
            if (values == null) return null;
            string oldPassword = values["old"], newPassword = values["new"];
            return () =>
            {
                UserAccountService.ChangeOwnPassword(oldPassword, newPassword);
                return newPassword.Length == 0 ? "Your password was removed." : "Your password was changed.";
            };
        }

        private static Func<string> RemoveOwnPassword()
        {
            var request = new PromptRequest
            {
                Title = "Remove your password",
                Heading = "Remove your password",
                Text = "Without a password, anyone who can use this computer can sign in to your account.",
                OkText = "Remove password"
            };
            request.Fields.Add(new PromptField { Key = "old", Label = "Current password", Kind = "password" });
            var values = UiServices.Prompt(request);
            if (values == null) return null;
            string oldPassword = values["old"];
            return () =>
            {
                UserAccountService.ChangeOwnPassword(oldPassword, string.Empty);
                return "Your password was removed.";
            };
        }

        private static Func<string> SetOtherPassword(LocalAccount account, MainViewModel main)
        {
            if (!UacHelper.IsElevated)
            {
                if (UiServices.Confirm("To set the password of another account, Control Panel must run as administrator.\n\nRestart Control Panel as administrator now?", "User Accounts"))
                    main?.RestartElevated();
                return null;
            }
            var request = new PromptRequest
            {
                Title = "Change a password",
                Heading = "Change " + account.DisplayName + "'s password",
                Warning = "If you do this, " + account.DisplayName + " will lose all EFS-encrypted files, personal certificates, and stored passwords for Web sites or network resources.",
                OkText = "Change password",
                Validate = v => v["new"] != v["confirm"] ? "The passwords you typed do not match. Type the new password again in both boxes." : null
            };
            request.Fields.Add(new PromptField { Key = "new", Label = "New password", Kind = "password" });
            request.Fields.Add(new PromptField { Key = "confirm", Label = "Confirm new password", Kind = "password" });
            var values = UiServices.Prompt(request);
            if (values == null) return null;
            string name = account.Name, password = values["new"];
            return () =>
            {
                UserAccountService.SetPassword(name, password);
                return "The password was changed.";
            };
        }

        // ---- administrator tasks (one UAC prompt each) ----------------------------------------------------------

        private static Func<string> Rename(LocalAccount account, bool own)
        {
            var request = new PromptRequest
            {
                Title = "Change account name",
                Heading = own ? "Type a new account name" : "Type a new account name for " + account.DisplayName + "'s account",
                Text = "This name will appear on the Welcome screen and on the Start menu.",
                OkText = "Change Name",
                Validate = v => string.IsNullOrWhiteSpace(v["name"]) ? "Type a name." : null
            };
            request.Fields.Add(new PromptField { Key = "name", Label = "New account name", Value = account.DisplayName, MaxLength = 256 });
            var values = UiServices.Prompt(request);
            if (values == null) return null;
            string name = account.Name, fullName = values["name"].Trim();
            return () => Elevated(new ElevatedOperation { Kind = "user_fullname", Name = name, Value = fullName }, "The account name was changed.");
        }

        private static Func<string> ChangeType(LocalAccount account, bool own)
        {
            var request = new PromptRequest
            {
                Title = "Change account type",
                Heading = own ? "Choose a new account type" : "Choose a new account type for " + account.DisplayName,
                OkText = "Change Account Type"
            };
            var field = new PromptField { Key = "type", Kind = "choice", Value = account.IsAdministrator ? "1" : "0" };
            field.Choices.Add(new PromptChoice { Label = "Standard user", Value = "0", Description = StandardDescription });
            field.Choices.Add(new PromptChoice { Label = "Administrator", Value = "1", Description = AdminDescription });
            request.Fields.Add(field);
            var values = UiServices.Prompt(request);
            if (values == null || values["type"] == field.Value) return null;
            if (values["type"] == "0" && !CanDemote(account.Name)) return null;
            string name = account.Name, admin = values["type"];
            return () => Elevated(new ElevatedOperation { Kind = "user_admin", Name = name, Value = admin },
                admin == "1" ? "The account is now an administrator." : "The account is now a standard user." +
                (own ? " Sign out and back in for the change to take effect." : string.Empty));
        }

        private static Func<string> CreateAccount()
        {
            var request = new PromptRequest
            {
                Title = "Create New Account",
                Heading = "Name the account and choose an account type",
                Text = "This name will appear on the Welcome screen and on the Start menu.",
                OkText = "Create Account",
                Validate = v => UserAccountService.IsValidUserName(v["name"]?.Trim())
                    ? null
                    : "Type a name of up to 20 characters without \" / \\ [ ] : ; | = , + * ? < > @"
            };
            request.Fields.Add(new PromptField { Key = "name", Label = "New account name", MaxLength = 20 });
            var type = new PromptField { Key = "type", Kind = "choice", Value = "standard" };
            type.Choices.Add(new PromptChoice { Label = "Standard user", Value = "standard", Description = StandardDescription });
            type.Choices.Add(new PromptChoice { Label = "Administrator", Value = "admin", Description = AdminDescription });
            request.Fields.Add(type);
            var values = UiServices.Prompt(request);
            if (values == null) return null;
            string name = values["name"].Trim(), kind = values["type"];
            return () => Elevated(new ElevatedOperation { Kind = "user_create", Name = name, Value = kind },
                "The account " + name + " was created. It has no password yet.");
        }

        private static Func<string> Delete(LocalAccount account)
        {
            if (account.IsAdministrator && !CanDemote(account.Name)) return null;
            if (!UiServices.Confirm("Are you sure you want to delete " + account.DisplayName + "'s account?\n\n" +
                                    "Windows keeps the files in the account's user folder; you can delete them later.", "Delete Account"))
                return null;
            string name = account.Name;
            return () => Elevated(new ElevatedOperation { Kind = "user_delete", Name = name }, "The account was deleted.");
        }

        /// <summary>Checked here as well as in the elevated helper, whose failures only come back as an exit code.</summary>
        private static bool CanDemote(string user)
        {
            try
            {
                UserAccountService.EnsureAnotherAdministrator(user);
                return true;
            }
            catch (InvalidOperationException ex)
            {
                UiServices.Error(ex.Message, "User Accounts");
                return false;
            }
        }

        private static string Elevated(ElevatedOperation op, string success)
        {
            var result = UacHelper.RunElevated(new List<ElevatedOperation> { op });
            if (result.Success) return success;
            if (result.Cancelled) return result.Message;
            throw new InvalidOperationException(result.Message ?? "The change could not be made.");
        }
    }
}
